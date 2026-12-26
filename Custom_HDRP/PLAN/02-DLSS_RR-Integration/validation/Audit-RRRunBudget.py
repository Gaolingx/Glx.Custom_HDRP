#!/usr/bin/env python3
import argparse
import hashlib
import json
import math
import re
import struct
import sys
from pathlib import Path
from xml.etree import ElementTree as ET


CAPS = {'r5b': (128, 16), 'b2': (2100, 700), 'editor-control': (96, 0), 'editor-scenario': (96, 0),
        'editor-rigid-scenario': (208, 0), 'editor-rigid-rehearsal': (512, 0), 'editor-r5b-rehearsal': (128, 0),
        'editor-before-evaluate': (128, 0)}
LANES = {'Noisy', 'Classic', 'RR'}
R5B_SEGMENTS = ('fixed-exposure', 'automatic-exposure')
R5B_ORDINALS = list(range(4))


class BudgetError(ValueError):
    pass


def positive_int(value):
    return type(value) is int and value > 0


def audit_captures(captures, root, dry_run, successful_frames, scenario=False, r5b=False):
    if not captures:
        raise BudgetError('no measured captures in the ledger')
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
        provenance = None
        if scenario or r5b:
            pose, input_size = capture.get('pose'), capture.get('inputSize')
            if (not isinstance(input_size, list) or len(input_size) != 2 or not all(map(positive_int, input_size)) or
                    input_size != size or roi != [0, 0, *size] or
                    not isinstance(pose, list) or len(pose) != 7 or
                    not all(type(v) in (int, float) and -math.inf < v < math.inf for v in pose) or
                    capture.get('exposureSource') != 'HDRP-bound-texture'):
                raise BudgetError(f'line {number}: missing full-frame DLAA, pose, or bound exposure evidence')
            provenance = (input_size, pose)
        samples.append((ordinal, size, roi, exposure, provenance))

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

    if r5b and (tuple(segments) != R5B_SEGMENTS or any(lanes.keys() != {'Classic', 'RR'} for lanes in segments.values())):
        raise BudgetError('R5b requires fixed and automatic exposure with exactly Classic and RR')
    report = {}
    for segment, lanes in segments.items():
        if r5b:
            classic, rr = lanes['Classic'], lanes['RR']
            _, size, roi, exposure, provenance = classic[0]
            if any([s[0] for s in lane] != R5B_ORDINALS for lane in (classic, rr)) or any(
                    (s[1], s[2], s[4]) != (size, roi, provenance) or
                    (segment == 'fixed-exposure' and s[3] != exposure) for s in classic + rr):
                raise BudgetError(f'{segment}: mismatched R5b ordinals, full-frame geometry or fixed exposure')
            report[segment] = {'firstOrdinal': 0, 'samplesPerLane': len(classic), 'size': size, 'roi': roi}
            continue
        if lanes.keys() != LANES:
            raise BudgetError(f'{segment}: measured captures require all three lanes')
        samples = lanes['Classic']
        if lanes['Noisy'] != samples or lanes['RR'] != samples:
            raise BudgetError(f'{segment}: capture ordinals, size, ROI, pose or exposure differ across lanes')
        first, size, roi, exposure, _ = samples[0]
        if any(sample[1:4] != (size, roi, exposure) for sample in samples):
            raise BudgetError(f'{segment}: capture size, ROI and exposure must remain fixed within a segment')
        report[segment] = {'firstOrdinal': first, 'samplesPerLane': len(samples),
                           'size': size, 'roi': roi, 'exposure': exposure}
    for path in root.glob('*/*/*-LDR.raw'):
        if re.fullmatch(r'\d+-LDR\.raw', path.name) and path not in files:
            raise BudgetError(f'unledgered capture raw: {path.relative_to(root)}')
    return report


MOTION_SEGMENT = 'fixed-camera-motion-control'
RIGID_SEGMENT = 'fixed-rigid-motion-control'
RIGID_REHEARSAL_SEGMENT = 'fixed-rigid-motion-rehearsal'
MOTION_ORDINALS = list(range(32, 42))
RIGID_WARMUP = 30
RIGID_REHEARSAL_ORDINALS = list(range(RIGID_WARMUP + 120))
MOTION_READBACKS = ('BeforeNative', 'Fallback', 'NativeOutput', 'BeforePost', 'UberInput')


def fresh_branch_receipt(branches, *, metering_warmup=False):
    expected = {'RTR', 'RTAO', 'SSGI', 'RTGI', 'RTSSS', 'Shadow', 'PunctualShadow', 'AreaShadow'}
    return (branches is not None and len(branches) == len(expected) and {entry.tag for entry in branches} == expected and
            all(entry.get(key) == '0' for entry in branches for key in ('denoiseCalls', 'upscaleCalls', 'temporalDispatches', 'historyCopyDispatches')) and
            branches.find('RTR').get('dispatches') == '1' and branches.find('RTR').get('rtrAdjustWeightDispatches') == '1' and
            all(branches.find('RTR').get(key) == '0' for key in ('rtrTemporalDispatches', 'rtrHistoryCopyDispatches', 'rtrUpscaleDispatches')) and
            branches.find('SSGI').get('indirectDiffuseRoute') in ('Off', 'RayTraced') and
            (branches.find('SSGI').get('predictedIndirectDiffuseRoute') in ('Off', 'RayTraced') or
             metering_warmup and branches.find('SSGI').get('indirectDiffuseRoute') == 'Off' and
             branches.find('SSGI').get('predictedIndirectDiffuseRoute') == 'unobserved') and
            branches.find('SSGI').get('antialiasing') == 'None' and branches.find('AreaShadow').get('areaHistoryWrites') == '0')


