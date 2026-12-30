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

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator VerifiedRrRetirementAllowsSrOnTheNextFrame()
        {
            var owner = RrHostRetirementFence.Begin();
            Assert.IsNotNull(owner);
            try
            {
                Assert.AreEqual(SrTransitionState.DrainingSafe, RrHostRetirementFence.State);
            }
            finally
            {
                RrHostRetirementFence.Complete(owner, true);
            }
            Assert.AreEqual(SrTransitionState.DrainingSafe, RrHostRetirementFence.State);
            yield return null;
            Assert.AreEqual(SrTransitionState.Ready, RrHostRetirementFence.State);
        }

        [UnityTest]
        public IEnumerator RuntimeDynamicResolutionSettingsApplyWithoutRebuildingPipeline()
        {
            var asset = GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset;
            Assert.IsNotNull(asset);
            var go = new GameObject("Runtime DRS apply camera");
            var camera = go.AddComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 0;
            var target = RenderTexture.GetTemporary(64, 64, 24);
            var original = asset.currentPlatformRenderPipelineSettings;
            void Apply(RenderPipelineSettings source, DlssResolutionMode mode, DlssResolutionPreset preset, float scale) =>
                asset.ApplyRuntimeDynamicResolutionSettings(source.dynamicResolutionSettings,
                    source.allowDLSSRayReconstruction, source.allowDLSSRRPresent, source.dlssRRPreset,
                    mode, preset, scale, source.dlssRRUseCustomContentProfile, source.dlssRRContentProfileId,
                    source.dlssRRContentProfileVersion, source.dlssRRContentProfileProducerVersion,
                    source.dlssRRContentSupportedClasses, source.dlssRRContentTransparencyPolicy,
                    source.dlssRRContentSssGuideExpected, source.dlssRRContentRtSssGuideExpected,
                    source.dlssRRContentSpecularHitDistanceExpected);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                var pipeline = RenderPipelineManager.currentPipeline;
                Assert.IsInstanceOf<HDRenderPipeline>(pipeline);

                Apply(original, DlssResolutionMode.CustomScale, DlssResolutionPreset.UltraPerformance, 0.5f);
                yield return null;
                camera.Render();
                Assert.AreSame(pipeline, RenderPipelineManager.currentPipeline);
                var applied = asset.currentPlatformRenderPipelineSettings;
                Assert.AreEqual(DlssResolutionMode.CustomScale, applied.dlssResolutionMode);
                Assert.AreEqual(DlssResolutionPreset.UltraPerformance, applied.dlssResolutionPreset);
                Assert.AreEqual(0.5f, applied.dlssResolutionCustomScale);

                Apply(original, original.dlssResolutionMode, original.dlssResolutionPreset, original.dlssResolutionCustomScale);
                camera.Render();
                Assert.AreSame(pipeline, RenderPipelineManager.currentPipeline);
                Assert.AreEqual(original.dlssResolutionMode, asset.currentPlatformRenderPipelineSettings.dlssResolutionMode);
                Assert.AreEqual(original.dlssResolutionPreset, asset.currentPlatformRenderPipelineSettings.dlssResolutionPreset);
                Assert.AreEqual(original.dlssResolutionCustomScale, asset.currentPlatformRenderPipelineSettings.dlssResolutionCustomScale);
            }
            finally
            {
                Apply(original, original.dlssResolutionMode, original.dlssResolutionPreset, original.dlssResolutionCustomScale);
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(go);
            }
        }
