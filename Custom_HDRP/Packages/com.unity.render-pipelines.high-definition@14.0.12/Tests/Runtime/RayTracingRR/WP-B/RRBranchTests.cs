#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB
{
    public class RRBranchTests
    {
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator RTR() => Measure("RTR");

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator RTGI() => Measure("RTGI");

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator SSGI() => Measure("SSGI");

        [UnityTest]
        public IEnumerator SSGIReadsPreviousFrameColor() => Measure("SSGI", historySampling: true);

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator RTAO() => Measure("RTAO");

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator RTSSS() => Measure("RTSSS");

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator Shadow() => Measure("Shadow");

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator PunctualShadow() => Measure("PunctualShadow");

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator SpotShadow() => Measure("SpotShadow");

        [UnityTest]
        public IEnumerator DirectionalFreshNoisyShadow() => Measure("Shadow", shadowWriteSampling: true);

        [UnityTest]
        public IEnumerator PointFreshNoisyShadow() => Measure("PunctualShadow", shadowWriteSampling: true);

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator AreaShadowFilterToggle() => Measure("AreaShadow");

        [UnityTest, Explicit("Requires D3D12 DXR PlayMode and an external evidence directory")]
        public IEnumerator AreaShadowHistoryAcrossFilterGap() => Measure("AreaShadow", areaHistorySampling: true);

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator RTGIDirectionPeriodProbe() => Measure("RTGI", true);

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator DirectionalShadowPeriodProbe() => Measure("Shadow", shadowSampling: true);

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator PointShadowPeriodProbe() => Measure("PunctualShadow", shadowSampling: true);

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator SpotShadowPeriodProbe() => Measure("SpotShadow", shadowSampling: true);

        [UnityTest, Explicit("Requires D3D12 compute and an external evidence directory")]
        public IEnumerator AreaTemporalKernelRejectsInvalidHistory()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var root = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
            Assert.IsNotEmpty(root);
            const int size = 32;
            const string shaderPath = "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/Raytracing/Shaders/Shadows/RaytracingShadowFilter.compute";
            var shaderAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(shaderPath);
            Assert.NotNull(shaderAsset);
            var shader = Object.Instantiate(shaderAsset);
            var depth = new Texture2DArray(size, size, 1, TextureFormat.RGBAFloat, false, true);
            var velocity = new Texture2DArray(size, size, 1, TextureFormat.RGBAFloat, false, true);
            var current = new Texture2DArray(size, size, 1, TextureFormat.RGBAFloat, false, true);
            var analytic = new Texture2DArray(size, size, 1, TextureFormat.RGBAFloat, false, true);
            var history = new Texture2DArray(size, size, 1, TextureFormat.RGBAFloat, false, true);
            var analyticHistory = new Texture2DArray(size, size, 1, TextureFormat.RGBAFloat, false, true);
            var output = new RenderTexture(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
            {
                dimension = TextureDimension.Tex2DArray, volumeDepth = 1, enableRandomWrite = true
            };
            var cmd = CommandBufferPool.Get("Area temporal compute probe");
            try
            {
                var pixels = new Color[size * size];
                void Fill(Texture2DArray texture, Color value)
                {
                    for (int i = 0; i < pixels.Length; ++i) pixels[i] = value;
                    texture.SetPixels(pixels, 0);
                    texture.Apply();
                }
                Fill(depth, new Color(.5f, 0, 0, 0));
                Fill(velocity, Color.clear);
                Fill(analytic, new Color(.5f, 0, 0, 0));
                for (int y = 0; y < size; ++y)
                for (int x = 0; x < size; ++x)
                    pixels[y * size + x] = new Color(.25f + x / 64f, .5f + y / 64f, 0, 0);
                current.SetPixels(pixels, 0);
                current.Apply();
                for (int i = 0; i < pixels.Length; ++i) pixels[i] = new Color(.5f, 0, .75f, 1);
                analyticHistory.SetPixels(pixels, 0);
                analyticHistory.Apply();
                Assert.IsTrue(output.Create());

                var globals = new ShaderVariablesGlobal
                {
                    _ScreenSize = new Vector4(size, size, 1f / size, 1f / size),
                    _RTHandleScale = Vector4.one, _RTHandleScaleHistory = Vector4.one,
                    _InvViewProjMatrix = Matrix4x4.identity, _ViewMatrix = Matrix4x4.identity
                };
                int kernel = shader.FindKernel("AreaShadowApplyTAA");
                var captures = new float[4][];
                for (int phase = 0; phase < captures.Length; ++phase)
                {
                    bool high = (phase & 1) != 0;
                    bool valid = phase >= 2;
                    for (int i = 0; i < pixels.Length; ++i)
                        pixels[i] = high ? new Color(.875f, 1, .75f, 1) : new Color(.125f, .25f, .75f, 1);
                    history.SetPixels(pixels, 0);
                    history.Apply();
                    cmd.Clear();
                    ConstantBuffer.Push(cmd, globals, shader, HDShaderIDs._ShaderVariablesGlobal);
                    cmd.SetComputeTextureParam(shader, kernel, "_DepthTexture", depth);
                    cmd.SetComputeTextureParam(shader, kernel, "_CameraMotionVectorsTexture", velocity);
                    cmd.SetComputeTextureParam(shader, kernel, "_DenoiseInputTexture", current);
                    cmd.SetComputeTextureParam(shader, kernel, "_AnalyticProbBuffer", analytic);
                    cmd.SetComputeTextureParam(shader, kernel, "_AreaShadowHistory", history);
                    cmd.SetComputeTextureParam(shader, kernel, "_AnalyticHistoryBuffer", analyticHistory);
                    cmd.SetComputeTextureParam(shader, kernel, "_DenoiseOutputTextureRW", output);
                    cmd.SetComputeIntParam(shader, "_DenoisingHistorySlice", 0);
                    cmd.SetComputeVectorParam(shader, "_DenoisingHistoryMaskSn", new Vector4(1, 0, 0, 0));
                    cmd.SetComputeVectorParam(shader, "_DenoisingHistoryMaskUn", new Vector4(0, 1, 0, 0));
                    cmd.SetComputeFloatParam(shader, "_HistoryValidity", valid ? 1f : 0f);
                    cmd.DispatchCompute(shader, kernel, size / 8, size / 8, 1);
                    Graphics.ExecuteCommandBuffer(cmd);
                    var request = AsyncGPUReadback.Request(output);
                    double deadline = Time.realtimeSinceStartupAsDouble + 15;
                    while (!request.done && Time.realtimeSinceStartupAsDouble < deadline)
                        yield return null;
                    Assert.IsTrue(request.done && !request.hasError, "Area temporal compute readback");
                    var values = request.GetData<float>().ToArray();
                    Assert.AreEqual(size * size * 4, values.Length);
                    captures[phase] = values;
                    var raw = new byte[values.Length * sizeof(float)];
                    System.Buffer.BlockCopy(values, 0, raw, 0, raw.Length);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"B6_AreaTemporal_{phase}.raw"), raw);
                }

                int different = 0;
                for (int i = 0; i < size * size; ++i)
                {
                    int k = i * 4;
                    for (int phase = 0; phase < captures.Length; ++phase)
                    {
                        var values = captures[phase];
                        Assert.That(values[k], Is.InRange(0f, 2f));
                        Assert.That(values[k + 1], Is.InRange(0f, 2f));
                        Assert.AreEqual(.5f, values[k + 2]);
                        Assert.AreEqual(1f, values[k + 3]);
                        if (phase >= 2) continue;
                        Assert.AreEqual(.25f + (i % size) / 64f, values[k]);
                        Assert.AreEqual(.5f + (i / size) / 64f, values[k + 1]);
                    }
                    if (captures[3][k] > captures[2][k] + .001f && captures[3][k + 1] > captures[2][k + 1] + .001f)
                        ++different;
                }
                TestContext.WriteLine($"B6 AreaTemporal {size}x{size} invalidExact={size * size * 2} validRespondsToHistory={different}");
                Assert.Greater(different, size * size / 2, "The valid-history control must change both channels");
            }
            finally
            {
                CommandBufferPool.Release(cmd);
                output.Release();
                foreach (var texture in new Texture[] { depth, velocity, current, analytic, history, analyticHistory, output })
                    Object.DestroyImmediate(texture);
                Object.DestroyImmediate(shader);
            }
        }

        static int EqualDirections(ulong[] a, ulong[] b, int dx, int dy)
        {
            int count = 0;
            for (int y = 0; y < 256 - dy; y++)
            for (int x = 0; x < 256 - dx; x++)
                if (a[y * 256 + x] == b[(y + dy) * 256 + x + dx]) count++;
            return count;
        }

        static IEnumerator ReadAreaHistories(HDCamera camera, int slot, byte[][] captured)
        {
            int slice = slot / 4;
            var shadow = camera.GetCurrentFrameRT((int)HDCameraFrameHistoryType.RaytracedShadowHistory);
            var analytic = camera.GetCurrentFrameRT((int)HDCameraFrameHistoryType.RaytracedShadowHistoryValidity);
            Assert.NotNull(shadow?.rt);
            Assert.NotNull(analytic?.rt);
            var shadowRequest = AsyncGPUReadback.Request(shadow.rt, 0, 0, camera.actualWidth, 0, camera.actualHeight, slice, 1);
            var analyticRequest = AsyncGPUReadback.Request(analytic.rt, 0, 0, camera.actualWidth, 0, camera.actualHeight, slice, 1);
            double deadline = Time.realtimeSinceStartupAsDouble + 20;
            while ((!shadowRequest.done || !analyticRequest.done) && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            Assert.IsTrue(shadowRequest.done && !shadowRequest.hasError, "Shadow history readback");
            Assert.IsTrue(analyticRequest.done && !analyticRequest.hasError, "Analytic history readback");
            captured[0] = shadowRequest.GetData<byte>().ToArray();
            captured[1] = analyticRequest.GetData<byte>().ToArray();
            int expected = camera.actualWidth * camera.actualHeight * 8;
            Assert.AreEqual(expected, captured[0].Length);
            Assert.AreEqual(expected, captured[1].Length);
        }

        static IEnumerator MeasureFreshNoisyShadow(Camera camera, HDAdditionalLightData light, string effect)
        {
            var root = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
            Assert.IsNotEmpty(root);
            var hd = HDCamera.GetOrCreate(camera);
            int width = hd.actualWidth, height = hd.actualHeight;
            var histories = new[] { HDCameraFrameHistoryType.RaytracedShadowHistory,
                HDCameraFrameHistoryType.RaytracedShadowHistoryValidity, HDCameraFrameHistoryType.RaytracedShadowDistanceValidity };
            var baseline = new ushort[histories.Length][];
            int slot = -1;
            uint previousFrame = hd.GetCameraFrameCount();
            uint filteredFrame = 0;
            ushort[] Crop(AsyncGPUReadbackRequest request)
            {
                if (request.hasError) return null;
                var input = request.GetData<ushort>();
                var pixels = new ushort[width * height * 4];
                for (int y = 0; y < height; y++)
                    Unity.Collections.NativeArray<ushort>.Copy(input, y * request.width * 4, pixels, y * width * 4, width * 4);
                return pixels;
            }
            for (int step = 0; step < 4; step++)
            {
                bool noisy = step == 1;
                ushort[] raw = null, packed = null;
                var probe = new RRBranchProbe { camera = camera, branch = effect, noisy = noisy,
                    shadowRaw = r => raw = Crop(r), shadowPacked = r => packed = Crop(r) };
                RRBranchProbe.current = probe;
                try { camera.Render(); }
                finally { RRBranchProbe.current = null; }
                AsyncGPUReadback.WaitAllRequests();
                uint frame = hd.GetCameraFrameCount();
                Assert.AreEqual(previousFrame + 1, frame);
                previousFrame = frame;
                Assert.IsFalse(hd.IsDLSSRREnabled());
                Assert.AreEqual(1, probe.dispatches);
                Assert.AreEqual(1, probe.readbacks);
                Assert.AreEqual(probe.expected, probe.groups);
                Assert.AreEqual(1, probe.shadowWrites);
                Assert.AreEqual(noisy ? 0 : 1, probe.denoiseCalls);
                Assert.AreEqual(noisy ? 0 : 2, probe.temporalDispatches);
                Assert.AreEqual(noisy ? 0 : 2, probe.historyCopyDispatches);
                Assert.AreEqual(noisy ? 0 : 2, probe.diffuseDispatches);
                Assert.AreEqual(step == 0 || step == 3 ? 1f : 0f, probe.maxTemporalValidity, "History must be valid only across consecutive filtered frames");
                if (step == 0) { slot = probe.shadowSlot; filteredFrame = frame; }
                Assert.AreEqual(slot, probe.shadowSlot);
                Assert.AreEqual(light.GetInstanceID(), hd.shadowHistoryUsage[slot].lightInstanceID);
                Assert.AreEqual(noisy ? filteredFrame : frame, hd.shadowHistoryUsage[slot].frameCount);
                Assert.NotNull(raw);
                Assert.NotNull(packed);
                void Save(string name, ushort[] pixels)
                {
                    var bytes = new byte[pixels.Length * sizeof(ushort)];
                    System.Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"{effect}_{step}_{name}.raw"), bytes);
                }
                Save("Trace", raw);
                Save("Packed", packed);
                int shadowed = 0, lit = 0, exact = 0;
                for (int i = 0; i < raw.Length; i += 4)
                {
                    if (raw[i] == 0) shadowed++;
                    if (raw[i] == 0x3c00) lit++;
                    if (raw[i] == packed[i + slot % 4]) exact++;
                }
                var changes = new int[histories.Length];
                for (int i = 0; i < histories.Length; i++)
                {
                    var texture = hd.GetCurrentFrameRT((int)histories[i]);
                    Assert.NotNull(texture?.rt);
                    var request = AsyncGPUReadback.Request(texture.rt, 0, 0, width, 0, height, slot / 4, 1);
                    request.WaitForCompletion();
                    var current = Crop(request);
                    Assert.NotNull(current);
                    Save(histories[i].ToString(), current);
                    if (step == 0) baseline[i] = current;
                    for (int n = 0; n < current.Length; n += 4)
                        if (current[n + slot % 4] != baseline[i][n + slot % 4]) changes[i]++;
                    if (noisy) CollectionAssert.AreEqual(baseline[i], current, histories[i].ToString());
                }
                TestContext.WriteLine($"{effect} step={step} frame={frame} slot={slot} {width}x{height} trace/temporal/copy/spatial/pack={probe.dispatches}/{probe.temporalDispatches}/{probe.historyCopyDispatches}/{probe.diffuseDispatches}/{probe.shadowWrites} validity={probe.maxTemporalValidity:R} shadowed={shadowed} lit={lit} exact={exact} historyChanges={string.Join(",", changes)}");
                if (noisy)
                {
                    Assert.Greater(shadowed, 100);
                    Assert.Greater(lit, 100);
                    Assert.AreEqual(width * height, exact, "The packed slot must carry the raw Noisy trace");
                }
                else if (step == 2)
                    Assert.Greater(changes[0] + changes[1] + changes[2], 0, "Classic must resume writing history");
                yield return null;
            }
        }

        static IEnumerator Measure(string branch, bool sampling = false, bool shadowSampling = false, bool historySampling = false,
            bool areaHistorySampling = false, bool shadowWriteSampling = false)
        {
            Assert.IsTrue(Application.isPlaying && SystemInfo.supportsRayTracing);
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            Assert.IsNull(RRBranchProbe.current);
            var previous = SceneManager.GetActiveScene();
            var pipeline = QualitySettings.renderPipeline;
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.NotNull(asset);
            bool minimal = areaHistorySampling || shadowWriteSampling;
            Scene scene;
            if (minimal)
                scene = SceneManager.CreateScene(branch + "HistoryMinimal");
            else
            {
                yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
                scene = SceneManager.GetSceneByName("Sponza_2");
            }
            RenderTexture target = null;
            VolumeProfile profile = null;
            AsyncOperation unload;
            try
            {
                SceneManager.SetActiveScene(scene);
                QualitySettings.renderPipeline = asset;
                var camera = minimal ? new GameObject(branch + " history camera").AddComponent<Camera>() : Camera.main;
                Assert.AreEqual(scene, camera.gameObject.scene);
                var data = minimal ? camera.gameObject.AddComponent<HDAdditionalCameraData>() : camera.GetComponent<HDAdditionalCameraData>();
                if (minimal)
                {
                    camera.enabled = false;
                    camera.cullingMask = 1 << 30;
                    camera.farClipPlane = 30;
                    target = new RenderTexture(256, 192, 24);
                    camera.targetTexture = target;
                    foreach (var (name, position, scale) in new[]
                    {
                        ("Receiver", new Vector3(0, 0, 7), new Vector3(12, 8, .1f)),
                        ("Occluder", new Vector3(0, 0, 4), new Vector3(1.2f, 1.2f, .5f))
                    })
                    {
                        var mesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        mesh.name = name;
                        mesh.layer = 30;
                        mesh.transform.position = position;
                        mesh.transform.localScale = scale;
                        mesh.GetComponent<MeshRenderer>().sharedMaterial = asset.defaultMaterial;
                    }
                }
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.RayTracing,
                    FrameSettingsField.SSR, FrameSettingsField.SSGI, FrameSettingsField.SSAO,
                    FrameSettingsField.SubsurfaceScattering, FrameSettingsField.ScreenSpaceShadows, FrameSettingsField.ShadowMaps })
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, true);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                if (shadowSampling || minimal)
                {
                    foreach (var field in new[] { FrameSettingsField.SSR, FrameSettingsField.SSGI, FrameSettingsField.SSAO, FrameSettingsField.SubsurfaceScattering })
                        data.renderingPathCustomFrameSettings.SetEnabled(field, false);
                }
                var volume = new GameObject("V3 " + branch).AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                profile = volume.profile;
                HDAdditionalLightData area = null, shadowLight = null;
                if (branch == "RTAO")
                {
                    var ao = profile.Add<ScreenSpaceAmbientOcclusion>(true);
                    ao.rayTracing.Override(true);
                    ao.intensity.Override(1);
                    ao.quality.levelAndOverride = (0, true);
                    ao.denoise = true;
                    ao.sampleCount = 1;
                }
                else if (branch == "RTSSS")
                {
                    var sss = profile.Add<SubSurfaceScattering>(true);
                    sss.rayTracing.Override(true);
                    sss.sampleCount.Override(1);
                }
                else if (branch.EndsWith("Shadow"))
                {
                    bool directional = branch == "Shadow";
                    foreach (var light in Object.FindObjectsOfType<Light>())
                        if (light.gameObject.scene == scene && (light.type == LightType.Directional) == directional)
                            light.shadows = LightShadows.None;
                    var source = new GameObject("V3 Shadow").AddComponent<Light>();
                    source.type = directional ? LightType.Directional : branch == "SpotShadow" ? LightType.Spot : LightType.Point;
                    source.transform.position = camera.transform.position + camera.transform.forward * 2;
                    source.transform.rotation = Quaternion.Euler(45, 30, 0);
                    source.range = 15;
                    source.shadows = LightShadows.Soft;
                    var extra = source.gameObject.AddComponent<HDAdditionalLightData>();
                    if (branch == "AreaShadow")
                    {
                        area = extra;
                        area.type = HDLightType.Area;
                        area.areaLightShape = AreaLightShape.Rectangle;
                        area.SetAreaLightSize(Vector2.one);
                        source.transform.rotation = camera.transform.rotation;
                        source.shadows = LightShadows.Soft;
                        if (areaHistorySampling)
                        {
                            source.gameObject.layer = 30;
                            source.transform.position = new Vector3(-1.25f, 1, 2);
                            source.cullingMask = camera.cullingMask;
                        }
                    }
                    extra.intensity = 1000;
                    extra.useScreenSpaceShadows = true;
                    extra.useRayTracedShadows = true;
                    extra.filterTracedShadow = true;
                    extra.numRayTracingSamples = 1;
                    if (directional) extra.angularDiameter = shadowSampling || shadowWriteSampling ? 8 : 1;
                    else extra.shapeRadius = .2f;
                    if (shadowWriteSampling)
                    {
                        shadowLight = extra;
                        source.gameObject.layer = 30;
                        source.cullingMask = camera.cullingMask;
                        source.transform.SetPositionAndRotation(new Vector3(-2, 0, 2), Quaternion.Euler(0, 20, 0));
                        extra.colorShadow = false;
                        extra.distanceBasedFiltering = true;
                    }
                    if (shadowSampling && !directional)
                    {
                        source.transform.SetPositionAndRotation(camera.transform.position + camera.transform.forward * .25f, camera.transform.rotation);
                        source.spotAngle = 120;
                    }
                }
                if (branch == "RTR" || sampling)
                {
                    var rtr = profile.Add<ScreenSpaceReflection>(true);
                    rtr.enabled.Override(true);
                    rtr.tracing.Override(RayCastingMode.RayTracing);
                    rtr.mode.Override(RayTracingMode.Performance);
                    rtr.quality.levelAndOverride = (0, true);
                    rtr.fullResolution = false;
                    rtr.denoise = true;
                    rtr.minSmoothness = 0;
                }
                if (branch == "RTGI" || branch == "SSGI")
                {
                    var gi = profile.Add<GlobalIllumination>(true);
                    gi.enable.Override(true);
                    gi.tracing.Override(branch == "SSGI" ? RayCastingMode.RayMarching : RayCastingMode.RayTracing);
                    gi.mode.Override(RayTracingMode.Performance);
                    gi.quality.levelAndOverride = (0, true);
                    gi.fullResolution = false;
                    gi.fullResolutionSS.Override(false);
                    gi.denoise = true;
                    gi.denoiseSS = true;
                }
                if (sampling || shadowSampling)
                {
                    data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                    var plane = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    plane.transform.SetPositionAndRotation(camera.transform.position + camera.transform.forward, camera.transform.rotation);
                    plane.transform.localScale = new Vector3(4, 4, .01f);
                    plane.GetComponent<MeshRenderer>().sharedMaterial = asset.defaultMaterial;
                }
                if (historySampling)
                {
                    profile.TryGet<GlobalIllumination>(out var gi);
                    gi.rayMiss.Override(RayMarchingFallbackHierarchy.None);
                    data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                    foreach (var field in new[] { FrameSettingsField.RayTracing, FrameSettingsField.SSR, FrameSettingsField.SSAO,
                        FrameSettingsField.SubsurfaceScattering, FrameSettingsField.ExposureControl, FrameSettingsField.NormalizeReflectionProbeWithProbeVolume,
                        FrameSettingsField.ProbeVolume })
                    {
                        data.renderingPathCustomFrameSettings.SetEnabled(field, false);
                        data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                    }
                }
                data.hasPersistentHistory = true;
                camera.enabled = false;
                yield return null;
                Debug.Log($"RRProbe warmup {branch} frame={Time.frameCount}");
                var effect = branch == "SpotShadow" ? "PunctualShadow" : branch;
                var warmup = area == null && !shadowSampling ? null : new RRBranchProbe { camera = camera, branch = effect };
                RRBranchProbe.current = warmup;
                camera.Render();
                RRBranchProbe.current = null;
                if (warmup != null)
                {
                    Assert.AreEqual(1, warmup.dispatches);
                    double deadline = Time.realtimeSinceStartupAsDouble + 30;
                    while (warmup.readbacks == 0 && Time.realtimeSinceStartupAsDouble < deadline)
                        yield return null;
                    Assert.AreEqual(1, warmup.readbacks, "Shadow warmup readback");
                    if (area != null)
                    {
                        Assert.IsFalse(warmup.areaInvalid);
                        Assert.AreEqual(1, warmup.areaHistoryWrites);
                    }
                    Debug.Log($"RRProbe warmup readback passed {branch} frame={Time.frameCount}");
                }
                yield return null;
                if (shadowWriteSampling)
                {
                    Assert.AreEqual(ScreenSpaceShadowFormat.R16G16B16A16, asset.currentPlatformRenderPipelineSettings.hdShadowInitParams.screenSpaceShadowBufferFormat);
                    yield return MeasureFreshNoisyShadow(camera, shadowLight, effect);
                }
                ulong[] first = null, firstReflection = null;
                int repeats = 0;
                int start = Time.frameCount;
                uint firstShadowCameraFrame = 0, priorAreaFrame = 0;
                int priorAreaSlot = -1;
                var filteredAreaHistory = areaHistorySampling ? new byte[2][] : null;
                bool classicShadow = shadowSampling && System.Environment.GetEnvironmentVariable("GLX_RR_TEST_CLASSIC_SHADOW") == "1";
                for (int step = 0; !shadowWriteSampling && step < (sampling || shadowSampling ? 33 : 3); step++)
                {
                    bool noisy = sampling || historySampling || (shadowSampling ? !classicShadow : step == 1);
                    if (area != null) area.filterTracedShadow = !noisy;
                    var probe = new RRBranchProbe { camera = camera, branch = effect, noisy = noisy };
                    ushort[] areaIntegration = null, areaAnalytic = null, areaResolved = null;
                    if (area != null && noisy)
                    {
                        ushort[] CropArea(AsyncGPUReadbackRequest r)
                        {
                            if (r.hasError) return null;
                            var hd = HDCamera.GetOrCreate(camera);
                            var crop = new ushort[hd.actualWidth * hd.actualHeight * 4];
                            var source = r.GetData<ushort>();
                            for (int y = 0; y < hd.actualHeight; y++)
                                Unity.Collections.NativeArray<ushort>.Copy(source, y * r.width * 4, crop, y * hd.actualWidth * 4, hd.actualWidth * 4);
                            return crop;
                        }
                        probe.areaIntegration = r => areaIntegration = CropArea(r);
                        probe.areaAnalytic = r => areaAnalytic = CropArea(r);
                        probe.sample = r => areaResolved = CropArea(r);
                    }
                    Debug.Log($"RRProbe submit {branch} frame={Time.frameCount} noisy={noisy}");
                    ulong[] directions = null, reflections = null;
                    if (sampling || shadowSampling)
                    {
                        Assert.AreEqual(start + step, Time.frameCount);
                        int left = (camera.pixelWidth - 256) / 2, top = (camera.pixelHeight - 256) / 2;
                        Assert.IsTrue(left >= 0 && top >= 0);
                        ulong[] Crop(AsyncGPUReadbackRequest request)
                        {
                            var pixels = request.GetData<ulong>();
                            var crop = new ulong[256 * 256];
                            for (int row = 0; row < 256; row++)
                                Unity.Collections.NativeArray<ulong>.Copy(pixels, (top + row) * request.width + left, crop, row * 256, 256);
                            return crop;
                        }
                        probe.sample = request => directions = Crop(request);
                        if (sampling)
                            probe.paired = new RRBranchProbe { camera = camera, branch = "RTR", noisy = true, sample = request => reflections = Crop(request) };
                        if (sampling && step == 0)
                        {
                            var views = new Vector3[256 * 256];
                            for (int i = 0; i < views.Length; i++)
                                views[i] = -camera.ScreenPointToRay(new Vector3(left + i % 256 + .5f, camera.pixelHeight - top - i / 256 - .5f)).direction;
                            TestContext.WriteLine($"B7 normal={(-camera.transform.forward).ToString("F8")}");
                            var dir = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
                            if (!string.IsNullOrEmpty(dir))
                                using (var writer = new System.IO.BinaryWriter(System.IO.File.Create(System.IO.Path.Combine(dir, "B7_View.raw"))))
                                    foreach (var v in views) { writer.Write(v.x); writer.Write(v.y); writer.Write(v.z); }
                        }
                    }
                    var hdCamera = HDCamera.GetOrCreate(camera);
                    const int colorHistory = (int)HDCameraFrameHistoryType.ColorBufferMipChain;
                    RTHandle stamped = null;
                    uint[] irradiance = null;
                    int stride = 0;
                    if (historySampling)
                    {
                        AsyncGPUReadback.WaitAllRequests();
                        stamped = hdCamera.GetCurrentFrameRT(colorHistory);
                        Assert.NotNull(stamped?.rt);
                        Assert.GreaterOrEqual(stamped.rt.mipmapCount, 2);
                        var cmd = CommandBufferPool.Get("SSGI history marker");
                        try
                        {
                            Color marker = step == 0 ? Color.red : step == 1 ? Color.green : Color.black;
                            CoreUtils.SetRenderTarget(cmd, stamped, ClearFlag.Color, marker, miplevel: 1, depthSlice: 0);
                            Graphics.ExecuteCommandBuffer(cmd);
                        }
                        finally { CommandBufferPool.Release(cmd); }
                        probe.sample = request => { irradiance = request.GetData<uint>().ToArray(); stride = request.width; };
                    }
                    RRBranchProbe.current = probe;
                    camera.Render();
                    RRBranchProbe.current = null;
                    Debug.Log($"RRProbe rendered {branch} frame={Time.frameCount} dispatches={probe.dispatches}");
                    AsyncGPUReadback.WaitAllRequests();
                    Debug.Log($"RRProbe drained {branch} frame={Time.frameCount} readbacks={probe.readbacks}");
                    if (historySampling)
                    {
                        Assert.AreSame(stamped, hdCamera.GetPreviousFrameRT(colorHistory));
                        Assert.AreNotSame(stamped, hdCamera.GetCurrentFrameRT(colorHistory));
                        Assert.NotNull(irradiance);
                        int width = hdCamera.actualWidth, height = hdCamera.actualHeight;
                        var pixels = new uint[width * height];
                        for (int row = 0; row < height; row++)
                            System.Array.Copy(irradiance, row * stride, pixels, row * width, width);
                        int red = 0, green = 0, other = 0;
                        foreach (uint value in pixels)
                        {
                            if (value == 0) continue;
                            float r = Mathf.HalfToFloat((ushort)((value & 2047) << 4));
                            float g = Mathf.HalfToFloat((ushort)(((value >> 11) & 2047) << 4));
                            float b = Mathf.HalfToFloat((ushort)((value >> 22) << 5));
                            // HDRP's RGB-to-HSV epsilon leaves about 1e-4 in non-dominant channels.
                            if (r == 1 && g <= .00011f && b <= .00011f) red++;
                            else if (g == 1 && r <= .00011f && b <= .00011f) green++;
                            else other++;
                        }
                        var root = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
                        Assert.IsNotEmpty(root);
                        var bytes = new byte[pixels.Length * sizeof(uint)];
                        System.Buffer.BlockCopy(pixels, 0, bytes, 0, bytes.Length);
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"B6_SSGI_{step}_{Time.frameCount}.raw"), bytes);
                        TestContext.WriteLine($"B6 SSGI step={step} frame={Time.frameCount} {width}x{height} red={red} green={green} other={other}");
                        Assert.AreEqual(0, other);
                        Assert.AreEqual(step == 1, green > 100);
                        Assert.AreEqual(step == 0, red > 100);
                        if (step != 0) Assert.AreEqual(0, red);
                        if (step != 1) Assert.AreEqual(0, green);
                    }
                    else
                        TestContext.WriteLine($"V3 {branch} frame={Time.frameCount} noisy={noisy} groups={probe.groups} full={probe.expected} dispatches={probe.dispatches} readbacks={probe.readbacks} denoise={probe.denoiseCalls} upscale={probe.upscaleCalls}");
                    Assert.IsFalse(HDCamera.GetOrCreate(camera).IsDLSSRREnabled());
                    Assert.AreEqual(1, probe.dispatches);
                    Assert.AreEqual(1, probe.readbacks);
                    bool half = !noisy && (branch == "RTR" || branch == "RTGI" || branch == "SSGI");
                    Assert.AreEqual(half ? probe.expected / 2 : probe.expected, probe.groups);
                    Assert.AreEqual(noisy ? 0 : 1, probe.denoiseCalls);
                    Assert.AreEqual(half ? 1 : 0, probe.upscaleCalls);
                    if (sampling)
                    {
                        Assert.AreEqual(1, probe.paired.dispatches);
                        Assert.AreEqual(1, probe.paired.readbacks);
                        Assert.AreEqual(probe.expected, probe.paired.groups);
                        Assert.AreEqual(0, probe.paired.denoiseCalls);
                        Assert.AreEqual(0, probe.paired.upscaleCalls);
                        Assert.NotNull(reflections);
                        firstReflection ??= reflections;
                        int matches = EqualDirections(firstReflection, reflections, 0, 0);
                        if (step > 0 && matches == reflections.Length) repeats++;
                        int valid = 0;
                        foreach (ulong pixel in reflections)
                        {
                            if (pixel == 0xbc00000000000000UL) continue;
                            float pdfInverse = Mathf.HalfToFloat((ushort)(pixel >> 48));
                            var l = new Vector3(Mathf.HalfToFloat((ushort)pixel), Mathf.HalfToFloat((ushort)(pixel >> 16)), Mathf.HalfToFloat((ushort)(pixel >> 32)));
                            if (!(pdfInverse > 0 && pdfInverse <= 65504 && Mathf.Abs(l.sqrMagnitude - 1) < .003f)) Assert.Fail($"Invalid RTR {l}, {pdfInverse}");
                            valid++;
                        }
                        Assert.Greater(valid, reflections.Length / 2);
                        TestContext.WriteLine($"B7 RTR frame={Time.frameCount} cameraFrame={HDCamera.GetOrCreate(camera).GetCameraFrameCount()} lag={step} valid={valid} same={matches}");
                        Assert.NotNull(directions);
                        foreach (ulong pixel in directions)
                        {
                            float invPdf = Mathf.HalfToFloat((ushort)(pixel >> 48));
                            if (!(invPdf >= 1 && invPdf <= 65504)) Assert.Fail($"Invalid RTGI inverse PDF {invPdf}");
                        }
                        first ??= directions;
                        int same = EqualDirections(first, directions, 0, 0);
                        int x = EqualDirections(directions, directions, 128, 0);
                        int y = EqualDirections(directions, directions, 0, 128);
                        int control = EqualDirections(directions, directions, 127, 0);
                        TestContext.WriteLine($"B7 RTGI frame={Time.frameCount} lag={step} same={same}/65536 x128={x}/32768 y128={y}/32768 x127={control}/33024");
                        Assert.Less(control, 33024);
                        Assert.Less(x, 32768);
                        Assert.Less(y, 32768);
                        if (step > 0) Assert.Less(same, 65536);
                        var root = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
                        if (!string.IsNullOrEmpty(root))
                        {
                            var bytes = new byte[directions.Length * sizeof(ulong)];
                            System.Buffer.BlockCopy(directions, 0, bytes, 0, bytes.Length);
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"B7_RTGI_{Time.frameCount}.raw"), bytes);
                            System.Buffer.BlockCopy(reflections, 0, bytes, 0, bytes.Length);
                            System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"B7_RTR_{Time.frameCount}.raw"), bytes);
                        }
                        if (step == 32) Assert.Zero(repeats, "Repeated RTR direction frames");
                    }
                    if (shadowSampling)
                    {
                        Assert.NotNull(directions);
                        Assert.AreEqual(1, probe.shadowSamples);
                        uint cameraFrame = HDCamera.GetOrCreate(camera).GetCameraFrameCount();
                        if (step == 0) firstShadowCameraFrame = cameraFrame;
                        Assert.AreEqual(firstShadowCameraFrame + (uint)step, cameraFrame);
                        int valid = 0;
                        foreach (ulong pixel in directions)
                        {
                            float w = Mathf.HalfToFloat((ushort)(pixel >> 48));
                            if (w <= 0) continue;
                            var direction = new Vector3(Mathf.HalfToFloat((ushort)pixel), Mathf.HalfToFloat((ushort)(pixel >> 16)),
                                Mathf.HalfToFloat((ushort)(pixel >> 32)));
                            if (!(w <= 65504 && Mathf.Abs(direction.sqrMagnitude - 1) < .003f))
                                Assert.Fail($"Invalid {branch} direction {direction}, w={w}");
                            ++valid;
                        }
                        Assert.Greater(valid, directions.Length * 3 / 4);
                        int? dirIndexBase = ReadProbeInt(probe, "directionSampleIndexBase");
                        if (dirIndexBase.HasValue)
                        {
                            int expectedBase = noisy ? (int)(cameraFrame & 0x7fffffff)
                                : probe.shadowFrameIndex * probe.shadowSamples + (probe.shadowSamples - 1);
                            Assert.AreEqual(expectedBase, dirIndexBase.Value);
                            Assert.AreEqual(noisy ? 68 : 0, ReadProbeInt(probe, "directionSampleDimBase"));
                        }
                        else
                        {
                            Assert.AreEqual(noisy ? (int)(cameraFrame & 0x7fffffff) : -1, dirIndexBase.Value);
                        }
                        TestContext.WriteLine($"B7 {branch} frame={Time.frameCount} cameraFrame={cameraFrame} sequenceFrame={probe.shadowFrameIndex} valid={valid}");
                        TestContext.WriteLine($"B7 {branch} sampleFrame={(dirIndexBase.HasValue ? dirIndexBase.Value : dirIndexBase.Value)}");
                        var root = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
                        Assert.IsNotEmpty(root, "Shadow direction probe requires an external evidence directory");
                        var bytes = new byte[directions.Length * sizeof(ulong)];
                        System.Buffer.BlockCopy(directions, 0, bytes, 0, bytes.Length);
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"B7_{branch}_{Time.frameCount}.raw"), bytes);
                    }
                    if (area != null)
                    {
                        TestContext.WriteLine($"Area filter={area.filterTracedShadow} historyWrites={probe.areaHistoryWrites} resolves={probe.areaResolves} invalidRG={probe.areaInvalid}");
                        Assert.AreEqual(noisy ? 1 : 0, probe.areaResolves);
                        Assert.AreEqual(noisy ? 0 : 1, probe.areaHistoryWrites);
                        Assert.IsFalse(probe.areaInvalid);
                        if (areaHistorySampling)
                        {
                            uint frame = hdCamera.GetCameraFrameCount();
                            if (step > 0)
                            {
                                Assert.AreEqual(priorAreaFrame + 1, frame);
                                Assert.AreEqual(priorAreaSlot, probe.areaSlot);
                            }
                            priorAreaFrame = frame;
                            priorAreaSlot = probe.areaSlot;
                            var histories = step == 0 ? filteredAreaHistory : new byte[2][];
                            yield return ReadAreaHistories(hdCamera, probe.areaSlot, histories);
                            var root = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
                            Assert.IsNotEmpty(root, "Area history probe requires an external evidence directory");
                            for (int i = 0; i < histories.Length; i++)
                            {
                                var kind = i == 0 ? "Shadow" : "Analytic";
                                System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"B6_AreaHistory_{step}_{kind}.raw"), histories[i]);
                                if (noisy) CollectionAssert.AreEqual(filteredAreaHistory[i], histories[i], kind + " changed in the no-filter frame");
                            }
                            TestContext.WriteLine($"B6 AreaHistory step={step} cameraFrame={frame} slot={probe.areaSlot} previousSlotValid={probe.areaPreviousSlotValid} imports={probe.areaHistoryImports} temporalValidity={probe.areaTemporalValidity:R} {hdCamera.actualWidth}x{hdCamera.actualHeight}");
                            Assert.AreEqual(step != 2, probe.areaPreviousSlotValid);
                            Assert.AreEqual(noisy ? 0 : 2, probe.areaHistoryImports);
                            Assert.AreEqual(!noisy && probe.areaPreviousSlotValid ? 1f : 0f, probe.areaTemporalValidity,
                                "Area temporal validity must reject a skipped history frame");
                        }
                        if (noisy)
                        {
                            int width = hdCamera.actualWidth, height = hdCamera.actualHeight;
                            var root = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
                            void Save(string name, ushort[] data)
                            {
                                Assert.NotNull(data, name);
                                Assert.AreEqual(width * height * 4, data.Length);
                                if (string.IsNullOrEmpty(root)) return;
                                var bytes = new byte[data.Length * sizeof(ushort)];
                                System.Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
                                System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"B6_Area_{Time.frameCount}_{name}.raw"), bytes);
                            }
                            Save("Integration", areaIntegration);
                            Save("Analytic", areaAnalytic);
                            Save("Resolved", areaResolved);
                            int valid = 0, nonTrivial = 0;
                            float maxError = 0;
                            for (int i = 0; i < areaResolved.Length; i += 4)
                            {
                                float x = Mathf.HalfToFloat(areaIntegration[i]);
                                float y = Mathf.HalfToFloat(areaIntegration[i + 1]);
                                float analytic = Mathf.HalfToFloat(areaAnalytic[i]);
                                float value = Mathf.HalfToFloat(areaResolved[i]);
                                float reference = y > 0 ? x / y : 0;
                                float error = Mathf.Abs(value - reference);
                                if (float.IsNaN(error) || error > Mathf.Max(.000001f, Mathf.Abs(reference) * .0005f) ||
                                    float.IsNaN(analytic) || float.IsInfinity(analytic) || areaResolved[i + 1] != areaAnalytic[i] ||
                                    areaResolved[i + 2] != 0 || areaResolved[i + 3] != 0x3c00)
                                    Assert.Fail($"Area resolve pixel {i / 4}: {x:R}/{y:R} -> {value:R}, analytic={analytic:R}");
                                if (y > 0) valid++;
                                if (y > 0 && x != 0 && Mathf.Abs(x - reference) > .001f) nonTrivial++;
                                maxError = Mathf.Max(maxError, error);
                            }
                            Assert.Greater(valid, 0);
                            Assert.Greater(nonTrivial, 0, "The fixture must distinguish normalization from an unmodified integration buffer");
                            TestContext.WriteLine($"B6 Area frame={Time.frameCount} {width}x{height} valid={valid} nonTrivial={nonTrivial} maxError={maxError:R}");
                        }
                    }
                    yield return null;
                }
            }
            finally
            {
                RRBranchProbe.current = null;
                QualitySettings.renderPipeline = pipeline;
                SceneManager.SetActiveScene(previous);
                unload = SceneManager.UnloadSceneAsync(scene);
                CoreUtils.Destroy(profile);
            }
            yield return unload;
            if (target != null)
            {
                target.Release();
                CoreUtils.Destroy(target);
            }
        }

        static int? ReadProbeInt(RRBranchProbe probe, string fieldName)
        {
            var field = typeof(RRBranchProbe).GetField(fieldName,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            return field == null ? (int?)null : (int)field.GetValue(probe);
        }

        static byte[] CropRawBytes(AsyncGPUReadbackRequest r)
        {
            if (r.hasError) return null;
            var src = r.GetData<byte>();
            int w = (int)r.width, h = (int)r.height;
            if (w <= 0 || h <= 0 || src.Length == 0 || src.Length % (w * h) != 0) return null;
            int bpp = src.Length / (w * h);
            int bw = System.Math.Min(256, w), bh = System.Math.Min(256, h);
            int left = (w - bw) / 2, top = (h - bh) / 2;
            var dst = new byte[bw * bh * bpp];
            for (int row = 0; row < bh; row++)
                Unity.Collections.NativeArray<byte>.Copy(src, (top + row) * w * bpp + left * bpp, dst, row * bw * bpp, bw * bpp);
            return dst;
        }

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2RTRFullClassic() => CaptureBN("RTRFull", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2RTRHalfClassic() => CaptureBN("RTRHalf", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2RTGIHalfClassic() => CaptureBN("RTGIHalf", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2RTGIFullClassic() => CaptureBN("RTGIFull", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2RTAOClassic() => CaptureBN("RTAO", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2RTSSSClassic() => CaptureBN("RTSSS", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2DirectionalShadowClassic() => CaptureBN("DirectionalShadow", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2PointShadowClassic() => CaptureBN("PointShadow", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2SpotShadowClassic() => CaptureBN("SpotShadow", false);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB2QualityRTGIClassic() => CaptureBN("QualityGI", false);

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB3PairRTRRTGINoisy() => CaptureBN("Pair", true);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB3DirectionalShadowNoisy() => CaptureBN("DirectionalShadow", true);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB3PointShadowNoisy() => CaptureBN("PointShadow", true);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB3SpotShadowNoisy() => CaptureBN("SpotShadow", true);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB3RTAONoisy() => CaptureBN("RTAO", true);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB3RTSSSNoisy() => CaptureBN("RTSSS", true);
        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")] public IEnumerator BNB3QualityRTGINoisy() => CaptureBN("QualityGI", true);

        static IEnumerator CaptureBN(string tag, bool noisy)
        {
            Assert.IsTrue(Application.isPlaying && SystemInfo.supportsRayTracing);
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            Assert.IsNull(RRBranchProbe.current);
            string root = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR");
            Assert.IsNotEmpty(root, "BN capture requires GLX_RR_TEST_DUMP_DIR");
            System.IO.Directory.CreateDirectory(root);

            bool isPair = tag == "Pair";
            bool isRTR = tag == "RTRFull" || tag == "RTRHalf" || isPair;
            bool isRTGI = tag == "RTGIHalf" || tag == "RTGIFull" || tag == "QualityGI" || isPair;
            bool isQuality = tag == "QualityGI";
            bool isAO = tag == "RTAO";
            bool isSSS = tag == "RTSSS";
            bool isDirectionalShadow = tag == "DirectionalShadow";
            bool isPunctualShadow = tag == "PointShadow" || tag == "SpotShadow";
            bool isShadow = isDirectionalShadow || isPunctualShadow;
            string effect = isShadow ? (isDirectionalShadow ? "Shadow" : "PunctualShadow")
                : isAO ? "RTAO" : isSSS ? "RTSSS" : isRTR && !isRTGI ? "RTR" : "RTGI";

            var previous = SceneManager.GetActiveScene();
            var pipeline = QualitySettings.renderPipeline;
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.NotNull(asset);
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            Scene scene = SceneManager.GetSceneByName("Sponza_2");
            VolumeProfile profile = null;
            AsyncOperation unload;
            try
            {
                SceneManager.SetActiveScene(scene);
                QualitySettings.renderPipeline = asset;
                var camera = Camera.main;
                Assert.NotNull(camera);
                Assert.AreEqual(scene, camera.gameObject.scene);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.RayTracing,
                    FrameSettingsField.SSR, FrameSettingsField.SSGI, FrameSettingsField.SSAO,
                    FrameSettingsField.SubsurfaceScattering, FrameSettingsField.ScreenSpaceShadows, FrameSettingsField.ShadowMaps })
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, true);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                if (isShadow)
                {
                    foreach (var field in new[] { FrameSettingsField.SSR, FrameSettingsField.SSGI, FrameSettingsField.SSAO, FrameSettingsField.SubsurfaceScattering })
                        data.renderingPathCustomFrameSettings.SetEnabled(field, false);
                }
                var volume = new GameObject("BN " + tag).AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                profile = volume.profile;
                if (isAO)
                {
                    var ao = profile.Add<ScreenSpaceAmbientOcclusion>(true);
                    ao.rayTracing.Override(true);
                    ao.intensity.Override(1);
                    ao.quality.levelAndOverride = (0, true);
                    ao.denoise = true;
                    ao.sampleCount = noisy ? 1 : 3;
                }
                if (isSSS)
                {
                    var sss = profile.Add<SubSurfaceScattering>(true);
                    sss.rayTracing.Override(true);
                    sss.sampleCount.Override(noisy ? 2 : 3);
                }
                if (isShadow)
                {
                    foreach (var light in Object.FindObjectsOfType<Light>())
                        if (light.gameObject.scene == scene && (light.type == LightType.Directional) == isDirectionalShadow)
                            light.shadows = LightShadows.None;
                    var source = new GameObject("BN Shadow").AddComponent<Light>();
                    source.type = isDirectionalShadow ? LightType.Directional : tag == "SpotShadow" ? LightType.Spot : LightType.Point;
                    source.transform.position = camera.transform.position + camera.transform.forward * 2;
                    source.transform.rotation = Quaternion.Euler(45, 30, 0);
                    source.range = 15;
                    source.shadows = LightShadows.Soft;
                    var extra = source.gameObject.AddComponent<HDAdditionalLightData>();
                    extra.intensity = 1000;
                    extra.useScreenSpaceShadows = true;
                    extra.useRayTracedShadows = true;
                    extra.filterTracedShadow = true;
                    extra.numRayTracingSamples = noisy ? 1 : 2;
                    if (isDirectionalShadow) extra.angularDiameter = 8;
                    else extra.shapeRadius = .2f;
                    if (isPunctualShadow)
                    {
                        source.transform.SetPositionAndRotation(camera.transform.position + camera.transform.forward * .25f, camera.transform.rotation);
                        source.spotAngle = 120;
                    }
                }
                if (isRTR)
                {
                    var rtr = profile.Add<ScreenSpaceReflection>(true);
                    rtr.enabled.Override(true);
                    rtr.tracing.Override(RayCastingMode.RayTracing);
                    rtr.mode.Override(RayTracingMode.Performance);
                    rtr.quality.levelAndOverride = (0, true);
                    rtr.fullResolution = noisy || tag == "RTRFull";
                    rtr.denoise = true;
                    rtr.minSmoothness = 0;
                }
                if (isRTGI)
                {
                    var gi = profile.Add<GlobalIllumination>(true);
                    gi.enable.Override(true);
                    gi.tracing.Override(RayCastingMode.RayTracing);
                    gi.mode.Override(isQuality ? RayTracingMode.Quality : RayTracingMode.Performance);
                    gi.quality.levelAndOverride = (0, true);
                    gi.fullResolution = tag == "RTGIFull";
                    gi.fullResolutionSS.Override(false);
                    gi.denoise = true;
                    gi.denoiseSS = true;
                    if (isQuality)
                    {
                        gi.sampleCount.Override(2);
                        gi.bounceCount.Override(2);
                    }
                }
                if (noisy && (isRTR || isRTGI || isAO || isSSS || isQuality))
                    data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                if (isPair)
                {
                    var plane = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    plane.transform.SetPositionAndRotation(camera.transform.position + camera.transform.forward, camera.transform.rotation);
                    plane.transform.localScale = new Vector3(4, 4, .01f);
                    plane.GetComponent<MeshRenderer>().sharedMaterial = asset.defaultMaterial;
                }
                data.hasPersistentHistory = true;
                camera.enabled = false;
                yield return null;

                var warmProbe = new RRBranchProbe { camera = camera, branch = effect, noisy = noisy, countersOnly = true };
                RRBranchProbe.current = warmProbe;
                try
                {
                    for (int w = 0; w < 4; ++w)
                    {
                        camera.Render();
                        AsyncGPUReadback.WaitAllRequests();
                        yield return null;
                    }
                    int guard = 0;
                    while (HDCamera.GetOrCreate(camera).GetCameraFrameCount() % 64u != 16u && guard++ < 200)
                    {
                        camera.Render();
                        AsyncGPUReadback.WaitAllRequests();
                        yield return null;
                    }
                }
                finally { RRBranchProbe.current = null; }
                Assert.AreEqual(16u, HDCamera.GetOrCreate(camera).GetCameraFrameCount() % 64u, "BN capture phase alignment");
                string arm = noisy ? "Noisy" : "Classic";
                var manifest = new System.Text.StringBuilder();
                uint prevCameraFrame = 0;
                for (int step = 0; step < 33; ++step)
                {
                    var outputs = new List<KeyValuePair<string, byte[]>>();
                    var probe = new RRBranchProbe { camera = camera, branch = effect, noisy = noisy };
                    if (isPair)
                    {
                        probe.branch = "RTGI";
                        probe.sample = r => outputs.Add(new KeyValuePair<string, byte[]>("RTGI", CropRawBytes(r)));
                        probe.paired = new RRBranchProbe { camera = camera, branch = "RTR", noisy = true,
                            sample = r => outputs.Add(new KeyValuePair<string, byte[]>("RTR", CropRawBytes(r))) };
                    }
                    else
                    {
                        probe.sample = r => outputs.Add(new KeyValuePair<string, byte[]>("cb", CropRawBytes(r)));
                        if (isRTGI || isQuality)
                        {
                            probe.rtgiRawLight = r => outputs.Add(new KeyValuePair<string, byte[]>("raw", CropRawBytes(r)));
                            probe.rtgiResolvedLight = r => outputs.Add(new KeyValuePair<string, byte[]>("resolved", CropRawBytes(r)));
                        }
                        if (isAO)
                            probe.rtaoComposed = r => outputs.Add(new KeyValuePair<string, byte[]>("composed", CropRawBytes(r)));
                        if (isSSS)
                            probe.rtsssComposeInput = r => outputs.Add(new KeyValuePair<string, byte[]>("subsurface", CropRawBytes(r)));
                    }

                    RRBranchProbe.current = probe;
                    camera.Render();
                    RRBranchProbe.current = null;
                    AsyncGPUReadback.WaitAllRequests();
                    var hdNow = HDCamera.GetOrCreate(camera);
                    uint cameraFrame = hdNow.GetCameraFrameCount();
                    if (step > 0) Assert.AreEqual(prevCameraFrame + 1, cameraFrame, "Camera frames must be consecutive");
                    prevCameraFrame = cameraFrame;
                    Assert.IsFalse(hdNow.IsDLSSRREnabled());
                    Assert.Greater(outputs.Count, 0, "BN capture produced no readbacks");

                    var counters = new Dictionary<string, int>();
                    foreach (var kv in outputs)
                    {
                        Assert.NotNull(kv.Value, $"Null readback for {tag}");
                        counters.TryGetValue(kv.Key, out int idx);
                        counters[kv.Key] = idx + 1;
                        string suffix = $"{kv.Key}{idx}";
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(root, $"{tag}_{arm}_{step:D2}_{suffix}.raw"), kv.Value);
                    }
                    if (isPair)
                    {
                        Assert.AreEqual(1, cbCount(outputs, "RTGI"), "Pair mode requires one RTGI direction readback");
                        Assert.AreEqual(1, cbCount(outputs, "RTR"), "Pair mode requires one RTR direction readback");
                    }
                    if (isShadow && cbCount(outputs, "cb") >= 2)
                    {
                        var first = FindNth(outputs, "cb", 0);
                        var second = FindNth(outputs, "cb", 1);
                        Assert.IsFalse(System.Linq.Enumerable.SequenceEqual(first, second), "Shadow sampleIdx loop offset must vary direction");
                    }
                    manifest.AppendLine($"step={step} cameraFrame={cameraFrame} buffers={outputs.Count}");
                    TestContext.WriteLine($"BN step={step} tag={tag} arm={arm} cameraFrame={cameraFrame} buffers={outputs.Count}");
                    yield return null;
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(root, $"{tag}_{arm}_manifest.txt"), manifest.ToString());
                TestContext.WriteLine($"BN capture complete tag={tag} arm={arm} root={root}");
            }
            finally
            {
                RRBranchProbe.current = null;
                QualitySettings.renderPipeline = pipeline;
                SceneManager.SetActiveScene(previous);
                unload = SceneManager.UnloadSceneAsync(scene);
                CoreUtils.Destroy(profile);
            }
            yield return unload;
        }

        static int cbCount(List<KeyValuePair<string, byte[]>> items, string key)
        {
            int n = 0;
            foreach (var kv in items) if (kv.Key == key) ++n;
            return n;
        }

        static byte[] FindNth(List<KeyValuePair<string, byte[]>> items, string key, int nth)
        {
            int n = 0;
            foreach (var kv in items) if (kv.Key == key && n++ == nth) return kv.Value;
            return null;
        }
    }
}
#endif
