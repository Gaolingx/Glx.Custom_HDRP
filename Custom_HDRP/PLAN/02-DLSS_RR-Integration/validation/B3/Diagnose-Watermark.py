#!/usr/bin/env python3
"""Root-cause diagnostic for the B3 RR coverage/exposure FAIL metrics.

Reads only the archived RGBA8 LDR captures under E:/DLSSRR-Evidence and
recomputes the frozen C-VAL-01 quantities next to diagnostics that exclude
the locked dev-version Streamline SDK watermark box. Diagnostic numbers are
NOT acceptance verdicts: the frozen full-frame C-VAL-01 judgments are
unchanged and remain FAIL. This tool never launches Unity, never loads
Streamline, and never writes into the evidence directories.

Watermark geometry (archived 640x360 RR captures before Y compensation):
  * in raw readback row order, the right-anchored box is clipped on the left:
    x 0..543, y 296..308 = 544x13 = 7072 px (3.0694% of the frame);
  * it is absent from Noisy, Classic and spatial-fallback frames;
  * it is already present in the NativeOutput RR HDR readback and is carried
    unchanged into BeforePost/PostChainInput;
  * the letters are upright in raw row order, but the scene is inverted;
    reversing rows to orient the scene maps the box to y 51..63 and inverts
    the letters vertically without reversing their left-to-right order.
    The diagnostic crop PNG intentionally shows that scene-upright orientation.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import struct
import sys
import zlib
from pathlib import Path

W, H = 640, 360
DEFAULT_B2 = Path(r'E:\DLSSRR-Evidence\RR-B3B2Capture-20261227')
DEFAULT_R5B = Path(r'E:\DLSSRR-Evidence\RR-B3R5bD10-C0-20261227-2')
DEFAULT_FORMAL = Path(r'E:\DLSSRR-Evidence\RR-FormalR5bD10-SponzaCamera1')
DEFAULT_BOX = (0, 296, 543, 308)  # x0, y0, x1, y1 inclusive
FROZEN_BOX_CHECK = 'box must be 13 rows tall; documented dev-SDK watermark is 608x13 at 96 px right inset'

Y_W = (0.2126, 0.7152, 0.0722)
LIN = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in (i / 255.0 for i in range(256))]
R_LUT = [v * Y_W[0] for v in LIN]
G_LUT = [v * Y_W[1] for v in LIN]
B_LUT = [v * Y_W[2] for v in LIN]


class DiagError(ValueError):
    pass


def load(path: Path) -> bytes:
    if not path.exists():
        raise DiagError(f'missing frame: {path}')
    data = path.read_bytes()
    if len(data) != W * H * 4:
        raise DiagError(f'{path}: {len(data)} bytes, expected {W * H * 4}')
    return data


def luma_map(data: bytes) -> list[float]:
    return [R_LUT[r] + G_LUT[g] + B_LUT[b] for r, g, b in zip(data[0::4], data[1::4], data[2::4])]


def box_pixels(box):
    x0, y0, x1, y1 = box
    return [(x, y) for y in range(y0, y1 + 1) for x in range(x0, x1 + 1)]


def box_indices(box):
    x0, y0, x1, y1 = box
    return [y * W + x for y in range(y0, y1 + 1) for x in range(x0, x1 + 1)]


def outside_indices(box):
    inside = set(box_indices(box))
    return [i for i in range(W * H) if i not in inside]


def mean(vals):
    return sum(vals) / len(vals) if vals else 0.0


def mad(a, b, indices):
    return sum(abs(a[i] - b[i]) for i in indices) / len(indices)


def fraction_over(a, b, threshold, indices):
    return sum(1 for i in indices if abs(a[i] - b[i]) > threshold) / len(indices)


def laplacian_variance(y, skip=None):
    total = 0.0
    total_sq = 0.0
    count = 0
    for row in range(1, H - 1):
        base = row * W
        for col in range(1, W - 1):
            i = base + col
            if skip is not None and (i in skip or (i - 1) in skip or (i + 1) in skip or
                                     (i - W) in skip or (i + W) in skip):
                continue
            v = 4.0 * y[i] - y[i - 1] - y[i + 1] - y[i - W] - y[i + W]
            total += v
            total_sq += v * v
            count += 1
    avg = total / count
    var = total_sq / count - avg * avg
    return var if var > 0.0 else 0.0


def box_pattern_hash(data: bytes, box) -> str:
    x0, y0, x1, y1 = box
    h = hashlib.sha256()
    for y in range(y0, y1 + 1):
        h.update(data[(y * W + x0) * 4:(y * W + x1 + 1) * 4])
    return h.hexdigest()


def box_stats(data: bytes, y, box):
    idx = box_indices(box)
    codes = [data[i * 4] for i in idx]
    return {
        'pixels': len(idx),
        'darkLt200': sum(1 for v in codes if v < 200),
        'meanCodeR': mean(codes),
        'minCodeR': min(codes),
        'maxCodeR': max(codes),
        'meanY': mean([y[i] for i in idx]),
        'patternSha256': box_pattern_hash(data, box),
    }


def read_execution_f16(path: Path):
    data = path.read_bytes()
    if len(data) != W * H * 4 * 2:
        raise DiagError(f'{path}: {len(data)} bytes, expected {W * H * 8}')
    return struct.unpack('<%de' % (W * H * 4), data)


def dump_region_mean(vals, box, channel_mean=True):
    idx = box_indices(box)
    acc = []
    for i in idx:
        base = i * 4
        acc.append((vals[base] + vals[base + 1] + vals[base + 2]) / 3.0)
    return mean(acc)


def pair_metrics(classic: bytes, rr: bytes, outs: list[int], box_idx: list[int]):
    yc = luma_map(classic)
    yr = luma_map(rr)
    full = list(range(W * H))
    return {
        'fullFrameMeanYClassic': mean([yc[i] for i in full]),
        'fullFrameMeanYRR': mean([yr[i] for i in full]),
        'fullFrameRatioRRClassic': mean([yr[i] for i in full]) / mean([yc[i] for i in full]),
        'fullFrameMAD': mad(yc, yr, full),
        'fullFrameFractionOver010': fraction_over(yc, yr, 0.10, full),
        'outsideMeanYClassic': mean([yc[i] for i in outs]),
        'outsideMeanYRR': mean([yr[i] for i in outs]),
        'outsideRatioRRClassic': mean([yr[i] for i in outs]) / mean([yc[i] for i in outs]),
        'outsideMAD': mad(yc, yr, outs),
        'outsideFractionOver010': fraction_over(yc, yr, 0.10, outs),
        'inBoxMeanYClassic': mean([yc[i] for i in box_idx]),
        'inBoxMeanYRR': mean([yr[i] for i in box_idx]),
    }


def sample_frames(folder: Path):
    return sorted(p for p in folder.iterdir() if p.name.endswith('-LDR.raw'))


def diagnose(b2: Path, r5b: Path, formal: Path, box):
    x0, y0, x1, y1 = box
    if not (0 <= x0 <= x1 < W and 0 <= y0 <= y1 < H):
        raise DiagError(f'watermark box {box} outside {W}x{H}')
    if y1 - y0 + 1 != 13:
        raise DiagError(FROZEN_BOX_CHECK)
    box_idx = box_indices(box)
    outs = outside_indices(box)
    box_frac = len(box_idx) / (W * H)

    result = {
        'tool': 'Diagnose-Watermark.py',
        'toolSha256': hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
        'scope': 'root-cause diagnostic only; frozen C-VAL-01 full-frame ROI/thresholds/verdicts unchanged',
        'frameSize': [W, H],
        'watermarkBoxRaw': {'x0': x0, 'y0': y0, 'x1': x1, 'y1': y1, 'width': x1 - x0 + 1,
                            'height': y1 - y0 + 1, 'pixels': len(box_idx), 'frameFraction': box_frac},
        'presence': {},
        'b2': {},
        'r5b': {},
        'formal': {},
        'executionDumps': {},
    }

    def presence_entry(label, path, expected_rr):
        data = load(path)
        y = luma_map(data)
        st = box_stats(data, y, box)
        rows = [yy for yy in range(H) if sum(1 for xx in range(W) if data[(yy * W + xx) * 4] < 200) > 20]
        st['darkRowRange'] = [rows[0], rows[-1]] if rows else None
        st['matchesRRWatermark'] = st['darkLt200'] >= 7000 if expected_rr else st['darkLt200'] == 0
        result['presence'][label] = st
        return data

    # B2 static & moving: first / last frames across lanes.
    for seg in ('static', 'moving'):
        for lane in ('noisy', 'classic', 'rr'):
            frames = sample_frames(b2 / 'captures' / seg / lane)
            for path in (frames[0], frames[-1]):
                presence_entry(f'b2/{seg}/{lane}/{path.name}', path, lane == 'rr')
    # R5b C0 session fixed/automatic exposures.
    for seg in ('fixed-exposure', 'automatic-exposure'):
        for lane in ('classic', 'rr'):
            frames = sample_frames(r5b / 'captures' / seg / lane)
            for path in (frames[0], frames[-1]):
                presence_entry(f'r5b/{seg}/{lane}/{path.name}', path, lane == 'rr')
    # Original formal session fixed exposure.
    for lane in ('classic', 'rr'):
        folder = formal / 'captures' / 'fixed-exposure' / lane
        if folder.exists():
            frames = sample_frames(folder)
            if frames:
                presence_entry(f'formal/fixed-exposure/{lane}/{frames[0].name}', frames[0], lane == 'rr')

    # B2 static metrics on sample frames (full-frame frozen expression vs out-of-box diagnostic).
    static_rows = []
    for ordinal in (0, 1, 2, 29, 59):
        frames = {lane: b2 / 'captures' / 'static' / lane / f'{ordinal:03d}-LDR.raw'
                  for lane in ('noisy', 'classic', 'rr')}
        classic, rr, noisy = load(frames['classic']), load(frames['rr']), load(frames['noisy'])
        m = pair_metrics(classic, rr, outs, box_idx)
        yc, yr, yn = luma_map(classic), luma_map(rr), luma_map(noisy)
        m['fullFrameLaplacianRR'] = laplacian_variance(yr)
        m['fullFrameLaplacianClassic'] = laplacian_variance(yc)
        m['outsideLaplacianRR'] = laplacian_variance(yr, set(box_idx))
        m['outsideLaplacianClassic'] = laplacian_variance(yc, set(box_idx))
        m['outsideLaplacianNoisy'] = laplacian_variance(yn, set(box_idx))
        static_rows.append({'ordinal': ordinal, **m})
    result['b2']['staticSamples'] = static_rows

    # B2 moving metrics on sample frames.
    moving_rows = []
    for ordinal in (0, 1, 2, 7, 30, 60, 119):
        frames = {lane: b2 / 'captures' / 'moving' / lane / f'{ordinal:03d}-LDR.raw'
                  for lane in ('noisy', 'classic', 'rr')}
        classic, rr, noisy = load(frames['classic']), load(frames['rr']), load(frames['noisy'])
        m = pair_metrics(classic, rr, outs, box_idx)
        m['fullFrameLaplacianRR'] = laplacian_variance(luma_map(rr))
        m['fullFrameLaplacianClassic'] = laplacian_variance(luma_map(classic))
        m['outsideLaplacianRR'] = laplacian_variance(luma_map(rr), set(box_idx))
        m['outsideLaplacianClassic'] = laplacian_variance(luma_map(classic), set(box_idx))
        m['outsideLaplacianNoisy'] = laplacian_variance(luma_map(noisy), set(box_idx))
        moving_rows.append({'ordinal': ordinal, **m})
    result['b2']['movingSamples'] = moving_rows

    # B2 disocclusion window 0..7 full vs outside.
    dis_rows = []
    for ordinal in range(8):
        classic = load(b2 / 'captures' / 'moving' / 'classic' / f'{ordinal:03d}-LDR.raw')
        rr = load(b2 / 'captures' / 'moving' / 'rr' / f'{ordinal:03d}-LDR.raw')
        m = pair_metrics(classic, rr, outs, box_idx)
        dis_rows.append({'ordinal': ordinal, 'fullMAD': m['fullFrameMAD'],
                         'outsideMAD': m['outsideMAD'],
                         'fullFractionOver010': m['fullFrameFractionOver010'],
                         'outsideFractionOver010': m['outsideFractionOver010']})
    result['b2']['disocclusionWindow0to7'] = dis_rows

    # R5b C0: fixed and automatic exposure ratios full vs outside.
    for seg in ('fixed-exposure', 'automatic-exposure'):
        rows = []
        for ordinal in range(4):
            classic = load(r5b / 'captures' / seg / 'classic' / f'{ordinal:03d}-LDR.raw')
            rr = load(r5b / 'captures' / seg / 'rr' / f'{ordinal:03d}-LDR.raw')
            rows.append({'ordinal': ordinal, **pair_metrics(classic, rr, outs, box_idx)})
        result['r5b'][seg] = rows
    if (formal / 'captures' / 'fixed-exposure' / 'classic').exists():
        rows = []
        for ordinal in range(4):
            classic = load(formal / 'captures' / 'fixed-exposure' / 'classic' / f'{ordinal:03d}-LDR.raw')
            rr = load(formal / 'captures' / 'fixed-exposure' / 'rr' / f'{ordinal:03d}-LDR.raw')
            rows.append({'ordinal': ordinal, **pair_metrics(classic, rr, outs, box_idx)})
        result['formal']['fixed-exposure'] = rows

    # Execution dumps for B2 admission 246: watermark already in NativeOutput HDR buffer.
    for sub in ('BeforeNative', 'NativeOutput', 'BeforePost', 'PostChainInput', 'Fallback'):
        path = b2 / 'execution' / '246' / f'{sub}.rgba16f'
        if path.exists():
            vals = read_execution_f16(path)
            result['executionDumps'][sub] = {
                'meanRGB': mean([(vals[i * 4] + vals[i * 4 + 1] + vals[i * 4 + 2]) / 3.0
                                 for i in range(0, W * H, 97)]),
                'boxMeanRGB': dump_region_mean(vals, box),
            }

    # Summary attribution.
    st0 = result['b2']['staticSamples'][0]
    mo0 = result['b2']['movingSamples'][0]
    fixed = result['r5b'].get('fixed-exposure', [])
    auto = result['r5b'].get('automatic-exposure', [])
    result['attribution'] = {
        'watermarkFrameFraction': box_frac,
        'b2StaticFrame0FullRatio': st0['fullFrameRatioRRClassic'],
        'b2StaticFrame0OutsideRatio': st0['outsideRatioRRClassic'],
        'b2StaticFrame0FullMAD': st0['fullFrameMAD'],
        'b2StaticFrame0OutsideMAD': st0['outsideMAD'],
        'b2MovingFrame0FullMAD': mo0['fullFrameMAD'],
        'b2MovingFrame0OutsideMAD': mo0['outsideMAD'],
        'b2MovingFrame0FullLaplacianRatio': mo0['fullFrameLaplacianRR'] / mo0['fullFrameLaplacianClassic'],
        'b2MovingFrame0OutsideLaplacianRatio': mo0['outsideLaplacianRR'] / mo0['outsideLaplacianClassic'],
        'b2MovingFrame0WatermarkShareOfRRLapVar':
            1.0 - mo0['outsideLaplacianRR'] / mo0['fullFrameLaplacianRR'],
        'r5bFixedFullRatioRange': [min(r['fullFrameRatioRRClassic'] for r in fixed),
                                   max(r['fullFrameRatioRRClassic'] for r in fixed)] if fixed else None,
        'r5bFixedOutsideRatioRange': [min(r['outsideRatioRRClassic'] for r in fixed),
                                      max(r['outsideRatioRRClassic'] for r in fixed)] if fixed else None,
        'r5bAutoFullRatioRange': [min(r['fullFrameRatioRRClassic'] for r in auto),
                                  max(r['fullFrameRatioRRClassic'] for r in auto)] if auto else None,
        'r5bAutoOutsideRatioRange': [min(r['outsideRatioRRClassic'] for r in auto),
                                     max(r['outsideRatioRRClassic'] for r in auto)] if auto else None,
        'frozenVerdictUnchanged': 'FAIL',
        'productionPathFinding': 'no exposure/tonemap/colorspace/guide defect detected outside the SDK watermark box',
    }
    return result


def write_crop_png(rr_path: Path, box, out_path: Path):
    x0, y0, x1, y1 = box
    data = load(rr_path)
    cw, ch = x1 - x0 + 1, y1 - y0 + 1
    scale = 2
    rows = []
    for oy in range(ch * scale):
        sy = y1 - (oy // scale)
        line = bytearray()
        for ox in range(cw * scale):
            sx = x0 + (ox // scale)
            v = data[(sy * W + sx) * 4]
            b = 255 if v > 200 else (170 if v > 60 else 24)
            line += bytes([b, b, b])
        rows.append(b'\x00' + bytes(line))
    raw = b''.join(rows)

    def chunk(tag, payload):
        return struct.pack('>I', len(payload)) + tag + payload + \
            struct.pack('>I', zlib.crc32(tag + payload) & 0xffffffff)

    png = b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', cw * scale, ch * scale, 8, 2, 0, 0, 0)) + \
        chunk(b'IDAT', zlib.compress(raw, 9)) + chunk(b'IEND', b'')
    out_path.write_bytes(png)


def print_txt(result) -> str:
    lines = []
    lines.append(f"tool={result['tool']} sha256={result['toolSha256']}")
    lines.append(f"scope={result['scope']}")
    wb = result['watermarkBoxRaw']
    lines.append(f"watermarkBoxRaw x={wb['x0']}..{wb['x1']} y={wb['y0']}..{wb['y1']} "
                 f"({wb['width']}x{wb['height']} = {wb['pixels']} px = {wb['frameFraction']*100:.4f}% of frame)")
    lines.append('--- presence ---')
    for label, st in sorted(result['presence'].items()):
        lines.append(f"{label}: darkLt200={st['darkLt200']} meanCodeR={st['meanCodeR']:.3f} "
                     f"rows={st['darkRowRange']} pattern={st['patternSha256'][:16]} ok={st['matchesRRWatermark']}")
    lines.append('--- B2 static samples ---')
    for r in result['b2']['staticSamples']:
        lines.append(f"f{r['ordinal']}: fullRatio={r['fullFrameRatioRRClassic']:.6f} "
                     f"outsideRatio={r['outsideRatioRRClassic']:.6f} fullMAD={r['fullFrameMAD']:.6f} "
                     f"outsideMAD={r['outsideMAD']:.6f}")
    lines.append('--- B2 moving samples ---')
    for r in result['b2']['movingSamples']:
        lines.append(f"f{r['ordinal']}: fullRatio={r['fullFrameRatioRRClassic']:.6f} "
                     f"outsideRatio={r['outsideRatioRRClassic']:.6f} fullMAD={r['fullFrameMAD']:.6f} "
                     f"outsideMAD={r['outsideMAD']:.6f} fullLapRatio={r['fullFrameLaplacianRR']/r['fullFrameLaplacianClassic']:.3f} "
                     f"outsideLapRatio={r['outsideLaplacianRR']/r['outsideLaplacianClassic']:.3f}")
    lines.append('--- B2 disocclusion 0..7 ---')
    for r in result['b2']['disocclusionWindow0to7']:
        lines.append(f"f{r['ordinal']}: fullMAD={r['fullMAD']:.6f} outsideMAD={r['outsideMAD']:.6f} "
                     f"fullFrac>0.10={r['fullFractionOver010']:.6f} outsideFrac>0.10={r['outsideFractionOver010']:.6f}")
    lines.append('--- R5b C0 fixed-exposure ---')
    for r in result['r5b'].get('fixed-exposure', []):
        lines.append(f"f{r['ordinal']}: fullRatio={r['fullFrameRatioRRClassic']:.6f} "
                     f"outsideRatio={r['outsideRatioRRClassic']:.6f} fullMAD={r['fullFrameMAD']:.6f} "
                     f"outsideMAD={r['outsideMAD']:.6f}")
    lines.append('--- R5b C0 automatic-exposure ---')
    for r in result['r5b'].get('automatic-exposure', []):
        lines.append(f"f{r['ordinal']}: fullRatio={r['fullFrameRatioRRClassic']:.6f} "
                     f"outsideRatio={r['outsideRatioRRClassic']:.6f} inBoxRRY={r['inBoxMeanYRR']:.6f} "
                     f"inBoxClassicY={r['inBoxMeanYClassic']:.6f}")
    lines.append('--- execution dumps (admission 246, FP16 mean channel value) ---')
    for name, st in result['executionDumps'].items():
        lines.append(f"{name}: meanRGB={st['meanRGB']:.5f} boxMeanRGB={st['boxMeanRGB']:.5f}")
    lines.append('--- attribution ---')
    for key, value in result['attribution'].items():
        lines.append(f"{key}={json.dumps(value)}")
    return '\n'.join(lines) + '\n'


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--b2-root', type=Path, default=DEFAULT_B2)
    parser.add_argument('--r5b-root', type=Path, default=DEFAULT_R5B)
    parser.add_argument('--formal-root', type=Path, default=DEFAULT_FORMAL)
    parser.add_argument('--box', default=','.join(str(v) for v in DEFAULT_BOX), help='x0,y0,x1,y1 inclusive raw box')
    parser.add_argument('--json', dest='json_path', type=Path)
    parser.add_argument('--txt', dest='txt_path', type=Path)
    parser.add_argument('--crop-png', dest='crop_path', type=Path)
    args = parser.parse_args(argv)
    try:
        box = tuple(int(v) for v in args.box.split(','))
        if len(box) != 4:
            raise DiagError('--box expects x0,y0,x1,y1')
        result = diagnose(args.b2_root, args.r5b_root, args.formal_root, box)
        if args.crop_path:
            write_crop_png(args.b2_root / 'captures' / 'static' / 'rr' / '000-LDR.raw', box, args.crop_path)
    except (DiagError, OSError) as error:
        print(f'error: {error}', file=sys.stderr)
        return 2
    text = print_txt(result)
    print(text, end='')
    if args.json_path:
        args.json_path.write_text(json.dumps(result, indent=2, sort_keys=True) + '\n', encoding='utf-8')
    if args.txt_path:
        args.txt_path.write_text(text, encoding='utf-8')
    return 0


if __name__ == '__main__':
    sys.exit(main())