def audit_motion(captures, root, rigid=False, full_rigid=False):
    def check(condition, message):
        if not condition:
            raise BudgetError(f'motion dry run: {message}')

    def xml(name):
        try:
            return ET.parse(root / name).getroot()
        except ET.ParseError as error:
            raise BudgetError(f'motion dry run: invalid {name}: {error}') from error

    def fields(node, *names):
        check(node is not None, f'missing receipt for {names}')
        try:
            return tuple(int(node.get(name, '')) for name in names)
        except ValueError as error:
            raise BudgetError(f'motion dry run: invalid integer fields {names}') from error

    ordinals = RIGID_REHEARSAL_ORDINALS if full_rigid else MOTION_ORDINALS
    warmup = RIGID_WARMUP if full_rigid else 0
    lanes = {lane: [row for _, row in captures if row['lane'] == lane] for lane in LANES}
    for lane, rows in lanes.items():
        check([r['capture']['ordinal'] for r in rows] == ordinals,
              f'{lane} replay ordinals must be {ordinals[0]}–{ordinals[-1]}')
        check(len({r['capture']['sha256'] for r in rows[warmup:]}) > 1, f'{lane} motion captures repeat one unchanged image')
    poses = [r['capture']['pose'] for r in lanes['Classic']]
    origin = poses[0][:3]
    qx, qy, qz, qw = poses[0][3:]
    check(math.isclose(qx*qx + qy*qy + qz*qz + qw*qw, 1, abs_tol=1e-5), 'invalid camera quaternion')
    right = (1 - 2*(qy*qy + qz*qz), 2*(qx*qy + qw*qz), 2*(qx*qz - qw*qy))
    for offset, pose in enumerate(poses):
        step = max(0, offset - warmup + 1) if full_rigid else offset
        check(pose[3:] == poses[0][3:] and all(math.isclose(pose[i] - origin[i], right[i] * .42 * step / 120,
              abs_tol=2e-5, rel_tol=0) for i in range(3)), 'pose does not follow the pinned camera trajectory')
    for lane, denoises in [('Classic', 1), ('Noisy', 0)]:
        witnesses = xml(f'{lane}-Branches.xml').findall('branches')
        check(len(witnesses) == (ordinals[-1] + 1 if rigid else len(ordinals)), f'{lane} branch receipts missing')
        if rigid:
            check(all(fields(b.find('RTR'), 'dispatches', 'denoiseCalls') == (1, denoises) for b in witnesses),
                  f'{lane} warm-up branch mismatch')
            check([fields(b, 'cameraRender')[0] for b in witnesses] ==
                  list(range(lanes[lane][0]['frame'] - ordinals[0], lanes[lane][-1]['frame'] + 1)), f'{lane} warm-up is not contiguous')
        for branch, row in zip(witnesses[-len(ordinals):], lanes[lane]):
            check(branch.get('mode') == lane and fields(branch, 'cameraRender', 'unityFrame') == (row['frame'], row['unityFrame']) and
                  fields(branch.find('RTR'), 'dispatches', 'denoiseCalls') == (1, denoises), f'{lane} RTR branch mismatch')

    receipt = xml('MotionFallback.xml')
    check(receipt.get('result') == 'Completed' and receipt.get('evaluate') == '0', 'no completed zero-call receipt')
    registration = receipt.find('registration')
    device, viewport, generation, registration_ticket, boundary, done = fields(registration, 'deviceGeneration', 'viewportId',
        'resourceGeneration', 'ticket', 'target', 'completed')
    check(min(device, viewport, generation, registration_ticket, boundary) > 0 and boundary <= done < (1 << 64) - 1,
          'invalid registration fence or identity')
    samples = receipt.findall('sample')
    check(len(samples) == len(ordinals), 'missing or duplicated RR frame receipts')
    handle = ticket = 0
    files = set()
    for sample, row in zip(samples, lanes['RR']):
        ordinal, frame, unity, h, create, allocate, evaluate, work, post, completed, called = fields(sample, 'ordinal',
            'cameraRender', 'unityFrame', 'handle', 'create', 'allocate', 'evaluate', 'work', 'boundary', 'completed', 'sdkCalled')
        check((ordinal, frame, unity) == (row['capture']['ordinal'], row['frame'], row['unityFrame']) and called == 0 and
              sample.get('outcome') == 'SpatialFallback', 'receipt not bound to the same zero-call camera frame')
        check((0 < create < allocate < evaluate and h > 0 if not handle else
              h == handle and create == allocate == 0 and ticket < evaluate) and boundary < work <= post <= completed < (1 << 64) - 1,
              'ticket reuse, generation handle or GPU fence order mismatch')
        handle, ticket, boundary = h, evaluate, post
        w, height = row['capture']['size']
        nodes = sample.findall('readback')
        sources = {node.get('name'): node for node in nodes}
        names = MOTION_READBACKS + (('HdrCompositeSource', 'InputColor') if rigid else ())
        check(len(nodes) == len(names) and set(sources) == set(names), 'wrong FP16 readback set')
        identities = [fields(sources[name], 'texture')[0] for name in MOTION_READBACKS]
        before_id, fallback_id, output_id, post_id, uber_id = identities
        check(all(identities) and before_id == output_id and post_id == uber_id and
              len({fallback_id, output_id, post_id}) == 3, 'FP16 copies are not joined to actual Uber identity')
        pixels = []
        for name in names:
            path = root / 'MotionFallback' / f'{ordinal:03d}' / f'{name}.rgba16f'
            raw = path.read_bytes()
            check(len(raw) == w * height * 8 and hashlib.sha256(raw).hexdigest() == sources[name].get('sha256') and
                  all(word & 0x7c00 != 0x7c00 for (word,) in struct.iter_unpack('<H', raw)), f'invalid {name} FP16 pixels')
            files.add(path)
            pixels.append(raw)
        before, fallback, output, post_pixels, uber_pixels = pixels[:5]
        check(not any(before) and fallback == output == post_pixels == uber_pixels and
              any(fallback[i:i + 6] != fallback[:6] for i in range(8, len(fallback), 8)),
              'spatial fallback did not replace the cleared sentinel and reach actual Uber')
        if rigid:
            fresh = sample.find('freshInput')
            calls, hdr_id, input_id = fields(fresh, 'calls', 'source', 'input')
            check(calls == 1 and {hdr_id, input_id}.isdisjoint({0, fallback_id, output_id, post_id}) and hdr_id != input_id and
                  fresh.get('format') == 'R16G16B16A16_SFloat' and (hdr_id, input_id) ==
                  tuple(fields(sources[name], 'texture')[0] for name in names[-2:]), 'fresh HDR input texture identity mismatch')
            branches = fresh.find('branches')
            check(fields(branches, 'cameraRender', 'unityFrame') == (frame, unity) and branches.get('mode') == 'RRDryRawInput',
                  'fresh input branch receipt belongs to a different admission')
            check(pixels[5] == pixels[6] == fallback and fresh_branch_receipt(branches),
                  'fresh HDR input differs from registered FP16 snapshot or used classical history')
    check(files == set((root / 'MotionFallback').glob('*/*.rgba16f')), 'unexpected FP16 files')
    release_handle, release, last_work, target, completed = fields(receipt.find('release'), 'handle', 'ticket', 'lastWork', 'target', 'completed')
    check(release_handle == handle and release > ticket and last_work == work and boundary < target <= completed < (1 << 64) - 1,
          'RELEASE/host acknowledgement does not dominate the last frame')
    result = {'samplesPerLane': len(samples) - warmup, 'spatialFallbackFrames': len(samples), 'nativeEvaluateCalls': 0,
              'deviceGeneration': device, 'resourceGeneration': generation, 'releaseTicket': release, 'releaseFence': target}
    if full_rigid:
        result['warmupPerLane'] = warmup
    return result


def rigid_raster_offset(ordinal):
    def radical_inverse(index, base):
        result, weight = 0.0, 1.0
        while index:
            index, digit = divmod(index, base)
            weight /= base
            result += digit * weight
        return result

    index = (ordinal + 1) % 32 + 1
    return .5 - radical_inverse(index, 2), radical_inverse(index, 3) - .5


