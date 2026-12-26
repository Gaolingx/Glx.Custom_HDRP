import hashlib
import io
import json
import runpy
import struct
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from xml.etree import ElementTree as ET


tool = runpy.run_path(str(Path(__file__).with_name('Audit-RRRunBudget.py')))
audit, BudgetError = tool['audit'], tool['BudgetError']


class RigidInputTests(unittest.TestCase):
    def test_phase_is_the_rr_32_sample_cycle(self):
        phase = tool['rigid_raster_offset']
        for ordinal, expected in ((31, (0, -1 / 6)), (32, (.25, 1 / 6)), (33, (-.25, -7 / 18))):
            for actual, reference in zip(phase(ordinal), expected):
                self.assertAlmostEqual(actual, reference)
            self.assertEqual(phase(ordinal), phase(ordinal + 32))

    def test_full_rigid_rehearsal_rejects_missing_warmup_or_tail_sample(self):
        for missing in (0, 149):
            with self.subTest(missing=missing):
                captures = [(None, {'lane': lane, 'capture': {'ordinal': ordinal, 'sha256': str(ordinal)}})
                            for lane in ('Classic', 'Noisy', 'RR') for ordinal in range(150) if ordinal != missing]
                with self.assertRaisesRegex(BudgetError, 'replay ordinals must be 0–149'):
                    tool['audit_motion'](captures, Path('.'), rigid=True, full_rigid=True)

    def test_shared_execution_diagnostic_cannot_count_as_a_formal_session(self):
        stage = 'editor-before-evaluate'
        rows = [dict(event='begin', session='proof', stage=stage, dryRun=True),
                dict(event='cameraFrame', session='proof', frame=1, unityFrame=1, lane='RR'),
                dict(event='end', session='proof', cameraFrames=1, nativeEvaluateCalls=0)]
        self.assertEqual(audit(rows, stage, True)['nativeEvaluateCalls'], 0)
        with self.assertRaisesRegex(BudgetError, 'requires zero evaluate'):
            audit(rows, stage, False)
        with self.assertRaisesRegex(BudgetError, 'missing or mismatched session start'):
            audit(rows, 'r5b', False)
        rows.insert(-1, dict(event='evaluateCall', session='proof', frame=1, ticket=1))
        with self.assertRaisesRegex(BudgetError, 'real evaluate recorded'):
            audit(rows, stage, True)

    def test_full_rigid_rehearsal_is_not_a_live_stage(self):
        with self.assertRaisesRegex(BudgetError, 'requires zero evaluate'):
            audit([], 'editor-rigid-rehearsal', False, capture_root=Path('.'))

    def test_fresh_receipt_rejects_history_and_missing_effect(self):
        branches = ET.Element('branches')
        for name in ('RTR', 'RTAO', 'SSGI', 'RTGI', 'RTSSS', 'Shadow', 'PunctualShadow', 'AreaShadow'):
            ET.SubElement(branches, name, denoiseCalls='0', upscaleCalls='0', temporalDispatches='0', historyCopyDispatches='0')
        branches.find('RTR').attrib.update(dict(dispatches='1', rtrAdjustWeightDispatches='1', rtrTemporalDispatches='0',
                                               rtrHistoryCopyDispatches='0', rtrUpscaleDispatches='0'))
        branches.find('SSGI').attrib.update(dict(indirectDiffuseRoute='Off', predictedIndirectDiffuseRoute='Off', antialiasing='None'))
        branches.find('AreaShadow').set('areaHistoryWrites', '0')
        valid = tool['fresh_branch_receipt']
        self.assertTrue(valid(branches))
        for name, key, bad in (('RTR', 'denoiseCalls', '1'), ('RTR', 'rtrHistoryCopyDispatches', '1'),
                                ('SSGI', 'predictedIndirectDiffuseRoute', 'ScreenSpace'), ('AreaShadow', 'areaHistoryWrites', '1')):
            entry = branches.find(name)
            old = entry.get(key)
            entry.set(key, bad)
            self.assertFalse(valid(branches))
            entry.set(key, old)
        branches.remove(branches.find('RTGI'))
        self.assertFalse(valid(branches))


def ledger(stage='b2', frames=3, calls=1, dry_run=False):
    yield dict(event='begin', session='test', stage=stage, dryRun=dry_run)
    for frame in range(1, frames + 1):
        lane = 'RR' if frame <= calls else ('Classic' if frame % 2 else 'Noisy')
        yield dict(event='cameraFrame', session='test', frame=frame, unityFrame=frame + 9, lane=lane)
        if frame <= calls:
            yield dict(event='evaluateCall', session='test', frame=frame, ticket=frame + 100, sdkResult=-1)
    yield dict(event='end', session='test', cameraFrames=frames, nativeEvaluateCalls=calls)


