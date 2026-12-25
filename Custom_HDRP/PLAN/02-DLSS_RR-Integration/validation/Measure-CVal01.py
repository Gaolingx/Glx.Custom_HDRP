#!/usr/bin/env python3
"""Canonical C-VAL-01 measurement tool (frozen definitions from DESIGN.md 10.3).

Stdlib only, matching the other offline verifiers in this directory. This tool
never launches Unity and never loads Streamline or the native plugin. It only
reads captured raw frames and computes the frozen metrics and thresholds.

Frozen definitions implemented here (do not reimplement them elsewhere):
  * Y: final LDR sRGB decoded to linear, then 0.2126 R + 0.7152 G + 0.0722 B.
  * Frame difference / MAD: mean(|Y_a - Y_b|) over the ROI.
  * Laplacian variance: interior ROI pixels only (1 px border excluded),
    L = 4Y(x,y) - Y(x-1,y) - Y(x+1,y) - Y(x,y-1) - Y(x,y+1); population variance.
  * ROI: full frame by default; no scaling; identical for every mode.
  * Frames: RGBA8 files named NNN-LDR.raw, exactly width*height*4 bytes (R,G,B,A).

NaN/Inf: an RGBA8 LDR frame cannot hold a non-finite sample, so the item 6
non-finite count is reported as N/A for this input format; item 6 all-black
frames (every ROI luma == 0) are counted and reported.

Exit codes: 0 verdict PASS, 1 verdict FAIL, 2 usage or input error.
"""
from __future__ import annotations

import argparse
import csv
import hashlib
import json
import re
import sys
from pathlib import Path

Y_WEIGHTS = (0.2126, 0.7152, 0.0722)
CURVE = [i / 255.0 for i in range(256)]
LINEAR = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in CURVE]
R_LUT = [v * Y_WEIGHTS[0] for v in LINEAR]
G_LUT = [v * Y_WEIGHTS[1] for v in LINEAR]
B_LUT = [v * Y_WEIGHTS[2] for v in LINEAR]

FROZEN = {
    'static.rel_luma_change': 0.005,
    'static.temporal_mad': 0.005,
    'moving.mad_mean': 0.02,
    'moving.mad_max': 0.04,
    'moving.lap_ratio_min': 0.7,
    'moving.lap_ratio_max': 1.3,
    'disocclusion.window': 8,
    'disocclusion.mad': 0.02,
    'disocclusion.pixel_delta': 0.10,
    'disocclusion.pixel_fraction': 0.005,
    'disocclusion.consecutive': 3,
    'coverage.area_delta_points': 2.0,
    'coverage.retain': 0.98,
    'exposure.ratio_min': 0.98,
    'exposure.ratio_max': 1.02,
    'exposure.frame_change': 0.005,
}

FRAME_RE = re.compile(r'^(\d+)-LDR\.raw$')
TOOL_SHA256 = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()


class FrameError(ValueError):
    pass


def parse_size(text):
    parts = text.lower().split('x')
    if len(parts) != 2:
        raise FrameError(f'invalid size {text!r}; expected WxH')
    width, height = int(parts[0]), int(parts[1])
    if width <= 0 or height <= 0:
        raise FrameError(f'invalid size {text!r}')
    return width, height


def parse_roi(text, width, height):
    parts = [int(v) for v in text.split(',')]
    if len(parts) != 4:
        raise FrameError(f'invalid ROI {text!r}; expected x,y,w,h')
    x, y, w, h = parts
    if x < 0 or y < 0 or w <= 0 or h <= 0 or x + w > width or y + h > height:
        raise FrameError(f'ROI {text!r} outside {width}x{height}')
    return x, y, w, h


def _crop_roi(roi, width, height):
    x, y, w, h = roi
    if x < 0 or y < 0 or w <= 0 or h <= 0 or x + w > width or y + h > height:
        raise FrameError(f'ROI {roi} outside {width}x{height}')
    return x, y, w, h


