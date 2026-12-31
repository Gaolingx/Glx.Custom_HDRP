using System;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;

namespace Glx.DLSSRR.Tests.EditMode.WPR
{
    public sealed class DlssResolutionRulesTests
    {
        static readonly DlssResolutionPreset[] AllPresets =
        {
            DlssResolutionPreset.Performance, DlssResolutionPreset.Balanced, DlssResolutionPreset.Quality,
            DlssResolutionPreset.UltraPerformance, DlssResolutionPreset.DLAA
        };

        [Test]
        public void CanonicalPresetMapsFullTableToRrSrAndBack()
        {
            var rrModes = new[]
            {
                DlssRRQualityMode.Performance, DlssRRQualityMode.Balanced, DlssRRQualityMode.Quality,
                DlssRRQualityMode.UltraPerformance, DlssRRQualityMode.DLAA
            };
            var srQualities = new[]
            {
                SrQuality.Performance, SrQuality.Balanced, SrQuality.Quality,
                SrQuality.UltraPerformance, SrQuality.DLAA
            };
            for (int i = 0; i < AllPresets.Length; ++i)
            {
                Assert.IsTrue(DlssResolutionRules.TryMapRrMode(AllPresets[i], out var rr));
                Assert.AreEqual(rrModes[i], rr);
                Assert.AreEqual(rrModes[i], DlssResolutionRules.ToRrMode(AllPresets[i]));
                Assert.IsTrue(DlssResolutionRules.TryMapPreset(rr, out var back));
                Assert.AreEqual(AllPresets[i], back);
                Assert.IsTrue(DlssResolutionRules.TryMapSrQuality(AllPresets[i], out var sr));
                Assert.AreEqual(srQualities[i], sr);
                Assert.Greater(DlssResolutionRules.NominalScale(AllPresets[i]), 0f);
                Assert.IsNotEmpty(DlssResolutionRules.DescribePreset(AllPresets[i]));
            }
            Assert.IsFalse(DlssResolutionRules.TryMapRrMode((DlssResolutionPreset)99, out _));
            Assert.IsFalse(DlssResolutionRules.TryMapSrQuality((DlssResolutionPreset)99, out _));
            Assert.IsFalse(DlssResolutionRules.TryMapPreset((DlssRRQualityMode)99, out _));
            Assert.AreEqual(DlssRRQualityMode.Quality, DlssResolutionRules.ToRrMode((DlssResolutionPreset)99));
            Assert.AreEqual(0.5f, DlssResolutionRules.NominalScale(DlssResolutionPreset.Performance));
            Assert.AreEqual(0.58f, DlssResolutionRules.NominalScale(DlssResolutionPreset.Balanced));
            Assert.AreEqual(2f / 3f, DlssResolutionRules.NominalScale(DlssResolutionPreset.Quality));
            Assert.AreEqual(1f / 3f, DlssResolutionRules.NominalScale(DlssResolutionPreset.UltraPerformance));
            Assert.AreEqual(1f, DlssResolutionRules.NominalScale(DlssResolutionPreset.DLAA));
            Assert.AreEqual(0f, DlssResolutionRules.NominalScale((DlssResolutionPreset)99));
        }

        [TestCase(2560u, 1440u, 0.49f, 1254u, 706u)]
        [TestCase(2560u, 1440u, 0.5f, 1280u, 720u)]
        [TestCase(1920u, 1080u, 2f / 3f, 1280u, 720u)]
        [TestCase(1920u, 1080u, 1f / 3f, 640u, 360u)]
        [TestCase(1920u, 1080u, 1f, 1920u, 1080u)]
        public void EvenRoundInputMatchesIncidentAndReferenceSamples(uint outW, uint outH, float scale, uint expectW, uint expectH)
        {
            Assert.IsTrue(DlssResolutionRules.EvenRoundInput(outW, scale, out uint inW));
            Assert.IsTrue(DlssResolutionRules.EvenRoundInput(outH, scale, out uint inH));
            Assert.AreEqual(expectW, inW);
            Assert.AreEqual(expectH, inH);
            Assert.AreEqual(0u, inW & 1u);
            Assert.AreEqual(0u, inH & 1u);
        }

