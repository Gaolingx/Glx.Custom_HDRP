"""In-memory regression cases for the offline reviewer. No evidence is written."""
import json
import runpy
import struct
import unittest
from pathlib import Path
from unittest.mock import patch
from xml.etree import ElementTree as ET

review = runpy.run_path(str(Path(__file__).with_name('Test-WPVEvidence.py')))


class BranchEvidenceTests(unittest.TestCase):
    def test_measured_sequence(self):
        rows = ['V3 RTR frame=1 noisy=False groups=(40, 30) full=(80, 60) dispatches=1 readbacks=1 denoise=1 upscale=1',
                'V3 RTR frame=2 noisy=True groups=(80, 60) full=(80, 60) dispatches=1 readbacks=1 denoise=0 upscale=0',
                'V3 RTR frame=3 noisy=False groups=(40, 30) full=(80, 60) dispatches=1 readbacks=1 denoise=1 upscale=1']
        output = '\n'.join(rows)
        verify = review['measured_branch']
        verify('RTR', output)
        for invalid in ('', '\n'.join(rows[:2]), output.replace('frame=3', 'frame=2'),
                        output.replace('readbacks=1', 'readbacks=0'), output.replace('denoise=0', 'denoise=1'),
                        output.replace('groups=(80, 60)', 'groups=(40, 30)'), output.replace('upscale=1', 'upscale=0')):
            with self.assertRaises(ValueError):
                verify('RTR', invalid)

    def test_sr_switch(self):
        verify = review['switch_sequence']
        modes = ['SuperResolution', 'RayReconstruction', 'RayReconstruction', 'Off', 'SuperResolution']
        output = '\n'.join(f'W2Switch frame={i} request={m} SR={m == "SuperResolution"} RR=False attempts=0'
                           for i, m in enumerate(modes))
        verify(output)
        for bad in (output.splitlines()[0], output.replace('frame=2', 'frame=1'), output.replace('Off', 'RayReconstruction'),
                    output.replace('SR=False', 'SR=True'), output.replace('RR=False', 'RR=True'), output.replace('attempts=0', 'attempts=1')):
            with self.assertRaises(ValueError):
                verify(bad)

    def test_sr_asset_gate(self):
        verify = review['sr_asset_gate']
        phases = [('legacy-off', 'Off'), ('legacy-requested', 'RayReconstruction'),
                  ('opted-in-off', 'Off'), ('backend-missing', 'RayReconstruction'),
                  ('restored-legacy', 'RayReconstruction')]
        rows = [f'AssetGate phase={phase} request={mode} SR=True RR=False initialization=0 submissions=0'
                for phase, mode in phases]
        output = '\n'.join(rows)
        verify(output)
        for bad in ('\n'.join(rows[:-1]), output.replace('SR=True', 'SR=False', 1),
                    output.replace('RR=False', 'RR=True', 1), output.replace('initialization=0', 'initialization=1', 1),
                    output.replace('submissions=0', 'submissions=1', 1)):
            with self.assertRaises(ValueError):
                verify(bad)

    def test_area_diagnostic(self):
        verify = review['area_filter']
        on = 'Area filter=True historyWrites=1 resolves=0 invalidRG=False'
        off = 'Area filter=False historyWrites=0 resolves=1 invalidRG=False'
        output = '\n'.join((on, off, on))
        verify(output)
        for bad in (on, output.replace('Writes=0', 'Writes=1'), output.replace('resolves=1', 'resolves=0'),
                    output.replace('invalidRG=False', 'invalidRG=True')):
            with self.assertRaises(ValueError):
                verify(bad)


run = Path(__file__).resolve().parent