def read_frame(path, width, height, roi=None):
    data = Path(path).read_bytes()
    expected = width * height * 4
    if len(data) != expected:
        raise FrameError(f'{path}: {len(data)} bytes, expected {expected} for {width}x{height} RGBA8')
    if roi is None:
        return data, width, height
    x, y, w, h = _crop_roi(roi, width, height)
    if x == 0 and w == width:
        raw = data[y * width * 4:(y + h) * width * 4]
    else:
        raw = b''.join(data[((y + row) * width + x) * 4:((y + row) * width + x + w) * 4] for row in range(h))
    return raw, w, h


def read_mask(path, width, height, roi=None):
    data = Path(path).read_bytes()
    expected = width * height
    if len(data) != expected:
        raise FrameError(f'{path}: {len(data)} bytes, expected {expected} for {width}x{height} 1-byte mask')
    if any(v not in (0, 1) for v in set(data)):
        raise FrameError(f'{path}: mask values must be 0 or 1')
    if roi is None:
        return data, width, height
    x, y, w, h = _crop_roi(roi, width, height)
    if x == 0 and w == width:
        raw = data[y * width:(y + h) * width]
    else:
        raw = b''.join(data[(y + row) * width + x:(y + row) * width + x + w] for row in range(h))
    return raw, w, h


def luma(raw):
    r = raw[0::4]
    g = raw[1::4]
    b = raw[2::4]
    return [R_LUT[a] + G_LUT[c] + B_LUT[d] for a, c, d in zip(r, g, b)]


def mean(values):
    return sum(values) / len(values)


def laplacian_variance(y, width, height):
    if width < 3 or height < 3:
        raise FrameError(f'Laplacian variance needs at least 3x3, got {width}x{height}')
    count = (width - 2) * (height - 2)
    total = 0.0
    total_sq = 0.0
    for row in range(1, height - 1):
        base = row * width
        for col in range(1, width - 1):
            i = base + col
            value = 4.0 * y[i] - y[i - 1] - y[i + 1] - y[i - width] - y[i + width]
            total += value
            total_sq += value * value
    average = total / count
    variance = total_sq / count - average * average
    return variance if variance > 0.0 else 0.0


def mean_abs_diff(a, b):
    if len(a) != len(b):
        raise FrameError('luma maps differ in size')
    return sum(abs(x - y) for x, y in zip(a, b)) / len(a)


def fraction_over(a, b, threshold):
    if len(a) != len(b):
        raise FrameError('luma maps differ in size')
    return sum(1 for x, y in zip(a, b) if abs(x - y) > threshold) / len(a)


def list_frames(folder):
    folder = Path(folder)
    frames = {}
    for path in sorted(folder.iterdir()):
        match = FRAME_RE.match(path.name)
        if match:
            ordinal = int(match.group(1))
            if ordinal in frames:
                raise FrameError(f'{folder}: duplicate frame ordinal {ordinal}')
            frames[ordinal] = path
    if not frames:
        raise FrameError(f'{folder}: no NNN-LDR.raw frames')
    return frames


def common_ordinals(sets):
    keys = [set(frames) for frames in sets.values()]
    shared = sorted(set.intersection(*keys))
    missing = {name: sorted(set(frames) - set(shared)) for name, frames in sets.items() if set(frames) - set(shared)}
    if missing:
        raise FrameError(f'unpaired frames: {missing}')
    if not shared:
        raise FrameError('no common frames')
    return shared


def roi_record(roi, width, height):
    if roi is None:
        return {'x': 0, 'y': 0, 'width': width, 'height': height, 'fullFrame': True}
    x, y, w, h = roi
    return {'x': x, 'y': y, 'width': w, 'height': h, 'fullFrame': False}


def header(item, roi, width, height):
    return {'tool': 'Measure-CVal01.py', 'toolSha256': TOOL_SHA256, 'item': item,
            'roi': roi_record(roi, width, height), 'experiment': 'RGBA8 NNN-LDR.raw'}


