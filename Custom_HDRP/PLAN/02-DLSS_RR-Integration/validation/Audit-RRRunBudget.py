#!/usr/bin/env python3
import argparse
import hashlib
import json
import math
import re
import struct
import sys
from pathlib import Path


CAPS = {'r5b': (128, 16), 'b2': (2100, 700), 'editor-control': (96, 0)}
LANES = {'Noisy', 'Classic', 'RR'}


class BudgetError(ValueError):
    pass


def positive_int(value):
    return type(value) is int and value > 0


def audit_captures(captures, root, dry_run, successful_frames):
    if not captures:
        raise BudgetError('no measured captures in the B2 ledger')
    root = root.resolve()
    segments = {}
    files = set()
    for number, row in captures:
        capture = row['capture']
        if not isinstance(capture, dict):
            raise BudgetError(f'line {number}: expected a capture object')
        segment, ordinal = capture.get('segment'), capture.get('ordinal')
        if (not isinstance(segment, str) or not re.fullmatch(r'[a-z0-9][a-z0-9_-]{0,63}', segment) or
                type(ordinal) is not int or not 0 <= ordinal <= CAPS['b2'][0]):
            raise BudgetError(f'line {number}: invalid capture segment or sample ordinal')
        size, roi = capture.get('size'), capture.get('roi')
        if not isinstance(size, list) or len(size) != 2 or not all(map(positive_int, size)):
            raise BudgetError(f'line {number}: invalid capture size')
        if not isinstance(roi, list) or len(roi) != 4 or any(type(v) is not int for v in roi):
            raise BudgetError(f'line {number}: invalid capture ROI')
        x, y, w, h = roi
        if x < 0 or y < 0 or w <= 0 or h <= 0 or x + w > size[0] or y + h > size[1]:
            raise BudgetError(f'line {number}: capture ROI outside frame')
        exposure = capture.get('exposure')
        if type(exposure) not in (int, float) or not 0 < exposure < math.inf:
            raise BudgetError(f'line {number}: expected a finite positive capture exposure')
        lane = row['lane']
        if lane == 'RR' and not dry_run and row['frame'] not in successful_frames:
            raise BudgetError(f'line {number}: RR sample has no verified successful evaluate on its rendered frame')
        samples = segments.setdefault(segment, {}).setdefault(lane, [])
        if samples and ordinal != samples[-1][0] + 1:
            raise BudgetError(f'line {number}: {segment}/{lane} samples must be consecutive in render order')
        samples.append((ordinal, size, roi, exposure))

        path = root / segment / lane.lower() / f'{ordinal:03d}-LDR.raw'
        if not path.resolve().is_relative_to(root) or not path.is_file():
            raise BudgetError(f'line {number}: capture raw missing from {segment}/{lane} ordinal {ordinal}')
        with path.open('rb') as source:
            digest = hashlib.sha256()
            byte_count = 0
            for chunk in iter(lambda: source.read(1 << 20), b''):
                digest.update(chunk)
                byte_count += len(chunk)
        if byte_count != size[0] * size[1] * 4 or digest.hexdigest() != capture.get('sha256'):
            raise BudgetError(f'line {number}: RGBA8 byte count or SHA-256 mismatch for {segment}/{lane} ordinal {ordinal}')
        files.add(path)

    report = {}
    for segment, lanes in segments.items():
        if lanes.keys() != LANES:
            raise BudgetError(f'{segment}: measured captures require all three lanes')
        samples = lanes['Classic']
        if lanes['Noisy'] != samples or lanes['RR'] != samples:
            raise BudgetError(f'{segment}: capture ordinals, size, ROI or exposure differ across lanes')
        first, size, roi, exposure = samples[0]
        if any(sample[1:] != (size, roi, exposure) for sample in samples):
            raise BudgetError(f'{segment}: capture size, ROI and exposure must remain fixed within a segment')
        report[segment] = {'firstOrdinal': first, 'samplesPerLane': len(samples),
                           'size': size, 'roi': roi, 'exposure': exposure}
    for path in root.glob('*/*/*-LDR.raw'):
        if re.fullmatch(r'\d+-LDR\.raw', path.name) and path not in files:
            raise BudgetError(f'unledgered capture raw: {path.relative_to(root)}')
    return report


