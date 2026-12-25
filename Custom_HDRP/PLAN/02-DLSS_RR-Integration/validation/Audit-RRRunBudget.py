#!/usr/bin/env python3
import argparse
import json
import sys
from pathlib import Path


CAPS = {'r5b': (128, 16), 'b2': (2100, 700)}
LANES = {'Noisy', 'Classic', 'RR'}


class BudgetError(ValueError):
    pass


def positive_int(value):
    return type(value) is int and value > 0


def audit(rows, stage, dry_run):
    frame_cap, evaluate_cap = CAPS[stage]
    session = None
    closed = False
    frames = []
    evaluations = set()
    tickets = set()
    last_unity_frame = 0
    last_lane = None

    for number, row in enumerate(rows, 1):
        def reject(reason):
            raise BudgetError(f'line {number}: {reason}')

        if not isinstance(row, dict):
            reject('expected a JSON object')
        event = row.get('event')
        if closed:
            reject('records after session end; the session cannot be reused or split')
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
                    not positive_int(unity_frame) or unity_frame < last_unity_frame or
                    not isinstance(lane, str) or lane not in LANES):
                reject('invalid lane, Unity frame or rendered-camera ordinal')
            if unity_frame == last_unity_frame and lane != last_lane:
                reject('one Unity frame was shared by different lanes')
            last_unity_frame, last_lane = unity_frame, lane
            frames.append(lane)
        elif event == 'evaluateCall':
            if dry_run:
                reject('real evaluate recorded in zero-evaluate dry run')
            if len(tickets) == evaluate_cap:
                reject(f'real evaluate ceiling exceeded ({evaluate_cap})')
            frame, ticket = row.get('frame'), row.get('ticket')
            if (not positive_int(frame) or frame > len(frames) or frames[frame - 1] != 'RR' or
                    frame in evaluations or not positive_int(ticket) or ticket in tickets):
                reject('evaluate is not tied to a distinct RR frame and ticket')
            evaluations.add(frame)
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
    return {'stage': stage, 'session': session, 'dryRun': dry_run,
            'cameraFrames': len(frames), 'nativeEvaluateCalls': len(tickets)}


def main(argv=None):
    parser = argparse.ArgumentParser(description='Audit a single session JSONL ledger; not a live budget guard or Hard Gate verdict.')
    parser.add_argument('stage', choices=CAPS)
    parser.add_argument('ledger', type=Path)
    parser.add_argument('--dry-run', action='store_true', help='require zero real Native evaluate calls')
    args = parser.parse_args(argv)
    try:
        with args.ledger.open(encoding='utf-8') as source:
            result = audit((json.loads(line) for line in source), args.stage, args.dry_run)
    except (OSError, ValueError) as error:
        print(f'Budget audit rejected: {error}', file=sys.stderr)
        return 1
    print(json.dumps(result))
    return 0


if __name__ == '__main__':
    sys.exit(main())