def run_static(noisy=None, classic=None, width=None, height=None, roi=None, require_frames=None, csv_path=None, *, rr=None):
    if rr and not (noisy and classic):
        raise FrameError('static with --rr requires both --noisy and --classic')
    modes = {name: list_frames(folder) for name, folder in (('noisy', noisy), ('classic', classic), ('rr', rr)) if folder}
    if not modes:
        raise FrameError('static needs --noisy and/or --classic')
    if rr:
        ordinals = common_ordinals(modes)
        if any(b != a + 1 for a, b in zip(ordinals, ordinals[1:])):
            raise FrameError('static with --rr requires consecutive frames')
    result = header(1, roi, width, height)
    result['name'] = 'static flicker'
    result['modes'] = {}
    rows = []
    failed = False
    for name, frames in modes.items():
        ordinals = sorted(frames)
        if require_frames is not None and len(ordinals) != require_frames:
            raise FrameError(f'{name}: {len(ordinals)} frames, require {require_frames}')
        previous = None
        previous_mean = None
        over = 0
        pairs = 0
        black = 0
        max_change = 0.0
        max_mad = 0.0
        for ordinal in ordinals:
            raw, w, h = read_frame(frames[ordinal], width, height, roi)
            y = luma(raw)
            frame_mean = mean(y)
            frame_lap = laplacian_variance(y, w, h)
            if not any(y):
                black += 1
            change = None
            temporal = None
            if previous is not None:
                pairs += 1
                temporal = mean_abs_diff(y, previous)
                if previous_mean > 0.0:
                    change = abs(frame_mean - previous_mean) / previous_mean
                    max_change = max(max_change, change)
                max_mad = max(max_mad, temporal)
                if (change is not None and change > FROZEN['static.rel_luma_change']) \
                        or temporal > FROZEN['static.temporal_mad']:
                    over += 1
            rows.append({'ordinal': ordinal, 'mode': name, 'meanY': frame_mean, 'lapVar': frame_lap,
                         'relativeLumaChange': change, 'temporalMAD': temporal})
            previous, previous_mean = y, frame_mean
        mode_fail = over > 0 or black > 0
        failed = failed or mode_fail
        result['modes'][name] = {
            'frames': len(ordinals), 'pairs': pairs, 'maxRelativeLumaChange': max_change,
            'maxTemporalMAD': max_mad, 'overThreshold': over, 'allBlackFrames': black,
            'nonFinite': 'N/A (RGBA8 LDR)', 'verdict': 'FAIL' if mode_fail else 'PASS'}
    result['thresholds'] = {'relativeLumaChange': FROZEN['static.rel_luma_change'],
                            'temporalMAD': FROZEN['static.temporal_mad']}
    result['verdictScope'] = 'rr' if rr else 'all measured modes'
    result['verdict'] = result['modes']['rr']['verdict'] if rr else ('FAIL' if failed else 'PASS')
    if csv_path:
        write_csv(csv_path, rows, ['ordinal', 'mode', 'meanY', 'lapVar', 'relativeLumaChange', 'temporalMAD'])
    return result, rows


