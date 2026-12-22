import math
import re
import statistics
import struct
import sys
from pathlib import Path
from xml.etree import ElementTree


def corr(a, b):
    pairs = [(x, y) for x, y in zip(a, b, strict=True) if x is not None and y is not None]
    return abs(statistics.correlation(*zip(*pairs)))


def measure(xml):
    run = xml.parent
    case, = ElementTree.parse(xml).findall(".//test-case[@name='RTGIDirectionPeriodProbe']")
    out = case.findtext('output')
    nx, ny, nz = map(float, re.search(r'B7 normal=\(([^)]+)\)', out)[1].split(','))
    views = list(struct.iter_unpack('<3f', (run / 'B7_View.raw').read_bytes()))
    rows = re.findall(r'B7 RTR frame=(\d+) cameraFrame=(\d+) lag=(\d+) valid=(\d+) same=(\d+)', out)
    if len(rows) != 33 or len(views) != 65536:
        raise ValueError('Incomplete pair probe')
    # ScreenPointToRay was exported top-first; these direction readbacks start at the bottom.
    views = [views[(255-y)*256+x] for y in range(256) for x in range(256)]
    frames, metrics = [], []
    for step, row in enumerate(rows):
        frame, camera, lag, valid, same = map(int, row)
        if (frame, camera, lag) != (int(rows[0][0])+step, int(rows[0][1])+step, step):
            raise ValueError('Nonconsecutive frames')
        raw = (run / f'B7_RTR_{frame}.raw').read_bytes()
        gi = (run / f'B7_RTGI_{frame}.raw').read_bytes()
        frames.append(raw)
        if sum(x == y for x, y in zip(memoryview(raw).cast('Q'), memoryview(frames[0]).cast('Q'), strict=True)) != same:
            raise ValueError('RTR repeat count mismatch')
        h, g = [], []
        for (x, y, z, w), (a, b, c), (u, v, t, d) in zip(struct.iter_unpack('<4e', raw), views, struct.iter_unpack('<4e', gi), strict=True):
            if not (1 <= d <= 65504 and abs(u*u + v*v + t*t - 1) < .003 and abs(a*a+b*b+c*c-1) < .00001):
                raise ValueError('Invalid GI or view direction')
            g.append(1/d)
            if (x, y, z, w) == (0, 0, 0, -1):
                h.append(None)
                continue
            if not (0 < w <= 65504 and abs(x*x + y*y + z*z - 1) < .003):
                raise ValueError('Invalid reflection')
            x, y, z = x+a, y+b, z+c
            h.append((nx*x + ny*y + nz*z) / math.hypot(x, y, z))
        if len(h) - h.count(None) != valid:
            raise ValueError('RTR validity mismatch')
        if not step:
            first = h
        def horizontal(dx):
            indices = [i for i in range(len(h)) if i % 256 < 256-dx]
            return corr([h[i] for i in indices], [h[i+dx] for i in indices])
        metrics.append((corr(h, first) if step else 0, horizontal(127), horizontal(128), corr(h[:32768], h[32768:]), corr(h, g)))
    print(xml, case.get('result'), 'unique', len(set(frames)), 'equal lag 1/8/16/32', [sum(a == b for a, b in zip(frames, frames[k:])) for k in (1, 8, 16, 32)])
    print('max absolute Pearson first/x127/x128/y128/GI', *map(max, zip(*metrics)))


if __name__ == '__main__':
    for path in sys.argv[1:]:
        measure(Path(path))
