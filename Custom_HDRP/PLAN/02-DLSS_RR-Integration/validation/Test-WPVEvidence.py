"""Offline W2a evidence review (Python 3.10+). Point at ONE Run-* directory.
Only SR may use a separate, explicitly selected run. No recursive/latest lookup.

V3: read Classic/noisy/Classic hook measurements directly from NUnit XML.
Shadow is directional; PunctualShadow is required independently.

V4a.json (review index over G8 exports, not a replacement producer):
{width, height, colorFormat, c3Reject, g2Reject, guides: {"C-RT-03": ...}}
Reject fields are exact HDRP NUnit fullnames (fake/preflight rejection tests).
Each guide: {case, producer, format, raw, mask}; case is the exact G8 NUnit
fullname, producer is the capture pass name. Files relative to run: raw is
little-endian tightly packed target bytes; mask is one byte/pixel, bit 0
applicable, bit 1 written by producer, bit 2 forceNoMotion (MV only).
Use a fixture exercising both applicable/default pixels and the MV sentinel.
Only exact encoded defaults accepted; conversion exceptions need manual review.
"""
import argparse
import json
import math
import re
import struct
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

HD = 'UnityEngine.Rendering.HighDefinition.Tests.'
WPB = HD + 'RayTracingRR.WPB.'
CAM = 'Glx.DLSSRR.Tests.PlayMode.WPV.CameraRegressionTests.'
ASSEMBLIES = {'HDRPRuntime': 'Unity.RenderPipelines.HighDefinition.Runtime.Tests',
              'ContractsRuntime': 'Glx.DLSSRR.EditModeTests'}


def check(ok, reason):
    if not ok:
        raise ValueError(reason)


def suite(run, name):
    mode = 'EditMode' if name == 'ContractsRuntime' else 'PlayMode'
    prefix = run / f'{name}-{mode}'
    path = prefix.with_suffix('.xml')
    root = ET.parse(path).getroot()
    cases = root.findall('.//test-case')
    names = {c.get('fullname') for c in cases}
    assembly = ASSEMBLIES.get(name, 'Glx.DLSSRR.PlayModeTests') + '.dll'
    assemblies = root.findall(".//test-suite[@type='Assembly']")
    check(len(assemblies) == 1 and assemblies[0].get('name') == assembly and
          cases == assemblies[0].findall('.//test-case'), f'{path}: wrong assembly')
    check(root.tag == 'test-run' and cases and len(names) == len(cases) and all(names),
          f'{path}: empty/duplicate/unnamed cases')
    external_names = ({HD + 'RRGuideTests.G8StackLit' + suffix for suffix in ('Positive', 'MissingProducer')} |
                      {WPB + 'RRBranchTests.' + light + 'ShadowPeriodProbe' for light in ('Directional', 'Point', 'Spot')} |
                      {WPB + 'RRBranchTests.' + leaf for leaf in ('AreaShadowHistoryAcrossFilterGap',
                                                                  'AreaTemporalKernelRejectsInvalidHistory')})
    external = [c for c in cases if name == 'HDRPRuntime' and c.get('fullname') in external_names and
                c.get('result') == 'Skipped' and c.get('runstate') == c.get('label') == 'Explicit']
    passed = [c for c in cases if c.get('result') == 'Passed']
    check(passed and len(passed) + len(external) == len(cases), f'{path}: unexecuted or failed cases')
    for key, expected in dict(total=len(cases), passed=len(passed), failed=0,
                              skipped=len(external), inconclusive=0).items():
        check(root.get(key) == str(expected), f'{path}: inconsistent {key}')
    for item in [root, *root.iter('test-suite')]:
        check(item.get('result') == 'Passed', f'{path}: not passed: {item.get("name")}')
    # Canonical B1 archives retain XML only. If runner metadata exists, it must agree.
    counts = prefix.with_suffix('.counts.json')
    if counts.exists():
        meta = json.loads(counts.read_text('utf-16' if counts.read_bytes().startswith(b'\xff\xfe') else 'utf-8-sig'))
        check(meta['suite'] == name and meta['exitCode'] == 0 and
              all(meta[k] == int(root.get(k)) for k in ('total', 'passed', 'failed', 'skipped')),
              f'{counts}: runner mismatch')
    print(f'{path}: {len(passed)} passed, {len(external)} external opt-in not run')
    return {c.get('fullname') for c in passed}