def run_moving(noisy=None, classic=None, rr=None, width=None, height=None, roi=None, require_frames=None, csv_path=None):
    if not classic or not rr:
        raise FrameError('moving needs --classic and --rr')
    sets = {'classic': list_frames(classic), 'rr': list_frames(rr)}
    if noisy:
        sets['noisy'] = list_frames(noisy)
    ordinals = common_ordinals(sets)
    if require_frames is not None and len(ordinals) != require_frames:
        raise FrameError(f'{len(ordinals)} frames, require {require_frames}')
    rows = []
    ratios = []
    mads = []
    bad_frames = []
    black = {'classic': 0, 'rr': 0, 'noisy': 0}
    lap_sums = {'classic': 0.0, 'rr': 0.0}
    noisy_lap_sum = 0.0
    noisy_lap_count = 0
    for ordinal in ordinals:
        y = {}
        lap = {}
        for name in sets:
            raw, w, h = read_frame(sets[name][ordinal], width, height, roi)
            y[name] = luma(raw)
            if not any(y[name]):
                black[name] += 1
            lap[name] = laplacian_variance(y[name], w, h)
            if name == 'noisy':
                noisy_lap_sum += lap[name]
                noisy_lap_count += 1
            else:
                lap_sums[name] += lap[name]
        mad = mean_abs_diff(y['rr'], y['classic'])
        mads.append(mad)
        classic_lap = lap['classic']
        if classic_lap == 0.0:
            raise FrameError(f'{ordinal}: Classic Laplacian variance is zero; ratio undefined')
        ratio = lap['rr'] / classic_lap
        ratios.append(ratio)
        frame_bad = mad > FROZEN['moving.mad_max'] or ratio < FROZEN['moving.lap_ratio_min'] or ratio > FROZEN['moving.lap_ratio_max']
        if frame_bad:
            bad_frames.append(ordinal)
        rows.append({'ordinal': ordinal, 'madRRClassic': mad, 'lapNoisy': (lap.get('noisy') if 'noisy' in lap else None),
                     'lapClassic': classic_lap, 'lapRR': lap['rr'], 'lapRatioRRClassic': ratio,
                     'meanYRR': mean(y['rr']), 'meanYClassic': mean(y['classic'])})
    mad_mean = mean(mads)
    mad_max = max(mads)
    ratio_min = min(ratios)
    ratio_max = max(ratios)
    count = len(ordinals)
    failed = mad_mean > FROZEN['moving.mad_mean'] or bool(bad_frames) or any(black.values())
    result = header(2, roi, width, height)
    result.update({
        'name': 'moving camera/rigid body',
        'frames': count,
        'madRRClassicMean': mad_mean, 'madRRClassicMax': mad_max,
        'lapRatioMin': ratio_min, 'lapRatioMax': ratio_max,
        'lapAbsolute': {'noisyMean': (noisy_lap_sum / noisy_lap_count) if noisy_lap_count else None,
                        'classicMean': lap_sums['classic'] / count, 'rrMean': lap_sums['rr'] / count},
        'badFrames': bad_frames, 'allBlackFrames': black, 'nonFinite': 'N/A (RGBA8 LDR)',
        'thresholds': {'madMean': FROZEN['moving.mad_mean'], 'madMax': FROZEN['moving.mad_max'],
                       'lapRatioMin': FROZEN['moving.lap_ratio_min'], 'lapRatioMax': FROZEN['moving.lap_ratio_max']},
        'verdict': 'FAIL' if failed else 'PASS'})
    if csv_path:
        write_csv(csv_path, rows, ['ordinal', 'madRRClassic', 'lapNoisy', 'lapClassic', 'lapRR', 'lapRatioRRClassic',
                                   'meanYRR', 'meanYClassic'])
    return result, rows


def run_disocclusion(classic, rr, width, height, roi=None, window=None):
    sets = {'classic': list_frames(classic), 'rr': list_frames(rr)}
    ordinals = common_ordinals(sets)
    if window:
        first, last = window
        ordinals = [o for o in ordinals if first <= o <= last]
        if len(ordinals) != last - first + 1:
            raise FrameError(f'window {first}-{last} incomplete: have {ordinals}')
    if not ordinals:
        raise FrameError('no frames in window')
    rows = []
    consecutive = 0
    max_consecutive = 0
    over = 0
    for ordinal in ordinals:
        y = {}
        for name in sets:
            raw, _, _ = read_frame(sets[name][ordinal], width, height, roi)
            y[name] = luma(raw)
        mad = mean_abs_diff(y['rr'], y['classic'])
        fraction = fraction_over(y['rr'], y['classic'], FROZEN['disocclusion.pixel_delta'])
        bad = mad > FROZEN['disocclusion.mad'] or fraction > FROZEN['disocclusion.pixel_fraction']
        if bad:
            over += 1
            consecutive += 1
            max_consecutive = max(max_consecutive, consecutive)
        else:
            consecutive = 0
        rows.append({'ordinal': ordinal, 'madRRClassic': mad, 'fractionOverPixelDelta': fraction, 'overThreshold': bad})
    ghosting = max_consecutive >= FROZEN['disocclusion.consecutive']
    failed = over > 0 or ghosting
    result = header(3, roi, width, height)
    result.update({
        'name': 'disocclusion window',
        'frames': [ordinals[0], ordinals[-1]],
        'madRRClassicMax': max(row['madRRClassic'] for row in rows),
        'fractionOverPixelDeltaMax': max(row['fractionOverPixelDelta'] for row in rows),
        'overThresholdFrames': over, 'maxConsecutiveOverThreshold': max_consecutive,
        'ghostingFail': ghosting,
        'thresholds': {'mad': FROZEN['disocclusion.mad'], 'pixelDelta': FROZEN['disocclusion.pixel_delta'],
                       'pixelFraction': FROZEN['disocclusion.pixel_fraction'],
                       'consecutive': FROZEN['disocclusion.consecutive']},
        'verdict': 'FAIL' if failed else 'PASS'})
    return result, rows