def audit_execution(evaluations, frame_rows, root):
    root = root.resolve()
    samples = {'BeforeNative', 'Fallback', 'NativeOutput', 'BeforePost', 'UberInput'}
    completed_frames = set()
    counts = {'success': 0, 'sdkFailureFallback': 0}
    epochs = {}
    files = set()
    last_ticket, last_boundary, last_frame = 0, 0, 0
    device = viewport = None
    for frame, call in evaluations.items():
        receipt = call.get('receipt')
        if not isinstance(receipt, dict):
            raise BudgetError(f'frame {frame}: missing Native execution receipt')

        def check(condition, message):
            if not condition:
                raise BudgetError(f'frame {frame}: {message}')

        unity_frame = frame_rows[frame]['unityFrame']
        evaluate = call['ticket']
        check(type(receipt.get('unityFrame')) is int and receipt['unityFrame'] == unity_frame and
              receipt.get('handoffAccepted') is True and type(receipt.get('handoffEntries')) is int and
              receipt['handoffEntries'] == 1, 'receipt not bound to a single accepted same-frame handoff')
        d, g, v, h = (receipt.get(k) for k in ('deviceGeneration', 'resourceGeneration', 'viewport', 'handle'))
        check(all(map(positive_int, (d, g, v, h))) and (device is None or (d, v) == (device, viewport)),
              'missing or changed device/camera identity')
        device, viewport = d, v
        target, boundary, completed = (receipt.get(k) for k in ('target', 'boundary', 'completed'))
        check(all(map(positive_int, (target, boundary, completed))) and
              last_boundary < target <= boundary <= completed < (1 << 64) - 1 and frame > last_frame,
              'incomplete, replayed or removed-device fence')
        create, allocate = receipt.get('create'), receipt.get('allocate')
        check(type(create) is int and type(allocate) is int and last_ticket < evaluate <= (1 << 31) - 1,
              'invalid or replayed execution tickets')
        if g not in epochs:
            check(g > max(epochs, default=0) and last_ticket < create < allocate < evaluate,
                  'new resource generation requires matching CREATE/ALLOCATE/EVALUATE order')
        else:
            check(g == max(epochs) and epochs[g] == (h, 'Success') and create == allocate == 0,
                  'subsequent frame needs the prior successful generation and EVALUATE only')
        last_ticket, last_boundary, last_frame = evaluate, boundary, frame
        raw_sdk, failure, outcome = call.get('sdkResult'), receipt.get('failure'), receipt.get('outcome')
        check(type(raw_sdk) is int and 0 <= raw_sdk <= (1 << 31) - 1 and type(failure) is int and
              ((outcome == 'Success' and raw_sdk == failure == 0) or
               (outcome == 'SpatialFallback' and raw_sdk != 0 and failure > 0)),
              'SDK call result and Native outcome disagree')
        epochs[g] = h, outcome
        size = receipt.get('size')
        check(isinstance(size, list) and len(size) == 2 and all(positive_int(x) and x <= 16384 for x in size) and
              receipt.get('format') == 'R16G16B16A16_SFloat', 'invalid FP16 execution extent or format')
        pixel_count = size[0] * size[1]
        pixels = receipt.get('pixels')
        check(isinstance(pixels, dict) and pixels.keys() == samples, 'missing or unexpected independent FP16 reads')
        data, identities = {}, {}
        for name in sorted(samples):
            source = pixels[name]
            check(isinstance(source, dict) and type(source.get('texture')) is int and source['texture'] != 0 and
                  type(source.get('unityFrame')) is int and source['unityFrame'] == unity_frame and source.get('size') == size,
                  f'{name} is not bound to the matching frame, texture and extent')
            path = root / str(frame) / f'{name}.rgba16f'
            check(path.resolve().is_relative_to(root) and path.is_file() and path.stat().st_size == pixel_count * 8,
                  f'{name} is missing or has wrong FP16 byte count')
            raw = path.read_bytes()
            check(hashlib.sha256(raw).hexdigest() == source.get('sha256'), f'{name} SHA-256 mismatch')
            check(all(word & 0x7c00 != 0x7c00 for (word,) in struct.iter_unpack('<H', raw)), f'{name} has nonfinite pixels')
            data[name], identities[name] = raw, source['texture']
            files.add(path)
        check(identities['BeforeNative'] == identities['NativeOutput'] and identities['BeforePost'] == identities['UberInput'] and
              len({identities['Fallback'], identities['NativeOutput'], identities['BeforePost']}) == 3,
              'Native/fallback/post/Uber texture identities do not match the handoff')
        before, fallback, output = (data[k] for k in ('BeforeNative', 'Fallback', 'NativeOutput'))
        check(not any(before) and any(fallback[i:i + 6] != fallback[:6] for i in range(8, len(fallback), 8)),
              'missing cleared sentinel or spatially varying fallback')
        check(output == data['BeforePost'] == data['UberInput'], 'Native output did not reach actual Uber bit-for-bit')
        if outcome == 'Success':
            check(any(output[i:i + 6] != output[:6] for i in range(8, len(output), 8)) and
                  any(output[i:i + 6] != fallback[i:i + 6] for i in range(0, len(output), 8)),
                  'SDK success has sentinel, constant, or fallback RGB output')
            counts['success'] += 1
            completed_frames.add(frame)
        else:
            check(output == fallback, 'SDK failure did not replace the whole output with the fallback')
            counts['sdkFailureFallback'] += 1
    check_files = set(root.glob('*/*.rgba16f'))
    if check_files != files:
        raise BudgetError('unledgered execution FP16 readback')
    return counts, completed_frames