def audit_rigid(captures, root, full=False):
    def check(condition, message):
        if not condition:
            raise BudgetError(f'rigid replay: {message}')

    try:
        trace = ET.parse(root.parent / 'RigidReplay.xml').getroot()
    except ET.ParseError as error:
        raise BudgetError('rigid replay: invalid receipt') from error
    slots = trace.findall('slot')
    names = ['CVAL stationary probe', 'CVAL moving probe']
    check(trace.get('profile') == '295' and trace.get('productionProfile') == '1' and
          trace.get('scope') == 'isolated-zero-call' and trace.get('uvStartsAtTop') == 'true', 'wrong fixture scope or D3D orientation')
    check([(s.get('key'), s.get('renderer'), s.get('mode')) for s in slots] ==
          [('29501', names[0], 'Camera'), ('29502', names[1], 'Object')] and all(
              s.get('index') == '0' and s.get('class') == 'DeferredLit' and s.get('material') == 'HDRP/Lit' and
              int(s.get('crc', '0')) > 0 for s in slots), 'unverified renderer/material inventory')
    trace_samples = trace.findall('sample')
    check(len(trace_samples) == len(captures), 'missing or extra GPU samples')
    canonical, phase_geometry, previous, masks, camera_frames = {}, {}, {}, {}, {}
    max_error, max_phase_error = 0.0, 0.0
    for (_, frame), sample in zip(captures, trace_samples):
        lane, ordinal = frame['lane'], frame['capture']['ordinal']
        check((lane, str(ordinal), str(frame['frame']), str(frame['unityFrame'])) == tuple(
              sample.get(k) for k in ('lane', 'ordinal', 'cameraRender', 'unityFrame')), 'GPU sample belongs to a different admission')
        if lane in previous:
            check(frame['unityFrame'] == camera_frames[lane, ordinal - 1] + 1, 'nonconsecutive Unity replay frames')
        camera_frames[lane, ordinal] = frame['unityFrame']
        offset = tuple(map(float, sample.get('rasterOffset', '').split(',')))
        expected_offset = rigid_raster_offset(ordinal)
        check(len(offset) == 2 and all(math.isfinite(v) for v in offset), 'missing actual raster projection offset')
        phase_error = max(abs(a - b) for a, b in zip(offset, expected_offset))
        check(phase_error <= .0001, 'actual raster offset differs from the pinned Halton phase')
        max_phase_error = max(max_phase_error, phase_error)
        measured = not full or ordinal >= RIGID_WARMUP
        segment = RIGID_REHEARSAL_SEGMENT if full else RIGID_SEGMENT
        folder = root / segment / lane.lower()
        w, h = frame['capture']['size']
        raw = [(folder / f'{ordinal:03d}-{tag}.raw').read_bytes() for tag in ('Depth', 'MV')]
        check(all(len(data) == 4 * w * h and hashlib.sha256(data).hexdigest() == sample.get(tag + 'Hash')
                  for data, tag in zip(raw, ('Depth', 'MV'))), 'invalid same-frame depth/MV size or hash')
        if measured:
            geometry = (offset, sample.get('DepthHash'), sample.get('MVHash'))
            check(phase_geometry.setdefault(ordinal, geometry) == geometry, 'same-phase depth/MV differ between lanes')
        depth = memoryview(raw[0]).cast('f')
        motion = list(struct.iter_unpack('<ee', raw[1]))
        check(all(0 <= z <= 1 for z in depth) and max(depth) - min(depth) > .002 and
              all(math.isfinite(dx) and math.isfinite(dy) for dx, dy in motion), 'invalid reverse-Z depth or motion pixels')
        probes = sample.findall('probe')
        check([p.get('name') for p in probes] == names, 'missing projected probe identity')
        pose = [[tuple(map(float, p.get(k, '').split(','))) for k in ('world', 'center', 'low', 'high')] for p in probes]
        check(all(len(v) == 3 and all(map(math.isfinite, v)) for p in pose for v in p), 'invalid projected probe')
        check(canonical.setdefault(ordinal, pose) == pose, 'camera or rigid pose differs between lanes')
        old = previous.get(lane)
        foreground = set()
        for i, (world, center, low, high) in enumerate(pose):
            u, v, z = center
            x, y = int(u * w + offset[0]), int(v * h + offset[1])
            check(4 <= x < w - 4 and 4 <= y < h - 4 and 0 < z < 1, 'probe outside logical viewport')
            if old:
                old_world, old_center, *_ = old[0][i]
                xyz = frame['capture']['pose'][:3]
                check(all(abs(world[j] - old_world[j] - (xyz[j] - old[3][j]) * (.99 / .42 if i else 0)) <= 2e-5
                          for j in range(3)), 'rigid body does not follow the pinned world trajectory')
                expected = (u - old_center[0], v - old_center[1])
                if measured:
                    check(expected[0] > 0 if i else expected[0] < 0, 'camera and object motions are not distinguished')
            for py in range(y - 3, y + 3):
                for px in range(x - 3, x + 3):
                    pos = py * w + px
                    check(abs(depth[pos] - z) <= .0002, 'projected front depth does not match hardware depth')
                    if old and measured:
                        error = max(abs(a - b) for a, b in zip(expected, motion[pos]))
                        max_error = max(error, max_error)
                        check(error <= .0002, 'GPU object or camera motion does not match projected displacement')
            bounds = [(min(low[j], high[j]) * size + offset[j], max(low[j], high[j]) * size + offset[j])
                      for j, size in enumerate((w, h))]
            for py in range(max(0, int(bounds[1][0]) - 1), min(h, int(bounds[1][1]) + 3)):
                for px in range(max(0, int(bounds[0][0]) - 1), min(w, int(bounds[0][1]) + 3)):
                    pos = py * w + px
                    if abs(depth[pos] - z) <= .0002:
                        foreground.add(pos)
        if old and measured:
            _, old_depth, old_foreground, _, old_offset = old
            shift_x, shift_y = (old_offset[j] - offset[j] for j in range(2))
            revealed = set()
            for pos, (dx, dy) in enumerate(motion):
                if not (0 < depth[pos] and abs(dx) < .05 and abs(dy) < .05) or pos in foreground:
                    continue
                y, x = divmod(pos, w)
                px, py = math.floor(x + .5 - dx * w + shift_x), math.floor(y + .5 - dy * h + shift_y)
                if 0 <= px < w and 0 <= py < h:
                    back = py * w + px
                    if back in old_foreground and old_depth[back] - depth[pos] > .002:
                        revealed.add(pos)
            masks.setdefault(ordinal, []).append(revealed)
        previous[lane] = (pose, depth, foreground, frame['capture']['pose'][:3], offset)
    common = {ordinal: len(set.intersection(*per_lane)) for ordinal, per_lane in masks.items() if len(per_lane) == 3}
    measured_ordinals = RIGID_REHEARSAL_ORDINALS[RIGID_WARMUP:] if full else MOTION_ORDINALS
    window = next(([first + i for i in range(8)] for first in measured_ordinals
                   if all(common.get(first + i, 0) >= 8 for i in range(8))), None)
    check(window is not None, f'no shared eight-sample depth/MV disocclusion window with at least eight newly visible pixels '
          f'per sample; shared counts={common}, max projected motion error={max_error:.9g}')
    return {'samplesPerLane': len(measured_ordinals), 'maxProjectedMotionError': max_error,
            'maxRasterPhaseErrorPixels': max_phase_error, 'bitwiseEqualDepthAndMotion': True,
            'disocclusionOrdinals': window, 'sharedNewlyVisiblePixels': [common[i] for i in window],
            'unityFrames': {lane: [camera_frames[lane, i] for i in window] for lane in sorted(LANES)}}


def audit_execution(evaluations, frame_rows, root):
    root = root.resolve()
    samples_base = {'BeforeNative', 'Fallback', 'NativeOutput', 'BeforePost'}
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
        post_chain = pixels.keys() & {'UberInput', 'PostChainInput'} if isinstance(pixels, dict) else set()
        check(len(post_chain) == 1, 'missing or ambiguous independent FP16 post-chain read')
        post_name = next(iter(post_chain))
        samples = samples_base | {post_name}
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
        check(identities['BeforeNative'] == identities['NativeOutput'] and identities['BeforePost'] == identities[post_name] and
              len({identities['Fallback'], identities['NativeOutput'], identities['BeforePost']}) == 3,
              'Native/fallback/post/Uber texture identities do not match the handoff')
        before, fallback, output = (data[k] for k in ('BeforeNative', 'Fallback', 'NativeOutput'))
        check(not any(before) and any(fallback[i:i + 6] != fallback[:6] for i in range(8, len(fallback), 8)),
              'missing cleared sentinel or spatially varying fallback')
        check(output == data['BeforePost'] == data[post_name], 'Native output did not reach actual Uber bit-for-bit')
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


