import hashlib
import io
import json
import runpy
import struct
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path


tool = runpy.run_path(str(Path(__file__).with_name('Audit-RRRunBudget.py')))
audit, BudgetError = tool['audit'], tool['BudgetError']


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


if __name__ == '__main__':
    unittest.main()
