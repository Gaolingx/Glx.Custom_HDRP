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
            settings.allowDLSSRayReconstruction = true;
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

        [UnityTest, Category("C5SpatialFallback")]
        public IEnumerator RejectedCandidateRestoresOutputWithPost() => CheckSpatialFallback(true);

        [UnityTest, Category("C5SpatialFallback")]
        public IEnumerator RejectedCandidateRestoresOutputWithoutPostOrAA() => CheckSpatialFallback(false);

        static IEnumerator CheckSpatialFallback(bool postProcess)
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var oldQualityAsset = QualitySettings.renderPipeline;
            var oldService = DlssRRServiceRegistry.Service;
            var oldActiveTarget = RenderTexture.active;
            var asset = Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.supportRayTracing = false;
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = true;
            drs.dynResType = DynamicResolutionType.Software;
            drs.forceResolution = true;
            drs.forcedPercentage = 100;
            settings.dynamicResolutionSettings = drs;
            asset.currentPlatformRenderPipelineSettings = settings;

            const int width = 322;
            const int height = 242;
            var backend = new FakeDlssRRBackend { RenderWidth = 162, RenderHeight = 122 };
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384, 1u << (int)DlssRRPreset.F);
            using var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log) { RequestedPreset = DlssRRPreset.F };
            var go = new GameObject("C5 spatial fallback camera") { tag = "MainCamera" };
            var camera = go.AddComponent<Camera>();
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBHalf);
            var readback = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
            var graphField = typeof(HDRenderPipeline).GetField("m_RenderGraph", PrivateInstance);
            var graphType = graphField.FieldType;
            var requireDebugData = graphType.GetProperty("requireDebugData", BindingFlags.Static | BindingFlags.NonPublic);
            var oldRequireDebugData = requireDebugData.GetValue(null);
            try
            {
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.targetTexture = target;
                camera.cullingMask = 0;
                var data = go.AddComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                data.allowDynamicResolution = true;
                data.allowDeepLearningSuperSampling = false;
                data.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                data.backgroundColorHDR = new Color(0.25f, 0.5f, 0.75f, 1);
                data.customRenderingSettings = true;
                data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.Postprocess, postProcess);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(int)FrameSettingsField.Postprocess] = true;
                data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.Antialiasing, false);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(int)FrameSettingsField.Antialiasing] = true;
                QualitySettings.renderPipeline = asset;
                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                Assert.AreSame(camera, Camera.main);
                requireDebugData.SetValue(null, true);

                Color[] Capture(DlssRRRequestedMode mode, int expectedWidth, int expectedHeight, bool candidate)
                {
                    RenderTexture.active = target;
                    GL.Clear(false, true, Color.magenta);
                    RenderTexture.active = oldActiveTarget;
                    service.RequestedMode = mode;
                    camera.Render();
                    Assert.AreSame(asset, GraphicsSettings.currentRenderPipeline);
                    var hd = HDCamera.GetOrCreate(camera);
                    Assert.AreEqual(new Vector2Int(expectedWidth, expectedHeight), new Vector2Int(hd.actualWidth, hd.actualHeight));
                    Assert.AreEqual(postProcess, hd.frameSettings.IsEnabled(FrameSettingsField.Postprocess));
                    Assert.IsFalse(hd.frameSettings.IsEnabled(FrameSettingsField.Antialiasing));
                    Assert.AreEqual(candidate, typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd));
                    Assert.AreEqual(false, typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null));
                    var snapshot = service.GetCameraSnapshot(camera.GetInstanceID());
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome);
                    Assert.Zero(snapshot.LastCompletedFrame);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);
                    var graph = graphField.GetValue(RenderPipelineManager.currentPipeline);
                    var graphData = graphType.GetMethod("GetDebugData", PrivateInstance).Invoke(graph, new object[] { hd.name });
                    Assert.NotNull(graphData);
                    var passes = ((IEnumerable)graphData.GetType().GetField("passList").GetValue(graphData)).Cast<object>()
                        .Where(pass => !(bool)pass.GetType().GetField("culled").GetValue(pass))
                        .Select(pass => (string)pass.GetType().GetField("name").GetValue(pass)).ToList();
                    const string fallbackPass = "RR BeforePost Spatial Fallback";
                    Assert.AreEqual(candidate ? 1 : 0, passes.Count(pass => pass == fallbackPass));
                    if (candidate)
                    {
                        int spatial = passes.IndexOf(fallbackPass);
                        int switchSize = passes.LastIndexOf("Update RT Handle Scales CB");
                        int nextPost = passes.IndexOf(postProcess ? "Uber Post" : "Final Pass");
                        Assert.That(switchSize, Is.GreaterThan(spatial));
                        Assert.That(nextPost, Is.GreaterThan(switchSize));
                        Debug.Log($"[C5 spatial fallback] post={postProcess}; executed pass order {spatial} < {switchSize} < {nextPost}");
                    }
                    RenderTexture.active = target;
                    readback.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    RenderTexture.active = oldActiveTarget;
                    return readback.GetPixels();
                }

                var baseline = Capture(DlssRRRequestedMode.Off, width, height, false);
                Assert.That(baseline.Min(pixel => pixel.g), Is.GreaterThan(0.02f), "Classic reference must differ from black and the magenta sentinel.");
                var fallback = Capture(DlssRRRequestedMode.RayReconstruction, 162, 122, true);
                var restored = Capture(DlssRRRequestedMode.Off, width, height, false);
                float Compare(Color[] actual)
                {
                    float maxError = 0;
                    for (int i = 0; i < baseline.Length; ++i)
                    {
                        for (int channel = 0; channel < 3; ++channel)
                        {
                            var error = Mathf.Abs(baseline[i][channel] - actual[i][channel]);
                            if (!(error <= 0.01f))
                                Assert.Fail($"Pixel ({i % width},{i / width}) channel {channel}: expected {baseline[i]}, got {actual[i]}");
                            maxError = Mathf.Max(maxError, error);
                        }
                    }
                    return maxError;
                }
                Debug.Log($"[C5 spatial fallback] post={postProcess}; 162x122 -> {width}x{height}; {baseline.Length} pixels; " +
                    $"max RGB error fallback={Compare(fallback):G9}, restored={Compare(restored):G9}; RR viewport/frame attempts=0");
            }
            finally
            {
                RenderTexture.active = oldActiveTarget;
                requireDebugData.SetValue(null, oldRequireDebugData);
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                camera.targetTexture = null;
                Object.Destroy(go);
                Object.Destroy(target);
                Object.Destroy(readback);
                QualitySettings.renderPipeline = oldQualityAsset;
                Object.Destroy(asset);
            }
            yield return null;
        }

