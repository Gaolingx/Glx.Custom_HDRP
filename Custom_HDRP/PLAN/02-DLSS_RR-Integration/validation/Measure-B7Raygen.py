import argparse
from dataclasses import dataclass
import hashlib
from itertools import combinations
import json
import math
from pathlib import Path
import re
import statistics
import struct
import xml.etree.ElementTree as ET


SIZE = 256
PIXELS = SIZE * SIZE
FRAMES = 33
EFFECTS = {'RTAO': ((0, 0), (1, 0)), 'RTSSS': ((0, 0), (0, 1), (1, 0), (1, 1))}
PREFIX = 'UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.'


def require(ok, message):
    if not ok:
        raise ValueError(message)


@dataclass
class Capture:
    words: memoryview
    valid: bytearray

    @property
    def digest(self):
        return hashlib.sha256(self.words).hexdigest()


def parse(root, effect, mode):
    xml = root / effect / 'Probe.xml'
    case, = ET.parse(xml).iter('test-case')
    require(case.get('fullname') == PREFIX + effect + 'RandomProbe' and case.get('result') == 'Passed',
            f'{xml}: expected the passed exact {effect} test case')
    rows = re.findall(rf'^B7RAW {effect} cameraFrame=(\d+) sample=(\d+) walk=(\d+) x=(\d+) y=(\d+) valid=(\d+) noisy=(True|False)$',
                      case.findtext('output', ''), re.M)
    ordinal = EFFECTS[effect]
    require(len(rows) == FRAMES * len(ordinal), f'{xml}: capture table has unexpected row count')
    captures = {}
    rect = {(int(row[3]), int(row[4])) for row in rows}
    require(len(rect) == 1, f'{xml}: crop changed between samples')
    first = min(int(row[0]) for row in rows)
    frames = range(first, first + FRAMES)
    for frame, sample, walk, x, y, count, noisy in rows:
        frame, sample, walk, count = map(int, (frame, sample, walk, count))
        key = frame, sample, walk
        require(key not in captures and frame in frames and (sample, walk) in ordinal, f'{xml}: unexpected stream {key}')
        require((noisy == 'True') == (mode != 'classic'), f'{xml}: wrong diagnostic gate in {key}')
        raw = (xml.parent / f'B7_{effect}_{frame}_{sample}_{walk}.raw').read_bytes()
        require(len(raw) == PIXELS * 16, f'{key}: incorrect RGBA32F byte count')
        mask = bytearray(PIXELS)
        for i, values in enumerate(struct.iter_unpack('<4f', raw)):
            if values == (-1, -1, -1, -1):
                continue
            rng = values if effect == 'RTSSS' else values[:2]
            require(all(0 <= v < 1 and math.isfinite(v) for v in rng), f'{effect} {key}: random sample out of range')
            if mode == 'noisy':
                require(all(0 < v < 1 and (v * 65536) % 1 == .5 for v in rng), f'{effect} {key}: expected noisy interval midpoints')
            require(effect != 'RTAO' or values[2:] == (0, 1), f'{effect} {key}: invalid sample validity marker')
            mask[i] = 1
        require(sum(mask) == count and count > PIXELS // 2, f'{effect} {key}: incorrect coverage')
        captures[key] = Capture(memoryview(raw).cast('Q'), mask)
    for frame in frames:
        for sample in (0, 1):
            if effect == 'RTSSS':
                mask0 = captures[frame, sample, 0].valid
                mask1 = captures[frame, sample, 1].valid
                require(all(not second or first for first, second in zip(mask0, mask1)), 'RTSSS step-1 sample without step 0')
    return frames, rect.pop(), captures


def compare(a, b, dx=0, dy=0, direction_only=False):
    count = equal = 0
    offset = dx + dy * SIZE
    for y in range(SIZE - dy):
        for i in range(y * SIZE, y * SIZE + SIZE - dx):
            j = i + offset
            if not (a.valid[i] and b.valid[j]):
                continue
            count += 1
            equal += a.words[2*i] == b.words[2*j] and (direction_only or a.words[2*i+1] == b.words[2*j+1])
    return equal, count


def sum_pairs(pairs):
    return list(map(sum, zip(*pairs)))


def measure(parsed, effect):
    frames, _, data = parsed
    report = {}
    for sample, walk in EFFECTS[effect]:
        series = [data[frame, sample, walk] for frame in frames]
        report[f'{sample}/{walk}'] = dict(
            unique=len({capture.digest for capture in series}),
            valid=[min(sum(c.valid) for c in series), max(sum(c.valid) for c in series)],
            temporal={lag: sum_pairs(compare(a, b) for a, b in zip(series, series[lag:])) for lag in (1, 8, 16, 32)},
            spatial={name: sum_pairs(compare(c, c, dx, dy) for c in series)
                     for name, dx, dy in (('x127', 127, 0), ('x128', 128, 0), ('y128', 0, 128))},
        )
    return report


def crosses(ao, sss):
    a_frames, a_rect, a_data = ao
    s_frames, s_rect, s_data = sss
    require(a_frames == s_frames and a_rect == s_rect, 'Cross-effect runs do not share camera phase and crop')
    results = {}
    for sample in (0, 1):
        pairs = [(a_data[frame, sample, 0], s_data[frame, sample, 0]) for frame in a_frames]
        av, sv = [[], []], [[], []]
        for a, s in pairs:
            ar, sr = a.words.cast('B').cast('f'), s.words.cast('B').cast('f')
            for i in range(0, PIXELS, 17):
                if a.valid[i] and s.valid[i]:
                    for k in (0, 1):
                        av[k].append(ar[4*i+k])
                        sv[k].append(sr[4*i+k])
        results[sample] = dict(exact=sum_pairs(compare(a, s, direction_only=True) for a, s in pairs),
            pearson=[[statistics.correlation(a, s) for s in sv] for a in av], subsamples=len(av[0]))
    return results


def main():
    p = argparse.ArgumentParser()
    p.add_argument('baseline', type=Path)
    p.add_argument('--noisy', type=Path)
    p.add_argument('--classic', type=Path)
    p.add_argument('--effect', choices=EFFECTS, action='append')
    args = p.parse_args()
    effects = tuple(args.effect) if args.effect else tuple(EFFECTS)
    cases = {'baseline': args.baseline, 'noisy': args.noisy, 'classic': args.classic}
    data = {mode: {e: parse(path, e, mode) for e in effects} for mode, path in cases.items() if path}
    result = {mode: {e: measure(value, e) for e, value in observations.items()}
              for mode, observations in data.items() if mode != 'classic'}
    for e in effects:
        legacy = result['baseline'][e]
        for stream in legacy.values():
            require(stream['unique'] == 8, f'{e}: baseline did not reproduce the eight-frame cycle')
            for lag in (8, 16, 32):
                hits, total = stream['temporal'][lag]
                require(hits == total and total > 0, f'{e}: baseline not temporally periodic at {lag}')
            for axis in ('x128', 'y128'):
                hits, total = stream['spatial'][axis]
                require(hits == total and total > 0, f'{e}: baseline not spatially periodic at {axis}')
        if 'noisy' in data:
            base, noisy = data['baseline'][e], data['noisy'][e]
            require(base[:2] == noisy[:2], f'{e}: camera phase or crop changed')
            require(all(cap.valid == noisy[2][key].valid for key, cap in base[2].items() if key[2] == 0),
                    f'{e}: first actual sample coverage changed')
            frames, _, captures = noisy
            differences = {}
            for a, b in combinations(EFFECTS[e], 2):
                hits, total = sum_pairs(compare(captures[(frame,) + a], captures[(frame,) + b]) for frame in frames)
                require(total > 0 and hits / total < .01, f'{e}: streams {a} and {b} reuse samples')
                differences[f'{a[0]}/{a[1]} vs {b[0]}/{b[1]}'] = [hits, total]
            result.setdefault('noisyWithinEffect', {})[e] = differences
            for stream in result['noisy'][e].values():
                require(stream['unique'] == FRAMES, f'{e}: noisy repeated a complete image')
                require(all(total > 0 and hits / total < .01 for hits, total in (*stream['temporal'].values(), *stream['spatial'].values())),
                        f'{e}: noisy retained excessive exact matches')
        if 'classic' in data:
            base, classic = data['baseline'][e], data['classic'][e]
            require(base[:2] == classic[:2] and all(c.digest == classic[2][k].digest for k, c in base[2].items()),
                    f'{e}: Classic inputs differ from legacy byte for byte')
            result.setdefault('classicByteIdentical', {})[e] = len(classic[2])
    if set(effects) == set(EFFECTS):
        result['paired'] = {mode: crosses(observations['RTAO'], observations['RTSSS'])
                            for mode, observations in data.items() if mode != 'classic'}
        if 'noisy' in result['paired']:
            for row in result['paired']['noisy'].values():
                hits, total = row['exact']
                require(total > 0 and hits / total < .01 and max(abs(r) for line in row['pearson'] for r in line) < .02,
                        'Excess between-effect agreement in this fixture')
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    main()