def require(names, *required):
    missing = set(required) - names
    check(not missing, 'Missing cases: ' + ', '.join(sorted(missing)))


def switch_sequence(output):
    rows = [line for line in output.splitlines() if line.startswith('W2Switch ')]
    modes = ['SuperResolution', 'RayReconstruction', 'RayReconstruction', 'Off', 'SuperResolution']
    check(len(rows) == len(modes), 'Missing or extra switch frame')
    previous = None
    for row, mode in zip(rows, modes):
        sr = mode == 'SuperResolution'
        match = re.fullmatch(rf'W2Switch frame=(\d+) request={mode} SR={sr} RR=False attempts=0', row)
        check(match, f'Wrong fallback state: {row}')
        frame = int(match[1])
        check(previous is None or frame == previous + 1, 'Nonconsecutive switch frames')
        previous = frame


def sr_asset_gate(output):
    rows = [line for line in output.splitlines() if line.startswith('AssetGate ')]
    expected = [('legacy-off', 'Off'), ('legacy-requested', 'RayReconstruction'),
                ('opted-in-off', 'Off'), ('backend-missing', 'RayReconstruction'),
                ('restored-legacy', 'RayReconstruction')]
    check(rows == [f'AssetGate phase={phase} request={mode} SR=True RR=False initialization=0 submissions=0'
                   for phase, mode in expected], 'SR asset gate trace is incomplete or changed route')


def sr_fallback(sr):
    prefix = 'Glx.DLSSRR.Tests.PlayMode.WPB.RRUnsupportedTests.'
    cases = suite(sr, 'SRFallback')
    case = prefix + 'UnavailableRRPreservesConfiguredSR'
    verify = sr_asset_gate
    if case not in cases:
        case = prefix + 'UnavailableRRDoesNotFallThroughToSR'
        verify = switch_sequence
    require(cases, case)
    tree = ET.parse(sr / 'SRFallback-PlayMode.xml')
    verify(tree.findtext(f".//test-case[@fullname='{case}']/output", ''))


def v2(run, sr, hd):
    require(suite(run, 'Classic'), CAM + 'ClassicWithRROff')
    require(suite(sr, 'SR'), CAM + 'SuperResolutionWithRROff')
    require(suite(run, 'FakeBackend'), CAM + 'CandidatePinsWithoutActivatingAndUnpins',
            'Glx.DLSSRR.Tests.PlayMode.WPV.FakeBackendTests.RejectedViewportDoesNotLeakConfiguredTicket')
    require(suite(run, 'ContractsRuntime'),
            'Glx.DLSSRR.Tests.EditMode.WPV.ContractsTests.RequestIsNotActivationAndRetryIsCameraLocal')
    require(hd, WPB + 'RRCameraGateTests.CandidateJittersWithoutAAOrBypassAndRequiresExactFinalSize',
            *(HD + 'DLSSPassRegressionTests.' + method for method in (
                'NonRRRequestsDoNotProbeTheBackend(Off)', 'NonRRRequestsDoNotProbeTheBackend(SuperResolution)',
                'SR_AutomaticDRS_UsesIntersectionAndSmallerSuggestedRatio',
                'ClassicToSRAndBack_PreservesInjectionAndCameraOverrides',
                'SR_ViewContextRetainedUntilCleanup_ThenReacquiredClean')))


def index(run, gate):
    def unique(pairs):
        result = dict(pairs)
        check(len(result) == len(pairs), 'Duplicate evidence key')
        return result
    return json.loads((run / (gate + '.json')).read_text('utf-8-sig'), object_pairs_hook=unique)


