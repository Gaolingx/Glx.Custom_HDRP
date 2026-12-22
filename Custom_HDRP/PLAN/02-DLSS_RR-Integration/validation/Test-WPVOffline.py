"""In-memory regression cases for the offline reviewer. No evidence is written."""
import runpy
import struct
import unittest
from pathlib import Path
from unittest.mock import patch
from xml.etree import ElementTree as ET

review = runpy.run_path(str(Path(__file__).with_name('Test-WPVEvidence.py')))
run = Path(__file__).resolve().parent


class OfflineTests(unittest.TestCase):
    def test_false_green(self):
        for leaf in ('', '<test-case result="Skipped" fullname="Example"/>',
                     '<test-case result="Passed"/>'):
            xml = ET.fromstring(f'''<test-run result="Passed" total="1" passed="1" failed="0"
                skipped="0" inconclusive="0"><test-suite type="Assembly" result="Passed"
                name="Unity.RenderPipelines.HighDefinition.Runtime.Tests.dll">{leaf}</test-suite></test-run>''')
            with patch.object(ET, 'parse', return_value=ET.ElementTree(xml)), self.assertRaises(ValueError):
                review['suite'](run, 'HDRPRuntime')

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
            sample = {7: struct.pack('<4e', 0, 0, 1, .5), 8: struct.pack('<f', 1)}.get(number, bytes(stride))
            files[key] = sample + (default or bytes(stride))
            files[key+'.mask'] = bytes([7 if number == 4 else 3, 0 if default else 3])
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
                              ('C-RT-05.mask', bytes([1, 0])), ('C-RT-07', bytes(16)),
                              ('C-RT-08', struct.pack('<II', 0, 0x7f7fffff)), ('C-RT-08', bytes(8)),
                              ('C-RT-03', struct.pack('<ff', 2, 0)), ('C-RT-10', b'')]:
                with patch.dict(files, {name: bad}), self.assertRaises(ValueError):
                    gate(run, cases)


if __name__ == '__main__':
    unittest.main()