class ContentTextureTests(unittest.TestCase):
    def test_serialized_null_is_not_a_missing_asset(self):
        checker = runpy.run_path(str(run / 'Measure-ContentTextures.py'))
        source = b'''%YAML 1.1
--- !u!21 &2100000
Material:
  m_SavedProperties:
    m_TexEnvs:
    - _HeightMap:
        m_Texture: {fileID: 0}
    - _DetailMap:
        m_Texture: {fileID: 2800000, guid: 0123456789abcdef0123456789abcdef, type: 3}
    m_Floats: []
'''
        empty = {'name': '_HeightMap', 'importedStatus': 'null-reference'}
        missing = dict(name='_DetailMap', importedStatus='null-reference', shaderTextureProperty=True,
                       effectiveTextureBound=False, effectiveAssetPath='')
        bindings = [empty, missing]
        slot = dict(materialPath='Assets/Example.mat', materialLocalFileId='2100000', shaderGuid=checker['LIT'],
                    enabledKeywords=[], textureBindingsStatus='imported-saved-properties', textureBindings=bindings)
        inventory = dict(schemaVersion=3, evidenceStatus='static-evidence-candidate-only',
                         certificationStatus='independent-owner-certification-required',
                         dynamicKeysStatus='not-inventoried-unknown',
                         scenes=[{'components': [{'materialSlots': [slot]}]}])

        def measure():
            return checker['measure'](run, json.dumps(inventory).encode())

        with patch.object(Path, 'read_bytes', return_value=source):
            result = measure()
            self.assertEqual({'serializedEmpty': 1, 'unresolved': 1}, result['counts'])
            row, = result['unresolved'][0]['references']
            self.assertEqual('_DetailMap', row['property'])
            self.assertEqual({'name': '_DETAIL_MAP', 'enabledInImportedMaterial': False}, row['keywordHint'])
            missing.update(importedStatus='resolved', assetLocalFileId='7', assetPath='Assets/Wrong.tif', assetGuid='')
            with self.assertRaisesRegex(ValueError, 'identity disagrees with source'):
                measure()
            bindings.pop()
            with self.assertRaisesRegex(ValueError, 'entries differ from source'):
                measure()