def v3(run, hd):
    require(hd, WPB + 'RRCallsiteTests.PreflightUsesCurrentCullAfterResizeBeforePost',
            WPB + 'RRCallsiteTests.RawSignalsKeepCompositionAndQualityRTRKeepsClassicFilter')
    require(suite(run, 'FakeBackend'), CAM + 'CandidatePinsWithoutActivatingAndUnpins')
    print('V3 structural checks present; checking measured branches')
    outputs = {c.get('fullname'): c.findtext('output', '') for c in
               ET.parse(run / 'HDRPRuntime-PlayMode.xml').iter('test-case')}
    for branch in ('RTAO', 'RTGI', 'RTR', 'RTSSS', 'Shadow', 'PunctualShadow', 'SpotShadow', 'SSGI'):
        case = WPB + 'RRBranchTests.' + branch
        require(hd, case)
        measured_branch(branch, outputs[case])
        print(branch, case)
    area = WPB + 'RRBranchTests.AreaShadowFilterToggle'
    if area in hd:
        measured_branch('AreaShadow', outputs[area])
        area_filter(outputs[area])
        print('Additional diagnostic only: area light filter toggle, not RR bypass')


def area_filter(output):
    rows = [line for line in output.splitlines() if line.startswith('Area ')]
    expected = [f'Area filter={on} historyWrites={int(on)} resolves={int(not on)} invalidRG=False'
                for on in (True, False, True)]
    check(rows == expected, 'Invalid area shadow filter sequence')


