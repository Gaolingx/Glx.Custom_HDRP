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
FORMATS = {'Depth.raw': 4, 'Albedo.raw': 8, 'SpecularAlbedo.raw': 8, 'NormalRoughness.raw': 8,
           'ColorBeforeTransparency.raw': 8, 'OpaqueStencil.raw': 4, 'Albedo.mask': 1,
           'CompositedColor.raw': 8, 'ExpectedTransparency.mask': 1}
CASE = 'UnityEngine.Rendering.HighDefinition.Tests.RRGuideTests.G8TransparentComposition'


def require(ok, message):
    if not ok:
        raise ValueError(message)


def expected(x, y, label):
    if label == 'Control':
        return 0
    pane_row, particle_row = (90, 90) if label == 'Static' else (156, 24)
    if 55 <= x < 115 and pane_row <= y < pane_row + 60:
        return 1
    if 205 <= x < 265 and particle_row <= y < particle_row + 60:
        return 2
    return 0


def measure(path):
    case, = (t for t in ET.parse(path).iter('test-case') if t.get('fullname') == CASE)
    require(case.get('result') == 'Passed', 'Transparent composition GPU leaf did not pass')
    rows = re.findall(r'^Transparency (Control|Static|Moved) frame=(\d+) 320x240 ([^:]+): (.+)$',
                      case.findtext('output', ''), re.M)
    require([row[0] for row in rows] == ['Control', 'Static', 'Moved'], 'Missing or duplicated phase')
    frames = [int(row[1]) for row in rows]
    require(frames[0] < frames[1] < frames[2], 'Frames did not advance')
    report, control = {}, None
    for label, frame, producers, directory in rows:
        require({'DepthMotion', 'Deferred', 'BeforeTransparency'} <= set(producers.split(', ')), 'Missing diagnostic producers')
        root = Path(directory.strip())
        if not root.is_dir():
            root = path.parent / root.name
        data = {name: (root / name).read_bytes() for name in FORMATS}
        require(all(len(data[name]) == PIXELS * stride for name, stride in FORMATS.items()), 'Unexpected raw size')
        mask = bytes(expected(i % WIDTH, i // WIDTH, label) for i in range(PIXELS))
        require(mask == data['ExpectedTransparency.mask'], 'Harness mask differs from independent geometry')
        if control is None:
            control = data
        for key in FORMATS.keys() - {'CompositedColor.raw', 'ExpectedTransparency.mask', 'ColorBeforeTransparency.raw'}:
            require(data[key] == control[key], f'{label}: unexpected {key} change')
        for name in ('Albedo.raw', 'SpecularAlbedo.raw', 'NormalRoughness.raw'):
            require(all(math.isfinite(v) and v != -65504 for (v,) in struct.iter_unpack('<e', data[name])), f'{label}: invalid {name}')
        opaque = changed = 0
        counts = [0, 0, 0]
        max_error = 0
        for i, region in enumerate(mask):
            x, y = i % WIDTH, i // WIDTH
            covered = 40 <= x < 280 and 30 <= y < 210
            z, = struct.unpack_from('<f', data['Depth.raw'], i * 4)
            stencil, = struct.unpack_from('<I', data['OpaqueStencil.raw'], i * 4)
            require(math.isfinite(z) and abs(z - ((20 - 5.95) / (20 - .3) if covered else 0)) < 1e-5 and
                    data['Albedo.mask'][i] == (3 if covered else 2) and bool(stencil & 2) == covered,
                    f'{label}: wrong opaque depth, stencil or coverage at {x}/{y}')
            opaque += covered
            before = struct.unpack_from('<4e', data['ColorBeforeTransparency.raw'], i * 8)
            after = struct.unpack_from('<4e', data['CompositedColor.raw'], i * 8)
            delta = before[:3] != after[:3]
            require(all(map(math.isfinite, (*before, *after))) and delta == bool(region), f'{label}: invalid or changed RGB at {x}/{y}')
            changed += delta
            counts[region] += 1
            if region:
                reference = [(.5 * (v + (c == region - 1))) for c, v in enumerate(before[:3])]
                error = max(abs(a - b) for a, b in zip(after[:3], reference))
                require(error <= .002, f'{label}: wrong blend at {x}/{y}: {error}')
                max_error = max(max_error, error)
        report[label] = dict(frame=int(frame), opaque=opaque, pane=counts[1], particle=counts[2], changed=changed,
                             maxRgbError=max_error, hashes={key: hashlib.sha256(raw).hexdigest() for key, raw in data.items()})
    return report


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('xml', type=Path)
    args = parser.parse_args()
    print(json.dumps(measure(args.xml), indent=2))


if __name__ == '__main__':
    main()
