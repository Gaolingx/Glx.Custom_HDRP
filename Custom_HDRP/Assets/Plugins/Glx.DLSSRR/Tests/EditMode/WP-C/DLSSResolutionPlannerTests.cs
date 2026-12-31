using System;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;

namespace UnityEngine.Rendering.HighDefinition.Tests
{
    public sealed class DLSSResolutionPlannerTests
    {
        sealed class RangeBackend : IDlssRRBackend, IDlssRRRenderSizeRangeBackend
        {
            public uint OptimalW = 1280, OptimalH = 720;
            public uint MinW = 1280, MinH = 720;
            public uint MaxW = 2560, MaxH = 1440;
            public bool DlaaEchoOutput;
            public bool FailRange;
            public int RangeFailureCode;
            public string RangeFailureReason = "";
            public DlssRRQualityMode LastMode;
            public DlssRRPreset LastPreset;

            public bool TryInitialize(out int failureCode, out string reason) { failureCode = 0; reason = ""; return true; }
            public bool QuerySupport(out int failureCode, out string reason) { failureCode = 0; reason = ""; return true; }
            public bool TryGetOptimalSettings(uint outputWidth, uint outputHeight, DlssRRQualityMode mode,
                out uint renderWidth, out uint renderHeight, out int failureCode, out string reason)
            {
                renderWidth = OptimalW; renderHeight = OptimalH; failureCode = 0; reason = ""; return true;
            }
            public bool TryGetOptimalSettingsRange(uint outputWidth, uint outputHeight, DlssRRQualityMode mode, DlssRRPreset preset,
                out uint optimalWidth, out uint optimalHeight, out uint minWidth, out uint minHeight,
                out uint maxWidth, out uint maxHeight, out int failureCode, out string reason)
            {
                LastMode = mode; LastPreset = preset;
                optimalWidth = optimalHeight = minWidth = minHeight = maxWidth = maxHeight = 0;
                if (FailRange)
                {
                    failureCode = RangeFailureCode;
                    reason = RangeFailureReason;
                    return false;
                }
                if (DlaaEchoOutput && mode == DlssRRQualityMode.DLAA)
                {
                    optimalWidth = outputWidth; optimalHeight = outputHeight;
                    minWidth = maxWidth = outputWidth; minHeight = maxHeight = outputHeight;
                }
                else
                {
                    optimalWidth = OptimalW; optimalHeight = OptimalH;
                    minWidth = MinW; minHeight = MinH; maxWidth = MaxW; maxHeight = MaxH;
                }
                failureCode = 0; reason = "";
                return true;
            }
            public bool TryGetVram(int cameraId, out ulong estimatedVramBytes, out int failureCode, out string reason)
            { estimatedVramBytes = 0; failureCode = 0; reason = ""; return true; }
            public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport,
                out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
            { ticket = default; failureCode = 0; reason = ""; return false; }
            public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket,
                out int failureCode, out string reason)
            { ticket = default; failureCode = 0; reason = ""; return false; }
            public bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome,
                out int failureCode, out string reason)
            { outcome = default; failureCode = 0; reason = ""; return false; }
        }

        static DLSSRRRuntimeService Service(RangeBackend backend, DlssResolutionPreset preset) =>
            Service(backend, DlssResolutionRules.ToRrMode(preset));

        static DLSSRRRuntimeService Service(RangeBackend backend, DlssRRQualityMode quality)
        {
            var service = new DLSSRRRuntimeService(backend, new DlssRRRequirements(1, 1, 16384, 16384, 0xFF), _ => { });
            service.SetPipelineRRSettings(true, true, quality, DlssRRPreset.Default);
            return service;
        }

        static DlssResolutionSelection Selection(in RenderPipelineSettings pipeline) =>
            DLSSResolutionPlanner.ResolveSelection(in pipeline);

        [Test]
        public void DefaultSettingsResolveToPresetPerformanceAndSyntheticProfile()
        {
            var settings = RenderPipelineSettings.NewDefault();
            Assert.AreEqual(DlssResolutionMode.Preset, settings.dlssResolutionMode);
            Assert.AreEqual(DlssResolutionPreset.Performance, settings.dlssResolutionPreset);
            Assert.AreEqual(0.5f, settings.dlssResolutionCustomScale);
            Assert.IsFalse(settings.dlssRRUseCustomContentProfile);
            var selection = Selection(in settings);
            Assert.AreEqual(DlssResolutionMode.Preset, selection.Source);
            Assert.AreEqual(DlssResolutionPreset.Performance, selection.Preset);

            settings.dlssResolutionMode = DlssResolutionMode.CustomScale;
            settings.dlssResolutionCustomScale = 0.49f;
            settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
            selection = Selection(in settings);
            Assert.AreEqual(DlssResolutionMode.CustomScale, selection.Source);
            Assert.AreEqual(DlssResolutionPreset.Quality, selection.Preset);
            Assert.AreEqual(0.49f, selection.Scale);
        }

        [Test]
        public void RrPresetPlansSdkOptimalEvenInputAndPins()
        {
            var backend = new RangeBackend { OptimalW = 1279, OptimalH = 719, MinW = 1278, MinH = 718, MaxW = 1280, MaxH = 722 };
            using var service = Service(backend, DlssResolutionPreset.Performance);
            var selection = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.Performance, 0f);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanRR(service, 2560, 1440, in selection, out var plan), plan.Rejection.Detail);
            Assert.IsTrue(plan.IsValid);
            Assert.AreEqual(1280u, plan.InputWidth);
            Assert.AreEqual(720u, plan.InputHeight);
            Assert.AreEqual(DlssRRQualityMode.Performance, backend.LastMode);
            Assert.Greater(plan.ForcedPercentage, 10f);
            Assert.AreEqual(DlssResolutionRejectionCode.None, plan.Rejection.Code);
        }

        [Test]
        public void RrCustom049At2560x1440RejectedAnd05Recovers()
        {
            var backend = new RangeBackend { OptimalW = 1280, OptimalH = 720, MinW = 1280, MinH = 720, MaxW = 2560, MaxH = 1440 };
            using var service = Service(backend, DlssResolutionPreset.Performance);
            var rejectedSelection = new DlssResolutionSelection(DlssResolutionMode.CustomScale, DlssResolutionPreset.Performance, 0.49f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanRR(service, 2560, 1440, in rejectedSelection, out var rejected));
            Assert.AreEqual(DlssResolutionRejectionCode.InputOutOfRange, rejected.Rejection.Code);
            Assert.AreEqual(
                "output=2560x1440 scale=0.49 input=1254x706 optimal=1280x720 allowed=1280x720..2560x1440",
                rejected.Rejection.Detail);
            Assert.AreEqual(1254u, rejected.InputWidth);
            Assert.AreEqual(706u, rejected.InputHeight);

            var recoveredSelection = new DlssResolutionSelection(DlssResolutionMode.CustomScale, DlssResolutionPreset.Performance, 0.5f);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanRR(service, 2560, 1440, in recoveredSelection, out var recovered),
                recovered.Rejection.Detail);
            Assert.IsTrue(recovered.IsValid);
            Assert.AreEqual(1280u, recovered.InputWidth);
            Assert.AreEqual(720u, recovered.InputHeight);
            Assert.Greater(recovered.ForcedPercentage, 10f);
        }

        [Test]
        public void RrCustomRejectsInvalidScaleDlaaMismatchAndUnpinnable()
        {
            var backend = new RangeBackend { OptimalW = 1280, OptimalH = 720, MinW = 640, MinH = 360, MaxW = 1920, MaxH = 1080 };
            using var service = Service(backend, DlssResolutionPreset.Quality);
            foreach (float scale in new[] { 0f, -1f, 1.01f, float.NaN })
            {
                var invalid = new DlssResolutionSelection(DlssResolutionMode.CustomScale, DlssResolutionPreset.Quality, scale);
                Assert.IsFalse(DLSSResolutionPlanner.TryPlanRR(service, 1920, 1080, in invalid, out var plan));
                Assert.AreEqual(DlssResolutionRejectionCode.InvalidScale, plan.Rejection.Code);
                StringAssert.Contains("scale=", plan.Rejection.Detail);
            }

            backend.DlaaEchoOutput = true;
            using (var dlaaService = Service(backend, DlssResolutionPreset.DLAA))
            {
                var dlaa = new DlssResolutionSelection(DlssResolutionMode.CustomScale, DlssResolutionPreset.DLAA, 0.5f);
                Assert.IsFalse(DLSSResolutionPlanner.TryPlanRR(dlaaService, 1920, 1080, in dlaa, out var plan));
                Assert.AreEqual(DlssResolutionRejectionCode.InputOutOfRange, plan.Rejection.Code);
                StringAssert.Contains("input=960x540", plan.Rejection.Detail);
            }

            var unpinnableBackend = new RangeBackend { OptimalW = 100, OptimalH = 100, MinW = 100, MinH = 100, MaxW = 100, MaxH = 100 };
            using var unpinnableService = Service(unpinnableBackend, DlssResolutionPreset.Quality);
            var preset = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.Quality, 0f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanRR(unpinnableService, 1920, 1080, in preset, out var unpinned));
            Assert.AreEqual(DlssResolutionRejectionCode.NotPinnable, unpinned.Rejection.Code);
            StringAssert.Contains("output=1920x1080 input=100x100", unpinned.Rejection.Detail);
        }

        [Test]
        public void SinglePointOddOptimalFallsBackToNextEvenForRrAndSr()
        {
            var backend = new RangeBackend { OptimalW = 853, OptimalH = 480, MinW = 853, MinH = 480, MaxW = 853, MaxH = 480 };
            using var service = Service(backend, DlssResolutionPreset.UltraPerformance);
            var preset = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.UltraPerformance, 0f);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanRR(service, 2560, 1440, in preset, out var plan), plan.Rejection.Detail);
            Assert.AreEqual(854u, plan.InputWidth);
            Assert.AreEqual(480u, plan.InputHeight);
            AssertPinnedSize(2560, 1440, plan);
            Assert.IsTrue(service.TryGetOptimalSettings(2560, 1440, DlssRRQualityMode.UltraPerformance,
                out uint width, out uint height, out _, out _));
            Assert.AreEqual(plan.InputWidth, width);
            Assert.AreEqual(plan.InputHeight, height);

            Assert.AreEqual(854u, plan.Range.MaxWidth);
            var rawRange = new DlssResolutionRange(853, 480, 853, 480, 853, 480);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanSR(in preset, 2560, 1440, in rawRange, out var srPlan), srPlan.Rejection.Detail);
            Assert.AreEqual(854u, srPlan.InputWidth);
            Assert.AreEqual(480u, srPlan.InputHeight);
            AssertPinnedSize(2560, 1440, srPlan);
            Assert.IsTrue(srPlan.Range.IsValid);
            Assert.IsTrue(DLSSResolutionPlanner.TryVerifyPinnedInput(in srPlan, 2560, 1440, 854, 480, out _));
            Assert.IsTrue(DLSSResolutionPlanner.TryVerifyPinnedInput(in plan, 2560, 1440, 854, 480, out _));
            Assert.IsFalse(DLSSResolutionPlanner.TryVerifyPinnedInput(in srPlan, 2560, 1440, 852, 480, out _));

            Assert.IsFalse(DLSSResolutionPlanner.TryResolveInput(in preset, 853, 1440, in rawRange, "RR",
                out _, out _, out var rejection));
            Assert.AreEqual(DlssResolutionRejectionCode.InputOutOfRange, rejection.Code);
        }

        [Test]
        public void SrDlaaPinsFullOutputEvenWhenSdkMinIsBelowOutput()
        {
            var dlaaWindow = new DlssResolutionRange(2560, 1440, 2534, 1426, 2560, 1440);
            var preset = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.DLAA, 0f);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanSR(in preset, 2560, 1440, in dlaaWindow, out var plan), plan.Rejection.Detail);
            Assert.AreEqual(2560u, plan.InputWidth);
            Assert.AreEqual(1440u, plan.InputHeight);
            Assert.AreEqual(100f, plan.ForcedPercentage);
            Assert.IsTrue(DLSSResolutionPlanner.TryVerifyPinnedInput(in plan, 2560, 1440, 2560, 1440, out _));

            var custom = new DlssResolutionSelection(DlssResolutionMode.CustomScale, DlssResolutionPreset.DLAA, 0.5f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanSR(in custom, 2560, 1440, in dlaaWindow, out var rejected));
            Assert.AreEqual(DlssResolutionRejectionCode.InputOutOfRange, rejected.Rejection.Code);
        }

        [Test]
        public void RrPresetReportsUnsupportedPresetAndSdkFailure()
        {
            var backend = new RangeBackend();
            using var service = Service(backend, DlssResolutionPreset.Quality);
            var unsupported = new DlssResolutionSelection(DlssResolutionMode.Preset, (DlssResolutionPreset)99, 0f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanRR(service, 1920, 1080, in unsupported, out var presetPlan));
            Assert.AreEqual(DlssResolutionRejectionCode.UnsupportedPreset, presetPlan.Rejection.Code);
            StringAssert.Contains("preset=99", presetPlan.Rejection.Detail);

            backend.FailRange = true;
            backend.RangeFailureCode = 4;
            backend.RangeFailureReason = "Invalid optimal size range";
            var selection = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.Quality, 0f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanRR(service, 1920, 1080, in selection, out var failed));
            Assert.AreEqual(DlssResolutionRejectionCode.OptimalRejected, failed.Rejection.Code);
            StringAssert.Contains("output=1920x1080", failed.Rejection.Detail);

            Assert.IsFalse(DLSSResolutionPlanner.TryPlanRR(service, 0, 1080, in selection, out var size));
            Assert.AreEqual(DlssResolutionRejectionCode.SizeNotRepresentable, size.Rejection.Code);
        }

        [Test]
        public void RrQualityOverrideFromServiceChangesEffectivePreset()
        {
            var backend = new RangeBackend { DlaaEchoOutput = true };
            using var service = Service(backend, DlssResolutionPreset.Performance);
            service.RequestedQuality = DlssRRQualityMode.DLAA;
            var selection = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.Performance, 0f);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanRR(service, 1920, 1080, in selection, out var plan), plan.Rejection.Detail);
            Assert.AreEqual(DlssResolutionPreset.DLAA, plan.Selection.Preset);
            Assert.AreEqual(1920u, plan.InputWidth);
            Assert.AreEqual(1080u, plan.InputHeight);
            Assert.AreEqual(DlssRRQualityMode.DLAA, backend.LastMode);
        }

        static void AssertPinnedSize(int outputWidth, int outputHeight, in DlssResolutionPlan plan)
        {
            // Mirrors DynamicResolutionHandler software DRS: clamp the forced fraction, ceil, then round up to even.
            float scale = Mathf.Clamp(plan.ForcedPercentage / 100f, 0.1f, 1.5f);
            uint width = (uint)Mathf.Min(outputWidth, (Mathf.CeilToInt(outputWidth * scale) + 1) & ~1);
            uint height = (uint)Mathf.Min(outputHeight, (Mathf.CeilToInt(outputHeight * scale) + 1) & ~1);
            Assert.AreEqual(plan.InputWidth, width);
            Assert.AreEqual(plan.InputHeight, height);
        }

        [Test]
        public void SrPresetAndCustomBothPinSdkOptimalWithSoftwareDrs()
        {
            var preset = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.UltraPerformance, 0f);
            var range = new DlssResolutionRange(640, 360, 640, 360, 640, 360);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanSR(in preset, 1920, 1080, in range, out var presetPlan),
                presetPlan.Rejection.Detail);
            Assert.AreEqual(640u, presetPlan.InputWidth);
            Assert.AreEqual(360u, presetPlan.InputHeight);
            Assert.Greater(presetPlan.ForcedPercentage, 10f);
            AssertPinnedSize(1920, 1080, presetPlan);

            var custom = new DlssResolutionSelection(DlssResolutionMode.CustomScale, DlssResolutionPreset.Quality, 0.5f);
            var customRange = new DlssResolutionRange(1280, 720, 960, 540, 1920, 1080);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanSR(in custom, 1920, 1080, in customRange, out var customPlan),
                customPlan.Rejection.Detail);
            Assert.AreEqual(960u, customPlan.InputWidth);
            Assert.AreEqual(540u, customPlan.InputHeight);
            Assert.Greater(customPlan.ForcedPercentage, 10f);
            AssertPinnedSize(1920, 1080, customPlan);
        }

        [Test]
        public void SrPresetQualityPinsExact1280x720InsteadOfCeilOvershoot()
        {
            var preset = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.Quality, 0f);
            var range = new DlssResolutionRange(1280, 720, 960, 540, 1920, 1080);
            Assert.IsTrue(DLSSResolutionPlanner.TryPlanSR(in preset, 1920, 1080, in range, out var plan), plan.Rejection.Detail);
            Assert.AreEqual(1280u, plan.InputWidth);
            Assert.AreEqual(720u, plan.InputHeight);
            AssertPinnedSize(1920, 1080, plan);
        }

        [Test]
        public void SrCustom049At2560x1440RejectedWithDetailAndInvalidInputsMapToRejectionCodes()
        {
            var range = new DlssResolutionRange(1280, 720, 1280, 720, 2560, 1440);
            var custom = new DlssResolutionSelection(DlssResolutionMode.CustomScale, DlssResolutionPreset.UltraPerformance, 0.49f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanSR(in custom, 2560, 1440, in range, out var rejected));
            Assert.AreEqual(DlssResolutionRejectionCode.InputOutOfRange, rejected.Rejection.Code);
            Assert.AreEqual(
                "output=2560x1440 scale=0.49 input=1254x706 optimal=1280x720 allowed=1280x720..2560x1440",
                rejected.Rejection.Detail);
            Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.InputExtentOutOfRange,
                DLSSResolutionPlanner.MapStreamlineSRRejection(rejected.Rejection.Code));

            var badScale = new DlssResolutionSelection(DlssResolutionMode.CustomScale, DlssResolutionPreset.Quality, 0f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanSR(in badScale, 1920, 1080, in range, out var scalePlan));
            Assert.AreEqual(DlssResolutionRejectionCode.InvalidScale, scalePlan.Rejection.Code);

            var badPreset = new DlssResolutionSelection(DlssResolutionMode.Preset, (DlssResolutionPreset)99, 0f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanSR(in badPreset, 1920, 1080, in range, out var presetPlan));
            Assert.AreEqual(DlssResolutionRejectionCode.UnsupportedPreset, presetPlan.Rejection.Code);

            var invalidRange = new DlssResolutionRange(0, 0, 0, 0, 0, 0);
            var ok = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.Performance, 0f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanSR(in ok, 1920, 1080, in invalidRange, out var optimalPlan));
            Assert.AreEqual(DlssResolutionRejectionCode.OptimalRejected, optimalPlan.Rejection.Code);
            Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.OptimalSettingsRejected,
                DLSSResolutionPlanner.MapStreamlineSRRejection(optimalPlan.Rejection.Code));

            var zero = new DlssResolutionSelection(DlssResolutionMode.Preset, DlssResolutionPreset.Performance, 0f);
            Assert.IsFalse(DLSSResolutionPlanner.TryPlanSR(in zero, 0, 1080, in range, out var sizePlan));
            Assert.AreEqual(DlssResolutionRejectionCode.SizeNotRepresentable, sizePlan.Rejection.Code);
            Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.InvalidOutputExtent,
                DLSSResolutionPlanner.MapStreamlineSRRejection(sizePlan.Rejection.Code));
            Assert.AreEqual(HDRenderPipeline.StreamlineSRRejection.None, DLSSResolutionPlanner.MapStreamlineSRRejection(DlssResolutionRejectionCode.None));
        }

        [Test]
        public void PipelineSettingsPushResolutionPresetAndInlineProfileIntoRuntimeService()
        {
            var pipeline = RenderPipelineSettings.NewDefault();
            pipeline.allowDLSSRayReconstruction = true;
            pipeline.allowDLSSRRPresent = true;
            pipeline.dlssResolutionPreset = DlssResolutionPreset.UltraPerformance;
            pipeline.dlssRRPreset = DlssRRPreset.F;
            pipeline.dlssRRUseCustomContentProfile = true;
            pipeline.dlssRRContentProfileId = 7;
            pipeline.dlssRRContentProfileVersion = 2;
            pipeline.dlssRRContentProfileProducerVersion = 1;
            pipeline.dlssRRContentSupportedClasses = DlssRRRenderableClass.DeferredLit;
            pipeline.dlssRRContentTransparencyPolicy = DlssRRTransparencyPolicy.Unsupported;
            pipeline.dlssRRContentSssGuideExpected = false;
            pipeline.dlssRRContentRtSssGuideExpected = false;
            pipeline.dlssRRContentSpecularHitDistanceExpected = true;

            var backend = new RangeBackend();
            using var service = Service(backend, DlssResolutionPreset.Quality);
            var apply = typeof(HDRenderPipeline).GetMethod("ApplyPipelineRRSettings", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(apply);
            apply.Invoke(null, new object[] { service, pipeline });
            Assert.AreEqual(DlssRRQualityMode.UltraPerformance, service.RequestedQuality);
            Assert.AreEqual(DlssRRPreset.F, service.RequestedPreset);
            Assert.IsTrue(service.HasCustomContentProfile);
            Assert.AreEqual(7UL, service.PipelineContentProfile.ProfileId);
            Assert.IsTrue(service.CertifyContent(1, 7, 2, 1, Array.Empty<ulong>()));

            pipeline.dlssRRContentProfileId = 0;
            apply.Invoke(null, new object[] { service, pipeline });
            Assert.IsFalse(service.TryGetCoverageProfile(1, out _, out int code, out string reason));
            Assert.AreEqual(3, code);
            Assert.AreEqual("Invalid RR profile identity", reason);

            pipeline.dlssRRContentProfileId = 7;
            apply.Invoke(null, new object[] { service, pipeline });
            Assert.IsTrue(service.TryGetCoverageProfile(1, out var profile, out code, out _));
            Assert.AreEqual(0, code);
            Assert.AreEqual(7UL, profile.ProfileId);
            Assert.AreEqual(2u, profile.Version);
            Assert.AreEqual(DlssRRRenderableClass.DeferredLit, profile.SupportedClasses);
            Assert.IsTrue(profile.SpecularHitDistanceExpected);
        }
    }
}
