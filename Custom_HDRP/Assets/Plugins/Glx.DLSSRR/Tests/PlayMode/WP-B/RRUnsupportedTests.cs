using System.Collections;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.PlayMode.WPB
{
    public sealed class RRUnsupportedTests
    {
        [UnityTest, Category("W2AssetGate")]
        public IEnumerator UnavailableRRPreservesClassic() => CheckAssetSwitch(false);

        [UnityTest, Category("W2SRFallback"), Explicit("Requires the NVIDIA module and RTX D3D12")]
        public IEnumerator UnavailableRRPreservesConfiguredSR() => CheckAssetSwitch(true);

        static IEnumerator CheckAssetSwitch(bool sr)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            bool d3d12 = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;
            if (sr) Assert.IsTrue(d3d12);
            var savedAsset = QualitySettings.renderPipeline;
            var savedService = DlssRRServiceRegistry.Service;
            var source = (HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            Assert.IsFalse(source.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction);
            var legacy = Object.Instantiate(source);
            var optedIn = Object.Instantiate(source);
            var settings = legacy.currentPlatformRenderPipelineSettings;
            settings.supportRayTracing = false;
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = sr;
            drs.enableDLSS = sr;
            drs.DLSSUseOptimalSettings = true;
            settings.dynamicResolutionSettings = drs;
            legacy.currentPlatformRenderPipelineSettings = settings;
            settings.allowDLSSRayReconstruction = true;
            optedIn.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend { RenderWidth = 320, RenderHeight = 240 };
            using var probe = new DLSSRRRuntimeService(backend, log: Debug.Log);
            using var missing = new DLSSRRRuntimeService(log: Debug.Log);
            var go = new GameObject("RR asset gate camera") { tag = "MainCamera" };
            var camera = go.AddComponent<Camera>();
            var target = new RenderTexture(640, 480, 24, RenderTextureFormat.ARGBHalf);
            try
            {
                camera.targetTexture = target;
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.cullingMask = 0;
                var data = go.AddComponent<HDAdditionalCameraData>();
                data.allowDynamicResolution = data.allowDeepLearningSuperSampling = sr;
                data.xrRendering = false;

                Vector2Int Render(string phase, HDRenderPipelineAsset asset, DLSSRRRuntimeService service, DlssRRRequestedMode mode)
                {
                    QualitySettings.renderPipeline = asset;
                    DlssRRServiceRegistry.Register(service);
                    service.RequestedMode = mode;
                    Assert.AreSame(camera, Camera.main, phase);
                    camera.Render();
                    Assert.AreSame(asset, GraphicsSettings.currentRenderPipeline, phase);
                    var hd = HDCamera.GetOrCreate(camera);
                    Assert.AreEqual(sr, typeof(HDCamera).GetMethod("IsDLSSEnabled", flags).Invoke(hd, null), phase);
                    if (sr) WPV.CameraRegressionTests.RequireSRContext(camera);
                    Assert.IsFalse((bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", flags).GetValue(hd), phase);
                    Assert.IsFalse((bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", flags).Invoke(hd, null), phase);
                    var state = service.GetCameraSnapshot(camera.GetInstanceID());
                    Assert.AreEqual(mode, state.RequestedMode, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome, phase);
                    Assert.Zero(backend.InitializationAttempts, $"{phase}: initialization");
                    Assert.Zero(backend.ViewportAttempts, $"{phase}: viewport");
                    Assert.Zero(backend.FrameAttempts, $"{phase}: frame");
                    TestContext.WriteLine($"AssetGate phase={phase} request={mode} SR={sr} RR=False initialization=0 submissions=0");
                    return new Vector2Int(hd.actualWidth, hd.actualHeight);
                }

                var baseline = Render("legacy-off", legacy, probe, DlssRRRequestedMode.Off);
                if (!sr) Assert.AreEqual(new Vector2Int(640, 480), baseline);
                Render("legacy-requested", legacy, probe, DlssRRRequestedMode.RayReconstruction);
                Render("opted-in-off", optedIn, probe, DlssRRRequestedMode.Off);
                Render("backend-missing", optedIn, missing, DlssRRRequestedMode.RayReconstruction);
                var reason = missing.GetCameraSnapshot(camera.GetInstanceID()).FailureReason;
                StringAssert.Contains(d3d12 ? "backend unavailable" : "Windows D3D12 in the Editor or Player", reason);
                if (!d3d12)
                    Render("unsupported-api", optedIn, probe, DlssRRRequestedMode.RayReconstruction);
                Render("restored-legacy", legacy, probe, DlssRRRequestedMode.RayReconstruction);
                if (!sr) Assert.AreEqual(baseline, new Vector2Int(HDCamera.GetOrCreate(camera).actualWidth, HDCamera.GetOrCreate(camera).actualHeight));
            }
            finally
            {
                DlssRRServiceRegistry.Register(savedService);
                QualitySettings.renderPipeline = savedAsset;
                camera.targetTexture = null;
                Object.Destroy(go);
                Object.Destroy(target);
                Object.Destroy(legacy);
                Object.Destroy(optedIn);
            }
            yield return null;
        }
    }
}
