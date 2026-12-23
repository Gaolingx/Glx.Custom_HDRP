import argparse
import hashlib
import json
import math
from pathlib import Path
import re
import struct
import xml.etree.ElementTree as ET


WIDTH, HEIGHT = 320, 240
PIXELS = WIDTH * HEIGHT
CLEAR = {'Albedo': (.5, .5, .5, 1), 'SpecularAlbedo': (0, 0, 0, 1), 'NormalRoughness': (0, 0, 0, 0)}
SOLID = {'Albedo': (0, 1, 0, 1), 'SpecularAlbedo': (.0401426, .0401426, .0401426, 1), 'NormalRoughness': (0, 0, -1, .25)}
NEAR_DEPTH = (20.0 - 1.95) / (20.0 - .3)
FAR_DEPTH = (20.0 - 5.95) / (20.0 - .3)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def expected(x, y, layered):
    if not (154 <= x < 226 and 84 <= y < 156):
        return 0
    if x < 172:
        return 3 if layered else 1
    if x >= 208:
        return 1
    return 2


def measure(xml_path, mode, layered=False):
    variant = 'Layered' if layered else ''
    fixture = f'{mode}{variant}Cutout'
    case, = (test for test in ET.parse(xml_path).iter('test-case') if test.get('fullname', '').endswith(f'.G8{mode}{variant}AlphaCutout'))
    require(case.get('result') == 'Passed', f'{mode}: GPU test did not pass')
    captures = {}
    for label, frame, path in re.findall(rf'^{fixture} (Control|Cutout) frame=(\d+) 320x240 .*?: (.+)$',
                                         case.findtext('output', ''), re.M):
        root = Path(path.strip())
        if not root.is_dir():
            root = xml_path.parent / root.name
        require(label not in captures, f'{mode}: duplicate capture {label}')
        captures[label] = int(frame), root
    require(set(captures) == {'Control', 'Cutout'}, f'{mode}: missing capture(s)')
    require(captures['Cutout'][0] > captures['Control'][0], f'{mode}: frame order unclear')
    regions = bytes(expected(i % WIDTH, i // WIDTH, layered) for i in range(PIXELS))

    def load(root, name, stride):
        data = (root / name).read_bytes()
        require(len(data) == PIXELS * stride, f'{root.name}: wrong size for {name}')
        return data

    max_error = {k: 0 for k in SOLID}
    first = {}
    hashes = {}
    for label, (_, root) in captures.items():
        expected_file = load(root, f'Expected{fixture}.mask', 1)
        require(expected_file == regions, f'{mode}: independent geometry does not match projected test mask')
        depth = load(root, 'Depth.raw', 4)
        coverage = load(root, 'Albedo.mask', 1)
        stencil = load(root, 'OpaqueStencil.raw', 4) if mode == 'Deferred' else None
        guides = {name: load(root, f'{name}.raw', 8) for name in SOLID}
        hashes[label] = {k: hashlib.sha256(v).hexdigest() for k, v in {'Depth': depth, 'Mask': coverage, **guides}.items()}
        require(label == 'Control' or first, 'Expected control before test capture')
        for i, region in enumerate(regions):
            x, y = i % WIDTH, i // WIDTH
            background = 40 <= x < 280 and 30 <= y < 210
            foreground = region in (1, 3) and label == 'Cutout'
            z, = struct.unpack_from('<f', depth, i*4)
            expected_z = NEAR_DEPTH if foreground else FAR_DEPTH if background else 0.0
            require(math.isfinite(z) and abs(z - expected_z) <= 1e-5, f'{mode}: wrong actual depth at {x}/{y}')
            require(coverage[i] == (3 if background else 2), f'{mode}: wrong coverage at {x}/{y}')
            if stencil is not None:
                value, = struct.unpack_from('<I', stencil, i*4)
                require(bool(value & 2) == background, f'{mode}: wrong deferred bit at {x}/{y}')
            if first and not foreground:
                require(depth[i*4:i*4+4] == first['Depth'][i*4:i*4+4] and coverage[i] == first['Mask'][i],
                        f'{mode}: unrelated depth or mask changed at {x}/{y}')
                if stencil is not None:
                    require(stencil[i*4:i*4+4] == first['Stencil'][i*4:i*4+4], f'{mode}: unrelated stencil changed')
            for name, raw in guides.items():
                actual = struct.unpack_from('<4e', raw, i*8)
                require(all(math.isfinite(v) and v != -65504 for v in actual), f'{mode}: invalid value in {name} at {x}/{y}')
                if not background:
                    require(actual == CLEAR[name], f'{mode}: sky default corrupted in {name}')
                elif foreground:
                    reference = (1, 0, 0, 1) if layered and region == 1 and name == 'Albedo' else SOLID[name]
                    error = max(abs(v - ref) for v, ref in zip(actual, reference))
                    max_error[name] = max(error, max_error[name])
                    require(error <= .003, f'{mode}: {name} disagrees with near material at {x}/{y}')
                elif name == 'Albedo':
                    require(actual == (0, 0, 1, 1), f'{mode}: missing blue background at {x}/{y}')
                if first and not foreground:
                    require(raw[i*8:i*8+8] == first[name][i*8:i*8+8], f'{mode}: unrelated {name} changed at {x}/{y}')
        if label == 'Control':
            first = {'Depth': depth, 'Mask': coverage, 'Stencil': stencil, **guides}
    foreground_count = regions.count(1) + regions.count(3)
    report = dict(foreground=foreground_count, holes=regions.count(2), sky=PIXELS-240*180,
                  preserved=PIXELS-foreground_count, maxError=max_error, hashes=hashes)
    if layered:
        report['layers'] = dict(main=regions.count(3), top=regions.count(1))
    return report


def main():
    p = argparse.ArgumentParser()
    p.add_argument('deferred_xml', type=Path)
    p.add_argument('forward_xml', type=Path)
    p.add_argument('--layered', action='store_true')
    a = p.parse_args()
    print(json.dumps({mode: measure(xml, mode, a.layered) for mode, xml in (
        ('Deferred', a.deferred_xml), ('Forward', a.forward_xml))}, indent=2))


if __name__ == '__main__':
    main()
