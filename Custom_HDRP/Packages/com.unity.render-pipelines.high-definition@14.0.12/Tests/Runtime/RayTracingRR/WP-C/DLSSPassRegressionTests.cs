using System;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using NUnit.Framework;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.HighDefinition.Tests
{
    public class DLSSPassRegressionTests
    {
        // No registry mutation: a capability probe must never enter the submission API.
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
        public void NoSR_FacadeIsInertEvenWithRRCapability(bool supported)
        {
            Assert.IsFalse(DLSSPass.SupportsRayReconstruction(null));
            var service = new FakeService { supported = supported, RequestedMode = DlssRRRequestedMode.RayReconstruction };
            var pass = new DLSSPass(new DLSSPass.Features(false, DLSSPass.SupportsRayReconstruction(service)));
            Assert.AreEqual(1, service.probes);
            Assert.AreEqual(supported, pass.features.rayReconstruction);
            Assert.IsFalse(pass.features.superResolution);
            var settings = new GlobalDynamicResolutionSettings { minPercentage = 47, maxPercentage = 81 };
            pass.BeginFrame(null);
            pass.SetupDRSScaling(true, null, null, ref settings);
            pass.Render(default, default, null);
            Assert.AreEqual(47, settings.minPercentage);
            Assert.AreEqual(81, settings.maxPercentage);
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
        public void ClassicToSRAndBack_PreservesInjectionAndCameraOverrides()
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
                // Mirror the component binding in HDCamera.Update without running a pipeline frame.
                typeof(HDCamera).GetField("m_AdditionalCameraData", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(hd, data);
                var classic = hd.IsTAAUEnabled() ? DynamicResolutionHandler.UpsamplerScheduleType.BeforePost : DynamicResolutionHandler.UpsamplerScheduleType.AfterPost;
                Assert.IsFalse(hd.IsDLSSEnabled());
                Assert.AreEqual(classic, hd.UpsampleSyncPoint());
                var parameters = new DLSSPass.Parameters { hdCamera = hd };
                parameters.drsSettings.DLSSSharpness = 0.35f;
                data.cameraCanRenderDLSS = true;
                Assert.IsTrue(hd.IsDLSSEnabled());
                Assert.IsFalse(hd.IsTAAUEnabled());
                Assert.AreEqual(HDRenderPipeline.currentAsset.currentPlatformRenderPipelineSettings.dynamicResolutionSettings.DLSSInjectionPoint, hd.UpsampleSyncPoint());
                data.deepLearningSuperSamplingSharpening = 0.8f;
                data.deepLearningSuperSamplingUseCustomAttributes = false;
                Assert.AreEqual(0.35f, DLSSPass.GetSRSharpness(parameters));
                data.deepLearningSuperSamplingUseCustomAttributes = true;
                Assert.AreEqual(0.8f, DLSSPass.GetSRSharpness(parameters));
                data.cameraCanRenderDLSS = false;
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

        sealed class FakeView : DLSSPass.ViewStateBase
        {
            public object context;
            public override void Cleanup(CommandBuffer cmdBuffer) => context = null;
        }

        [Test]
        public void SR_ViewContextRetainedUntilCleanup_ThenReacquiredClean()
        {
            var state = new DLSSPass.CameraState<FakeView>();
            try
            {
                Assert.IsTrue(state.EnsureViews(1, null));
                var context = new object();
                state.ViewStates[0].context = context;
                Assert.IsFalse(state.EnsureViews(1, null));
                Assert.AreSame(context, state.ViewStates[0].context);
                state.Cleanup(null);
                Assert.IsNull(state.ViewStates);
                Assert.IsTrue(state.EnsureViews(1, null));
                Assert.IsNull(state.ViewStates[0].context);
                Assert.IsTrue(state.EnsureViews(2, null));
                Assert.AreEqual(2, state.ViewStates.Count);
            }
            finally
            {
                state.Cleanup(null);
            }
        }

        sealed class MaskPass
        {
            public DLSSPass.CameraResourcesHandles handles;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SR_RenderGraphResolvesOptionalBiasMask(bool withMask)
        {
            var graph = new RenderGraph("SR mask regression");
            var color = RTHandles.Alloc(Texture2D.whiteTexture);
            var mask = RTHandles.Alloc(Texture2D.blackTexture);
            var cmd = CommandBufferPool.Get();
            DLSSPass.CameraResources resolved = default;
            try
            {
                using (graph.RecordAndExecute(new RenderGraphParameters { commandBuffer = cmd, executionName = "SR mask" }))
                using (var builder = graph.AddRenderPass<MaskPass>("Resolve SR textures", out var pass))
                {
                    var input = builder.ReadTexture(graph.ImportTexture(color));
                    pass.handles.resources = new DLSSPass.ViewResourceHandles
                    {
                        source = input, depth = input, motionVectors = input, output = input,
                        biasColorMask = withMask ? builder.ReadTexture(graph.ImportTexture(mask)) : TextureHandle.nullHandle
                    };
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc((MaskPass data, RenderGraphContext _) => resolved = DLSSPass.GetCameraResources(data.handles));
                }
                Assert.AreSame(Texture2D.whiteTexture, resolved.resources.source);
                Assert.AreSame(withMask ? Texture2D.blackTexture : null, resolved.resources.biasColorMask);
            }
            finally
            {
                graph.Cleanup();
                color.Release();
                mask.Release();
                CommandBufferPool.Release(cmd);
            }
        }
    }
}