def run_exposure(classic, rr, width, height, roi=None, csv_path=None):
    sets = {'classic': list_frames(classic), 'rr': list_frames(rr)}
    ordinals = common_ordinals(sets)
    rows = []
    bad = []
    previous = {}
    for ordinal in ordinals:
        averages = {}
        for name in sets:
            raw, _, _ = read_frame(sets[name][ordinal], width, height, roi)
            averages[name] = mean(luma(raw))
        if averages['classic'] == 0.0:
            raise FrameError(f'{ordinal}: Classic mean luminance is zero')
        ratio = averages['rr'] / averages['classic']
        changes = {}
        for name in sets:
            if name in previous:
                if previous[name] == 0.0:
                    raise FrameError(f'{ordinal}: previous {name} mean luminance is zero')
                changes[name] = abs(averages[name] - previous[name]) / previous[name]
            else:
                changes[name] = None
        frame_bad = ratio < FROZEN['exposure.ratio_min'] or ratio > FROZEN['exposure.ratio_max']
        if changes['rr'] is not None and changes['rr'] > FROZEN['exposure.frame_change']:
            frame_bad = True
        if frame_bad:
            bad.append(ordinal)
        rows.append({'ordinal': ordinal, 'meanYRR': averages['rr'], 'meanYClassic': averages['classic'],
                     'ratioRRClassic': ratio, 'frameChangeRR': changes['rr'], 'frameChangeClassic': changes['classic']})
        previous = averages
    result = header(8, roi, width, height)
    result.update({
        'name': 'exposure (R5b/D10)',
        'frames': len(ordinals),
        'ratioMin': min(row['ratioRRClassic'] for row in rows),
        'ratioMax': max(row['ratioRRClassic'] for row in rows),
        'maxFrameChangeRR': max((row['frameChangeRR'] for row in rows if row['frameChangeRR'] is not None), default=None),
        'maxFrameChangeClassic': max((row['frameChangeClassic'] for row in rows
                                      if row['frameChangeClassic'] is not None), default=None),
        'badFrames': bad,
        'thresholds': {'ratioMin': FROZEN['exposure.ratio_min'], 'ratioMax': FROZEN['exposure.ratio_max'],
                       'frameChange': FROZEN['exposure.frame_change']},
        'verdict': 'FAIL' if bad else 'PASS'})
    if csv_path:
        write_csv(csv_path, rows, ['ordinal', 'meanYRR', 'meanYClassic', 'ratioRRClassic', 'frameChangeRR',
                                   'frameChangeClassic'])
    return result, rows


def run_coverage(classic_mask, rr_mask, width, height, roi=None):
    classic, w, h = read_mask(classic_mask, width, height, roi)
    rr, _, _ = read_mask(rr_mask, width, height, roi)
    area = w * h
    coverage_classic = sum(classic) / area
    coverage_rr = sum(rr) / area
    delta_points = abs(coverage_rr - coverage_classic) * 100.0
    retain = (coverage_rr / coverage_classic) if coverage_classic > 0 else None
    if coverage_classic > 0:
        survived = coverage_rr > 0 and coverage_rr >= FROZEN['coverage.retain'] * coverage_classic
    else:
        survived = coverage_rr == 0
    failed = delta_points > FROZEN['coverage.area_delta_points'] or not survived
    result = header(5, roi, width, height)
    result.update({
        'name': 'transparent/particle coverage (masks)',
        'coverageClassic': coverage_classic, 'coverageRR': coverage_rr,
        'areaDeltaPoints': delta_points, 'retainRatio': retain, 'survived': survived,
        'thresholds': {'areaDeltaPoints': FROZEN['coverage.area_delta_points'], 'retain': FROZEN['coverage.retain']},
        'verdict': 'FAIL' if failed else 'PASS'})
    return result, None