class BudgetTests(unittest.TestCase):
    def test_exact_caps_include_failed_sdk_calls(self):
        for stage, frames, calls in [('r5b', 128, 16), ('b2', 2100, 700)]:
            with self.subTest(stage=stage):
                result = audit(ledger(stage, frames, calls), stage, False)
                self.assertEqual((result['cameraFrames'], result['nativeEvaluateCalls']), (frames, calls))

    def test_over_caps(self):
        for stage, frames, calls in [('r5b', 128, 16), ('b2', 2100, 700)]:
            with self.subTest(stage=stage):
                with self.assertRaisesRegex(BudgetError, 'frame ceiling'):
                    audit(ledger(stage, frames + 1, calls), stage, False)
                with self.assertRaisesRegex(BudgetError, 'evaluate ceiling'):
                    audit(ledger(stage, frames, calls + 1), stage, False)

    def test_dry_run_never_certifies_an_evaluate(self):
        result = audit(ledger(calls=0, dry_run=True), 'b2', True)
        self.assertEqual(result['nativeEvaluateCalls'], 0)
        with self.assertRaisesRegex(BudgetError, 'zero-evaluate'):
            audit(ledger(dry_run=True), 'b2', True)
        with self.assertRaisesRegex(BudgetError, 'no real evaluate'):
            audit(ledger(calls=0), 'b2', False)

    def test_editor_control_budget_is_diagnostic_only(self):
        stage = 'editor-control'
        rows = list(ledger(stage, frames=96, calls=0, dry_run=True))
        rows[1]['unityFrame'] = 0
        self.assertEqual(audit(rows, stage, True)['cameraFrames'], 96)
        with self.assertRaisesRegex(BudgetError, 'frame ceiling'):
            audit(ledger(stage, frames=97, calls=0, dry_run=True), stage, True)
        with self.assertRaisesRegex(BudgetError, 'zero-evaluate'):
            audit(rows, stage, False)
        with self.assertRaisesRegex(BudgetError, 'mismatched session start'):
            audit(rows, 'b2', True)
        rows[1]['lane'] = 'RR'
        with self.assertRaisesRegex(BudgetError, 'invalid lane'):
            audit(rows, stage, True)

    def test_split_or_reused_session_rejected(self):
        rows = list(ledger())
        with self.assertRaisesRegex(BudgetError, 'cannot be reused or split'):
            audit(rows + rows, 'b2', False)
        rows[-1]['session'] = 'another'
        with self.assertRaisesRegex(BudgetError, 'different session'):
            audit(rows, 'b2', False)

    def test_no_cross_lane_reuse_and_no_missing_camera_frame(self):
        rows = list(ledger())
        rows[3]['unityFrame'] = rows[1]['unityFrame']
        with self.assertRaisesRegex(BudgetError, 'shared by different lanes'):
            audit(rows, 'b2', False)
        rows = list(ledger())
        del rows[3]
        with self.assertRaisesRegex(BudgetError, 'ordinal'):
            audit(rows, 'b2', False)

    def test_rejects_two_live_rr_admissions_on_one_unity_frame(self):
        for stage in ('r5b', 'b2'):
            with self.subTest(stage=stage):
                rows = list(ledger(stage, calls=2))
                rows[3]['unityFrame'] = rows[1]['unityFrame']
                with self.assertRaisesRegex(BudgetError, 'reused by live RR admissions'):
                    audit(rows, stage, False)

    def test_evaluate_requires_own_rr_ticket_and_frame(self):
        rows = list(ledger(calls=2))
        rows[4]['ticket'] = rows[2]['ticket']
        with self.assertRaisesRegex(BudgetError, 'distinct RR frame and ticket'):
            audit(rows, 'b2', False)
        rows = list(ledger())
        rows[1]['lane'] = 'Classic'
        with self.assertRaisesRegex(BudgetError, 'distinct RR frame and ticket'):
            audit(rows, 'b2', False)

    def test_incomplete_log_and_native_counter_mismatch_rejected(self):
        rows = list(ledger())
        with self.assertRaisesRegex(BudgetError, 'missing session end'):
            audit(rows[:-1], 'b2', False)
        rows[-1]['nativeEvaluateCalls'] += 1
        with self.assertRaisesRegex(BudgetError, 'counters'):
            audit(rows, 'b2', False)


class CaptureTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.rows = [dict(event='begin', session='test', stage='b2', dryRun=True)]
        frame = 0
        for lane in ('Noisy', 'Classic', 'RR'):
            folder = self.root / 'static' / lane.lower()
            folder.mkdir(parents=True)
            for ordinal in (None, 30, 31):
                frame += 1
                row = dict(event='cameraFrame', session='test', frame=frame, unityFrame=frame + 10, lane=lane)
                if ordinal is not None:
                    raw = bytes([frame, 32, 64, 255]) * 4
                    (folder / f'{ordinal:03d}-LDR.raw').write_bytes(raw)
                    row['capture'] = dict(segment='static', ordinal=ordinal, size=[2, 2], roi=[0, 0, 2, 2],
                                          exposure=0.5, sha256=hashlib.sha256(raw).hexdigest())
                self.rows.append(row)
        self.rows.append(dict(event='end', session='test', cameraFrames=frame, nativeEvaluateCalls=0))

    def check(self, dry_run=True):
        return audit(self.rows, 'b2', dry_run, capture_root=self.root)

    def test_cli_dry_run_binds_three_lanes_and_counts_warmup_separately(self):
        ledger_path = self.root / 'run.jsonl'
        ledger_path.write_text(''.join(json.dumps(row) + '\n' for row in self.rows), encoding='utf-8')
        output = io.StringIO()
        with redirect_stdout(output):
            self.assertEqual(tool['main'](['b2', str(ledger_path), '--dry-run', '--capture-root', str(self.root)]), 0)
        result = json.loads(output.getvalue())
        self.assertEqual((result['cameraFrames'], result['nativeEvaluateCalls']), (9, 0))
        self.assertEqual(result['captureSegments'], {'static': dict(firstOrdinal=30, samplesPerLane=2,
                                                                  size=[2, 2], roi=[0, 0, 2, 2], exposure=0.5)})

    def test_editor_scenario_binds_post_render_readbacks_and_keeps_zero_call_budget(self):
        self.rows[0]['stage'] = 'editor-scenario'
        events = []
        for row in self.rows:
            if row.get('frame') == 7:
                continue
            if row.get('frame', 0) > 7:
                row['frame'] -= 1
            item = row.pop('capture', None)
            events.append(row)
            if item is not None:
                item.update(inputSize=item['size'], pose=[0, 1, 2, 0, 0, 0, 1], exposureSource='HDRP-bound-texture')
                events.append(dict(row, event='capture', capture=item))
        events[-1]['cameraFrames'] -= 1
        def check():
            return audit(events, 'editor-scenario', True, capture_root=self.root)
        self.assertEqual(check()['nativeEvaluateCalls'], 0)
        captures = [row for row in events if row['event'] == 'capture']
        captures[-1]['unityFrame'] -= 1
        with self.assertRaisesRegex(BudgetError, 'distinct current cameraFrame'):
            check()
        captures[-1]['unityFrame'] += 1
        captures[-1]['capture']['pose'][0] = 3
        with self.assertRaisesRegex(BudgetError, 'pose or exposure differ'):
            check()

    def test_rigid_diagnostic_cannot_certify_an_ordinary_three_lane_capture(self):
        stage = 'editor-rigid-scenario'
        self.rows[0]['stage'] = stage
        for row in self.rows:
            if 'capture' in row:
                item = row['capture']
                item.update(inputSize=item['size'], pose=[0, 1, 2, 0, 0, 0, 1], exposureSource='HDRP-bound-texture')
        with self.assertRaisesRegex(BudgetError, 'must not mix capture segments'):
            audit(self.rows, stage, True, capture_root=self.root)
        with self.assertRaisesRegex(BudgetError, 'requires zero evaluate'):
            audit(self.rows, stage, False, capture_root=self.root)

    def test_rejects_matched_filenames_attached_to_wrong_lane_event(self):
        self.rows[5]['capture'], self.rows[8]['capture'] = self.rows[8]['capture'], self.rows[5]['capture']
        with self.assertRaisesRegex(BudgetError, 'SHA-256 mismatch'):
            self.check()

    def test_rejects_unbudgeted_capture_and_reversed_sample_ordinals(self):
        first, second = self.rows[8], self.rows[9]
        capture = second.pop('capture')
        with self.assertRaisesRegex(BudgetError, 'differ across lanes'):
            self.check()
        second['capture'], first['capture'] = first['capture'], capture
        with self.assertRaisesRegex(BudgetError, 'consecutive in render order'):
            self.check()
        second['capture'], first['capture'] = first['capture'], second['capture']
        (self.root / 'static' / 'rr' / '032-LDR.raw').write_bytes(b'')
        with self.assertRaisesRegex(BudgetError, 'unledgered capture raw'):
            self.check()

    def test_rejects_mismatched_exposure_and_roi(self):
        capture = self.rows[8]['capture']
        for field, value in [('size', [4, 1]), ('roi', [0, 0, 1, 2]), ('exposure', 0.5001)]:
            with self.subTest(field=field):
                original = capture[field]
                capture[field] = value
                if field == 'size':
                    capture['roi'] = [0, 0, 4, 1]
                with self.assertRaisesRegex(BudgetError, 'differ across lanes'):
                    self.check()
                capture[field] = original
                capture['roi'] = [0, 0, 2, 2]
        for value in (0, float('inf'), float('nan'), True):
            with self.subTest(exposure=value):
                capture['exposure'] = value
                with self.assertRaisesRegex(BudgetError, 'finite positive'):
                    self.check()

    def test_live_capture_cannot_use_budget_only_evaluate_events_as_evidence(self):
        self.rows[0]['dryRun'] = False
        self.rows[-1]['nativeEvaluateCalls'] = 2
        for frame, result in ((8, 0), (9, 27)):
            self.rows.insert(-1, dict(event='evaluateCall', session='test', frame=frame, ticket=frame + 10, sdkResult=result))
        self.assertEqual(audit(self.rows, 'b2', False)['nativeEvaluateCalls'], 2)
        with self.assertRaisesRegex(BudgetError, 'live B2 capture audit requires --execution-root'):
            self.check(False)
        self.rows[0]['dryRun'] = True
        with self.assertRaisesRegex(BudgetError, 'zero-evaluate'):
            self.check()