#endif

        [UnityTest, Explicit("Requires Windows D3D12 without an admitted Streamline SR host")]
        public IEnumerator PresentSwitchPreservesClassicPixelsWithoutAdmittedHost()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            Assert.IsNull(DlssSRServiceRegistry.Service);
            var previous = QualitySettings.renderPipeline;
            var asset = Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var settings = asset.currentPlatformRenderPipelineSettings;
            settings.supportRayTracing = false;
            settings.allowDLSSRayReconstruction = false;
            settings.supportMotionVectors = true;
            settings.dynamicResolutionSettings.enabled = true;
            settings.dynamicResolutionSettings.enableDLSS = true;
            settings.dynamicResolutionSettings.DLSSInjectionPoint = DynamicResolutionHandler.UpsamplerScheduleType.BeforePost;
            settings.dynamicResolutionSettings.forceResolution = true;
            settings.dynamicResolutionSettings.forcedPercentage = 50;
            settings.dynamicResolutionSettings.dynResType = DynamicResolutionType.Software;
            asset.currentPlatformRenderPipelineSettings = settings;
            const int width = 640, height = 480;
            var go = new GameObject("SR Present permission camera");
            var camera = go.AddComponent<Camera>();
            var data = go.AddComponent<HDAdditionalCameraData>();
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            try
            {
                camera.targetTexture = target;
                camera.allowDynamicResolution = true;
                camera.cullingMask = 0;
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                data.allowDynamicResolution = data.allowDeepLearningSuperSampling = true;
                data.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.Postprocess, FrameSettingsField.Antialiasing })
                {
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                    data.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.MotionVectors);
                }
                QualitySettings.renderPipeline = asset;
                for (int i = 0; i < 12; ++i)
                    yield return null;
                Assert.AreSame(asset, GraphicsSettings.currentRenderPipeline);
                camera.enabled = false;
                foreach (var phase in new[] { (false, Color.blue), (true, Color.green), (false, Color.red) })
                {
                    var (enabled, clearColor) = phase;
                    settings.dynamicResolutionSettings.enableDLSS = enabled;
                    asset.currentPlatformRenderPipelineSettings = settings;
                    data.backgroundColorHDR = clearColor;
                    camera.Render();
                    var hd = HDCamera.GetOrCreate(camera);
                    Assert.AreEqual(enabled ? HDRenderPipeline.StreamlineSRRejection.NoAdmittedBackend :
                        HDRenderPipeline.StreamlineSRRejection.AssetPermissionOff, data.streamlineSRRejection);
                    Assert.IsFalse(hd.StreamlineSRActiveRoute || hd.RRRequestedCandidate || hd.IsAnyDLSSEnabled());
                    Assert.AreEqual(new Vector2Int(width / 2, height / 2), new Vector2Int(hd.actualWidth, hd.actualHeight));
                    var request = AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32);
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (!request.done)
                    {
                        Assert.Less(clock.Elapsed.TotalSeconds, 20.0);
                        yield return null;
                    }
                    Assert.IsFalse(request.hasError);
                    int matching = 0;
                    foreach (var color in request.GetData<Color32>())
                        if ((clearColor.r > 0f ? color.r > 64 : color.r < 16) &&
                            (clearColor.g > 0f ? color.g > 64 : color.g < 16) &&
                            (clearColor.b > 0f ? color.b > 64 : color.b < 16))
                            ++matching;
                    Assert.AreEqual(width * height, matching, $"EnableDLSS={enabled}, clear={clearColor}");
                    Debug.Log($"[asset-sr-switch] enabled={enabled} rejection={data.streamlineSRRejection} input={hd.actualWidth}x{hd.actualHeight} output={width}x{height} clear={clearColor} classicPixels={matching}");
                }
            }
            finally
            {
                QualitySettings.renderPipeline = previous;
                camera.targetTexture = null;
                Object.Destroy(go);
                Object.Destroy(target);
                Object.Destroy(asset);
            }
        }

        [UnityTest, Category("WPVFakeBackend")]
        public IEnumerator CandidatePinsWithoutActivatingAndUnpins() => RenderScene(true);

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
            settings.allowDLSSRRPresent = true;
            settings.dlssResolutionMode = DlssResolutionMode.Preset;
            settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
            settings.dlssRRPreset = DlssRRPreset.F;
            settings.supportRayTracing = false;
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = true;
            drs.dynResType = DynamicResolutionType.Software;
            drs.forceResolution = false;
            drs.minPercentage = drs.maxPercentage = 75;
            drs.enableDLSS = true;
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
                data.allowDeepLearningSuperSampling = true;
                QualitySettings.renderPipeline = asset;
                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                Assert.AreSame(camera, Camera.main);
                camera.Render();
                Assert.AreSame(asset, GraphicsSettings.currentRenderPipeline);

                void ApplyPreset(DlssResolutionPreset preset)
                {
                    var current = asset.currentPlatformRenderPipelineSettings;
                    asset.ApplyRuntimeDynamicResolutionSettings(current.dynamicResolutionSettings,
                        current.allowDLSSRayReconstruction, current.allowDLSSRRPresent, current.dlssRRPreset,
                        DlssResolutionMode.Preset, preset, current.dlssResolutionCustomScale,
                        current.dlssRRUseCustomContentProfile, current.dlssRRContentProfileId,
                        current.dlssRRContentProfileVersion, current.dlssRRContentProfileProducerVersion,
                        current.dlssRRContentSupportedClasses, current.dlssRRContentTransparencyPolicy,
                        current.dlssRRContentSssGuideExpected, current.dlssRRContentRtSssGuideExpected,
                        current.dlssRRContentSpecularHitDistanceExpected);
                }

                void Check(string phase, DlssRRRequestedMode mode, DlssResolutionPreset preset, int width, int height,
                    int expectedWidth, int expectedHeight, bool pinned)
                {
                    ApplyPreset(preset);
                    backend.RenderWidth = (uint)width;
                    backend.RenderHeight = (uint)height;
                    service.RequestedMode = mode;
                    camera.Render();
                    var hd = HDCamera.GetOrCreate(camera);
                    var candidate = (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd);
                    var active = (bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null);
                    var snapshot = service.GetCameraSnapshot(camera.GetInstanceID());
                    Debug.Log($"[W2b size] {phase}: {mode}/{preset}; input={hd.actualWidth}x{hd.actualHeight}; " +
                        $"output={camera.pixelWidth}x{camera.pixelHeight}; candidate={candidate}; active={active}; " +
                        $"viewport attempts={backend.ViewportAttempts}; frame attempts={backend.FrameAttempts}; reason={snapshot.FailureReason}");
                    Assert.AreEqual(new Vector2Int(1920, 1080), new Vector2Int(camera.pixelWidth, camera.pixelHeight), phase);
                    Assert.AreEqual(new Vector2Int(expectedWidth, expectedHeight), new Vector2Int(hd.actualWidth, hd.actualHeight), phase);
                    Assert.AreEqual(pinned, candidate, phase);
                    Assert.IsFalse(active || hd.StreamlineSRActiveRoute, phase);
                    Assert.AreEqual(pinned, data.streamlineSRRejection == HDRenderPipeline.StreamlineSRRejection.None, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.Zero(snapshot.LastCompletedFrame, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                }

                Check("classic baseline", DlssRRRequestedMode.Off, DlssResolutionPreset.Quality, 0, 0, 1440, 810, false);
                Check("measured Quality size replay", DlssRRRequestedMode.RayReconstruction, DlssResolutionPreset.Quality, 1280, 720, 1280, 720, true);
                Check("DLAA size replay", DlssRRRequestedMode.RayReconstruction, DlssResolutionPreset.DLAA, 1920, 1080, 1920, 1080, true);
                Check("unrepresentable size", DlssRRRequestedMode.RayReconstruction, DlssResolutionPreset.Quality, 1279, 720, 1440, 810, false);
                var rejected = service.GetCameraSnapshot(camera.GetInstanceID());
                Assert.AreEqual(DlssRRAvailability.Unsupported, rejected.Availability);
                Assert.AreEqual(-1, rejected.FailureCode);
                StringAssert.Contains("output=1920x1080 input=1279x720", rejected.FailureReason);
                Check("RR retry", DlssRRRequestedMode.RayReconstruction, DlssResolutionPreset.DLAA, 1920, 1080, 1920, 1080, true);
                Check("Off restored", DlssRRRequestedMode.Off, DlssResolutionPreset.DLAA, 0, 0, 1440, 810, false);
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
            settings.allowDLSSRRPresent = true;
            settings.dlssResolutionMode = DlssResolutionMode.Preset;
            settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
            settings.dlssRRPreset = DlssRRPreset.F;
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

        static IEnumerator RenderScene(bool candidate)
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
                    settings.allowDLSSRRPresent = true;
                    settings.dlssResolutionMode = DlssResolutionMode.Preset;
                    settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
                    settings.dlssRRPreset = DlssRRPreset.F;
                    asset.currentPlatformRenderPipelineSettings = settings;
                    QualitySettings.renderPipeline = asset;
                }
                SceneManager.SetActiveScene(scene);
                var camera = scene.GetRootGameObjects().SelectMany(go => go.GetComponentsInChildren<Camera>()).First(c => c.isActiveAndEnabled);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.allowDeepLearningSuperSampling = false;
                service.RequestedMode = DlssRRRequestedMode.Off;
                DlssRRServiceRegistry.Register(service);
                data.customRenderingSettings = true;
                data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.CustomPass, true);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(int)FrameSettingsField.CustomPass] = true;
                var volume = new GameObject("B1 camera probe").AddComponent<CustomPassVolume>();
                volume.isGlobal = true;
                volume.targetCamera = camera;
                volume.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
                volume.AddPassOfType(typeof(CameraColorFormatProbePass));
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
                    Assert.IsFalse(hd.IsDLSSEnabled());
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
                    Assert.AreEqual(0, backend.FrameAttempts + backend.ViewportAttempts);
                    Debug.Log($"[B1] SR=False frame={i} camera={camera.name} input={hd.actualWidth}x{hd.actualHeight} output={camera.pixelWidth}x{camera.pixelHeight} color={CameraColorFormatProbePass.Format} jitter={hd.taaJitter} RR submissions=0");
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


    public sealed class CameraColorFormatProbePass : CustomPass
    {
        public static bool Executed { get; private set; }
        public static bool Captured { get; private set; }
        public static UnityEngine.Experimental.Rendering.GraphicsFormat Format { get; private set; }
        public static int CameraId { get; private set; }
        public static int HandleId { get; private set; }

        public static void Reset()
        {
            Executed = false;
            Captured = false;
            Format = UnityEngine.Experimental.Rendering.GraphicsFormat.None;
            CameraId = 0;
            HandleId = 0;
        }

        protected override void Execute(CustomPassContext ctx)
        {
            Executed = true;
            CameraId = ctx.hdCamera.camera.GetInstanceID();
            HandleId = ctx.cameraColorBuffer?.GetInstanceID() ?? 0;

            var renderTexture = ctx.cameraColorBuffer?.rt;
            if (renderTexture == null)
                return;

            Captured = true;
            Format = renderTexture.graphicsFormat;
        }
    }
}