def write_csv(path, rows, columns):
    with Path(path).open('w', newline='', encoding='utf-8') as stream:
        writer = csv.DictWriter(stream, fieldnames=columns, extrasaction='ignore')
        writer.writeheader()
        writer.writerows(rows)


def print_result(result):
    print(f"tool={result['tool']} toolSha256={result['toolSha256']}")
    print(f"item={result['item']} name={result['name']} roi={json.dumps(result['roi'], sort_keys=True)}")
    for key, value in result.items():
        if key in ('tool', 'toolSha256', 'item', 'name', 'roi', 'verdict'):
            continue
        print(f"{key}={json.dumps(value, sort_keys=True)}")
    print(f"verdict={result['verdict']}")


def build_parser():
    parser = argparse.ArgumentParser(description='Canonical C-VAL-01 metrics (DESIGN.md 10.3).')
    subs = parser.add_subparsers(dest='item', required=True)

    def common(sub):
        sub.add_argument('--size', required=True, help='WxH of the raw frames')
        sub.add_argument('--roi', help='x,y,w,h; default full frame')
        sub.add_argument('--csv', dest='csv_path', help='write per-frame metrics CSV')
        sub.add_argument('--json', dest='json_path', help='write the result object as JSON')

    static = subs.add_parser('static', help='item 1 static flicker')
    common(static)
    static.add_argument('--noisy')
    static.add_argument('--classic')
    static.add_argument('--rr', help='measure RR alongside paired Noisy and Classic frames')
    static.add_argument('--require-frames', type=int)

    moving = subs.add_parser('moving', help='item 2 moving camera/object')
    common(moving)
    moving.add_argument('--noisy')
    moving.add_argument('--classic', required=True)
    moving.add_argument('--rr', required=True)
    moving.add_argument('--require-frames', type=int)

    disocclusion = subs.add_parser('disocclusion', help='item 3 disocclusion window')
    common(disocclusion)
    disocclusion.add_argument('--classic', required=True)
    disocclusion.add_argument('--rr', required=True)
    disocclusion.add_argument('--window', help='NNN-NNN inclusive ordinal range')

    exposure = subs.add_parser('exposure', help='item 8 exposure')
    common(exposure)
    exposure.add_argument('--classic', required=True)
    exposure.add_argument('--rr', required=True)

    coverage = subs.add_parser('coverage', help='item 5 transparent/particle coverage masks')
    common(coverage)
    coverage.add_argument('--classic-mask', required=True)
    coverage.add_argument('--rr-mask', required=True)
    return parser


def main(argv=None):
    args = build_parser().parse_args(argv)
    try:
        width, height = parse_size(args.size)
        roi = parse_roi(args.roi, width, height) if args.roi else None
        if args.item == 'static':
            result, _ = run_static(args.noisy, args.classic, width, height, roi, args.require_frames, args.csv_path, rr=args.rr)
        elif args.item == 'moving':
            result, _ = run_moving(args.noisy, args.classic, args.rr, width, height, roi, args.require_frames,
                                   args.csv_path)
        elif args.item == 'disocclusion':
            window = None
            if args.window:
                first, last = (int(v) for v in args.window.split('-'))
                if last - first + 1 > FROZEN['disocclusion.window']:
                    raise FrameError(f'window {args.window} longer than {FROZEN["disocclusion.window"]} frames')
                window = (first, last)
            result, _ = run_disocclusion(args.classic, args.rr, width, height, roi, window)
        elif args.item == 'exposure':
            result, _ = run_exposure(args.classic, args.rr, width, height, roi, args.csv_path)
        else:
            result, _ = run_coverage(args.classic_mask, args.rr_mask, width, height, roi)
    except (FrameError, OSError) as error:
        print(f'error: {error}', file=sys.stderr)
        return 2
    print_result(result)
    if args.json_path:
        Path(args.json_path).write_text(json.dumps(result, indent=2, sort_keys=True) + '\n', encoding='utf-8')
    return 1 if result['verdict'] == 'FAIL' else 0


if __name__ == '__main__':
    sys.exit(main())