#if UNITY_EDITOR
        [UnityTest, Category("SponzaRuntimeInventory")]
        public IEnumerator ObserveSponzaRuntimeContent()
        {
            const string loadOutput = "-rrInventoryAtLoad";
            const string settledOutput = "-rrInventoryAfterStartup";
            const string helpOutput = "-rrInventoryAfterConsoleHelp";
            const string scenePath = "Assets/Art/ClassicSponza/Scenes/Sponza_2.unity";
            var args = System.Environment.GetCommandLineArgs();
            if (!args.Contains(loadOutput) || !args.Contains(settledOutput))
                Assert.Ignore("Requires dedicated batch mode with two external inventory output paths.");

            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            Assert.IsFalse(SceneManager.GetSceneByPath(scenePath).isLoaded);
            var oldScene = SceneManager.GetActiveScene();
            var oldQualityAsset = QualitySettings.renderPipeline;
            Assert.IsInstanceOf<HDRenderPipelineAsset>(GraphicsSettings.currentRenderPipeline);
            var asset = Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = false;
            settings.supportRayTracing = false;
            var drs = settings.dynamicResolutionSettings;
            drs.enableDLSS = false;
            settings.dynamicResolutionSettings = drs;
            asset.currentPlatformRenderPipelineSettings = settings;

            var inventoryType = System.AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("Glx.DLSSRR.Editor.DlssRRContentInventory"))
                .Single(type => type != null);
            var export = inventoryType.GetMethod("ExportPlayModeSnapshot", BindingFlags.Public | BindingFlags.Static);
            Scene loadedScene = default;
            AsyncOperation unload = null;
            System.Exception snapshotError = null;
            int loadFrame = -1;
            void OnSceneLoaded(Scene scene, LoadSceneMode mode)
            {
                if (scene.path != scenePath)
                    return;
                loadedScene = scene;
                try
                {
                    Assert.IsTrue(SceneManager.SetActiveScene(scene));
                    loadFrame = Time.frameCount;
                    export.Invoke(null, new object[] { loadOutput });
                }
                catch (System.Exception ex)
                {
                    snapshotError = ex;
                }
            }

            try
            {
                QualitySettings.renderPipeline = asset;
                SceneManager.sceneLoaded += OnSceneLoaded;
                yield return SceneManager.LoadSceneAsync(scenePath, LoadSceneMode.Additive);
                Assert.IsNull(snapshotError);
                Assert.IsTrue(loadedScene.isLoaded);
                Assert.That(loadFrame, Is.GreaterThanOrEqualTo(0));
                for (int frame = 0; frame < 30; ++frame)
                    yield return null;
                Assert.AreSame(asset, GraphicsSettings.currentRenderPipeline);
                Assert.AreEqual(loadedScene, SceneManager.GetActiveScene());
                export.Invoke(null, new object[] { settledOutput });
                Debug.Log($"[Sponza content inventory] sceneLoaded frame={loadFrame}; startup sample frame={Time.frameCount}; RT/SR/RR disabled on clone; no content profile written");
                if (args.Contains(helpOutput))
                {
                    var managerType = System.AppDomain.CurrentDomain.GetAssemblies()
                        .Select(assembly => assembly.GetType("IngameDebugConsole.DebugLogManager"))
                        .Single(type => type != null);
                    var manager = (MonoBehaviour)managerType.GetProperty("Instance").GetValue(null);
                    Assert.IsTrue(manager && manager.isActiveAndEnabled);
                    var visible = managerType.GetProperty("IsLogWindowVisible");
                    Assert.AreEqual(false, visible.GetValue(manager));
                    managerType.GetMethod("ShowLogWindow").Invoke(manager, null);
                    try
                    {
                        Assert.AreEqual(true, visible.GetValue(manager));
                        var input = managerType.GetField("commandInputField", PrivateInstance).GetValue(manager);
                        var submit = input.GetType().GetProperty("onSubmit").GetValue(input);
                        LogAssert.Expect(LogType.Log, new System.Text.RegularExpressions.Regex(@"^Available commands:\r?\n\s+- .*help"));
                        submit.GetType().GetMethod("Invoke", new[] { typeof(string) }).Invoke(submit, new object[] { "help" });
                        yield return null;
                        export.Invoke(null, new object[] { helpOutput });
                        Debug.Log($"[Sponza content inventory] submitted help through the scene console input event; window open; sample frame={Time.frameCount}");
                    }
                    finally
                    {
                        managerType.GetMethod("HideLogWindow").Invoke(manager, null);
                    }
                    Assert.AreEqual(false, visible.GetValue(manager));
                }
            }
            finally
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                if (loadedScene.isLoaded)
                {
                    SceneManager.SetActiveScene(oldScene);
                    unload = SceneManager.UnloadSceneAsync(loadedScene);
                }
                QualitySettings.renderPipeline = oldQualityAsset;
                Object.Destroy(asset);
            }
            Assert.NotNull(unload);
            yield return unload;
        }
#endif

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
            var oldQualityAsset = QualitySettings.renderPipeline;
            HDRenderPipelineAsset asset = null;
            var backend = new FakeDlssRRBackend();
            var service = new FakeDlssRRRuntimeService(backend);
            AsyncOperation unload;
            try
            {
                if (candidate)
                {
                    asset = Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
                    var settings = asset.currentPlatformRenderPipelineSettings;
                    settings.allowDLSSRayReconstruction = true;
                    asset.currentPlatformRenderPipelineSettings = settings;
                    QualitySettings.renderPipeline = asset;
                }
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
                            Assert.AreEqual(HDAdditionalCameraData.AntialiasingMode.None,
                                typeof(HDCamera).GetProperty("antialiasing", PrivateInstance).GetValue(hd));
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
                if (asset != null)
                {
                    QualitySettings.renderPipeline = oldQualityAsset;
                    Object.Destroy(asset);
                }
                unload = SceneManager.UnloadSceneAsync(scene);
            }
            Assert.NotNull(unload);
            yield return unload;
            Assert.IsFalse(scene.isLoaded);
            Debug.Log($"[WPV] Sponza unloaded frame={Time.frameCount}");
        }
    }
}