def audit_r5b(captures, frames, evaluations, execution_root, root, session, dry_run):
    def require(condition, reason):
        if not condition:
            raise BudgetError(f'R5b: {reason}')

    def read_xml(name):
        try:
            return ET.parse(root / name).getroot()
        except ET.ParseError as error:
            raise BudgetError(f'R5b: invalid {name}: {error}') from error

    def num(node, key):
        return int(node.get(key, '-1'))

    def singleton(parent, tag):
        nodes = parent.findall(tag)
        require(len(nodes) == 1, f'missing or duplicate {tag}')
        return nodes[0]

    def fence(previous, work, boundary, completed):
        return 0 <= previous < work <= boundary <= completed < (1 << 64) - 1

    report = read_xml('R5bD10.xml')
    require(report.tag == 'r5b-d10' and
            (report.get('stage'), report.get('result')) == (('rehearsal', 'Rehearsed') if dry_run else ('formal', 'CapturedNotMeasured')) and
            num(report, 'sdkCalls') == len(evaluations) and num(report, 'device') > 0 and num(report, 'viewport') > 0,
            'scenario did not capture both exposure sequences')
    control = read_xml('Control.xml')
    require(control.tag == 'editor-host-control' and num(control, 'cameraRenders') == len(frames) and
            num(control, 'evaluate') == len(evaluations), 'Control.xml counters disagree with ledger')
    register = singleton(report, 'registration')
    register_target = num(register, 'target')
    last_ticket, last_work, last_boundary = 0, 0, register_target
    require(num(register, 'ticket') > 0 and num(register, 'generation') > 0 and fence(0, register_target, register_target, num(register, 'completed')),
            'missing registration fence')
    cut = singleton(report, 'automaticCut')
    cut_admission = num(cut, 'admission')
    require(0 < cut_admission <= len(frames) and frames[cut_admission - 1]['lane'] == 'RR' and
            frames[cut_admission - 1]['unityFrame'] == num(cut, 'unityFrame') and cut_admission not in evaluations and
            cut.get('noEvaluate') == cut.get('classic') == 'true' and (dry_run or cut.get('resetPending') == 'true') and
            cut.get('reason') == 'RR current-frame exposure unavailable or invalid.', 'automatic cut did not stay Classic with zero evaluate')
    samples = report.findall('sample')
    branches = {num(node, 'cameraRender'): node for node in report.findall('branches')}
    require(len(samples) == len(captures) and len(branches) == len(report.findall('branches')), 'duplicate or missing sample evidence')
    evaluated_samples = []
    expected_rr = set()
    guide_joins = {}
    ordered = [(segment, lane, ordinal) for segment in R5B_SEGMENTS for lane in ('Classic', 'RR') for ordinal in R5B_ORDINALS]
    for node, (_, row), (segment, lane, ordinal) in zip(samples, captures, ordered, strict=True):
        frame, unity = row['frame'], row['unityFrame']
        capture = row['capture']
        exposure = capture['exposure']
        is_rr = lane == 'RR'
        live_sample = is_rr and not dry_run
        reset = live_sample and ordinal == 0
        require((capture['segment'], row['lane'], capture['ordinal']) == (segment, lane, ordinal) and
                (node.get('segment'), node.get('lane'), num(node, 'ordinal')) == (segment, lane, ordinal) and
                (num(node, 'admission'), num(node, 'unityFrame')) == (frame, unity) and frame != cut_admission and
                float(node.get('actualExposure', 'nan')) == exposure and node.get('sdkImageVerified') == str(live_sample).lower() and
                node.get('submittedReset') == str(reset).lower(), f'sample receipt does not match admission {frame}')
        require((frame > cut_admission) == (is_rr and segment == 'automatic-exposure'), 'cut occurred outside the matched exposure sequence')
        if not is_rr:
            require(node.find('dryHandoff') is None, f'unexpected Classic handoff at {frame}')
            continue
        expected_rr.add(frame)
        branch = branches.pop(frame, None)
        require(branch is not None and num(branch, 'unityFrame') == unity and fresh_branch_receipt(branch),
                f'missing fresh HDR branch evidence at {frame}')
        if dry_run:
            handoff = singleton(node, 'dryHandoff')
            ticket, work, boundary, complete = (num(handoff, key) for key in ('ticket', 'target', 'boundary', 'completed'))
            pre, scale = (float(handoff.get(key, 'nan')) for key in ('preExposure', 'exposureScale'))
            if handoff.find('guideJoin') is not None:
                witness = singleton(handoff, 'guideJoin')
                keys = ('admission', 'unityFrame', 'device', 'viewport', 'generation', 'registration', 'ticket', 'target', 'boundary', 'completed')
                require(ordinal == 0 and tuple(num(witness, key) for key in keys) ==
                        (frame, unity, num(report, 'device'), num(report, 'viewport'), num(register, 'generation'),
                         num(register, 'ticket'), ticket, work, boundary, complete) and
                        float(witness.get('preExposure', 'nan')) == pre and float(witness.get('exposureScale', 'nan')) == scale,
                        f'Guide witness does not join the same frame and dry ticket at {frame}')
                guide_joins[segment] = audit_joined_guides(witness, root, frame, capture['size'], pre)
        else:
            require(node.find('dryHandoff') is None and frame in evaluations, f'missing SDK call at {frame}')
            call = evaluations[frame]
            receipt = call['receipt']
            require(receipt.get('reset') is reset and receipt['size'] == capture['size'] and receipt.get('readbacksComplete') is True and
                    (receipt['deviceGeneration'], receipt['viewport'], receipt['resourceGeneration']) ==
                    (num(report, 'device'), num(report, 'viewport'), num(register, 'generation')), f'wrong reset, extent or registration at {frame}')
            ticket, work, boundary, complete = call['ticket'], receipt['target'], receipt['boundary'], receipt['completed']
            pre, scale = receipt.get('preExposure'), receipt.get('exposureScale')
            evaluated_samples.append((row, call))
        require(last_ticket < ticket and fence(last_boundary, work, boundary, complete) and
                type(pre) in (int, float) and abs(pre - exposure) <= exposure * 1e-7 and type(scale) in (int, float) and scale == 1,
                f'fence, ticket or marshalled exposure mismatch at {frame}')
        last_ticket, last_work, last_boundary = ticket, work, boundary
    require(not branches, 'unmatched fresh HDR branch evidence')
    preheat = report.findall('preheat')
    if not dry_run:
        schedule = singleton(report, 'meteringSchedule')
        require(abs(float(schedule.get('deltaTime', 'nan')) - 1 / 60) < 1e-7 and
                schedule.get('adaptation') == 'Progressive' and schedule.get('sampling') == 'cycling' and
                num(schedule, 'automaticWarmup') == 24 and len(preheat) == 23, 'formal warmup differs from the verified metering schedule')
        for phase, node in enumerate(preheat, 1):
            branch = singleton(node, 'branches')
            frame = num(branch, 'cameraRender')
            require(frame == cut_admission + phase < len(frames) and frames[frame - 1]['lane'] == 'Noisy' and frame not in evaluations and
                    num(branch, 'unityFrame') == frames[frame - 1]['unityFrame'] and num(node, 'phase') == phase and
                    abs(float(node.get('deltaTime', 'nan')) - 1 / 60) < 1e-7 and fresh_branch_receipt(branch, metering_warmup=True),
                    f'fresh metering warmup is unbound or evaluated at phase {phase}')
        require(evaluated_samples[4][0]['frame'] == cut_admission + 24, 'first automatic SDK sample did not follow the agreed warmup')
    other_rr = {row['frame'] for row in frames if row['lane'] == 'RR'} - expected_rr - {cut_admission}
    require((dry_run and not other_rr and not evaluations) or
            (not dry_run and len(other_rr) == 1 and max(other_rr) < captures[0][1]['frame'] and set(evaluations) == expected_rr),
            'unexpected RR admissions or evaluate calls')
    release = singleton(report, 'release')
    require(num(release, 'ticket') > last_ticket and num(release, 'lastWork') == last_work and
            fence(last_boundary, num(release, 'target'), num(release, 'target'), num(release, 'completed')),
            'release fence does not cover the last matching work')
    stop = read_xml('SdkStop.xml')
    require(stop.tag == 'editor-sdk-stop' and num(stop, 'deviceGeneration') == num(report, 'device') and
            num(stop, 'ticket') > 0 and num(stop, 'shutdownResult') == num(stop, 'presentRestoreResult') == 0 and
            fence(num(release, 'completed'), num(stop, 'target'), num(stop, 'target'), num(stop, 'completed')), 'missing SDK stop fence or Present restoration')
    unload = num(stop, 'unloadResult')
    require(unload >= 0 and control.get('result') == ('Completed' if unload == 0 else 'Incomplete'),
            'independent unload result is absent or inconsistent')
    result = {'cutAdmission': cut_admission, 'rrSampleAdmissions': sorted(expected_rr), 'releaseTarget': num(release, 'target'),
              'unloadResult': unload, 'controlResult': control.get('result')}
    if guide_joins:
        require(set(guide_joins) == set(R5B_SEGMENTS) and {path.name for path in (root / 'guide-join').iterdir()} ==
                {str(proof['admission']) for proof in guide_joins.values()}, 'missing or unledgered joined Guide captures')
        result['joinedGuides'] = guide_joins
    else:
        require(not (root / 'guide-join').exists(), 'unledgered joined Guide capture')
    histogram = root / 'metering' / 'Histogram.xml'
    if dry_run:
        require(not any((root / name).exists() for name in ('FirstRR.png', 'FirstRR.xml', 'execution')), 'rehearsal contains live artifacts')
        if histogram.is_file():
            result['metering'] = audit_r5b_metering(read_xml('metering/Histogram.xml'), histogram.parent, frames, captures,
                                                  cut_admission, num(report, 'viewport'))
    else:
        require(not histogram.exists(), 'formal run contains a zero-evaluate metering control')
        result['firstImageAdmission'] = audit_r5b_images(evaluated_samples, execution_root, root, session)
    return result


