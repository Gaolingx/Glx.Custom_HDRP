using System;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using NUnit.Framework;

namespace UnityEngine.Rendering.HighDefinition.Tests
{
    public class DLSSPassRegressionTests
    {
        sealed class FakeService : IDlssRRRuntimeService
        {
            public bool supported;
            public int probes;
            public DlssRRRequestedMode RequestedMode { get; set; }
            public DlssRRQualityMode RequestedQuality { get; set; }
            public DlssRRPreset RequestedPreset { get; set; }
            public bool QuerySupport(out int code, out string reason)
            {
                ++probes;
                code = supported ? 0 : -1;
                reason = supported ? null : "Unsupported";
                return supported;
            }

            public bool TryGetOptimalSettings(uint w, uint h, DlssRRQualityMode mode, out uint rw, out uint rh, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryGetCoverageProfile(int id, out DlssRRContentProfileSnapshot profile, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryGetVram(int id, out ulong bytes, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint id, DlssRRViewportDesc viewport, out DlssRRRenderEventTicket ticket, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryGetSubmissionResult(int id, out DlssRRExecutionOutcome outcome, out int code, out string reason) => throw new InvalidOperationException();
            public DlssRRServiceSnapshot GetCameraSnapshot(int id) => throw new InvalidOperationException();
            public void RequestResetHistory(int id) => throw new InvalidOperationException();
            public void RequestRetry(int id) => throw new InvalidOperationException();
            public void ReportCameraState(int id, DlssRRActiveMode mode, DlssRRAvailability availability, DlssRRExecutionOutcome outcome, int code, string reason) => throw new InvalidOperationException();
        }

        [TestCase(DlssRRRequestedMode.Off)]
        [TestCase(DlssRRRequestedMode.SuperResolution)]
        public void NonRRRequestsDoNotProbeTheBackend(DlssRRRequestedMode mode)
        {
            var service = new FakeService { supported = true, RequestedMode = mode };
            Assert.IsFalse(DLSSPass.SupportsRayReconstruction(service));
            Assert.AreEqual(0, service.probes);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RRCapabilityProbeIsIndependentOfSR(bool supported)
        {
            Assert.IsFalse(DLSSPass.SupportsRayReconstruction(null));
            var service = new FakeService { supported = supported, RequestedMode = DlssRRRequestedMode.RayReconstruction };
            Assert.AreEqual(supported, DLSSPass.SupportsRayReconstruction(service));
            Assert.AreEqual(1, service.probes);
            Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
        }

        [Test]
        public void SR_AutomaticDRS_UsesIntersectionAndSmallerSuggestedRatio()
        {
            var settings = new GlobalDynamicResolutionSettings { DLSSSharpness = 0.4f };
            var viewport = new Rect(20, 30, 2000, 1000);
            DLSSPass.ApplySRLimits(ref settings, viewport, 800, 500, 1600, 900);
            Assert.AreEqual(50f, settings.minPercentage, 0.001f);
            Assert.AreEqual(80f, settings.maxPercentage, 0.001f);
            Assert.AreEqual(60f, DLSSPass.GetSRScale(1400, 600, viewport), 0.001f);
            Assert.AreEqual(0.4f, settings.DLSSSharpness);
        }

        [Test]
        public void ClassicToSRAndBack_PreservesConfiguredInjection()
        {
            if (HDRenderPipeline.currentAsset == null)
                Assert.Ignore("Requires an active HDRP asset for the SR injection point.");

            var go = new GameObject("DLSS camera regression");
            HDCamera hd = null;
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.enabled = false;
                var data = go.AddComponent<HDAdditionalCameraData>();
                hd = new HDCamera(camera);
                typeof(HDCamera).GetField("m_AdditionalCameraData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(hd, data);
                var classic = hd.IsTAAUEnabled() ? DynamicResolutionHandler.UpsamplerScheduleType.BeforePost : DynamicResolutionHandler.UpsamplerScheduleType.AfterPost;
                Assert.IsFalse(hd.IsDLSSEnabled());
                Assert.AreEqual(classic, hd.UpsampleSyncPoint());
                data.streamlineSRRouteActive = true;
                Assert.IsTrue(hd.IsDLSSEnabled());
                Assert.IsFalse(hd.IsTAAUEnabled());
                Assert.AreEqual(HDRenderPipeline.currentAsset.currentPlatformRenderPipelineSettings.dynamicResolutionSettings.DLSSInjectionPoint, hd.UpsampleSyncPoint());
                data.streamlineSRRouteActive = false;
                Assert.IsFalse(hd.IsDLSSEnabled());
                Assert.AreEqual(classic, hd.UpsampleSyncPoint());
            }
            finally
            {
                if (hd != null)
                    typeof(HDCamera).GetMethod("Dispose", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hd, null);
                CoreUtils.Destroy(go);
            }
        }
    }
}