        [TestCase(0f)]
        [TestCase(-0.1f)]
        [TestCase(1.01f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void ScaleDomainRejectsOutsideUnitInterval(float scale)
        {
            Assert.IsFalse(DlssResolutionRules.IsValidScale(scale));
            Assert.IsFalse(DlssResolutionRules.EvenRoundInput(1920, scale, out _));
        }

        [Test]
        public void EvenRoundInputRejectsZeroOutputOrUnrepresentableInput()
        {
            Assert.IsFalse(DlssResolutionRules.EvenRoundInput(0, 0.5f, out _));
            Assert.IsTrue(DlssResolutionRules.EvenRoundInput(1920, 0.001f, out uint input));
            Assert.AreEqual(2u, input);
        }

        [Test]
        public void TryNormalizeEvenRoundsUpThenDownWithRangeLimits()
        {
            Assert.IsTrue(DlssResolutionRules.TryNormalizeEven(1280, 1280, 1280, out uint even));
            Assert.AreEqual(1280u, even);
            Assert.IsTrue(DlssResolutionRules.TryNormalizeEven(1279, 1278, 1280, out even));
            Assert.AreEqual(1280u, even);
            Assert.IsTrue(DlssResolutionRules.TryNormalizeEven(1279, 1200, 1279, out even));
            Assert.AreEqual(1278u, even);
            Assert.IsFalse(DlssResolutionRules.TryNormalizeEven(1279, 1279, 1279, out _));
            Assert.IsFalse(DlssResolutionRules.TryNormalizeEven(1280, 1300, 1200, out _));
            Assert.IsFalse(DlssResolutionRules.TryNormalizeEven(1281, 1281, 1281, out _));
        }

        [TestCase(853u, 853u, 853u, 2560u, true, 854u, 854u)]
        [TestCase(1279u, 1278u, 1279u, 2560u, true, 1278u, 1279u)]
        [TestCase(853u, 853u, 853u, 853u, false, 0u, 0u)]
        public void NormalizeSoftwareDrsRangeIsIdempotentAndHandlesSinglePointOdd(
            uint value, uint min, uint max, uint outputW, bool expected, uint expectedEven, uint expectedMax)
        {
            var raw = new DlssResolutionRange(value, 480, min, 480, max, 480);
            Assert.AreEqual(expected, DlssResolutionRules.TryNormalizeSoftwareDrsRange(in raw, outputW, 1440,
                out var normalized));
            if (!expected) return;
            Assert.AreEqual(expectedEven, normalized.OptimalWidth);
            Assert.AreEqual(expectedMax, normalized.MaxWidth);
            Assert.IsTrue(normalized.IsValid);
            Assert.IsTrue(DlssResolutionRules.TryNormalizeSoftwareDrsRange(in normalized, outputW, 1440, out var twice));
            Assert.AreEqual(normalized, twice);
        }

        static DlssResolutionRange Range320x180(uint optimalW = 1280, uint optimalH = 720,
            uint minW = 1280, uint minH = 720, uint maxW = 2560, uint maxH = 1440) =>
            new DlssResolutionRange(optimalW, optimalH, minW, minH, maxW, maxH);

        [Test]
        public void Custom049At2560x1440RejectedWithIncidentDetailAnd05Accepted()
        {
            var range = Range320x180();
            Assert.IsTrue(DlssResolutionRules.EvenRoundInput(2560, 0.49f, out uint inW));
            Assert.IsTrue(DlssResolutionRules.EvenRoundInput(1440, 0.49f, out uint inH));
            Assert.AreEqual(1254u, inW);
            Assert.AreEqual(706u, inH);
            Assert.IsFalse(DlssResolutionRules.TryValidateRange(2560, 1440, inW, inH, in range,
                DlssResolutionPreset.Performance, out var rejection, 0.49f));
            Assert.AreEqual(DlssResolutionRejectionCode.InputOutOfRange, rejection.Code);
            Assert.AreEqual(
                "output=2560x1440 scale=0.49 input=1254x706 optimal=1280x720 allowed=1280x720..2560x1440",
                rejection.Detail);

            Assert.IsTrue(DlssResolutionRules.TryValidateRange(2560, 1440, 1280, 720, in range,
                DlssResolutionPreset.Performance, out var accepted, 0.5f));
            Assert.IsTrue(accepted.IsValid);
        }

        [Test]
        public void RangeValidationRejectsOddCjkScaleOutputAndDlaaMismatch()
        {
            var range = Range320x180();
            Assert.IsFalse(DlssResolutionRules.TryValidateRange(2560, 1440, 1255, 706, in range,
                DlssResolutionPreset.Performance, out var odd, 0.49f));
            Assert.AreEqual(DlssResolutionRejectionCode.InputOutOfRange, odd.Code);
            Assert.IsFalse(DlssResolutionRules.TryValidateRange(2560, 1440, 1280, 720, in range,
                (DlssResolutionPreset)99, out var preset));
            Assert.AreEqual(DlssResolutionRejectionCode.UnsupportedPreset, preset.Code);
            Assert.IsFalse(DlssResolutionRules.TryValidateRange(0, 1440, 1280, 720, in range,
                DlssResolutionPreset.Performance, out var size));
            Assert.AreEqual(DlssResolutionRejectionCode.SizeNotRepresentable, size.Code);
            Assert.IsFalse(DlssResolutionRules.TryValidateRange(16385, 1440, 1280, 720, in range,
                DlssResolutionPreset.Performance, out size));
            Assert.AreEqual(DlssResolutionRejectionCode.SizeNotRepresentable, size.Code);
            var invalidRange = new DlssResolutionRange(0, 0, 0, 0, 0, 0);
            Assert.IsFalse(DlssResolutionRules.TryValidateRange(1920, 1080, 1920, 1080, in invalidRange,
                DlssResolutionPreset.DLAA, out var optimal));
            Assert.AreEqual(DlssResolutionRejectionCode.OptimalRejected, optimal.Code);

            var dlaaRange = new DlssResolutionRange(1920, 1080, 1920, 1080, 1920, 1080);
            Assert.IsFalse(DlssResolutionRules.TryValidateRange(1920, 1080, 960, 540, in dlaaRange,
                DlssResolutionPreset.DLAA, out var dlaa, 0.5f));
            Assert.AreEqual(DlssResolutionRejectionCode.InputOutOfRange, dlaa.Code);
            Assert.IsTrue(DlssResolutionRules.TryValidateRange(1920, 1080, 1920, 1080, in dlaaRange,
                DlssResolutionPreset.DLAA, out var dlaaOk, 1f));
            Assert.IsTrue(dlaaOk.IsValid);
        }

        [Test]
        public void SoftwareDrsPinMatchesLegacyReferenceCases()
        {
            Assert.IsTrue(DlssResolutionRules.TrySoftwareDrsPin(1920, 1080, 1600, 900, out float percentage));
            Assert.Greater(percentage, 10f);
            Assert.IsTrue(DlssResolutionRules.TrySoftwareDrsPin(1920, 1080, 1280, 720, out _));
            Assert.IsTrue(DlssResolutionRules.TrySoftwareDrsPin(322, 242, 162, 122, out _));
            Assert.IsTrue(DlssResolutionRules.TrySoftwareDrsPin(1920, 1080, 1920, 1080, out percentage));
            Assert.AreEqual(100f, percentage);
            Assert.IsTrue(DlssResolutionRules.TrySoftwareDrsPin(1919, 1079, 1919, 1079, out percentage));
            Assert.AreEqual(100f, percentage);
            Assert.IsFalse(DlssResolutionRules.TrySoftwareDrsPin(1920, 1080, 1601, 900, out _));
            Assert.IsFalse(DlssResolutionRules.TrySoftwareDrsPin(1920, 1080, 100, 100, out _));
            Assert.IsFalse(DlssResolutionRules.TrySoftwareDrsPin(0, 1080, 1, 1, out _));
            Assert.IsFalse(DlssResolutionRules.TrySoftwareDrsPin(1920, 1080, 0, 0, out _));
            Assert.IsFalse(DlssResolutionRules.TrySoftwareDrsPin(100, 100, 101, 100, out _));
        }

        [Test]
        public void StaticPreviewIsEstimatedAndReportsInvalidInputs()
        {
            Assert.IsTrue(DlssResolutionRules.TryStaticPreview(DlssResolutionPreset.Performance, 2560, 1440, 0f,
                out var preview, out var warning));
            Assert.AreEqual(1280u, preview.InputWidth);
            Assert.AreEqual(720u, preview.InputHeight);
            Assert.IsTrue(preview.Estimated);
            Assert.AreEqual(2f, preview.Multiplier);
            StringAssert.Contains("Estimated in Edit Mode", warning);

            Assert.IsTrue(DlssResolutionRules.TryStaticPreview(DlssResolutionPreset.DLAA, 2560, 1440, 0f,
                out preview, out _));
            Assert.AreEqual(2560u, preview.InputWidth);
            Assert.AreEqual(1440u, preview.InputHeight);
            Assert.AreEqual(1f, preview.Multiplier);

            Assert.IsTrue(DlssResolutionRules.TryStaticPreview(DlssResolutionPreset.Performance, 2560, 1440, 0.49f,
                out preview, out _));
            Assert.AreEqual(1254u, preview.InputWidth);
            Assert.AreEqual(706u, preview.InputHeight);

            Assert.IsFalse(DlssResolutionRules.TryStaticPreview((DlssResolutionPreset)99, 1920, 1080, 0f, out _, out warning));
            StringAssert.Contains("unsupported", warning);
            Assert.IsFalse(DlssResolutionRules.TryStaticPreview(DlssResolutionPreset.Performance, 0, 1080, 0f, out _, out warning));
            StringAssert.Contains("not representable", warning);
            Assert.IsFalse(DlssResolutionRules.TryStaticPreview(DlssResolutionPreset.Performance, 1920, 1080, 2f, out _, out warning));
            StringAssert.Contains("invalid", warning);
        }
    }

    public sealed class DlssResolutionRuntimeTests
    {
        static DLSSRRRuntimeService Service(FakeDlssRRBackend backend)
        {
            var service = new DLSSRRRuntimeService(backend,
                new DlssRRRequirements(1, 1, 16384, 16384, 0xFF), _ => { });
            service.SetPipelineRRSettings(true, true, DlssRRQualityMode.Quality, DlssRRPreset.Default);
            return service;
        }

        [Test]
        public void InputSizeRangeReturnsOptimalEvenAndAllowedBounds()
        {
            var backend = new FakeDlssRRBackend
            {
                RenderWidth = 853, RenderHeight = 480,
                MinRenderWidth = 640, MinRenderHeight = 360,
                MaxRenderWidth = 1280, MaxRenderHeight = 720
            };
            using var service = Service(backend);
            Assert.IsTrue(service.TryGetInputSizeRange(1280, 720, DlssRRQualityMode.Quality,
                out var optimalW, out var optimalH, out var minW, out var minH, out var maxW, out var maxH,
                out var code, out var reason));
            Assert.AreEqual(0, code);
            Assert.IsEmpty(reason);
            Assert.AreEqual(854u, optimalW);
            Assert.AreEqual(480u, optimalH);
            Assert.AreEqual(640u, minW);
            Assert.AreEqual(360u, minH);
            Assert.AreEqual(1280u, maxW);
            Assert.AreEqual(720u, maxH);
            Assert.IsTrue(DlssResolutionRules.TryValidateRange(1280, 720, optimalW, optimalH,
                new DlssResolutionRange(optimalW, optimalH, minW, minH, maxW, maxH),
                DlssResolutionPreset.Quality, out _));
        }

        [Test]
        public void CustomInputValidationUsesCanonicalRejectionDetails()
        {
            var backend = new FakeDlssRRBackend
            {
                RenderWidth = 1280, RenderHeight = 720,
                MinRenderWidth = 1280, MinRenderHeight = 720,
                MaxRenderWidth = 2560, MaxRenderHeight = 1440
            };
            using var service = Service(backend);
            service.SetRequestedInputSize(1254, 706);
            Assert.IsFalse(service.TryGetOptimalSettings(2560, 1440, DlssRRQualityMode.Performance,
                out _, out _, out var code, out var reason));
            Assert.AreEqual((int)RRResult.InvalidArg, code);
            StringAssert.Contains("output=2560x1440 input=1254x706 optimal=1280x720 allowed=1280x720..2560x1440", reason);

            service.SetRequestedInputSize(1280, 720);
            Assert.IsTrue(service.TryGetOptimalSettings(2560, 1440, DlssRRQualityMode.Performance,
                out uint width, out uint height, out code, out reason));
            Assert.AreEqual(0, code);
            Assert.AreEqual(1280u, width);
            Assert.AreEqual(720u, height);

            service.SetRequestedInputSize(1255, 706);
            Assert.IsFalse(service.TryGetOptimalSettings(2560, 1440, DlssRRQualityMode.Performance,
                out _, out _, out code, out reason));
            Assert.AreEqual((int)RRResult.InvalidArg, code);
            StringAssert.Contains("input=1255x706", reason);

            service.SetRequestedInputSize(1280, 0);
            Assert.IsFalse(service.TryGetOptimalSettings(2560, 1440, DlssRRQualityMode.Performance,
                out _, out _, out code, out reason));
            Assert.AreEqual((int)RRResult.InvalidArg, code);
            StringAssert.Contains("input=1280x0", reason);
        }

        [Test]
        public void UnsupportedPresetMaskFailsQueryAndRangeReportsReason()
        {
            var backend = new FakeDlssRRBackend { RenderWidth = 1280, RenderHeight = 720 };
            using var service = new DLSSRRRuntimeService(backend,
                new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.Default), _ => { });
            service.SetPipelineRRSettings(true, true, DlssRRQualityMode.Quality, DlssRRPreset.F);
            Assert.IsFalse(service.TryGetInputSizeRange(1920, 1080, DlssRRQualityMode.Quality,
                out _, out _, out _, out _, out _, out _, out var code, out var reason));
            Assert.AreNotEqual(0, code);
            StringAssert.Contains("Unsupported quality or preset", reason);
        }

        [Test]
        public void IsSoftwareDrsPinnableMatchesRules()
        {
            foreach (var (outW, outH, inW, inH) in new[]
                     {
                         (1920u, 1080u, 1280u, 720u), (1920u, 1080u, 1600u, 900u),
                         (322u, 242u, 162u, 122u), (1920u, 1080u, 1601u, 900u),
                         (1920u, 1080u, 100u, 100u), (1919u, 1079u, 1919u, 1079u)
                     })
            {
                Assert.AreEqual(DlssResolutionRules.TrySoftwareDrsPin(outW, outH, inW, inH, out _),
                    DLSSRRRuntimeService.IsSoftwareDrsPinnable(outW, outH, inW, inH),
                    $"{outW}x{outH} <- {inW}x{inH}");
            }
        }
    }
}