def guide_material_reference(x, y, normal_roughness, material, view_matrix, fresnel):
    lo_x, lo_y, hi, rough = normal_roughness
    nx = 2 * (lo_x | ((hi & 15) << 8)) / 4095 - 1
    ny = 2 * (lo_y | ((hi >> 4) << 8)) / 4095 - 1
    nz = 1 - abs(nx) - abs(ny)
    fold = max(-nz, 0)
    nx -= fold if nx >= 0 else -fold
    ny -= fold if ny >= 0 else -fold
    length = math.sqrt(nx * nx + ny * ny + nz * nz)
    normal = (nx / length, ny / length, nz / length, (rough / 255) ** 2)
    if material[3] == 0:
        f0 = tuple(v * (v * (v * .305306011 + .682171111) + .012522878) for v in (c / 255 for c in material[:3]))
    elif material[3] in (64, 96) and material[2] >> 4 < len(fresnel):
        f0 = (fresnel[material[2] >> 4],) * 3
    else:
        raise BudgetError(f'R5b joined Guides: unsupported GBuffer material encoding at {x},{y}')
    coord = (x + .5, y + .5, 1, 1)
    view = [sum(coord[k] * view_matrix[k * 4 + row] for k in range(4)) for row in range(3)]
    length = math.sqrt(sum(v * v for v in view))
    if not length:
        raise BudgetError('R5b joined Guides: invalid world-space view direction')
    nv = abs(sum(a * b for a, b in zip(normal[:3], view)) / length)
    alpha = normal[3] ** 2
    nv2, nv3, alpha3 = nv * nv, nv ** 3, alpha ** 3
    bias = ((.99044 - 1.28514 * nv) + alpha * (1.29678 - .755907 * nv)) / (
        1 + 2.92338 * nv + 59.4188 * nv3 + alpha * (20.3225 - 27.0302 * nv + 222.592 * nv3) +
        alpha3 * (121.563 + 626.13 * nv + 316.627 * nv3))
    scale = ((.0365463 + 3.32707 * nv) + alpha * (9.0632 - 9.04756 * nv)) / (
        1 + 3.59685 * nv2 - 1.36772 * nv3 + alpha * (9.04401 - 16.3174 * nv2 + 9.22949 * nv3) +
        alpha3 * (5.56589 + 19.7886 * nv2 - 20.2123 * nv3))
    return normal, tuple(c * max(0, scale) + max(0, bias * min(1, f0[1] * 50)) for c in f0)