def audit(rows, stage, dry_run, *, capture_root=None, execution_root=None):
    if capture_root is not None and stage != 'b2':
        raise BudgetError('three-lane capture audit is for B2 only')
    if execution_root is not None and dry_run:
        raise BudgetError('Native execution evidence requires a live ledger')
    if capture_root is not None and not dry_run and execution_root is None:
        raise BudgetError('live B2 capture audit requires --execution-root with same-frame success evidence')
    control = stage == 'editor-control'
    if control and not dry_run:
        raise BudgetError('Editor control is a zero-evaluate diagnostic; use --dry-run')
    frame_cap, evaluate_cap = CAPS[stage]
    session = None
    closed = False
    frames = []
    captures = []
    evaluations = {}
    tickets = set()
    last_unity_frame = -1 if control else 0
    last_lane = None

    for number, row in enumerate(rows, 1):
        def reject(reason):
            raise BudgetError(f'line {number}: {reason}')

        if not isinstance(row, dict):
            reject('expected a JSON object')
        event = row.get('event')
        if closed:
            reject('records after session end; the session cannot be reused or split')
        if capture_root is not None and 'capture' in row:
            if event != 'cameraFrame':
                reject('capture must belong to a cameraFrame event')
            captures.append((number, row))
        if session is None:
            session = row.get('session')
            if (event != 'begin' or not isinstance(session, str) or not session.strip() or
                    row.get('stage') != stage or row.get('dryRun') is not dry_run):
                reject('missing or mismatched session start')
            continue
        if row.get('session') != session:
            reject('record belongs to a different session')
        if event == 'cameraFrame':
            if len(frames) == frame_cap:
                reject(f'rendered camera frame ceiling exceeded ({frame_cap})')
            frame = row.get('frame')
            unity_frame, lane = row.get('unityFrame'), row.get('lane')
            if (not positive_int(frame) or frame != len(frames) + 1 or
                    type(unity_frame) is not int or unity_frame < (0 if control else 1) or unity_frame < last_unity_frame or
                    not isinstance(lane, str) or lane not in LANES or (control and lane == 'RR')):
                reject('invalid lane, Unity frame or rendered-camera ordinal')
            if unity_frame == last_unity_frame:
                if lane != last_lane:
                    reject('one Unity frame was shared by different lanes')
                if lane == 'RR' and not dry_run:
                    reject('one Unity frame was reused by live RR admissions')
            last_unity_frame, last_lane = unity_frame, lane
            frames.append(row)
        elif event == 'evaluateCall':
            if dry_run:
                reject('real evaluate recorded in zero-evaluate dry run')
            if len(tickets) == evaluate_cap:
                reject(f'real evaluate ceiling exceeded ({evaluate_cap})')
            frame, ticket = row.get('frame'), row.get('ticket')
            if (not positive_int(frame) or frame > len(frames) or frames[frame - 1]['lane'] != 'RR' or
                    frame in evaluations or not positive_int(ticket) or ticket in tickets):
                reject('evaluate is not tied to a distinct RR frame and ticket')
            evaluations[frame] = row
            tickets.add(ticket)
        elif event == 'end':
            if not frames or (not dry_run and not tickets):
                reject('no rendered camera frames or no real evaluate in live run')
            if (type(row.get('cameraFrames')) is not int or row['cameraFrames'] != len(frames) or
                    type(row.get('nativeEvaluateCalls')) is not int or row['nativeEvaluateCalls'] != len(tickets)):
                reject('event ledger disagrees with final camera or Native evaluate counters')
            closed = True
        else:
            reject('unexpected event; only a single begin/end pair is allowed')

    if not closed:
        raise BudgetError('missing session end; an incomplete log cannot attest to the budget')
    result = {'stage': stage, 'session': session, 'dryRun': dry_run,
              'cameraFrames': len(frames), 'nativeEvaluateCalls': len(tickets)}
    successful_frames = set()
    if execution_root is not None:
        result['execution'], successful_frames = audit_execution(evaluations, {row['frame']: row for row in frames}, execution_root)
    if capture_root is not None:
        result['captureSegments'] = audit_captures(captures, capture_root, dry_run, successful_frames)
    return result


