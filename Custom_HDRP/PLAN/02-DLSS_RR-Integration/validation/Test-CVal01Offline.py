"""Offline regression cases for Measure-CVal01.py. Writes only to temp directories."""
import contextlib
import io
import runpy
import tempfile
import unittest
from pathlib import Path

tool = runpy.run_path(str(Path(__file__).with_name('Measure-CVal01.py')))


def rgba(width, height, pixel):
    out = bytearray()
    for y in range(height):
        for x in range(width):
            r, g, b = pixel(x, y)
            out += bytes((r, g, b, 255))
    return bytes(out)


def write_frame(folder, ordinal, data):
    (Path(folder) / f'{ordinal:03d}-LDR.raw').write_bytes(data)


def run(*args):
    return tool['main'](list(args))


class DefinitionTests(unittest.TestCase):
    def test_luma_is_linear_srgb_weighted(self):
        raw = bytes((255, 255, 255, 255, 0, 0, 0, 255, 128, 128, 128, 255, 255, 0, 0, 255))
        y = tool['luma'](raw)
        self.assertEqual(len(y), 4)
        self.assertAlmostEqual(y[0], 1.0, places=15)
        self.assertEqual(y[1], 0.0)
        curve = 128 / 255
        linear = ((curve + 0.055) / 1.055) ** 2.4
        self.assertAlmostEqual(y[2], linear, places=15)
        self.assertAlmostEqual(y[3], 0.2126, places=15)
        low = 10 / 255
        self.assertAlmostEqual(tool['LINEAR'][10], low / 12.92, places=15)

    def test_mad_and_pixel_fraction_use_normalized_luma(self):
        a = [0.0, 0.5, 0.2]
        b = [0.1, 0.5, 0.2]
        self.assertAlmostEqual(tool['mean_abs_diff'](a, b), 0.1 / 3, places=15)
        self.assertEqual(tool['fraction_over'](a, b, 0.10), 0.0)
        self.assertAlmostEqual(tool['fraction_over'](a, [0.11, 0.5, 0.2], 0.10), 1 / 3, places=15)

    def test_laplacian_variance_excludes_border_and_matches_formula(self):
        constant = [0.3] * 25
        self.assertEqual(tool['laplacian_variance'](constant, 5, 5), 0.0)
        impulse = [0.2] * 25
        impulse[12] = 0.6
        expected = (1.6 ** 2 + 4 * 0.4 ** 2) / 9
        self.assertAlmostEqual(tool['laplacian_variance'](impulse, 5, 5), expected, places=12)
        with self.assertRaises(tool['FrameError']):
            tool['laplacian_variance']([0.0] * 4, 2, 2)

    def test_roi_crops_bytes_and_validates_bounds(self):
        image = bytes(range(4 * 3 * 4))
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / '000-LDR.raw'
            path.write_bytes(image)
            raw, w, h = tool['read_frame'](path, 4, 3, (1, 1, 2, 2))
            expected = b''.join(image[(row * 4 + 1) * 4:(row * 4 + 3) * 4] for row in (1, 2))
            self.assertEqual((w, h), (2, 2))
            self.assertEqual(raw, expected)
            with self.assertRaises(tool['FrameError']):
                tool['read_frame'](path, 4, 3, (3, 0, 2, 1))
            with self.assertRaises(tool['FrameError']):
                tool['read_frame'](path, 4, 4)

    def test_mask_requires_binary_values(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / 'mask.raw'
            path.write_bytes(bytes((0, 1, 1, 0)))
            raw, w, h = tool['read_mask'](path, 2, 2)
            self.assertEqual((raw, w, h), (b'\x00\x01\x01\x00', 2, 2))
            path.write_bytes(bytes((0, 2, 1, 0)))
            with self.assertRaises(tool['FrameError']):
                tool['read_mask'](path, 2, 2)


class GateTests(unittest.TestCase):
    def test_static_passes_for_repeated_frames_and_fails_on_flicker(self):
        with tempfile.TemporaryDirectory() as folder:
            stable = rgba(8, 8, lambda x, y: (64, 96, 128))
            write_frame(folder, 30, stable)
            write_frame(folder, 31, stable)
            result, _ = tool['run_static'](noisy=folder, width=8, height=8, require_frames=2)
            self.assertEqual(result['verdict'], 'PASS')
            self.assertEqual(result['modes']['noisy']['maxTemporalMAD'], 0.0)
            write_frame(folder, 31, rgba(8, 8, lambda x, y: (67, 96, 128)))
            result, _ = tool['run_static'](noisy=folder, width=8, height=8, require_frames=2)
            self.assertEqual(result['verdict'], 'FAIL')
            self.assertEqual(result['modes']['noisy']['overThreshold'], 1)
            with self.assertRaises(tool['FrameError']):
                tool['run_static'](noisy=folder, width=8, height=8, require_frames=3)

    def test_static_measures_rr_with_paired_diagnostic_controls(self):
        stable = rgba(8, 8, lambda x, y: (64, 96, 128))
        flicker = rgba(8, 8, lambda x, y: (96, 96, 128))
        with tempfile.TemporaryDirectory() as noisy, tempfile.TemporaryDirectory() as classic, \
                tempfile.TemporaryDirectory() as rr:
            for folder in (noisy, classic, rr):
                write_frame(folder, 30, stable)
                write_frame(folder, 31, stable)
            write_frame(noisy, 31, flicker)
            args = dict(noisy=noisy, classic=classic, rr=rr, width=8, height=8, require_frames=2)
            result, rows = tool['run_static'](**args)
            self.assertEqual(result['verdictScope'], 'rr')
            self.assertEqual(result['verdict'], 'PASS')
            self.assertEqual(result['modes']['noisy']['verdict'], 'FAIL')
            self.assertEqual([row['ordinal'] for row in rows if row['mode'] == 'rr'], [30, 31])
            write_frame(rr, 31, flicker)
            result, _ = tool['run_static'](**args)
            self.assertEqual(result['verdict'], 'FAIL')
            self.assertEqual(result['modes']['rr']['overThreshold'], 1)
            with contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(run('static', '--noisy', noisy, '--classic', classic, '--rr', rr,
                                     '--size', '8x8', '--require-frames', '2'), 1)

    def test_static_rejects_mismatched_missing_and_gapped_rr_samples(self):
        stable = rgba(4, 4, lambda x, y: (64, 96, 128))
        with tempfile.TemporaryDirectory() as noisy, tempfile.TemporaryDirectory() as classic, \
                tempfile.TemporaryDirectory() as rr:
            for folder in (noisy, classic, rr):
                write_frame(folder, 30, stable)
                write_frame(folder, 32, stable)
            args = dict(noisy=noisy, classic=classic, rr=rr, width=4, height=4, require_frames=2)
            with self.assertRaisesRegex(tool['FrameError'], 'both --noisy and --classic'):
                tool['run_static'](**dict(args, noisy=None))
            with self.assertRaisesRegex(tool['FrameError'], 'consecutive frames'):
                tool['run_static'](**args)
            (Path(rr) / '032-LDR.raw').rename(Path(rr) / '031-LDR.raw')
            with self.assertRaisesRegex(tool['FrameError'], 'unpaired frames'):
                tool['run_static'](**args)
            (Path(rr) / '0030-LDR.raw').write_bytes(stable)
            with self.assertRaisesRegex(tool['FrameError'], 'duplicate frame ordinal 30'):
                tool['run_static'](**args)

    def test_static_fails_on_all_black_frame(self):
        with tempfile.TemporaryDirectory() as folder:
            black = rgba(4, 4, lambda x, y: (0, 0, 0))
            write_frame(folder, 0, black)
            write_frame(folder, 1, black)
            result, _ = tool['run_static'](noisy=folder, width=4, height=4)
            self.assertEqual(result['modes']['noisy']['allBlackFrames'], 2)
            self.assertEqual(result['verdict'], 'FAIL')

    def test_moving_uses_rr_classic_mad_and_laplacian_ratio(self):
        checker = rgba(12, 12, lambda x, y: (255, 255, 255) if (x + y) % 2 else (0, 0, 0))
        with tempfile.TemporaryDirectory() as classic, tempfile.TemporaryDirectory() as rr:
            write_frame(classic, 0, checker)
            write_frame(rr, 0, checker)
            result, _ = tool['run_moving'](classic=classic, rr=rr, width=12, height=12, require_frames=1)
            self.assertEqual(result['verdict'], 'PASS')
            self.assertAlmostEqual(result['madRRClassicMean'], 0.0, places=15)
            self.assertAlmostEqual(result['lapRatioMin'], 1.0, places=12)
            write_frame(rr, 0, rgba(12, 12, lambda x, y: (128, 128, 128)))
            result, _ = tool['run_moving'](classic=classic, rr=rr, width=12, height=12)
            self.assertEqual(result['verdict'], 'FAIL')
            self.assertEqual(result['badFrames'], [0])
            self.assertEqual(result['lapRatioMin'], 0.0)

    def test_moving_records_noisy_laplacian_absolute(self):
        checker = rgba(12, 12, lambda x, y: (255, 255, 255) if (x + y) % 2 else (0, 0, 0))
        pattern = rgba(12, 12, lambda x, y: (128, 128, 128) if x < 6 else (255, 255, 255))
        with tempfile.TemporaryDirectory() as noisy, tempfile.TemporaryDirectory() as classic, \
                tempfile.TemporaryDirectory() as rr, tempfile.TemporaryDirectory() as out:
            write_frame(noisy, 0, pattern)
            write_frame(classic, 0, checker)
            write_frame(rr, 0, checker)
            csv_path = Path(out) / 'moving.csv'
            result, rows = tool['run_moving'](noisy=noisy, classic=classic, rr=rr, width=12, height=12,
                                              require_frames=1, csv_path=csv_path)
            noisy_lap = tool['laplacian_variance'](tool['luma'](pattern), 12, 12)
            self.assertGreater(noisy_lap, 0.0)
            self.assertAlmostEqual(result['lapAbsolute']['noisyMean'], noisy_lap, places=15)
            self.assertAlmostEqual(rows[0]['lapNoisy'], noisy_lap, places=15)
            csv_rows = csv_path.read_text(encoding='utf-8').splitlines()
            self.assertEqual(csv_rows[1].split(',')[2], repr(noisy_lap))
            self.assertEqual(result['verdict'], 'PASS')

    def test_disocclusion_flags_pixels_over_ten_percent_and_consecutive_frames(self):
        base = rgba(20, 10, lambda x, y: (40, 40, 40))
        with tempfile.TemporaryDirectory() as classic, tempfile.TemporaryDirectory() as rr:
            for ordinal in range(34, 42):
                write_frame(classic, ordinal, base)
                write_frame(rr, ordinal, base)
            result, _ = tool['run_disocclusion'](classic, rr, 20, 10, window=(34, 41))
            self.assertEqual(result['verdict'], 'PASS')
            self.assertEqual(result['overThresholdFrames'], 0)
            for ordinal in (36, 37, 38):
                changed = bytearray(base)
                for pixel in range(3):
                    changed[pixel * 4:pixel * 4 + 3] = bytes((200, 200, 200))
                write_frame(rr, ordinal, bytes(changed))
            result, _ = tool['run_disocclusion'](classic, rr, 20, 10, window=(34, 41))
            self.assertEqual(result['verdict'], 'FAIL')
            self.assertEqual(result['overThresholdFrames'], 3)
            self.assertEqual(result['maxConsecutiveOverThreshold'], 3)
            self.assertTrue(result['ghostingFail'])

    def test_exposure_ratio_and_frame_change(self):
        with tempfile.TemporaryDirectory() as classic, tempfile.TemporaryDirectory() as rr:
            classic_frame = rgba(10, 10, lambda x, y: (0, 0, 0) if (x + y) % 2 else (255, 255, 255))
            write_frame(classic, 0, classic_frame)
            write_frame(classic, 1, classic_frame)
            write_frame(rr, 0, classic_frame)
            write_frame(rr, 1, classic_frame)
            result, _ = tool['run_exposure'](classic, rr, 10, 10)
            self.assertEqual(result['verdict'], 'PASS')
            self.assertAlmostEqual(result['ratioMin'], 1.0, places=12)
            brighter = rgba(10, 10, lambda x, y: (255, 255, 255) if (x + y) % 2 == 0 or x == 0 else (0, 0, 0))
            write_frame(rr, 0, brighter)
            write_frame(rr, 1, brighter)
            result, _ = tool['run_exposure'](classic, rr, 10, 10)
            self.assertEqual(result['verdict'], 'FAIL')
            self.assertGreater(result['ratioMax'], 1.02)

    def test_exposure_fails_on_temporal_change_with_both_ratios_in_range(self):
        baseline = rgba(8, 8, lambda x, y: (192, 192, 192))
        brighter = rgba(8, 8, lambda x, y: (193, 193, 193))
        with tempfile.TemporaryDirectory() as classic, tempfile.TemporaryDirectory() as rr:
            for folder in (classic, rr):
                write_frame(folder, 0, baseline)
                write_frame(folder, 1, baseline)
            write_frame(rr, 1, brighter)
            result, _ = tool['run_exposure'](classic, rr, 8, 8)
            self.assertGreaterEqual(result['ratioMin'], 0.98)
            self.assertLessEqual(result['ratioMax'], 1.02)
            self.assertGreater(result['maxFrameChangeRR'], 0.005)
            self.assertEqual(result['badFrames'], [1])
            self.assertEqual(result['verdict'], 'FAIL')

    def test_coverage_area_delta_and_retention(self):
        with tempfile.TemporaryDirectory() as folder:
            classic = Path(folder) / 'classic.raw'
            rr = Path(folder) / 'rr.raw'
            classic.write_bytes(bytes(([1] * 100) + [0] * 900))
            rr.write_bytes(bytes(([1] * 110) + [0] * 890))
            result, _ = tool['run_coverage'](classic, rr, 100, 10)
            self.assertEqual(result['verdict'], 'PASS')
            self.assertAlmostEqual(result['areaDeltaPoints'], 1.0, places=12)
            rr.write_bytes(bytes(([1] * 130) + [0] * 870))
            result, _ = tool['run_coverage'](classic, rr, 100, 10)
            self.assertEqual(result['verdict'], 'FAIL')
            self.assertAlmostEqual(result['areaDeltaPoints'], 3.0, places=12)
            rr.write_bytes(bytes(([1] * 90) + [0] * 910))
            result, _ = tool['run_coverage'](classic, rr, 100, 10)
            self.assertEqual(result['verdict'], 'FAIL')
            self.assertFalse(result['survived'])

    def test_cli_exit_codes_and_verdict_line(self):
        with tempfile.TemporaryDirectory() as folder:
            frame = rgba(4, 4, lambda x, y: (16, 32, 64))
            write_frame(folder, 0, frame)
            write_frame(folder, 1, frame)
            out = io.StringIO()
            with contextlib.redirect_stdout(out):
                code = run('static', '--noisy', folder, '--size', '4x4', '--require-frames', '2')
            self.assertEqual(code, 0)
            self.assertIn('verdict=PASS', out.getvalue())
            self.assertIn('toolSha256=', out.getvalue())
            write_frame(folder, 1, rgba(4, 4, lambda x, y: (64, 80, 96)))
            with contextlib.redirect_stdout(io.StringIO()):
                code = run('static', '--noisy', folder, '--size', '4x4', '--require-frames', '2')
            self.assertEqual(code, 1)
            err = io.StringIO()
            with contextlib.redirect_stderr(err):
                code = run('static', '--noisy', folder, '--size', '4x4', '--require-frames', '3')
            self.assertEqual(code, 2)
            self.assertIn('require 3', err.getvalue())
            with contextlib.redirect_stderr(io.StringIO()):
                self.assertEqual(run('static', '--noisy', folder, '--size', '4'), 2)
            with contextlib.redirect_stderr(io.StringIO()):
                self.assertEqual(run('coverage', '--classic-mask', folder + '/missing.raw', '--rr-mask',
                                     folder + '/missing.raw', '--size', '4x4'), 2)


if __name__ == '__main__':
    unittest.main()
