#if UNITY_EDITOR
using System.Collections;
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

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator AreaShadowFilterToggle() => Measure("AreaShadow");

        [UnityTest, Explicit("Requires Sponza D3D12 PlayMode")]
        public IEnumerator RTGIDirectionPeriodProbe() => Measure("RTGI", true);

        static int EqualDirections(ulong[] a, ulong[] b, int dx, int dy)
        {
            int count = 0;
            for (int y = 0; y < 256 - dy; y++)
            for (int x = 0; x < 256 - dx; x++)
                if (a[y * 256 + x] == b[(y + dy) * 256 + x + dx]) count++;
            return count;
        }

        static IEnumerator Measure(string branch, bool sampling = false)
        {
            Assert.IsTrue(Application.isPlaying && SystemInfo.supportsRayTracing);
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            Assert.IsNull(RRBranchProbe.current);
            var previous = SceneManager.GetActiveScene();
            var pipeline = QualitySettings.renderPipeline;
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.NotNull(asset);
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            VolumeProfile profile = null;
            AsyncOperation unload;
            try
            {
                SceneManager.SetActiveScene(scene);
                QualitySettings.renderPipeline = asset;
                var camera = Camera.main;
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
                var volume = new GameObject("V3 " + branch).AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                profile = volume.profile;
                HDAdditionalLightData area = null;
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
                    }
                    extra.intensity = 1000;
                    extra.useScreenSpaceShadows = true;
                    extra.useRayTracedShadows = true;
                    extra.filterTracedShadow = true;
                    extra.numRayTracingSamples = 1;
                    if (directional) extra.angularDiameter = 1;
                    else extra.shapeRadius = .2f;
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
                if (sampling)
                {
                    data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                    var plane = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    plane.transform.SetPositionAndRotation(camera.transform.position + camera.transform.forward, camera.transform.rotation);
                    plane.transform.localScale = new Vector3(4, 4, .01f);
                    plane.GetComponent<MeshRenderer>().sharedMaterial = asset.defaultMaterial;
                }
                data.hasPersistentHistory = true;
                camera.enabled = false;
                yield return null;
                Debug.Log($"RRProbe warmup {branch} frame={Time.frameCount}");
                var warmup = area == null ? null : new RRBranchProbe { camera = camera, branch = branch };
                RRBranchProbe.current = warmup;
                camera.Render();
                RRBranchProbe.current = null;
                if (warmup != null)
                {
                    Assert.AreEqual(1, warmup.dispatches);
                    double deadline = Time.realtimeSinceStartupAsDouble + 30;
                    while (warmup.readbacks == 0 && Time.realtimeSinceStartupAsDouble < deadline)
                        yield return null;
                    Assert.AreEqual(1, warmup.readbacks, "Area shadow warmup readback");
                    Assert.IsFalse(warmup.areaInvalid);
                    Assert.AreEqual(1, warmup.areaHistoryWrites);
                    Debug.Log($"RRProbe warmup readback passed {branch} frame={Time.frameCount}");
                }
                yield return null;
                ulong[] first = null, firstReflection = null;
                int repeats = 0;
                int start = Time.frameCount;
                for (int step = 0; step < (sampling ? 33 : 3); step++)
                {
                    bool noisy = sampling || step == 1;
                    if (area != null) area.filterTracedShadow = !noisy;
                    var probe = new RRBranchProbe { camera = camera, branch = branch == "SpotShadow" ? "PunctualShadow" : branch, noisy = noisy };
                    Debug.Log($"RRProbe submit {branch} frame={Time.frameCount} noisy={noisy}");
                    ulong[] directions = null, reflections = null;
                    if (sampling)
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
                        probe.paired = new RRBranchProbe { camera = camera, branch = "RTR", noisy = true, sample = request => reflections = Crop(request) };
                        if (step == 0)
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
                    RRBranchProbe.current = probe;
                    camera.Render();
                    RRBranchProbe.current = null;
                    Debug.Log($"RRProbe rendered {branch} frame={Time.frameCount} dispatches={probe.dispatches}");
                    AsyncGPUReadback.WaitAllRequests();
                    Debug.Log($"RRProbe drained {branch} frame={Time.frameCount} readbacks={probe.readbacks}");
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
                    if (area != null)
                    {
                        TestContext.WriteLine($"Area filter={area.filterTracedShadow} historyWrites={probe.areaHistoryWrites} resolves={probe.areaResolves} invalidRG={probe.areaInvalid}");
                        Assert.AreEqual(noisy ? 1 : 0, probe.areaResolves);
                        Assert.AreEqual(noisy ? 0 : 1, probe.areaHistoryWrites);
                        Assert.IsFalse(probe.areaInvalid);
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
        }
    }
}
#endif
