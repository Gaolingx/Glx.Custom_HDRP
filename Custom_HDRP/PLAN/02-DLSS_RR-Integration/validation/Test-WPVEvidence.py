"""Offline W2a evidence review (Python 3.10+). Point at ONE Run-* directory.
Only SR may use a separate, explicitly selected run. No recursive/latest lookup.

V3.json: object keyed by RTAO, RTGI, RTR, RTSSS, Shadow, SSGI. Each record:
{case: HDRP NUnit fullname, fullResolution: true, denoiseCalls: 0,
 upscaleCalls: 0, offRestored: true}. Use measured hooks, not source checks.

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
    for key, expected in dict(total=len(cases), passed=len(cases), failed=0,
                              skipped=0, inconclusive=0).items():
        check(root.get(key) == str(expected), f'{path}: inconsistent {key}')
    for item in [root, *root.iter('test-suite'), *cases]:
        check(item.get('result') == 'Passed', f'{path}: not passed: {item.get("name")}')
    # Canonical B1 archives retain XML only. If runner metadata exists, it must agree.
    counts = prefix.with_suffix('.counts.json')
    if counts.exists():
        meta = json.loads(counts.read_text('utf-16' if counts.read_bytes().startswith(b'\xff\xfe') else 'utf-8-sig'))
        check(meta['suite'] == name and meta['exitCode'] == 0 and
              all(meta[k] == int(root.get(k)) for k in ('total', 'passed', 'failed', 'skipped')),
              f'{counts}: runner mismatch')
    print(f'{path}: {len(cases)} passed')
    return names


def require(names, *required):
    missing = set(required) - names
    check(not missing, 'Missing cases: ' + ', '.join(sorted(missing)))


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
    branches = index(run, 'V3')
    for branch in ('RTAO', 'RTGI', 'RTR', 'RTSSS', 'Shadow', 'SSGI'):
        entry = branches[branch]
        case = entry['case']
        require(hd, case)
        check(case.startswith(WPB) and 'RRCallsiteTests.' not in case and branch.lower() in case.lower(),
              f'{branch}: missing branch-specific hook test')
        check(entry['fullResolution'] is True and entry['offRestored'] is True and
              all(type(entry[k]) is int and entry[k] == 0 for k in ('denoiseCalls', 'upscaleCalls')),
              f'{branch}: bypass/off restoration')
        print(branch, case)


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
        if flags not in (0, 2, 3, 7) or (flags == 7 and key != 'C-RT-04'):
            raise ValueError(f'{key}[{i}]: invalid mask or missing write')
        if fmt == PACKED:
            finite = all(((values[0] >> shift) & 31) != 31 for shift in (6, 17, 27))
        else:
            finite = all(map(math.isfinite, values))
        if not finite:
            raise ValueError(f'{key}[{i}]: NaN/Inf')
        if flags & 1:
            if key == 'C-RT-07':
                check(any(values[:3]) and 0 <= values[3] <= 1, f'{key}[{i}]: invalid surface normal/roughness')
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


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('run', type=Path)
    parser.add_argument('--sr-run', type=Path)
    parser.add_argument('--gate', choices=['V2', 'V3', 'V4a', 'all'], default='all')
    args = parser.parse_args()
    run = args.run.resolve()
    failed = False
    for gate in ('V2', 'V3', 'V4a'):
        if args.gate not in ('all', gate):
            continue
        try:
            hd = suite(run, 'HDRPRuntime')
            if gate == 'V2':
                v2(run, args.sr_run or run, hd)
            elif gate == 'V3':
                v3(run, hd)
            else:
                v4a(run, hd)
            print(f'PASS {gate} evidence only; not V4b/G8 or authorization to evaluate')
        except (OSError, ValueError, KeyError, TypeError, ET.ParseError) as error:
            failed = True
            print(f'BLOCKED {gate}: {error}', file=sys.stderr)
    return int(failed)


if __name__ == '__main__':
    sys.exit(main())