class OfflineTests(unittest.TestCase):
    def test_false_green(self):
        for leaf in ('', '<test-case result="Skipped" fullname="Example"/>',
                     '<test-case result="Passed"/>'):
            xml = ET.fromstring(f'''<test-run result="Passed" total="1" passed="1" failed="0"
                skipped="0" inconclusive="0"><test-suite type="Assembly" result="Passed"
                name="Unity.RenderPipelines.HighDefinition.Runtime.Tests.dll">{leaf}</test-suite></test-run>''')
            with patch.object(ET, 'parse', return_value=ET.ElementTree(xml)), self.assertRaises(ValueError):
                review['suite'](run, 'HDRPRuntime')

    def test_only_named_external_cases_may_be_skipped(self):
        stack = review['HD'] + 'RRGuideTests.G8StackLitPositive'
        text = f'''<test-run result="Passed" total="2" passed="1" failed="0" skipped="1" inconclusive="0">
            <test-suite type="Assembly" result="Passed" name="Unity.RenderPipelines.HighDefinition.Runtime.Tests.dll">
            <test-case result="Passed" fullname="Existing"/>
            <test-case result="Skipped" label="Explicit" runstate="Explicit" fullname="{stack}"/>
            </test-suite></test-run>'''
        with patch.object(ET, 'parse', return_value=ET.ElementTree(ET.fromstring(text))), patch('builtins.print'):
            self.assertEqual({'Existing'}, review['suite'](run, 'HDRPRuntime'))
        for bad in (text.replace(stack, 'Unrelated'), text.replace('label="Explicit"', 'label="Ignored"'),
                    text.replace('result="Skipped"', 'result="Failed"')):
            with patch.object(ET, 'parse', return_value=ET.ElementTree(ET.fromstring(bad))), self.assertRaises(ValueError):
                review['suite'](run, 'HDRPRuntime')

    def test_jitter_motion(self):
        output = ('Warmup frame=1 jitter=(-0.25,0.1666667)\nG8 frame=2 jitter=(0.25,-0.375,0.125,-0.375)\n'
                  'Jitter MV near=1 far=2 maxError=0')
        raw = {'Depth': struct.pack('<ff', 1, 0), 'MotionVectors': struct.pack('<4e', .125, -.0625, .0625, -.03125)}
        verify = review['jitter_motion']
        self.assertEqual(0, verify(output, 2, 2, 1, raw, bytes([3, 3]), True))
        for bad in ('frame=1', '0.125', 'Warmup', 'maxError=0'):
            with self.assertRaises(ValueError):
                verify(output.replace(bad, '0'), 2, 2, 1, raw, bytes([3, 3]), True)
        with self.assertRaises(ValueError):
            verify(output, 2, 2, 1, raw, bytes([3, 3]), False)

    def test_mixed_visibility(self):
        gaps = review['surface_gaps']
        depth = struct.pack('<fff', .5, .1, 0)
        self.assertEqual(1, gaps(depth, [2, 3, 2], [7, 3, 3], True))
        self.assertEqual(0, gaps(depth, [3, 3, 2], [7, 3, 3], False))
        for flags, mv, mixed in [([3, 3, 2], [7, 3, 3], True), ([2, 2, 2], [7, 3, 3], True),
                                 ([3, 3, 2], [3, 3, 3], True), ([3, 3, 2], [3, 3, 7], True),
                                 ([2, 3, 2], [7, 3, 3], False)]:
            with self.assertRaises(ValueError):
                gaps(depth, flags, mv, mixed)

    def test_capture_binding(self):
        folder = run.resolve() / ('WPG_Classic_1_2_' + 'a'*32)
        row = (f'{folder}: scheduled=DepthMotion, Deferred, HitDistance, BeforeTransparency, RtSss, '
               'depth=D32_SFloat_S8_UInt, motion=R16G16_SFloat')
        bind = review['classic_folder']
        self.assertEqual(folder, bind(folder.parent, row, 'Deferred', 'RtSss'))
        for bad in (row + '\n' + row, row.replace('RtSss', 'Sss'), row.replace(', RtSss', ''),
                    row.replace('Deferred', 'Forward'), row.replace('WPG_', 'other/WPG_')):
            with self.assertRaises(ValueError):
                bind(folder.parent, bad, 'Deferred', 'RtSss')
        with self.assertRaises(ValueError):
            bind(folder.parent, row, 'Deferred', None)

    def test_guide_gate(self):
        hd = review['HD']
        case = hd + 'G8.GuideDump'
        doc = dict(width=2, height=1, colorFormat=review['RGBA'], c3Reject=hd + 'C3.FakeReject',
                   g2Reject=hd + 'G2.RejectMissingProducer', guides={})
        cases = {case, doc['c3Reject'], doc['g2Reject']}
        files = {}
        for number, (fmt, default) in enumerate(review['GUIDES'], 3):
            key = f'C-RT-{number:02}'
            fmt = fmt or doc['colorFormat']
            stride = struct.calcsize('<' + review['FORMATS'][fmt])
            doc['guides'][key] = dict(case=case, producer='CapturePass', format=fmt, raw=key, mask=key+'.mask')
            black = struct.pack('<4e', 0, 0, 0, 1)
            sample = {5: black, 6: black, 7: struct.pack('<4e', 0, 0, 1, .5),
                      8: struct.pack('<f', 1)}.get(number, bytes(stride))
            files[key] = sample + (default or bytes(stride))
            files[key+'.mask'] = bytes([7 if number == 4 else 3, 2 if default else 3])
        gate = review['v4a']
        with patch.dict(gate.__globals__, index=lambda *_: doc), patch.object(Path, 'resolve', lambda p, **kw: p), \
             patch.object(Path, 'is_file', return_value=True), patch.object(Path, 'read_bytes', lambda p: files[p.name]), \
             patch('builtins.print'):
            gate(run, cases)
            for missing in cases:
                with self.assertRaises(ValueError):
                    gate(run, cases - {missing})
            for producer in ('', 'MissingProducer', 'Mock', None):
                with patch.dict(doc['guides']['C-RT-08'], producer=producer), self.assertRaises(ValueError):
                    gate(run, cases)
            for name, bad in [('C-RT-03', struct.pack('<ff', float('nan'), 0)),
                              ('C-RT-04.mask', bytes([3, 3])), ('C-RT-04', struct.pack('<4e', 2, 0, 0, 0)),
                              ('C-RT-05.mask', bytes([1, 2])), ('C-RT-05.mask', bytes([3, 0])),
                              ('C-RT-05', bytes(8) + files['C-RT-05'][8:]),
                              ('C-RT-06', struct.pack('<4e', -65504, 0, 0, 1) + black),
                              ('C-RT-07', struct.pack('<4e', 0, 0, .5, .5) + bytes(8)),
                              ('C-RT-08', struct.pack('<II', 0, 0x7f7fffff)), ('C-RT-08', bytes(8)),
                              ('C-RT-03', struct.pack('<ff', 2, 0)), ('C-RT-10', b'')]:
                with patch.dict(files, {name: bad}), self.assertRaises(ValueError):
                    gate(run, cases)


if __name__ == '__main__':
    unittest.main()
