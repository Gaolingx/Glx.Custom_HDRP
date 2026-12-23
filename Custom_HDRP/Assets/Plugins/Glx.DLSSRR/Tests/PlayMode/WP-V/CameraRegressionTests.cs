using System.Collections;
using System.Linq;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.PlayMode.WPV
{
    public sealed class CameraRegressionTests
    {
        const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTest, Category("B1Classic")]
        public IEnumerator ClassicWithRROff() => RenderScene(false);

        [UnityTest, Category("B1SR"), Explicit("Requires the NVIDIA module and SR-enabled HDRP asset")]
        public IEnumerator SuperResolutionWithRROff() => RenderScene(true);

        [UnityTest, Category("WPVFakeBackend")]
        public IEnumerator CandidatePinsWithoutActivatingAndUnpins() => RenderScene(false, true);

        [UnityTest, Category("W2bSizeSwitch")]
        public IEnumerator FixedRRSizeSwitchRestoresClassicSoftwareDRS()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var oldQualityAsset = QualitySettings.renderPipeline;
            var oldService = DlssRRServiceRegistry.Service;
            Assert.IsInstanceOf<HDRenderPipelineAsset>(GraphicsSettings.currentRenderPipeline);
            var asset = Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.supportRayTracing = false;
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = true;
            drs.dynResType = DynamicResolutionType.Software;
            drs.forceResolution = false;
            drs.minPercentage = drs.maxPercentage = 75;
            settings.dynamicResolutionSettings = drs;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend();
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            using var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var go = new GameObject("W2b fixed size camera") { tag = "MainCamera" };
            var camera = go.AddComponent<Camera>();
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGBHalf);
            try
            {
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.targetTexture = target;
                camera.cullingMask = 0;
                var data = go.AddComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                data.allowDynamicResolution = true;
                data.allowDeepLearningSuperSampling = false;
                QualitySettings.renderPipeline = asset;
                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                Assert.AreSame(camera, Camera.main);
                camera.Render();
                Assert.AreSame(asset, GraphicsSettings.currentRenderPipeline);

                void Check(string phase, DlssRRRequestedMode mode, DlssRRQualityMode quality, int width, int height,
                    int expectedWidth, int expectedHeight, bool pinned)
                {
                    backend.RenderWidth = (uint)width;
                    backend.RenderHeight = (uint)height;
                    service.RequestedMode = mode;
                    service.RequestedQuality = quality;
                    camera.Render();
                    var hd = HDCamera.GetOrCreate(camera);
                    var candidate = (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd);
                    var active = (bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null);
                    var snapshot = service.GetCameraSnapshot(camera.GetInstanceID());
                    Debug.Log($"[W2b size] {phase}: {mode}/{quality}; input={hd.actualWidth}x{hd.actualHeight}; " +
                        $"output={camera.pixelWidth}x{camera.pixelHeight}; candidate={candidate}; active={active}; " +
                        $"viewport attempts={backend.ViewportAttempts}; frame attempts={backend.FrameAttempts}; reason={snapshot.FailureReason}");
                    Assert.AreEqual(new Vector2Int(1920, 1080), new Vector2Int(camera.pixelWidth, camera.pixelHeight), phase);
                    Assert.AreEqual(new Vector2Int(expectedWidth, expectedHeight), new Vector2Int(hd.actualWidth, hd.actualHeight), phase);
                    Assert.AreEqual(pinned, candidate, phase);
                    Assert.IsFalse(active, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.Zero(snapshot.LastCompletedFrame, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                }

                Check("classic baseline", DlssRRRequestedMode.Off, DlssRRQualityMode.Quality, 0, 0, 1440, 810, false);
                Check("measured Quality size replay", DlssRRRequestedMode.RayReconstruction, DlssRRQualityMode.Quality, 1280, 720, 1280, 720, true);
                Check("DLAA size replay", DlssRRRequestedMode.RayReconstruction, DlssRRQualityMode.DLAA, 1920, 1080, 1920, 1080, true);
                Check("unrepresentable size", DlssRRRequestedMode.RayReconstruction, DlssRRQualityMode.Quality, 1279, 720, 1440, 810, false);
                StringAssert.Contains("cannot be pinned", service.GetCameraSnapshot(camera.GetInstanceID()).FailureReason);
                Check("RR retry", DlssRRRequestedMode.RayReconstruction, DlssRRQualityMode.DLAA, 1920, 1080, 1920, 1080, true);
                Check("Off restored", DlssRRRequestedMode.Off, DlssRRQualityMode.DLAA, 0, 0, 1440, 810, false);
            }
            finally
            {
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                camera.targetTexture = null;
                Object.Destroy(go);
                Object.Destroy(target);
                QualitySettings.renderPipeline = oldQualityAsset;
                Object.Destroy(asset);
            }
            yield return null;
        }

        internal static object RequireSRContext(Camera camera)
        {
            var pass = typeof(HDRenderPipeline).GetField("m_DLSSPass", PrivateInstance).GetValue(RenderPipelineManager.currentPipeline);
            Assert.NotNull(pass);
            var states = (IDictionary)pass.GetType().GetField("m_CameraStates", PrivateInstance).GetValue(pass);
            var state = states[camera.GetInstanceID()];
            Assert.NotNull(state);
            var views = (IList)state.GetType().GetProperty("ViewStates").GetValue(state);
            var context = views[0].GetType().GetProperty("DLSSContext").GetValue(views[0]);
            Assert.NotNull(context);
            return context;
        }

        static IEnumerator RenderScene(bool sr, bool candidate = false)
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var oldService = DlssRRServiceRegistry.Service;
            var backend = new FakeDlssRRBackend();
            var service = new FakeDlssRRRuntimeService(backend);
            AsyncOperation unload;
            try
            {
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>()).First(c => c.isActiveAndEnabled);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = sr;
                data.allowDeepLearningSuperSampling = sr;
                service.RequestedMode = sr ? DlssRRRequestedMode.SuperResolution : DlssRRRequestedMode.Off;
                DlssRRServiceRegistry.Register(service);
                data.customRenderingSettings = true;
                data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.CustomPass, true);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(int)FrameSettingsField.CustomPass] = true;
                var volume = new GameObject("B1 camera probe").AddComponent<CustomPassVolume>();
                volume.isGlobal = true;
                volume.targetCamera = camera;
                volume.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
                volume.AddPassOfType(typeof(CameraColorFormatProbePass));
                object firstContext = null;
                if (candidate)
                {
                    Assert.AreSame(camera, Camera.main);
                    backend.RenderWidth = (uint)camera.pixelWidth / 2;
                    backend.RenderHeight = (uint)camera.pixelHeight / 2;
                }
                for (int i = 0; i < 3; i++)
                {
                    bool pin = candidate && i == 0;
                    if (candidate)
                        service.RequestedMode = i < 2 ? DlssRRRequestedMode.RayReconstruction : DlssRRRequestedMode.Off;
                    CameraColorFormatProbePass.Reset();
                    if (candidate) Debug.Log($"[WPV] Candidate manual render begin phase={i} frame={Time.frameCount} camera={camera.GetInstanceID()}");
                    camera.Render();
                    if (candidate) Debug.Log($"[WPV] Candidate manual render returned phase={i} frame={Time.frameCount}");
                    Assert.IsTrue(CameraColorFormatProbePass.Captured);
                    Assert.AreEqual(camera.GetInstanceID(), CameraColorFormatProbePass.CameraId);
                    var hd = HDCamera.GetOrCreate(camera);
                    Assert.AreEqual(sr, typeof(HDAdditionalCameraData).GetField("cameraCanRenderDLSS", PrivateInstance).GetValue(data));
                    if (sr)
                    {
                        var context = RequireSRContext(camera);
                        if (i == 0) firstContext = context;
                        else Assert.AreSame(firstContext, context);
                    }
                    else
                    {
                        Assert.AreEqual(pin ? camera.pixelWidth / 2 : camera.pixelWidth, hd.actualWidth);
                        Assert.AreEqual(pin ? camera.pixelHeight / 2 : camera.pixelHeight, hd.actualHeight);
                        Assert.AreEqual(pin, typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd));
                        Assert.AreEqual(false, typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null));
                        if (pin)
                        {
                            Assert.IsFalse(hd.frameSettings.IsEnabled(FrameSettingsField.Antialiasing));
                            Assert.AreNotEqual(Vector4.zero, hd.taaJitter);
                        }
                    }
                    Assert.AreEqual(0, backend.FrameAttempts + backend.ViewportAttempts);
                    Debug.Log($"[B1] SR={sr} frame={i} camera={camera.name} input={hd.actualWidth}x{hd.actualHeight} output={camera.pixelWidth}x{camera.pixelHeight} color={CameraColorFormatProbePass.Format} jitter={hd.taaJitter} RR submissions=0");
                    yield return null;
                }
            }
            finally
            {
                DlssRRServiceRegistry.Unregister(service);
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
            Debug.Log($"[WPV] Sponza unloaded frame={Time.frameCount}");
        }
    }
}