def audit_joined_guides(witness, root, frame, size, exposure):
    def require(condition, reason):
        if not condition:
            raise BudgetError(f'R5b joined Guides frame {frame}: {reason}')

    w, h = size
    operands = [int(v) for v in witness.get('operands', '').split()]
    require(witness.get('color') == 'R16G16B16A16_SFloat' and len(operands) == len(set(operands)) == 4 and all(operands) and
            tuple(witness.get(k) for k in ('profile', 'version', 'visible', 'required', 'ready', 'scheduled')) ==
            ('1', '1', '177', '95', '95', '95'), 'missing signed coverage or independent color operands')
    folder = root / 'guide-join' / str(frame)
    entries = {}
    for node in witness.findall('readback'):
        name = Path(node.get('file', '')).name
        path = folder / name
        require(node.get('file') == path.relative_to(root).as_posix() and path.resolve().is_relative_to(folder) and
                name not in entries and path.is_file(), f'missing, duplicate or redirected artifact: {name}')
        entries[name] = node
    require(set(entries) == {path.name for path in folder.iterdir()}, 'unledgered readback')
    constants = witness.find('referenceConstants')
    view = fresnel = None
    if constants is not None:
        formats = dict(g0='R8G8B8A8_SRGB', g1='R8G8B8A8_UNorm', g2='R8G8B8A8_UNorm', hit='R32_SFloat',
                       direction='R16G16B16A16_SFloat', depth='D32_SFloat_S8_UInt', motion='R16G16_SFloat')
        require(all(constants.get(key) == fmt for key, fmt in formats.items()), 'independent producer formats do not match')
        fresnel, view = ([float(v) for v in constants.get(k, '').split(',')] for k in ('fresnel0', 'view'))
        require(len(view) == 16 and all(map(math.isfinite, view)) and all(0 <= v <= 1 for v in fresnel), 'invalid runtime material reference constants')
        guide_formats = dict(Depth='R32_SFloat', MotionVectors='R16G16_SFloat', SpecularHitDistance='R32_SFloat', SubsurfaceScattering='R16_SFloat')
        for slot in ('Depth', 'MotionVectors', 'Albedo', 'SpecularAlbedo', 'NormalRoughness', 'SpecularHitDistance',
                     'ColorBeforeTransparency', 'SubsurfaceScattering', 'InputColor', 'FallbackColor', 'OutputColor'):
            node = entries.get(slot + '.raw')
            require(node is not None and node.get('format') == guide_formats.get(slot, 'R16G16B16A16_SFloat'), f'wrong actual {slot} format')
    read = set()

    def data(name, bpp, *, source=False, extent=None):
        node = entries.get(name)
        require(node is not None, f'missing {name}')
        sw, sh = (int(node.get(key, '0')) for key in ('width', 'height'))
        path = folder / name
        raw = path.read_bytes()
        require(len(raw) == int(node.get('bytes', '-1')) == sw * sh * bpp and
                hashlib.sha256(raw).hexdigest() == node.get('sha256'), f'extent, encoding or SHA-256 mismatch in {name}')
        read.add(name)
        if source:
            require(sw >= w and sh >= h, f'active rect outside {name}')
            return b''.join(raw[y * sw * bpp:(y * sw + w) * bpp] for y in range(h))
        require((sw, sh) == (extent or (w, h)), f'wrong viewport for {name}')
        return raw

    chain = ('HdrCompositeSource', 'InputColor', 'Fallback', 'NativeOutput', 'BeforePost', 'UberInput')
    hdr = data('HdrCompositeSource.rgba16f', 8)
    require(not any(data('BeforeNative.rgba16f', 8)) and any(hdr) and
            all(v & 0x7c00 != 0x7c00 for (v,) in struct.iter_unpack('<H', hdr)) and
            all(data(name + '.rgba16f', 8) == hdr for name in chain[1:]) and
            all(data(name + '.raw', 8) == hdr for name in ('InputColor', 'FallbackColor', 'OutputColor')),
            'not full finite HDR input to distinct fallback, Native output and actual Uber')
    gpu_exposure, ev = struct.unpack('<ff', data('exposureTexture.source', 8, extent=(1, 1)))
    require(struct.pack('<f', exposure) == struct.pack('<f', gpu_exposure) and math.isfinite(ev),
            'bound GPU exposure differs from the submitted multiplier')
    require(data('Depth.raw', 4) == data('sourceDepthRaw.source', 4) and
            all(0 <= v <= 1 for (v,) in struct.iter_unpack('<f', data('Depth.raw', 4))), 'reverse-Z depth source mismatch')
    before = data('ColorBeforeTransparency.raw', 8)
    require(before == data('beforeTransparencySource.source', 8, source=True) and before != hdr and
            all(v & 0x7c00 != 0x7c00 for (v,) in struct.iter_unpack('<H', before)) and
            data('ColorBeforeTransparency.mask-u32', 4) == struct.pack('<I', 3) * (w * h), 'pre-transparency snapshot mismatch')

    def unpack(name, fmt, *, source=False):
        return struct.iter_unpack(fmt, data(name, struct.calcsize(fmt), source=source))

    count_forced = 0
    for source, mv, mask in zip(unpack('resolvedMotion.source', '<HH'), unpack('MotionVectors.raw', '<HH'),
                                unpack('MotionVectors.mask-u32', '<I'), strict=True):
        force = struct.unpack('<e', struct.pack('<H', source[0]))[0] > 1
        require(mask == ((7,) if force else (3,)) and mv == ((0, 0) if force else source) and
                all(-1 <= v <= 1 for v in struct.unpack('<2e', struct.pack('<2H', *mv))),
                'resolved motion or ForceNoMotion mismatch')
        count_forced += force
    hits = 0
    for (distance,), direction, (actual,), (mask,) in zip(unpack('hitDistanceRaw.source', '<f', source=True),
            unpack('hitDirectionRaw.source', '<4e', source=True), unpack('SpecularHitDistance.raw', '<I'),
            unpack('SpecularHitDistance.mask-u32', '<I'), strict=True):
        is_hit = direction[3] >= 0 and 0 < distance < 3.4028234663852886e38
        expected = struct.unpack('<I', struct.pack('<f', distance))[0] if is_hit else 0x7f7fffff
        require((actual, mask) == (expected, 3 if is_hit else 2), 'raw hit distance or exact miss sentinel mismatch')
        hits += is_hit
    surfaces = sss = 0
    g0 = data('gbuffer0.source', 4, source=True)
    linear = [(x / 255 / 12.92 if x / 255 <= .04045 else ((x / 255 + .055) / 1.055) ** 2.4) for x in range(256)]
    g1, g2 = data('gbuffer1.source', 4, source=True), data('gbuffer2.source', 4, source=True)
    require(g1 != g2, 'GBuffer material sources are not independent')
    max_normal_error = max_specular_error = 0.0

    def half_tolerance(reference):
        return 1.5 * 2 ** max(-24, math.frexp(reference)[1] - 11 if reference else -24) + 1e-5

    for index, ((stencil,), (ma,), alb, spec, normal, (ms,), (signal,), before_sss, after_sss) in enumerate(zip(
            unpack('stencil.source', '<I'), unpack('Albedo.mask-u32', '<I'), unpack('Albedo.raw', '<4e'), unpack('SpecularAlbedo.raw', '<4e'),
            unpack('NormalRoughness.raw', '<4e'), unpack('SubsurfaceScattering.mask-u32', '<I'), unpack('SubsurfaceScattering.raw', '<e'),
            unpack('beforeSssSource.source', '<4e', source=True), unpack('sssAfterSource.source', '<4e', source=True), strict=True)):
        material, subsurface = bool(stencil & 2), bool(stencil & 4)
        require(ma == (3 if material else 2) and ms == (3 if subsurface else 2), 'material or SSS applicability disagrees with stencil')
        if material:
            expected = tuple(linear[v] for v in g0[index * 4:index * 4 + 3])
            require(alb[3] == spec[3] == 1 and max(abs(v - ref) for v, ref in zip(alb[:3], expected)) <= .0025 and
                    all(0 <= v <= 1 for v in spec[:3]) and abs(sum(v * v for v in normal[:3]) - 1) <= .002 and
                    abs(normal[3] - (g1[index * 4 + 3] / 255) ** 2) <= .001, 'covered material values disagree with albedo, normal length or roughness')
            if view is not None:
                y, x = divmod(index, w)
                normal_ref, specular_ref = guide_material_reference(x, y, g1[index * 4:index * 4 + 4], g2[index * 4:index * 4 + 4], view, fresnel)
                normal_error = [abs(a - b) for a, b in zip(normal, normal_ref)]
                specular_error = [abs(a - b) for a, b in zip(spec[:3], specular_ref)]
                require(all(err <= half_tolerance(ref) for err, ref in zip(normal_error, normal_ref)) and
                        all(err <= half_tolerance(ref) for err, ref in zip(specular_error, specular_ref)),
                        f'independent GBuffer normal/roughness or specular RGB mismatch at {x},{y}')
                max_normal_error = max(max_normal_error, *normal_error)
                max_specular_error = max(max_specular_error, *specular_error)
        else:
            require(struct.pack('<12e', *alb, *spec, *normal) == struct.pack('<12e', .5, .5, .5, 1, 0, 0, 0, 1, 0, 0, 0, 0),
                    'material background defaults differ in target FP16 encoding')
        if subsurface:
            expected = sum((after - before) * weight for after, before, weight in zip(after_sss, before_sss, (.2126729, .7151522, .0721750)))
            half_ulp = 2 ** max(-24, math.frexp(expected)[1] - 11)
            require(abs(signal - expected) <= half_ulp * 1.5 + 2e-4, 'SSS disagrees with before/after HDR')
        else:
            require(struct.pack('<e', signal) == b'\0\0', 'non-SSS is not exact positive zero')
        surfaces += material
        sss += subsurface
    require(0 < hits < w * h and 0 < surfaces < w * h and sss > 0 and read == entries.keys(),
            'missing applicable positives, defaults or expected readbacks')
    proof = {'admission': frame, 'viewPixels': w * h, 'materialPixels': surfaces, 'hitPixels': hits,
             'sssPixels': sss, 'forceNoMotionPixels': count_forced, 'gpuExposure': gpu_exposure,
             'scope': 'signed dry fallback and Guide readbacks, not live output'}
    if view is not None:
        proof['independentMaterialReference'] = {'maxNormalRoughnessError': max_normal_error, 'maxSpecularRgbError': max_specular_error}
    return proof