def measured_branch(branch, output):
    rows = [line for line in output.splitlines() if line.startswith('V3 ')]
    check(len(rows) == 3, f'{branch}: missing or duplicate measurements')
    previous, size = -1, None
    for line, noisy in zip(rows, (False, True, False)):
        match = re.fullmatch(rf'V3 {branch} frame=(\d+) noisy={noisy} groups=\((\d+), (\d+)\) '
                             r'full=\((\d+), (\d+)\) dispatches=1 readbacks=1 denoise=(\d+) upscale=(\d+)', line)
        check(match, f'{branch}: invalid dispatch/readback or phase: {line}')
        frame, x, y, w, h, denoise, upscale = map(int, match.groups())
        check(frame > previous and min(x, y, w, h) > 0 and size in (None, (w, h)), f'{branch}: stale frame or resize')
        previous, size = frame, (w, h)
        half = not noisy and branch in ('RTGI', 'RTR', 'SSGI')
        check((x, y) == ((w // 2, h // 2) if half else size) and denoise == int(not noisy) and
              upscale == int(half), f'{branch}: unexpected resolution or filter count: {line}')


# Target format, bytes/pixel, encoded default outside the applicable set.
RGBA = 'R16G16B16A16_SFloat'
PACKED = 'B10G11R11_UFloatPack32'
FORMATS = {'D32_SFloat': 'f', 'R16G16_SFloat': 'ee', RGBA: 'eeee',
           'R32_SFloat': 'f', PACKED: 'I', 'R16_SFloat': 'e'}
GUIDES = [('D32_SFloat', None), ('R16G16_SFloat', None),
          (RGBA, struct.pack('<4e', .5, .5, .5, 1)), (RGBA, struct.pack('<4e', 0, 0, 0, 1)),
          (RGBA, bytes(8)), ('R32_SFloat', struct.pack('<I', 0x7f7fffff)),
          (None, None), ('R16_SFloat', bytes(2))]


def pixels(key, fmt, default, raw, mask, size):
    layout = struct.Struct('<' + FORMATS[fmt])
    check(len(raw) == size * layout.size and len(mask) == size, f'{key}: dump size')
    applicable = sentinel = 0
    for i, (flags, values) in enumerate(zip(mask, layout.iter_unpack(raw))):
        if flags not in (2, 3, 7) or (flags == 7 and key != 'C-RT-04'):
            raise ValueError(f'{key}[{i}]: invalid mask or missing write')
        if fmt == PACKED:
            finite = all(((values[0] >> shift) & 31) != 31 for shift in (6, 17, 27))
        else:
            finite = all(map(math.isfinite, values))
        if not finite:
            raise ValueError(f'{key}[{i}]: NaN/Inf')
        if flags & 1:
            if key in ('C-RT-05', 'C-RT-06'):
                check(values[3] == 1 and -65504 not in values, f'{key}[{i}]: invalid alpha or poison')
            elif key == 'C-RT-07':
                check(abs(math.hypot(*values[:3]) - 1) <= .001 and 0 <= values[3] <= 1,
                      f'{key}[{i}]: invalid surface normal/roughness')
            elif key == 'C-RT-08':
                check(0 < values[0] < 3.4028234663852886e38, f'{key}[{i}]: invalid hit distance')
            elif key == 'C-RT-03':
                check(0 <= values[0] <= 1, f'{key}[{i}]: invalid device depth')
            elif key == 'C-RT-04':
                check(values[0] <= 1, f'{key}[{i}]: unprocessed motion sentinel')
        applicable += flags & 1
        if flags == 7:
            sentinel += 1
        if not flags & 1 or flags == 7:
            expected = bytes(4) if flags == 7 else default
            if raw[i*layout.size:(i+1)*layout.size] != expected:
                raise ValueError(f'{key}[{i}]: default/sentinel mismatch')
    check(applicable and (default is None or applicable < size), f'{key}: unexercised coverage/default')
    check(key != 'C-RT-04' or sentinel, 'Missing forceNoMotion samples')
    return applicable


def v4a(run, hd):
    doc = index(run, 'V4a')
    for field, tokens in [('c3Reject', ('fake', 'c3')), ('g2Reject', ('coverage', 'producer', 'g2'))]:
        case = doc[field]
        require(hd, case)
        check(case.startswith(HD) and 'reject' in case.lower() and any(t in case.lower() for t in tokens), field)
    check(doc['c3Reject'] != doc['g2Reject'], 'Distinct rejection tests required')
    width, height, color = doc['width'], doc['height'], doc['colorFormat']
    check(all(type(n) is int and n > 0 for n in (width, height)) and color in (RGBA, PACKED), 'Invalid input')
    used = set()
    for number, (fmt, default) in enumerate(GUIDES, 3):
        key = f'C-RT-{number:02}'
        guide = doc['guides'][key]
        case, producer = guide['case'], guide['producer']
        require(hd, case)
        check(case.startswith(HD) and case not in (doc['c3Reject'], doc['g2Reject']) and
              any(t in case.lower() for t in ('g8', 'guidedump', 'guidecapture')) and
              isinstance(producer, str) and producer.strip() and producer.lower().strip() not in ('n/a', 'null', 'false', '0') and
              not any(t in producer.lower() for t in ('missing', 'none', 'mock', 'stub', 'dummy', 'unknown')),
              f'{key}: missing G8 producer/test')
        check(guide['format'] == (fmt or color), f'{key}: wrong format')
        raw, mask = ((run / guide[k]).resolve(strict=True) for k in ('raw', 'mask'))
        check(all(run in p.parents and p.is_file() for p in (raw, mask)) and raw not in used and raw != mask and
              all(not Path(guide[k]).is_absolute() for k in ('raw', 'mask')),
              f'{key}: invalid/reused dump')
        used.add(raw)
        count = pixels(key, fmt or color, default, raw.read_bytes(), mask.read_bytes(), width * height)
        print(key, producer, case, raw, mask, f'{count}/{count} covered')


CLASSIC = {'ClassicGuideCapture': ('Deferred', 'Sss'), 'ForwardGuideCapture': ('Forward', 'Sss'),
           'MixedUnlitRejected': ('Deferred', 'Sss'),
           'MovingCamera': ('Deferred', 'Sss'), 'JitterCamera': ('Deferred', 'Sss'),
           'JitterStatic': ('Deferred', 'Sss'),
           'MovingObjectWithoutSss': ('Deferred', None), 'RtSssGuideCapture': ('Deferred', 'RtSss')}
SLOTS = ('Depth', 'MotionVectors', 'Albedo', 'SpecularAlbedo', 'NormalRoughness',
         'SpecularHitDistance', 'ColorBeforeTransparency', 'SubsurfaceScattering')


def classic_folder(run, output, surface, sss):
    rows = [line for line in output.splitlines() if ': scheduled=' in line]
    check(len(rows) == 1, 'Missing or duplicate capture')
    path, schedule = rows[0].split(': scheduled=', 1)
    folder = Path(path).resolve()
    check(folder.parent == run and re.fullmatch(r'WPG_Classic_-?\d+_\d+_[a-f0-9]{32}', folder.name),
          'Capture outside selected run')
    producers = ['DepthMotion', surface, 'HitDistance', 'BeforeTransparency'] + ([sss] if sss else [])
    tags, sep, formats = schedule.partition(', depth=')
    check(sorted(tags.split(', ')) == sorted(producers) and sep and
          formats == 'D32_SFloat_S8_UInt, motion=R16G16_SFloat', 'Wrong producers or source format')
    return folder


def jitter_motion(output, frame, w, h, raw, flags, moving):
    warm = re.findall(r'^Warmup frame=(\d+) jitter=\(([^)]+)\)$', output, re.M)
    current = re.findall(r'^G8 frame=(\d+) jitter=\(([^)]+)\)$', output, re.M)
    stats = re.findall(r'^Jitter MV near=(\S+) far=(\S+) maxError=(\S+)$', output, re.M)
    check(len(warm) == len(current) == len(stats) == 1, 'Missing or duplicate jitter records')
    check(int(warm[0][0]) + 1 == int(current[0][0]) == frame, 'Stale jitter frame')
    a, b = map(float, warm[0][1].split(','))
    x, y, u, v = map(float, current[0][1].split(','))
    check(all(abs(n) <= .5 for n in (a, b, x, y)) and min(math.hypot(a, b), math.hypot(x, y)) > 0
          and math.hypot(x-a, y-b) > .2 and abs(x-u*w) < 1e-6 and abs(y-v*h) < 1e-6, 'Invalid jitter units or sequence')
    near, far, reported = map(float, stats[0])
    check(0 < near < far < math.inf and 0 <= reported < .0002, 'Invalid clipping planes or MV error')
    scale = max(.5, 2*near) / 16 if moving else 0
    worst = 0
    for (z,), (dx, dy), flag in zip(struct.iter_unpack('<f', raw['Depth']),
                                   struct.iter_unpack('<ee', raw['MotionVectors']), flags, strict=True):
        expected = 0 if flag == 7 else scale * (z/near + (1-z)/far)
        worst = max(worst, abs(dx-expected), abs(dy+expected/2))
    check(worst < .0002 and abs(worst-reported) < 1e-7, 'Jitter MV mismatch')
    return worst


def surface_gaps(depth, albedo, motion, mixed):
    gaps = 0
    for (z,), flag, mv in zip(struct.iter_unpack('<f', depth), albedo, motion, strict=True):
        if mixed and mv == 7:
            check(.4 < z < .6 and flag == 2, 'Occluded Deferred surface or missing Unlit depth')
            gaps += 1
        else:
            check((z > 0) == (flag == 3), 'Surface/depth mismatch')
    check(not mixed or gaps, 'Missing Unlit negative control')
    return gaps


def classic(run, hd):
    require(hd, HD + 'RRPreflightTests.C3FakeRejectsDiagnosticOnlyCoverage',
            HD + 'RRGuideTests.CoverageRejectsUnknownUnsupportedAndIncomplete')
    outputs = {c.get('fullname'): c.findtext('output', '') for c in
               ET.parse(run / 'HDRPRuntime-PlayMode.xml').iter('test-case')}
    seen = set()
    for fixture, (surface, sss) in CLASSIC.items():
        case = HD + 'RRGuideTests.G8' + fixture
        require(hd, case)
        output = outputs[case]
        folder = classic_folder(run, output, surface, sss)
        check(folder not in seen, 'Duplicate G8 capture')
        seen.add(folder)
        depth = list(folder.glob('*_Depth_R32_SFloat.raw'))
        check(len(depth) == 1, 'Expected one depth dump')
        size = depth[0].name.split('_')[0]
        check(re.fullmatch(r'[1-9]\d*x[1-9]\d*', size), 'Invalid dimensions')
        w, h = map(int, size.split('x'))
        files, raw, mask, counts = set(), {}, {}, {}
        for slot, (fmt, default) in zip(SLOTS if sss else SLOTS[:-1], GUIDES):
            fmt = fmt or PACKED
            stored = 'R32_SFloat' if slot == 'Depth' else fmt
            data = folder / f'{size}_{slot}_{stored}.raw'
            flags = folder / (('Albedo' if slot in SLOTS[2:5] else slot) + '.mask')
            check(all(p.resolve(strict=True).parent == folder for p in (data, flags)), 'Foreign capture file')
            files.update((data, flags))
            raw[slot], mask[slot] = data.read_bytes(), flags.read_bytes()
            counts[slot] = pixels(f'C-RT-{SLOTS.index(slot)+3:02}', fmt, default, raw[slot], mask[slot], w*h)
        check(files == set(folder.glob('*.raw')) | set(folder.glob('*.mask')), 'Unexpected guide or mask')
        mixed = fixture == 'MixedUnlitRejected'
        gaps = surface_gaps(raw['Depth'], mask['Albedo'], mask['MotionVectors'], mixed)
        if mixed:
            check('Mixed rejection: Unsupported RR renderable classes: Unlit' in output.splitlines(),
                  'Missing G2 Unlit rejection')
            print('Rejected Unlit pixels:', gaps)
        scattering = counts.get(SLOTS[-1], 0)
        nonzero = sum(v != 0 for (v,) in struct.iter_unpack('<e', raw.get(SLOTS[-1], b'')))
        check(not sss or nonzero, 'No SSS contribution')
        hits = counts['SpecularHitDistance']
        lines = output.splitlines()
        check(f'ForceNoMotion={mask["MotionVectors"].count(7)}, SSS stencil={scattering}, nonzero={nonzero}, omitted={not sss}' in lines
              and f'RTR hits={hits}, misses={w*h-hits}' in lines and
              f'{surface} applicable={counts["Albedo"]}, defaults={w*h-counts["Albedo"]}, depth mismatches={gaps}' in lines,
              'Capture counts disagree with XML')
        if fixture in ('JitterStatic', 'JitterCamera'):
            worst = jitter_motion(output, int(folder.name.split('_')[3]), w, h, raw, mask['MotionVectors'], fixture == 'JitterCamera')
            print(fixture, 'full-frame MV maxError', worst)
        if fixture in ('MovingObjectWithoutSss', 'MovingCamera', 'JitterCamera'):
            source = 'Object' if fixture == 'MovingObjectWithoutSss' else 'Camera'
            match = re.search(rf'{source} MV 8x8 expected=\(([^,]+),([^)]+)\) maxError=(\S+)', output)
            check(match and min(w, h) >= 8, 'Missing motion reference')
            dx, dy, reported = map(float, match.groups())
            check(abs(dx) > .05 and abs(dy) > .02 and 0 <= reported < .0002, 'Invalid motion reference')
            error = 0
            for y in range(h//2-4, h//2+4):
                for x in range(w//2-4, w//2+4):
                    check(mask['MotionVectors'][y*w+x] == 3, 'Unexpected sentinel on motion target')
                    a, b = struct.unpack_from('<ee', raw['MotionVectors'], 4*(y*w+x))
                    error = max(error, abs(a-dx), abs(b-dy))
            check(error < .0002 and abs(error-reported) < 1e-7, f'{source} MV error')
        print(fixture, folder.name, size, counts)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('run', type=Path)
    parser.add_argument('--sr-run', type=Path)
    gates = {'V2': lambda r, hd: v2(r, args.sr_run or r, hd), 'V3': v3, 'V4a': v4a, 'ClassicGuides': classic,
             'SRFallback': lambda r, hd: sr_fallback(args.sr_run or r)}
    parser.add_argument('--gate', choices=[*gates, 'all'], default='all')
    args = parser.parse_args()
    run = args.run.resolve()
    failed = False
    for gate in gates:
        if args.gate not in ('all', gate):
            continue
        try:
            hd = suite(run, 'HDRPRuntime')
            gates[gate](run, hd)
            print(f'PASS {gate} evidence only; not V4b/G8 or authorization to evaluate')
        except (OSError, ValueError, KeyError, TypeError, ET.ParseError) as error:
            failed = True
            print(f'BLOCKED {gate}: {error}', file=sys.stderr)
    return int(failed)


if __name__ == '__main__':
    sys.exit(main())