def main(argv=None):
    parser = argparse.ArgumentParser(description='Audit a single session JSONL ledger; not a live budget guard or Hard Gate verdict.',
                                     epilog='B2 capture schema: measured cameraFrame events carry capture={segment, ordinal, '
                                            'size:[w,h], roi:[x,y,w,h], exposure:<linear multiplier>, sha256:<raw digest>}. '
                                            'Raw paths are <root>/<segment>/<noisy|classic|rr>/<NNN>-LDR.raw; '
                                            'omit capture for frames not used in the measurement.')
    parser.add_argument('stage', choices=CAPS)
    parser.add_argument('ledger', type=Path)
    parser.add_argument('--dry-run', action='store_true', help='require zero real Native evaluate calls')
    parser.add_argument('--capture-root', type=Path, help='check B2 three-lane capture files and alignment; live runs require --execution-root')
    parser.add_argument('--execution-root', type=Path, help='check live evaluateCall receipts and <root>/<camera ordinal>/<readback>.rgba16f; not a Hard Gate verdict')
    args = parser.parse_args(argv)
    try:
        with args.ledger.open(encoding='utf-8') as source:
            result = audit((json.loads(line) for line in source), args.stage, args.dry_run,
                           capture_root=args.capture_root, execution_root=args.execution_root)
    except (OSError, ValueError) as error:
        print(f'Budget audit rejected: {error}', file=sys.stderr)
        return 1
    print(json.dumps(result))
    return 0


if __name__ == '__main__':
    sys.exit(main())