def audit_r5b_metering(document, folder, frames, captures, cut_admission, viewport):
    def require(condition, reason):
        if not condition:
            raise BudgetError(f'R5b metering: {reason}')

    phase_mode, warmup = document.get('rasterPhase'), document.get('rrWarmup', 'classic')
    require(document.tag == 'histogram-metering' and int(document.get('viewport', '0')) == viewport and
            phase_mode in ('cycling', 'held') and warmup in ('classic', 'fresh-noisy'), 'invalid session identity or control')
    warmup_frames = int(document.get('warmupFrames', '6'))
    capture_dt = float(document.get('captureDeltaTime', '0'))
    adaptation = document.get('adaptation', 'Fixed')
    require(warmup_frames in (6, 24) and adaptation in ('Fixed', 'Progressive') and
            (warmup_frames == 6 or abs(capture_dt - 1 / 60) < 1e-7 and adaptation == 'Progressive' and phase_mode == 'cycling'),
            'unexpected metering timebase or warmup schedule')
    schedule = [(lane, step) for lane in ('Classic', 'RR') for step in range(warmup_frames + len(R5B_ORDINALS))]
    readings = document.findall('frame')
    require(len(readings) == len(schedule), 'expected both complete metering sequences')
    measured = {row['frame']: row for _, row in captures if row['capture']['segment'] == 'automatic-exposure'}
    files, admitted, steps = set(), set(), {'Classic': [], 'RR': []}
    previous = None
    for node, (requested, step) in zip(readings, schedule):
        frame = int(node.get('admission', '0'))
        unity = int(node.get('unityFrame', '0'))
        lane = ('RR' if step == 0 or step >= warmup_frames else ('Noisy' if warmup == 'fresh-noisy' else 'Classic')) if requested == 'RR' else 'Classic'
        require(0 < frame <= len(frames) and (previous is None or frame == previous[0] + 1) and
                (frames[frame - 1]['lane'], frames[frame - 1]['unityFrame']) == (lane, unity) and
                node.get('lane') == lane and node.get('requestedLane') == requested and
                ((requested == 'RR' and step == 0) == (frame == cut_admission)), f'mismatched admission {frame}')
        if warmup_frames == 24:
            require(abs(float(node.get('deltaTime', 'nan')) - capture_dt) < 1e-7 and node.get('historyReset') == str(step == 0).lower(),
                    f'mismatched actual delta time or cut route at {frame}')
        if step >= warmup_frames:
            require(frame in measured and int(node.get('ordinal', '-1')) == measured[frame]['capture']['ordinal'] == step - warmup_frames,
                    f'mismatched measured sample {frame}')
            admitted.add(frame)
        else:
            require(frame not in measured and node.get('ordinal') == '-1', f'preheat counted as measured at {frame}')
        if lane == 'Noisy':
            branch = node.find('branches')
            require(fresh_branch_receipt(branch, metering_warmup=True) and int(branch.get('cameraRender', '0')) == frame and
                    int(branch.get('unityFrame', '0')) == unity, f'missing no-history preheat counters at {frame}')
        phase = 6 if phase_mode == 'held' else step
        x_shift, y_shift = rigid_raster_offset((phase - 1) % 32)
        require(int(node.get('phase', '-1')) == phase and abs(float(node.get('jitterX', 'nan')) + x_shift) < 1e-7 and
                abs(float(node.get('jitterY', 'nan')) - y_shift) < 1e-7, f'actual camera jitter disagrees at {frame}')
        previous_tex, next_tex, bound_tex = (int(node.get(k, '0')) for k in ('previousTexture', 'nextTexture', 'boundTexture'))
        previous_multiplier, next_multiplier, bound_multiplier = (float(node.get(k, 'nan')) for k in
                                                                  ('previousMultiplier', 'nextMultiplier', 'boundMultiplier'))
        previous_ev, next_ev = (float(node.get(k, 'nan')) for k in ('previousEV', 'nextEV'))
        require(all((previous_tex, next_tex, bound_tex)) and previous_tex != next_tex and
                all(0 < v < math.inf for v in (previous_multiplier, next_multiplier, bound_multiplier)) and
                all(map(math.isfinite, (previous_ev, next_ev))), f'invalid exposure values at {frame}')
        if step == 0:
            require(previous_multiplier == bound_multiplier == 1, f'reset did not start with neutral pre-exposure at {frame}')
        else:
            require((previous_tex, previous_multiplier, previous_ev) == previous[1:] and
                    (bound_tex, bound_multiplier) == (previous_tex, previous_multiplier), f'previous reduction is not the bound input at {frame}')
        if frame in measured:
            require(bound_multiplier == measured[frame]['capture']['exposure'], f'bound input disagrees with capture {frame}')
        previous = (frame, next_tex, next_multiplier, next_ev)
        bins = [int(v) for v in (node.findtext('bins') or '').split()]
        w, h = int(node.get('width', '0')), int(node.get('height', '0'))
        require(w > 0 and h > 0 and len(bins) == 128 and all(v >= 0 for v in bins) and
                0 < sum(bins) <= ((w + 1) // 2) * ((h + 1) // 2) * 2048, f'invalid histogram bins at {frame}')
        file = folder / f'{frame}-MeteringInput.rgba16f'
        require(node.get('raw') == file.name and file.is_file(), f'missing same-frame HDR metering source at {frame}')
        raw = file.read_bytes()
        require(len(raw) == w * h * 8 and hashlib.sha256(raw).hexdigest() == node.get('sha256') and
                all(word & 0x7c00 != 0x7c00 for (word,) in struct.iter_unpack('<H', raw)), f'invalid HDR metering pixels at {frame}')
        files.add(file)
        steps[requested].append({'admission': frame, 'phase': phase, 'bound': bound_multiplier, 'next': next_multiplier, 'binnedWeight': sum(bins),
                                 'changedBinsFromPrevious': sum(a != b for a, b in zip(bins, prior_bins)) if step else None})
        prior_bins = bins
    require(admitted == measured.keys() and files == set(folder.glob('*-MeteringInput.rgba16f')), 'extra or missing metering artifacts')
    return {'rasterPhase': phase_mode, 'rrWarmup': warmup, 'warmupFrames': warmup_frames, 'adaptation': adaptation,
            'captureDeltaTime': capture_dt, 'exposureHistoryJoins': len(readings) - 2, 'frames': steps}


def audit_r5b_images(samples, execution_root, root, session):
    try:
        from PIL import Image
    except ImportError as error:
        raise BudgetError('R5b: Pillow is required to decode final PNGs') from error

    for index, (row, call) in enumerate(samples):
        frame = row['frame']
        capture = row['capture']
        w, h = capture['size']
        stride = w * 4
        raw = (root / 'captures' / capture['segment'] / 'rr' / f"{capture['ordinal']:03d}-LDR.raw").read_bytes()
        png = execution_root / str(frame) / 'Final.png'
        with Image.open(png) as image:
            if image.format != 'PNG' or image.mode != 'RGBA' or image.size != (w, h) or image.tobytes() != b''.join(
                    raw[i:i + stride] for i in range(len(raw) - stride, -1, -stride)) or not any(
                    raw[i:i + 3] != b'\0\0\0' and raw[i:i + 3] != raw[:3] for i in range(0, len(raw), 4)):
                raise BudgetError(f'R5b: final PNG is not the visible same-admission LDR at {frame}')
        if index == 0:
            receipt = call['receipt']
            try:
                first = ET.parse(root / 'FirstRR.xml').getroot()
            except ET.ParseError as error:
                raise BudgetError(f'R5b: invalid FirstRR.xml: {error}') from error
            expected = {'session': session, 'admission': str(frame), 'unityFrame': str(row['unityFrame']), 'ticket': str(call['ticket']),
                        'boundary': str(receipt['boundary']), 'completed': str(receipt['completed']), 'sdkResult': '0', 'reset': 'true'}
            if first.tag != 'first-rr' or first.attrib != expected or (root / 'FirstRR.png').read_bytes() != png.read_bytes():
                raise BudgetError('R5b: FirstRR does not identify the earliest successful execution and image')
    return samples[0][0]['frame']


def audit(rows, stage, dry_run, *, capture_root=None, execution_root=None):
    full_rigid = stage == 'editor-rigid-rehearsal'
    rigid = stage == 'editor-rigid-scenario' or full_rigid
    scenario = stage == 'editor-scenario' or rigid
    rehearsal = stage == 'editor-r5b-rehearsal'
    r5b = rehearsal or stage == 'r5b'
    if rehearsal and (not dry_run or capture_root is None) or stage == 'r5b' and dry_run:
        raise BudgetError('R5b rehearsal requires zero evaluate and paired captures; formal R5b requires a live ledger')
    if scenario and (not dry_run or capture_root is None):
        raise BudgetError('Editor scenario requires zero evaluate and a three-lane capture root')
    if capture_root is not None and stage != 'b2' and not (scenario or r5b):
        raise BudgetError('capture audit is for R5b, B2, or the Editor dry scenario only')
    if execution_root is not None and dry_run:
        raise BudgetError('Native execution evidence requires a live ledger')
    if capture_root is not None and not dry_run and execution_root is None:
        raise BudgetError(f'live {stage.upper()} capture audit requires --execution-root with same-frame success evidence')
    control = stage == 'editor-control'
    if stage == 'editor-before-evaluate' and not dry_run:
        raise BudgetError('Editor before-evaluate proof requires zero evaluate')
    if control and not dry_run:
        raise BudgetError('Editor control is a zero-evaluate diagnostic; use --dry-run')
    frame_cap, evaluate_cap = CAPS[stage]
    session = None
    closed = False
    frames = []
    captures = []
    captured_frames = set()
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
        if 'capture' in row and event not in ('cameraFrame', 'capture'):
            reject('capture must belong to a cameraFrame event')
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
                if scenario or rehearsal:
                    reject('one Unity frame was reused by the Editor scenario')
                if lane != last_lane:
                    reject('one Unity frame was shared by different lanes')
                if lane == 'RR' and not dry_run:
                    reject('one Unity frame was reused by live RR admissions')
                if r5b and capture_root is not None:
                    reject('one Unity frame was reused by the R5b scenario')
            last_unity_frame, last_lane = unity_frame, lane
            frames.append(row)
            if 'capture' in row:
                captures.append((number, row))
                captured_frames.add(frame)
        elif event == 'capture':
            frame = row.get('frame')
            if (not positive_int(frame) or frame != len(frames) or frame in captured_frames or
                    type(row.get('unityFrame')) is not int or not frames or row['unityFrame'] != last_unity_frame or
                    row.get('lane') != last_lane or 'capture' not in row):
                reject('capture does not match a distinct current cameraFrame event')
            captures.append((number, row))
            captured_frames.add(frame)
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
        result['captureSegments'] = audit_captures(captures, capture_root, dry_run, successful_frames, scenario, r5b)
        if r5b:
            root = capture_root.resolve().parent
            if capture_root.resolve() != root / 'captures':
                raise BudgetError('R5b requires its session captures directory')
            result['r5bEvidence'] = audit_r5b(captures, frames, evaluations, execution_root, root, session, dry_run)
            return result
        segment = RIGID_REHEARSAL_SEGMENT if full_rigid else RIGID_SEGMENT if rigid else MOTION_SEGMENT
        if rigid or scenario and segment in result['captureSegments']:
            if set(result['captureSegments']) != {segment}:
                raise BudgetError('motion dry run must not mix capture segments')
            result['motionDryRun'] = audit_motion(captures, capture_root.resolve().parent, rigid, full_rigid)
            if rigid:
                result['rigidReplay'] = audit_rigid(captures, capture_root.resolve(), full=full_rigid)
        elif scenario and {RIGID_SEGMENT, RIGID_REHEARSAL_SEGMENT} & result['captureSegments'].keys():
            raise BudgetError('rigid motion requires the dedicated zero-call audit')
        if scenario and {row['frame'] for row in frames if row['lane'] == 'RR'} != {
                row['frame'] for _, row in captures if row['lane'] == 'RR'}:
            raise BudgetError('each Editor dry RR admission must have its own diagnostic capture')
    return result


def main(argv=None):
    parser = argparse.ArgumentParser(description='Audit a single session JSONL ledger; not a live budget guard or Hard Gate verdict.',
                                     epilog='Capture records carry capture={segment, ordinal, size:[w,h], roi:[x,y,w,h], '
                                            'exposure:<linear multiplier>, sha256:<raw digest>}. Record it on cameraFrame or '
                                            'as a capture event bound to the current cameraFrame. editor-scenario also requires '
                                            'inputSize, pose and exposureSource. Raw files are <root>/<segment>/<noisy|classic|rr>/<NNN>-LDR.raw.')
    parser.add_argument('stage', choices=CAPS)
    parser.add_argument('ledger', type=Path)
    parser.add_argument('--dry-run', action='store_true', help='require zero real Native evaluate calls')
    parser.add_argument('--capture-root', type=Path, help='check R5b paired exposure or B2 three-lane captures; live runs require --execution-root (R5b PNG validation uses Pillow)')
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