class MotionTests(unittest.TestCase):
    def test_motion_requires_fenced_tickets_trajectory_and_actual_uber(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            captures = root / 'captures'
            receipt = ET.Element('editor-resource-allocation', result='Completed', evaluate='0')
            ET.SubElement(receipt, 'registration', deviceGeneration='1', resourceGeneration='2', viewportId='3',
                          ticket='1', target='10', completed='11')
            rows = [dict(event='begin', session='test', stage='editor-scenario', dryRun=True)]
            fallback = struct.pack('<8e', .25, .5, 1, 1, 2, 3, 4, 1)
            segment = tool['MOTION_SEGMENT']
            frame = 0
            for lane in ('Classic', 'Noisy', 'RR'):
                branches = ET.Element('samples')
                for i, ordinal in enumerate(range(32, 42)):
                    frame += 1
                    event = dict(event='cameraFrame', session='test', frame=frame, unityFrame=frame + 10, lane=lane)
                    rows.append(event)
                    raw = captures / segment / lane.lower() / f'{ordinal:03d}-LDR.raw'
                    raw.parent.mkdir(parents=True, exist_ok=True)
                    rgba = bytes([i]) * 8
                    raw.write_bytes(rgba)
                    capture = dict(segment=segment, ordinal=ordinal, inputSize=[2, 1], size=[2, 1], roi=[0, 0, 2, 1],
                                   exposure=.5, pose=[.42 * i / 120, 0, 0, 0, 0, 0, 1],
                                   exposureSource='HDRP-bound-texture', sha256=hashlib.sha256(rgba).hexdigest())
                    rows.append(dict(event, event='capture', capture=capture))
                    if lane != 'RR':
                        branch = ET.SubElement(branches, 'branches', cameraRender=str(frame), unityFrame=str(frame + 10), mode=lane)
                        ET.SubElement(branch, 'RTR', dispatches='1', denoiseCalls=str(int(lane == 'Classic')))
                        continue
                    sample = ET.SubElement(receipt, 'sample', ordinal=str(ordinal), cameraRender=str(frame), unityFrame=str(frame + 10),
                                           handle='1', create='1' if not i else '0', allocate='2' if not i else '0',
                                           evaluate=str(3 + i), work=str(20 + i * 2), boundary=str(21 + i * 2),
                                           completed=str(21 + i * 2), sdkCalled='0', outcome='SpatialFallback')
                    for name, texture in zip(tool['MOTION_READBACKS'], (1, 2, 1, 3, 3)):
                        raw = root / 'MotionFallback' / f'{ordinal:03d}' / f'{name}.rgba16f'
                        raw.parent.mkdir(parents=True, exist_ok=True)
                        data = bytes(16) if name == 'BeforeNative' else fallback
                        raw.write_bytes(data)
                        ET.SubElement(sample, 'readback', name=name, texture=str(texture), sha256=hashlib.sha256(data).hexdigest())
                if lane != 'RR':
                    ET.ElementTree(branches).write(root / f'{lane}-Branches.xml')
            rows.append(dict(event='end', session='test', cameraFrames=frame, nativeEvaluateCalls=0))
            release = ET.SubElement(receipt, 'release', handle='1', ticket='13', lastWork='38', target='40', completed='41')
            later = receipt.findall('sample')[1]
            uber = later.findall('readback')[-1]

            def check():
                ET.ElementTree(receipt).write(root / 'MotionFallback.xml')
                return audit(rows, 'editor-scenario', True, capture_root=captures)

            self.assertEqual(check()['motionDryRun']['spatialFallbackFrames'], 10)
            for node, field, value, message in [(later, 'sdkCalled', '1', 'same zero-call'), (later, 'evaluate', '3', 'ticket reuse'),
                                                (later, 'completed', '22', 'fence order'), (uber, 'texture', '4', 'actual Uber'),
                                                (release, 'target', '39', 'last frame')]:
                with self.subTest(field=field):
                    original = node.get(field)
                    node.set(field, value)
                    with self.assertRaisesRegex(BudgetError, message):
                        check()
                    node.set(field, original)
            for row in rows:
                if row.get('event') == 'capture' and row['capture']['ordinal'] == 38:
                    row['capture']['pose'][0] = 0
            with self.assertRaisesRegex(BudgetError, 'pinned camera trajectory'):
                check()


class ExecutionTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.rows = list(ledger('r5b', frames=3, calls=2))
        self.first, self.later = self.rows[2], self.rows[4]
        self.fallback = struct.pack('<8e', .25, .5, 1, 1, 2, 3, 4, 1)
        raw = struct.pack('<8e', .5, 1, 2, 1, 3, 4, 5, 1)
        for call, output in ((self.first, raw), (self.later, self.fallback)):
            frame = call['frame']
            folder = self.root / str(frame)
            folder.mkdir()
            call['sdkResult'] = 0 if frame == 1 else 27
            call['receipt'] = dict(unityFrame=frame + 9, handoffAccepted=True, handoffEntries=1,
                                   deviceGeneration=1, resourceGeneration=3, viewport=4, handle=5,
                                   target=10 * frame, boundary=10 * frame + 1, completed=10 * frame + 2,
                                   create=99 if frame == 1 else 0, allocate=100 if frame == 1 else 0,
                                   failure=0 if frame == 1 else 6, outcome='Success' if frame == 1 else 'SpatialFallback',
                                   format='R16G16B16A16_SFloat', size=[2, 1], pixels={})
            for name, texture, image in (('BeforeNative', 1, bytes(16)), ('Fallback', 2, self.fallback),
                                         ('NativeOutput', 1, output), ('BeforePost', 3, output), ('UberInput', 3, output)):
                call['receipt']['pixels'][name] = dict(unityFrame=frame + 9, texture=texture, size=[2, 1])
                self.write(call, name, image)

    def write(self, call, name, raw):
        (self.root / str(call['frame']) / f'{name}.rgba16f').write_bytes(raw)
        call['receipt']['pixels'][name]['sha256'] = hashlib.sha256(raw).hexdigest()

    def check(self):
        return audit(self.rows, 'r5b', False, execution_root=self.root)

    def test_cli_counts_success_and_sdk_error_copy_separately(self):
        ledger_path = self.root / 'run.jsonl'
        ledger_path.write_text(''.join(json.dumps(row) + '\n' for row in self.rows), encoding='utf-8')
        output = io.StringIO()
        with redirect_stdout(output):
            self.assertEqual(tool['main'](['r5b', str(ledger_path), '--execution-root', str(self.root)]), 0)
        result = json.loads(output.getvalue())
        self.assertEqual(result['nativeEvaluateCalls'], 2)
        self.assertEqual(result['execution'], {'success': 1, 'sdkFailureFallback': 1})

    def test_rejects_stale_frame_unknown_and_early_or_removed_device_fence(self):
        receipt = self.first['receipt']
        for key, value, message in [('unityFrame', 9, 'same-frame'), ('handoffAccepted', False, 'accepted'),
                                    ('handoffEntries', 2, 'single'), ('completed', 10, 'fence'),
                                    ('completed', (1 << 64) - 1, 'fence'), ('allocate', 0, 'CREATE')]:
            with self.subTest(key=key, value=value):
                original, receipt[key] = receipt[key], value
                with self.assertRaisesRegex(BudgetError, message):
                    self.check()
                receipt[key] = original
        self.later['receipt']['handle'] += 1
        with self.assertRaisesRegex(BudgetError, 'prior successful generation'):
            self.check()

    def test_success_rejects_fallback_masked_by_alpha_and_failed_call_cannot_claim_success(self):
        output = bytearray(self.fallback)
        output[6:8] = struct.pack('<e', .5)
        for name in ('NativeOutput', 'BeforePost', 'UberInput'):
            self.write(self.first, name, output)
        with self.assertRaisesRegex(BudgetError, 'fallback RGB'):
            self.check()
        self.first['sdkResult'] = 27
        with self.assertRaisesRegex(BudgetError, 'SDK call result'):
            self.check()

    def test_failure_rejects_partial_fallback_and_stale_actual_uber(self):
        raw = struct.pack('<e', .75) + self.fallback[2:]
        for name in ('NativeOutput', 'BeforePost', 'UberInput'):
            self.write(self.later, name, raw)
        with self.assertRaisesRegex(BudgetError, 'whole output'):
            self.check()
        self.later['receipt']['pixels']['UberInput']['unityFrame'] -= 1
        with self.assertRaisesRegex(BudgetError, 'UberInput is not bound'):
            self.check()

    def test_rejects_same_frame_uber_pixel_tamper_even_with_updated_hash(self):
        self.write(self.first, 'UberInput', self.fallback)
        with self.assertRaisesRegex(BudgetError, 'actual Uber bit-for-bit'):
            self.check()

    def test_accepts_post_chain_input_label_from_current_production_hook(self):
        for call in (self.first, self.later):
            receipt = call['receipt']
            receipt['pixels']['PostChainInput'] = receipt['pixels'].pop('UberInput')
            folder = self.root / str(call['frame'])
            (folder / 'UberInput.rgba16f').rename(folder / 'PostChainInput.rgba16f')
        self.assertEqual(self.check()['execution'], {'success': 1, 'sdkFailureFallback': 1})

    def test_b2_measured_rr_requires_verified_success_not_sdk_error_copy(self):
        self.rows[0]['stage'] = 'b2'
        capture_root = self.root / 'capture'
        frames = [row for row in self.rows if row['event'] == 'cameraFrame']
        classic = frames[-1]
        classic['lane'] = 'Classic'
        noisy = dict(classic, lane='Noisy', frame=4, unityFrame=13)
        self.rows.insert(-1, noisy)
        self.rows[-1]['cameraFrames'] = 4
        for row in (frames[0], frames[1], classic, noisy):
            raw = bytes([row['frame'], 0, 0, 255]) * 2
            capture = dict(segment='static', ordinal=31, size=[2, 1], roi=[0, 0, 2, 1], exposure=1,
                           sha256=hashlib.sha256(raw).hexdigest())
            row['capture'] = capture
            if row is frames[1]:
                continue
            path = capture_root / 'static' / row['lane'].lower() / '031-LDR.raw'
            path.parent.mkdir(parents=True)
            path.write_bytes(raw)
        with self.assertRaisesRegex(BudgetError, 'no verified successful evaluate on its rendered frame'):
            audit(self.rows, 'b2', False, capture_root=capture_root, execution_root=self.root)
        del frames[1]['capture']
        result = audit(self.rows, 'b2', False, capture_root=capture_root, execution_root=self.root)
        self.assertEqual(result['execution'], {'success': 1, 'sdkFailureFallback': 1})
        self.assertEqual(result['captureSegments']['static']['samplesPerLane'], 1)


class R5bEvidenceTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.captures = self.root / 'captures'
        self.stage = 'editor-r5b-rehearsal'
        self.rows = [dict(event='begin', session='test', stage=self.stage, dryRun=True)]
        self.report = ET.Element('r5b-d10', stage='rehearsal', result='Rehearsed', viewport='2', device='1', sdkCalls='0')
        ET.SubElement(self.report, 'registration', generation='1', ticket='1', target='10', completed='11')
        frame, ticket, work = 1, 2, 10
        self.rows.append(dict(event='cameraFrame', session='test', frame=1, unityFrame=11, lane='Classic'))
        self.raw = bytes((0, 0, 0, 255, 180, 0, 0, 255, 0, 130, 0, 255, 0, 0, 90, 255))
        for segment in tool['R5B_SEGMENTS']:
            for lane in ('Classic', 'RR'):
                if segment == 'automatic-exposure' and lane == 'RR':
                    frame += 1
                    self.rows.append(dict(event='cameraFrame', session='test', frame=frame, unityFrame=frame + 10, lane='RR'))
                    self.cut = ET.SubElement(self.report, 'automaticCut', admission=str(frame), unityFrame=str(frame + 10),
                                             noEvaluate='true', classic='true', reason='RR current-frame exposure unavailable or invalid.')
                    ET.SubElement(self.report, 'meteringSchedule', deltaTime=str(1 / 60), adaptation='Progressive',
                                  automaticWarmup='24', sampling='cycling')
                    for phase in range(1, 24):
                        frame += 1
                        self.rows.append(dict(event='cameraFrame', session='test', frame=frame, unityFrame=frame + 10, lane='Noisy'))
                        preheat = ET.SubElement(self.report, 'preheat', phase=str(phase), deltaTime=str(1 / 60))
                        branches = ET.fromstring(ET.tostring(self.report.find('branches')))
                        branches.attrib.update(cameraRender=str(frame), unityFrame=str(frame + 10))
                        preheat.append(branches)
                for ordinal in tool['R5B_ORDINALS']:
                    frame += 1
                    exposure = 1 if segment == 'fixed-exposure' else .25 + ordinal / 16
                    capture = dict(segment=segment, ordinal=ordinal, size=[2, 2], inputSize=[2, 2], roi=[0, 0, 2, 2],
                                   pose=[0, 0, 0, 0, 0, 0, 1], exposure=exposure, exposureSource='HDRP-bound-texture',
                                   sha256=hashlib.sha256(self.raw).hexdigest())
                    self.rows.append(dict(event='cameraFrame', session='test', frame=frame, unityFrame=frame + 10, lane=lane, capture=capture))
                    raw = self.captures / segment / lane.lower() / f'{ordinal:03d}-LDR.raw'
                    raw.parent.mkdir(parents=True, exist_ok=True)
                    raw.write_bytes(self.raw)
                    sample = ET.SubElement(self.report, 'sample', segment=segment, lane=lane, ordinal=str(ordinal), admission=str(frame),
                                           unityFrame=str(frame + 10), actualExposure=str(exposure), sdkImageVerified='false', submittedReset='false')
                    if lane == 'RR':
                        ticket += 1
                        work += 3
                        ET.SubElement(sample, 'dryHandoff', ticket=str(ticket), target=str(work), boundary=str(work + 1),
                                      completed=str(work + 2), preExposure=str(exposure), exposureScale='1')
                        branches = ET.SubElement(self.report, 'branches', cameraRender=str(frame), unityFrame=str(frame + 10))
                        for name in ('RTR', 'RTAO', 'SSGI', 'RTGI', 'RTSSS', 'Shadow', 'PunctualShadow', 'AreaShadow'):
                            ET.SubElement(branches, name, denoiseCalls='0', upscaleCalls='0', temporalDispatches='0', historyCopyDispatches='0')
                        branches.find('RTR').attrib.update(dispatches='1', rtrAdjustWeightDispatches='1', rtrTemporalDispatches='0',
                                                           rtrHistoryCopyDispatches='0', rtrUpscaleDispatches='0')
                        branches.find('SSGI').attrib.update(indirectDiffuseRoute='Off', predictedIndirectDiffuseRoute='Off', antialiasing='None')
                        branches.find('AreaShadow').set('areaHistoryWrites', '0')
        self.release = ET.SubElement(self.report, 'release', ticket=str(ticket + 1), lastWork=str(work),
                                     target=str(work + 4), completed=str(work + 5))
        ET.ElementTree(ET.Element('editor-sdk-stop', deviceGeneration='1', ticket=str(ticket + 2), target=str(work + 7),
                                  completed=str(work + 8), shutdownResult='0', presentRestoreResult='0', unloadResult='1')).write(self.root / 'SdkStop.xml')
        ET.ElementTree(ET.Element('editor-host-control', result='Incomplete', cameraRenders=str(frame), evaluate='0')).write(self.root / 'Control.xml')
        self.rows.append(dict(event='end', session='test', cameraFrames=frame, nativeEvaluateCalls=0))

    def audit(self):
        ET.ElementTree(self.report).write(self.root / 'R5bD10.xml')
        return audit(self.rows, self.stage, True, capture_root=self.captures)

    def test_rehearsal_keeps_successful_fences_separate_from_unload(self):
        result = self.audit()
        self.assertEqual(result['nativeEvaluateCalls'], 0)
        self.assertEqual(result['r5bEvidence']['unloadResult'], 1)
        self.assertNotIn('firstImageAdmission', result['r5bEvidence'])

    def test_rehearsal_rejects_cut_exposure_and_release_mutations(self):
        handoff = self.report.find('sample/dryHandoff')
        for node, field, value, error in ((self.cut, 'classic', 'false', 'cut did not stay Classic'),
                                         (handoff, 'preExposure', '0.95', 'marshalled exposure mismatch'),
                                         (self.release, 'lastWork', '12', 'release fence')):
            with self.subTest(field=field):
                original = node.get(field)
                node.set(field, value)
                with self.assertRaisesRegex(BudgetError, error):
                    self.audit()
                node.set(field, original)

    def test_formal_receipts_join_native_exposure_reset_and_earliest_image(self):
        from PIL import Image

        self.rows[0].update(stage='r5b', dryRun=False)
        self.rows[1]['lane'] = 'RR'
        self.cut.set('resetPending', 'true')
        execution = self.root / 'execution'
        self.report.set('stage', 'formal')
        self.report.set('result', 'CapturedNotMeasured')
        rows_by_admission = {row['frame']: row for row in self.rows if row['event'] == 'cameraFrame'}
        calls = []
        for sample in self.report.findall('sample'):
            if sample.get('lane') != 'RR':
                continue
            handoff = sample.find('dryHandoff')
            sample.remove(handoff)
            frame = int(sample.get('admission'))
            unity = int(sample.get('unityFrame'))
            reset = sample.get('ordinal') == '0'
            sample.set('submittedReset', str(reset).lower())
            sample.set('sdkImageVerified', 'true')
            receipt = dict(unityFrame=unity, handoffAccepted=True, handoffEntries=1, deviceGeneration=1, resourceGeneration=1,
                           viewport=2, handle=4, create=1 if not calls else 0, allocate=2 if not calls else 0,
                           failure=0, outcome='Success', format='R16G16B16A16_SFloat', size=[2, 2], pixels={}, readbacksComplete=True,
                           reset=reset, preExposure=float(handoff.get('preExposure')), exposureScale=1)
            receipt.update({key: int(handoff.get(key)) for key in ('target', 'boundary', 'completed')})
            ticket = int(handoff.get('ticket'))
            call = dict(event='evaluateCall', session='test', frame=frame, ticket=ticket, sdkResult=0, receipt=receipt)
            self.rows.insert(self.rows.index(rows_by_admission[frame]) + 1, call)
            folder = execution / str(frame)
            folder.mkdir(parents=True)
            fallback = struct.pack('<8e', .25, .5, 1, 1, 2, 3, 4, 1) * 2
            output = struct.pack('<8e', .5, 1, 2, 1, 3, 4, 5, 1) * 2
            for name, texture, raw in (('BeforeNative', 1, bytes(32)), ('Fallback', 2, fallback), ('NativeOutput', 1, output),
                                       ('BeforePost', 3, output), ('UberInput', 3, output)):
                receipt['pixels'][name] = dict(unityFrame=unity, texture=texture, size=[2, 2], sha256=hashlib.sha256(raw).hexdigest())
                (folder / f'{name}.rgba16f').write_bytes(raw)
            png = folder / 'Final.png'
            Image.frombytes('RGBA', (2, 2), self.raw[8:] + self.raw[:8]).save(png)
            if not calls:
                (self.root / 'FirstRR.png').write_bytes(png.read_bytes())
                first = ET.Element('first-rr', session='test', admission=str(frame), unityFrame=str(unity), ticket=str(ticket),
                                   boundary=handoff.get('boundary'), completed=handoff.get('completed'), sdkResult='0', reset='true')
                ET.ElementTree(first).write(self.root / 'FirstRR.xml')
            calls.append(call)
        self.report.set('sdkCalls', str(len(calls)))
        self.rows[-1]['nativeEvaluateCalls'] = len(calls)
        ET.ElementTree(self.report).write(self.root / 'R5bD10.xml')
        control = ET.parse(self.root / 'Control.xml')
        control.getroot().set('evaluate', str(len(calls)))
        control.write(self.root / 'Control.xml')

        def verify():
            return audit(self.rows, 'r5b', False, capture_root=self.captures, execution_root=execution)

        self.assertEqual(verify()['r5bEvidence']['firstImageAdmission'], calls[0]['frame'])
        for tag, reason in (('meteringSchedule', 'missing or duplicate meteringSchedule'),
                            ('preheat', 'formal warmup differs')):
            with self.subTest(tag=tag):
                node = self.report.find(tag)
                index = list(self.report).index(node)
                self.report.remove(node)
                ET.ElementTree(self.report).write(self.root / 'R5bD10.xml')
                with self.assertRaisesRegex(BudgetError, reason):
                    verify()
                self.report.insert(index, node)
        ET.ElementTree(self.report).write(self.root / 'R5bD10.xml')
        auto_first = calls[4]['receipt']
        auto_first['reset'] = False
        with self.assertRaisesRegex(BudgetError, 'wrong reset'):
            verify()
        auto_first['reset'] = True
        auto_first['preExposure'] += .01
        with self.assertRaisesRegex(BudgetError, 'marshalled exposure mismatch'):
            verify()

    def test_png_must_match_same_admission_later_image_cannot_replace_first(self):
        from PIL import Image

        row = next(r for r in self.rows if r.get('lane') == 'RR' and 'capture' in r)
        frame, unity = row['frame'], row['unityFrame']
        execution = self.root / 'execution'
        folder = execution / str(frame)
        folder.mkdir(parents=True)
        png = folder / 'Final.png'
        call = dict(ticket=3, receipt=dict(boundary=14, completed=15))
        first = ET.Element('first-rr', session='test', admission=str(frame), unityFrame=str(unity), ticket='3',
                           boundary='14', completed='15', sdkResult='0', reset='true')
        first_path = self.root / 'FirstRR.xml'
        ET.ElementTree(first).write(first_path)
        verify = tool['audit_r5b_images']
        Image.frombytes('RGBA', (2, 2), self.raw[8:] + self.raw[:8]).save(png)
        (self.root / 'FirstRR.png').write_bytes(png.read_bytes())
        args = ([(row, call)], execution, self.root, 'test')
        self.assertEqual(verify(*args), frame)
        first.set('admission', str(frame + 1))
        ET.ElementTree(first).write(first_path)
        with self.assertRaisesRegex(BudgetError, 'earliest successful execution'):
            verify(*args)
        Image.frombytes('RGBA', (2, 2), self.raw).save(png)
        with self.assertRaisesRegex(BudgetError, 'same-admission LDR'):
            verify(*args)


if __name__ == '__main__':
    unittest.main()
