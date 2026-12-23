import argparse
import hashlib
import math
from pathlib import Path
import re
import struct
import xml.etree.ElementTree as ET


BRANCHES = {'Directional': 'Shadow', 'Point': 'PunctualShadow', 'Spot': 'SpotShadow'}
PREFIX = 'UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB.RRBranchTests.'
SIZE = 256
PIXELS = SIZE * SIZE


def require(ok, message):
    if not ok:
        raise ValueError(message)


def measure(path, light, mode):
    branch = BRANCHES[light]
    test, = ET.parse(path).iter('test-case')
    require(test.get('result') == 'Passed' and test.get('fullname') == PREFIX + light + 'ShadowPeriodProbe',
            f'{path}: not a passed directional/point/spot sampling case')
    output = test.findtext('output', '')
    rows = re.findall(rf'^B7 {branch} frame=(\d+) cameraFrame=(\d+) sequenceFrame=(\d+) valid=(\d+)$', output, re.M)
    require(len(rows) == 33, f'{path}: expected 33 measured frames')
    base_frame, base_camera, _, _ = map(int, rows[0])
    bound_frames = list(map(int, re.findall(rf'^B7 {branch} sampleFrame=(-?\d+)$', output, re.M)))
    if mode == 'noisy':
        require(bound_frames == [(base_camera + i) & 0x7fffffff for i in range(33)], 'Noisy sampler not bound to camera frame')
    elif mode == 'classic':
        require(bound_frames == [-1] * 33, 'Classic did not explicitly disable noisy sampling')
    frames, valid_masks, indices, frame_hashes = [], [], [], []
    spatial = {d: [0, 0] for d in ('x127', 'x128', 'y128')}
    for offset, row in enumerate(rows):
        frame, camera, sequence, expected_valid = map(int, row)
        require((frame, camera) == (base_frame + offset, base_camera + offset), 'Nonconsecutive frame IDs')
        data = (path.parent / f'B7_{branch}_{frame}.raw').read_bytes()
        require(len(data) == 8 * PIXELS, 'Incorrect RGBA16F crop size')
        valid = bytearray(PIXELS)
        for i, (x, y, z, w) in enumerate(struct.iter_unpack('<4e', data)):
            require(all(map(math.isfinite, (x, y, z, w))), f'Non-finite sample {frame}:{i}')
            if w <= 0:
                continue
            require(abs(x*x + y*y + z*z - 1) < .003, f'Non-unit ray {frame}:{i}')
            valid[i] = 1
        require(sum(valid) == expected_valid and expected_valid > PIXELS * .75, 'Invalid sample coverage')
        indices.append(sequence)
        frame_hashes.append(hashlib.sha256(data).hexdigest())
        pixels = memoryview(data).cast('Q')
        frames.append(pixels)
        valid_masks.append(valid)
        for direction, dx, dy in (('x127', 127, 0), ('x128', 128, 0), ('y128', 0, 128)):
            delta = dx + dy * SIZE
            equal, count = spatial[direction]
            for y in range(SIZE - dy):
                for i in range(y * SIZE, y * SIZE + SIZE - dx):
                    j = i + delta
                    if valid[i] and valid[j]:
                        count += 1
                        equal += pixels[i] == pixels[j]
            spatial[direction] = [equal, count]
    pairs = {}
    for lag in (1, 8, 16, 32):
        equal, count = 0, 0
        for k in range(len(frames) - lag):
            a, b = valid_masks[k], valid_masks[k + lag]
            require(a == b, f'Changed valid set at temporal lag {lag}')
            count += sum(a)
            equal += sum(frames[k][i] == frames[k + lag][i] for i, val in enumerate(a) if val)
        pairs[lag] = [equal, count]
    return dict(unique=len(set(frame_hashes)), lag=pairs, spatial=spatial, legacyIndices=indices,
                valid=sum(valid_masks[0]), hashes=frame_hashes)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('light', choices=BRANCHES)
    parser.add_argument('baseline', type=Path)
    parser.add_argument('noisy', type=Path, nargs='?')
    parser.add_argument('--classic', type=Path)
    args = parser.parse_args()
    before = measure(args.baseline, args.light, 'baseline')
    if args.classic:
        classic = measure(args.classic, args.light, 'classic')
        require(classic['hashes'] == before['hashes'] and classic['legacyIndices'] == before['legacyIndices'],
                'Classic did not reproduce every baseline direction image at the same legacy phase')
        print(args.light, 'classic: all 33 direction crops are byte-identical to the legacy baseline')
    print(args.light, 'baseline', {k: v for k, v in before.items() if k != 'hashes'})
    if args.noisy:
        after = measure(args.noisy, args.light, 'noisy')
        print(args.light, 'noisy', {k: v for k, v in after.items() if k != 'hashes'})
        require(after['valid'] == before['valid'] and after['unique'] == 33, 'Coverage changed or repeated complete frames')
        require(before['lag'][8][0] == before['lag'][8][1], 'Baseline does not show an eight-frame period')
        for equal, count in after['lag'].values():
            require(count > 0 and equal < count // 100, 'Excess exact temporal matches in this fixture')
        if args.light == 'Directional':
            for k in ('x128', 'y128'):
                require(before['spatial'][k][0] == before['spatial'][k][1], 'Baseline not exactly spatially periodic')
                equal, count = after['spatial'][k]
                require(count > 0 and equal < count // 100, 'Excess exact spatial matches in this fixture')
