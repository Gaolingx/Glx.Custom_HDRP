import runpy
import unittest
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


if __name__ == '__main__':
    unittest.main()
