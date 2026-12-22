using System;
using Glx.DLSSRR.Contracts;
using NUnit.Framework;
using UnityEngine.Experimental.Rendering;
using Slot = Glx.DLSSRR.Contracts.DlssRRResourceSemantic;

namespace UnityEngine.Rendering.HighDefinition.Tests
{
    [Category("WPG")]
    public class RRGuideTests
    {
        static RRInputCapture Layout(int width = 4, bool sss = true) => new RRInputCapture(
            new Vector2Int(width, 1), new Vector2Int(10, 2), GraphicsFormat.R16G16B16A16_SFloat, sss);

        [TestCase(GraphicsFormat.R16G16B16A16_SFloat, 10)]
        [TestCase(GraphicsFormat.B10G11R11_UFloatPack32, 26)]
        public void MockDescriptors(GraphicsFormat color, int dxgi)
        {
            var layout = new RRInputCapture(Layout().input, Layout().output, color, true);
            int[] expected = { 0, dxgi, dxgi, 40, 34, 10, 10, 10, 41, dxgi, 54, dxgi };
            for (int i = 1; i < expected.Length; ++i)
            {
                var slot = (Slot)i;
                Assert.IsTrue(layout.TryMock(slot, true, out var d));
                Assert.AreEqual(slot, d.Semantic);
                Assert.AreEqual(IntPtr.Zero, d.NativeResource);
                Assert.AreEqual(expected[i], d.DxgiFormat);
                Assert.AreEqual(i == 2 || i == 11 ? 10 : 4, d.Width);
                Assert.AreEqual(i == 2 || i == 11 ? 2 : 1, d.Height);
                Assert.AreEqual(i == 2 ? 8 : i == 11 ? 2048 : 64, d.ResourceState);
                Assert.AreEqual(DlssRRResourceLifetime.ValidUntilPresent, d.Lifetime);
                Assert.IsFalse(d.Optional);
            }
            Assert.IsFalse(Layout(4, false).TryMock(Slot.SubsurfaceScattering, true, out _));
            Assert.IsFalse(Layout().TryMock(Slot.MotionVectors, false, out _));
            Assert.IsFalse(Layout(0).TryMock(Slot.Depth, true, out _));
            Assert.IsFalse(layout.TryMock((Slot)12, true, out _));
            Assert.IsFalse(new RRInputCapture(layout.input, layout.output, GraphicsFormat.R8G8B8A8_SRGB, false).valid);
            Assert.AreEqual(float.MaxValue, RRInputCapture.ClearValue(Slot.SpecularHitDistance).r);
            Assert.AreEqual(Color.clear, RRInputCapture.ClearValue(Slot.SubsurfaceScattering));
        }

        [Test]
        public void ResolvedDepthAndMotion()
        {
            Assert.IsTrue(RRInputCapture.DepthInverted && RRInputCapture.DepthJittered);
            Assert.IsFalse(RRInputCapture.MotionVectorsJittered);
            Assert.AreEqual(Vector2.one, RRInputCapture.MotionVectorScale);
            Assert.AreEqual(Vector2.zero, RRInputCapture.DecodeMotion(new Vector2(2, 0)));
            Assert.AreEqual(Vector2.zero, RRInputCapture.DecodeMotion(new Vector2(1.01f, .5f)));
            var delta = new Vector2(1, -.75f);
            Assert.AreEqual(delta, RRInputCapture.DecodeMotion(delta));
        }

        [Test]
        public void CoverageRejectsUnknownUnsupportedAndIncomplete()
        {
            var missing = RRGuideCoverageBuilder.Build(null, 7, 42, true, false, false, (RRProducer)uint.MaxValue);
            Assert.AreNotEqual(0, missing.FailureCode);
            Assert.AreEqual(uint.MaxValue, missing.UnknownRendererCount);
            Assert.IsNotEmpty(missing.FailureReason);
            const DlssRRRenderableClass lit = DlssRRRenderableClass.DeferredLit;
            var all = (RRProducer)uint.MaxValue;
            DlssRRGuideCoverageReport Check(DlssRRRenderableClass classes, RRProducer ready, bool motion = true,
                bool sss = false, bool rt = false, uint version = 1) => RRGuideCoverageBuilder.Evaluate(
                    new DlssRRContentProfileSnapshot(7, 3, version, classes, DlssRRTransparencyPolicy.Unsupported,
                        true, true, true), 42, motion, sss, rt, ready);
            foreach (DlssRRRenderableClass c in Enum.GetValues(typeof(DlssRRRenderableClass)))
            {
                if (c == lit) continue;
                var rejected = Check(lit | c, all);
                Assert.AreNotEqual(0, rejected.FailureCode, c.ToString());
                Assert.AreNotEqual(0UL, rejected.UnsupportedClasses & (ulong)c);
            }
            Assert.AreNotEqual(0, Check(0, all).FailureCode);
            Assert.AreNotEqual(0, Check(lit, all, version: 2).FailureCode);
            Assert.AreNotEqual(0, Check(lit, all, motion: false).FailureCode);
            Assert.AreNotEqual(0, Check(lit, all & ~RRProducer.Sss, sss: true).FailureCode);
            Assert.AreNotEqual(0, Check(lit, all & ~RRProducer.RtSss, sss: true, rt: true).FailureCode);
            var report = Check(lit, all & ~RRProducer.HitDistance);
            Assert.AreEqual(42, report.FrameIndex);
            Assert.AreEqual((uint)RRProducer.HitDistance, report.RequiredProducerMask & ~report.ReadyProducerMask);
            Assert.AreNotEqual(0, report.FailureCode);
            Assert.IsNotEmpty(report.FailureReason);
            // Pure mask arithmetic only, never an availability decision.
            Assert.AreEqual(0, Check(lit, all & ~RRProducer.Sss).FailureCode);
        }

        static void RequireDevice()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 &&
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                Assert.Ignore("Requires D3D textures and compute");
        }

        [Test]
        public void PersistentGenerationAndDelayedRelease()
        {
            RequireDevice();
            using var resources = new RRGuideResources();
            ulong ticket = 0;
            try
            {
                Assert.IsTrue(resources.TryAcquire(Layout(), out ticket));
                var first = resources.Describe(ticket, Slot.Depth, 64);
                var depth = resources.Get(ticket, Slot.Depth);
                Assert.AreEqual(GraphicsFormat.D32_SFloat, depth.rt.depthStencilFormat);
                Assert.AreNotEqual(IntPtr.Zero, first.NativeResource);
                Assert.AreNotEqual(resources.Get(ticket, Slot.OutputColor), resources.Get(ticket, Slot.FallbackColor));
                Assert.IsFalse(resources.TryAcquire(Layout(), out _));
                Assert.IsFalse(resources.TryAcquire(Layout(5), out _));
                ulong stale = ticket;
                resources.Retire(ticket);
                Assert.IsTrue(resources.TryAcquire(Layout(), out ticket));
                Assert.Throws<InvalidOperationException>(() => resources.Retire(stale));
                Assert.AreSame(depth, resources.Get(ticket, Slot.Depth));
                Assert.AreEqual(first.ResourceGeneration, resources.Describe(ticket, Slot.Depth, 64).ResourceGeneration);
                resources.Retire(ticket);
                Assert.IsTrue(resources.TryAcquire(Layout(5, false), out ticket));
                Assert.IsNull(depth.rt);
                var resized = resources.Describe(ticket, Slot.Depth, 64);
                Assert.AreEqual(5, resized.Width);
                Assert.Greater(resized.ResourceGeneration, first.ResourceGeneration);
                Assert.Throws<ArgumentOutOfRangeException>(() => resources.Get(ticket, Slot.SubsurfaceScattering));
                var handle = resources.Get(ticket, Slot.Albedo);
                resources.Invalidate();
                Assert.Throws<InvalidOperationException>(() => resources.Describe(ticket, Slot.Depth, 64));
                Assert.IsNotNull(handle.rt);
                resources.Retire(ticket);
                Assert.IsNull(handle.rt);
                Assert.IsTrue(resources.TryAcquire(Layout(), out ticket));
                handle = resources.Get(ticket, Slot.InputColor);
                resources.Dispose();
                Assert.IsNotNull(handle.rt);
                resources.Retire(ticket);
                ticket = 0;
                Assert.IsNull(handle.rt);
                Assert.IsFalse(resources.TryAcquire(Layout(), out _));
            }
            finally
            {
                if (ticket != 0) resources.Retire(ticket);
            }
        }

#if UNITY_EDITOR
        static Texture2DArray Input(params Color[] pixels)
        {
            var texture = new Texture2DArray(pixels.Length, 1, 1, TextureFormat.RGBAFloat, false, true);
            texture.SetPixels(pixels, 0);
            texture.Apply();
            return texture;
        }

        internal static Material CaptureMaterial()
        {
            const string path = "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RR/RRGuideCapture.shader";
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.IsNotNull(shader);
            Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(shader));
            Assert.IsTrue(shader.isSupported);
            return CoreUtils.CreateEngineMaterial(shader);
        }

        // Run in Editor PlayMode on the chosen scene with a tagged main camera. This is
        // a Classic diagnostic, not a coverage, exposure, noisy-input or RR acceptance test.
        [UnityEngine.TestTools.UnityTest, Explicit("Needs a configured HDRP main camera with full-resolution Performance RTR")]
        public System.Collections.IEnumerator G8ClassicGuideCapture() => SceneGuides(false);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12 Forward Lit")]
        public System.Collections.IEnumerator G8ForwardGuideCapture() => SceneGuides(true);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12 RTSSS")]
        public System.Collections.IEnumerator G8RtSssGuideCapture() => SceneGuides(false, RRProducer.RtSss);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12 object motion")]
        public System.Collections.IEnumerator G8MovingObjectWithoutSss() => SceneGuides(false, 0, true);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12 camera motion")]
        public System.Collections.IEnumerator G8MovingCamera() => SceneGuides(false, moveCamera: true);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12 TAA")]
        public System.Collections.IEnumerator G8JitterStatic() => SceneGuides(false, jitter: true);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12 TAA translation")]
        public System.Collections.IEnumerator G8JitterCamera() => SceneGuides(false, moveCamera: true, jitter: true);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12 previews")]
        public System.Collections.IEnumerator G7PreviewChannels() => SceneGuides(false, jitter: true, debugViews: true);

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator G8MixedUnlitRejected() => SceneGuides(false, unlit: true);

        static System.Collections.IEnumerator SceneGuides(bool forward, RRProducer scattering = RRProducer.Sss, bool moving = false, bool moveCamera = false, bool jitter = false, bool debugViews = false, bool unlit = false)
        {
            RequireDevice();
            Assert.IsTrue(Application.isPlaying);
            var previous = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var pipeline = QualitySettings.renderPipeline;
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.NotNull(asset);
            yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("Sponza_2", UnityEngine.SceneManagement.LoadSceneMode.Additive);
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByName("Sponza_2");
            VolumeProfile profile = null;
            Material unlitMaterial = null;
            try
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                if (forward)
                {
                    asset = UnityEngine.Object.Instantiate(asset);
                    var settings = asset.currentPlatformRenderPipelineSettings;
                    settings.supportedLitShaderMode = RenderPipelineSettings.SupportedLitShaderMode.ForwardOnly;
                    asset.currentPlatformRenderPipelineSettings = settings;
                }
                QualitySettings.renderPipeline = asset;
                var camera = Camera.main;
                Assert.NotNull(camera);
                Assert.AreEqual(scene, camera.gameObject.scene);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.customRenderingSettings = true;
                if (jitter)
                {
                    data.hasPersistentHistory = true;
                    camera.enabled = false;
                    data.antialiasing = HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing;
                    data.taaJitterScale = 1f;
                    data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.Postprocess, true);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.Postprocess] = true;
                }
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.ObjectMotionVectors, FrameSettingsField.RayTracing, FrameSettingsField.SSR })
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, true);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SubsurfaceScattering, scattering != 0);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SubsurfaceScattering] = true;
                var sentinel = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sentinel.name = "RR ForceNoMotion";
                float distance = Mathf.Max(.5f, camera.nearClipPlane * 2);
                sentinel.transform.position = camera.ViewportToWorldPoint(new Vector3(.25f, .25f, distance));
                sentinel.transform.localScale = Vector3.one * (.08f * distance);
                var renderer = sentinel.GetComponent<MeshRenderer>();
                if (unlit)
                {
                    unlitMaterial = new Material(UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(
                        "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Unlit/Unlit.shader"));
                    var snapshot = new DlssRRContentProfileSnapshot(7, 3, RRGuideCoverageBuilder.ProducerVersion,
                        DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.Unlit | DlssRRRenderableClass.Sss,
                        DlssRRTransparencyPolicy.ColorBeforeTransparency, true, true, false);
                    var report = RRGuideCoverageBuilder.Evaluate(snapshot, (uint)Time.frameCount, true, true, false, (RRProducer)uint.MaxValue);
                    Assert.AreNotEqual(0, report.FailureCode);
                    Assert.AreEqual((ulong)DlssRRRenderableClass.Unlit, report.UnsupportedClasses);
                    TestContext.WriteLine($"Mixed rejection: {report.FailureReason}");
                }
                renderer.sharedMaterial = unlit ? unlitMaterial : asset.defaultMaterial;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                Transform mover = null;
                if (moving || moveCamera)
                {
                    mover = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                    mover.SetPositionAndRotation(camera.ViewportToWorldPoint(new Vector3(.4375f, .53125f, distance)), camera.transform.rotation);
                    mover.localScale = new Vector3(.08f, .08f, .001f) * distance;
                    var movingRenderer = mover.GetComponent<MeshRenderer>();
                    movingRenderer.sharedMaterial = asset.defaultMaterial;
                    movingRenderer.motionVectorGenerationMode = moveCamera ? MotionVectorGenerationMode.Camera : MotionVectorGenerationMode.Object;
                }
                var volume = new GameObject("RR Classic capture").AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                profile = volume.profile;
                var sss = profile.Add<SubSurfaceScattering>(true);
                sss.rayTracing.Override(scattering == RRProducer.RtSss);
                sss.sampleCount.Override(1);
                var reflections = profile.Add<ScreenSpaceReflection>(true);
                reflections.enabled.Override(true);
                reflections.tracing.Override(RayCastingMode.RayTracing);
                reflections.mode.Override(RayTracingMode.Performance);
                reflections.quality.levelAndOverride = (0, true);
                reflections.fullResolution = true;
                reflections.minSmoothness = 0f;
                reflections.smoothnessFadeStart = .05f;
                reflections.rayLength = 100f;
                reflections.layerMask.Override(-1);
                yield return null;
                camera.Render();
                var previousJitter = HDCamera.GetOrCreate(camera).taaJitter;
                if (jitter) TestContext.WriteLine($"Warmup frame={Time.frameCount} jitter=({previousJitter.x:R},{previousJitter.y:R})");
                yield return null;
                var active = HDCamera.GetOrCreate(camera).volumeStack.GetComponent<ScreenSpaceReflection>();
                TestContext.WriteLine($"RTR {active.tracing.value} {active.mode.value} full={active.fullResolution} min={active.minSmoothness} length={active.rayLength}");
                Assert.IsTrue(active.fullResolution && active.mode.value == RayTracingMode.Performance);
                Assert.AreEqual(0f, active.minSmoothness);
                Assert.AreEqual(forward ? LitShaderMode.Forward : LitShaderMode.Deferred, HDCamera.GetOrCreate(camera).frameSettings.litShaderMode);
                if (debugViews)
                {
                    var debug = camera.gameObject.AddComponent<RRGuideDebug>();
                    const string root = "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RR/";
                    debug.captureShader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(root + "RRGuideCapture.shader");
                    debug.unpackShader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(root + "RRGuideUnpack.compute");
                    Assert.IsFalse(debug.Capture());
                    foreach (RRGuideDebug.Channel channel in Enum.GetValues(typeof(RRGuideDebug.Channel)))
                    {
                        if (channel == RRGuideDebug.Channel.Off) continue;
                        debug.channel = channel;
                        Assert.IsNull(debug.Export());
                        Assert.IsTrue(debug.Capture(), channel.ToString());
                        Assert.IsNull(RRGuideCapture.Request);
                        var path = debug.Export();
                        var dir = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                        var copy = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(path));
                        System.IO.File.Move(path, copy);
                        var image = new Texture2D(2, 2);
                        try
                        {
                            Assert.IsTrue(image.LoadImage(System.IO.File.ReadAllBytes(copy)));
                            Assert.AreEqual(camera.pixelWidth, image.width);
                            Assert.AreEqual(camera.pixelHeight, image.height);
                            var pixels = image.GetPixels32();
                            if (channel == RRGuideDebug.Channel.Depth)
                            {
                                int lower = image.width * (image.height / 4) + image.width / 4;
                                int upper = lower + image.width * (image.height / 2);
                                Assert.Greater(pixels[lower].r, 160, "Expected the near ForceNoMotion cube at bottom left");
                                Assert.Less(pixels[upper].r, 160);
                            }
                            var j = HDCamera.GetOrCreate(camera).taaJitter;
                            TestContext.WriteLine($"G7 {channel} {copy} jitter=({j.x:R},{j.y:R})");
                            if (channel == RRGuideDebug.Channel.Jitter || channel == RRGuideDebug.Channel.Motion)
                            {
                                var offset = channel == RRGuideDebug.Channel.Jitter ? (Vector2)j : Vector2.zero;
                                Assert.IsTrue(Array.TrueForAll(pixels, p => Mathf.Abs(p.r - 255 * (.5f + offset.x)) <= 1 &&
                                    Mathf.Abs(p.g - 255 * (.5f + offset.y)) <= 1 && p.b == 0 && p.a == 255));
                            }
                            else Assert.IsTrue(Array.Exists(pixels, p => !p.Equals(pixels[0])), channel.ToString());
                        }
                        finally { CoreUtils.Destroy(image); }
                        yield return null;
                    }
                    data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SubsurfaceScattering, false);
                    debug.channel = RRGuideDebug.Channel.Scattering;
                    Assert.IsFalse(debug.Capture());
                    Assert.IsNull(debug.Export());
                    Assert.IsNull(RRGuideCapture.Request);
                    yield break;
                }
                Vector2? expectedMotion = null;
                if (moving || moveCamera)
                {
                    var vp = GL.GetGPUProjectionMatrix(camera.nonJitteredProjectionMatrix, true) * camera.worldToCameraMatrix;
                    var previousFace = vp.MultiplyPoint(mover.TransformPoint(Vector3.back * .5f));
                    var center = camera.ViewportToWorldPoint(new Vector3(.5f, .5f, distance));
                    if (moveCamera)
                    {
                        camera.transform.position += mover.position - center;
                        vp = GL.GetGPUProjectionMatrix(camera.nonJitteredProjectionMatrix, true) * camera.worldToCameraMatrix;
                    }
                    else mover.position = center;
                    var currentFace = vp.MultiplyPoint(mover.TransformPoint(Vector3.back * .5f));
                    Vector2 delta = (currentFace - previousFace) * .5f;
                    if (SystemInfo.graphicsUVStartsAtTop) delta.y = -delta.y;
                    Assert.Greater(Mathf.Abs(delta.x), .05f);
                    Assert.Greater(Mathf.Abs(delta.y), .02f);
                    expectedMotion = delta;
                }
                if (unlit)
                {
                    var shader = unlitMaterial.shader;
                    var modes = new System.Collections.Generic.List<string>();
                    for (int i = 0; i < shader.passCount; i++)
                        modes.Add(shader.FindPassTagValue(i, new ShaderTagId("LightMode")).name);
                    TestContext.WriteLine("Unlit LightMode: " + string.Join(",", modes));
                    CollectionAssert.Contains(modes, "ForwardOnly");
                    CollectionAssert.DoesNotContain(modes, "GBuffer");
                }
                // Run nested assertions inside this iterator's finally boundary.
                var capture = CaptureCamera(camera, forward, scattering, expectedMotion, moveCamera, jitter ? previousJitter : (Vector4?)null, unlit);
                while (capture.MoveNext()) yield return capture.Current;
            }
            finally
            {
                QualitySettings.renderPipeline = pipeline;
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);
                foreach (var root in scene.GetRootGameObjects()) root.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
                CoreUtils.Destroy(unlitMaterial);
                CoreUtils.Destroy(profile);
                if (forward) CoreUtils.Destroy(asset);
            }
        }

        static System.Collections.IEnumerator CaptureCamera(Camera camera, bool forward, RRProducer expectedSss, Vector2? expectedMotion, bool moveCamera, Vector4? previousJitter, bool unlit)
        {
            Assert.IsNull(RRGuideCapture.Request);
            using var resources = new RRGuideResources();
            const string path = "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RR/RRGuideUnpack.compute";
            var unpack = new RRGuideUnpackPass(UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(path));
            var masks = new System.Collections.Generic.Dictionary<Slot, byte[]>();
            var material = CaptureMaterial();
            ulong lease = 0;
            var data = new System.Collections.Generic.Dictionary<Slot, byte[]>();
            RRGuideCapture capture = null;
            RRInputCapture layout = default;
            Vector4 sample = default;
            int frame = -1;
            string error = null;
            try
            {
                RRGuideCapture.Request = (hd, format) =>
                {
                    if (hd.camera != camera || capture != null || error != null) return null;
                    var size = new Vector2Int(hd.actualWidth, hd.actualHeight);
                    layout = new RRInputCapture(size, size, format, hd.frameSettings.IsEnabled(FrameSettingsField.SubsurfaceScattering));
                    if (!resources.TryAcquire(layout, out lease))
                    {
                        error = "Guide allocation failed";
                        return null;
                    }
                    frame = Time.frameCount;
                    var j = sample = hd.taaJitter;
                    TestContext.WriteLine($"G8 frame={frame} jitter=({j.x:R},{j.y:R},{j.z:R},{j.w:R})");
                    capture = new RRGuideCapture(resources, lease, material, (slot, request) =>
                    {
                        if (request.hasError || data.ContainsKey(slot)) error = "Invalid readback: " + slot;
                        else data.Add(slot, request.GetData<byte>().ToArray());
                    }, unpack, (slot, request) =>
                    {
                        if (request.hasError || masks.ContainsKey(slot)) error = "Invalid mask readback: " + slot;
                        else masks.Add(slot, Array.ConvertAll(request.GetData<uint>().ToArray(), flags => checked((byte)flags)));
                    });
                    return capture;
                };
                camera.Render();
                for (int i = 0; i < 120 && error == null && (masks.Count < (layout.sss ? 5 : 4) || data.Count < (layout.sss ? 8 : 7)); ++i)
                    yield return null;
                Assert.IsNull(error);
                Assert.IsNotNull(capture, "No eligible camera frame");
                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                string dir = System.IO.Path.Combine(root, $"WPG_Classic_{camera.GetInstanceID()}_{frame}_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(dir);
                TestContext.WriteLine($"{dir}: scheduled={capture.scheduled}, depth={capture.sourceDepthFormat}, motion={capture.sourceMotionFormat}");
                foreach (var item in data)
                {
                    // D32 is sampled into R32 for portable byte readback, not linearized.
                    var fmt = item.Key == Slot.Depth ? GraphicsFormat.R32_SFloat : layout.Format(item.Key);
                    Assert.AreEqual(layout.input.x * layout.input.y * GraphicsFormatUtility.GetBlockSize(fmt), item.Value.Length);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir,
                        $"{layout.input.x}x{layout.input.y}_{item.Key}_{fmt}.raw"), item.Value);
                }
                foreach (var slot in new[] { Slot.Depth, Slot.MotionVectors, Slot.ColorBeforeTransparency, Slot.SpecularHitDistance })
                    Assert.IsTrue(data.ContainsKey(slot), "Missing producer/readback: " + slot);
                Assert.AreEqual(layout.sss ? 5 : 4, masks.Count);
                foreach (var pair in masks)
                {
                    Assert.AreEqual(layout.input.x * layout.input.y, pair.Value.Length);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, pair.Key + ".mask"), pair.Value);
                }
                var motion = masks[Slot.MotionVectors];
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "Depth.mask"), Array.ConvertAll(motion, flags => (byte)(flags & 3)));
                Assert.AreEqual(expectedSss, capture.scheduled & (RRProducer.Sss | RRProducer.RtSss));
                Assert.AreEqual(expectedSss != 0, layout.sss);
                Assert.AreEqual(layout.sss, masks.ContainsKey(Slot.SubsurfaceScattering));
                if (previousJitter.HasValue)
                {
                    var before = (Vector2)previousJitter.Value;
                    var after = (Vector2)sample;
                    Assert.Greater(before.sqrMagnitude, 0f);
                    Assert.Greater(after.sqrMagnitude, 0f);
                    Assert.Greater((after - before).magnitude, .2f);
                    Assert.AreEqual(sample.x, sample.z * layout.input.x, 1e-6f);
                    Assert.AreEqual(sample.y, sample.w * layout.input.y, 1e-6f);
                    var near = camera.nearClipPlane;
                    var far = camera.farClipPlane;
                    var offset = moveCamera ? new Vector2(.0625f, -.03125f) * Mathf.Max(.5f, near * 2) : Vector2.zero;
                    float worst = 0;
                    for (int i = 0; i < motion.Length; i++)
                    {
                        if (motion[i] == 7) continue;
                        float z = BitConverter.ToSingle(data[Slot.Depth], 4 * i);
                        // Pure lateral translation scales with reciprocal eye depth, including the far plane.
                        var reference = offset * (z / near + (1f - z) / far);
                        float x = Mathf.HalfToFloat(BitConverter.ToUInt16(data[Slot.MotionVectors], 4 * i));
                        float y = Mathf.HalfToFloat(BitConverter.ToUInt16(data[Slot.MotionVectors], 4 * i + 2));
                        if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z)) Assert.Fail($"Nonfinite sample at {i}");
                        worst = Mathf.Max(worst, Mathf.Max(Mathf.Abs(x - reference.x), Mathf.Abs(y - reference.y)));
                    }
                    TestContext.WriteLine($"Jitter MV near={near:R} far={far:R} maxError={worst:R}");
                    Assert.Less(worst, .0002f);
                }
                if (expectedMotion.HasValue)
                {
                    var expected = expectedMotion.Value;
                    var mv = data[Slot.MotionVectors];
                    float maxError = 0;
                    for (int y = -4; y < 4; y++)
                    for (int x = -4; x < 4; x++)
                    {
                        int i = (layout.input.y / 2 + y) * layout.input.x + layout.input.x / 2 + x;
                        Assert.AreEqual(3, motion[i]);
                        float dx = Mathf.HalfToFloat(BitConverter.ToUInt16(mv, 4 * i));
                        float dy = Mathf.HalfToFloat(BitConverter.ToUInt16(mv, 4 * i + 2));
                        if (!(Mathf.Abs(dx) <= 1 && Mathf.Abs(dy) <= 1)) Assert.Fail($"Invalid MV at {i}");
                        maxError = Mathf.Max(maxError, Mathf.Abs(dx - expected.x), Mathf.Abs(dy - expected.y));
                    }
                    TestContext.WriteLine($"{(moveCamera ? "Camera" : "Object")} MV 8x8 expected=({expected.x:R},{expected.y:R}) maxError={maxError:R}");
                    Assert.Less(maxError, .0002f);
                }
                int sentinels = 0, scattering = 0, nonzero = 0;
                for (int i = 0; i < motion.Length; ++i)
                {
                    if (motion[i] == 7)
                    {
                        sentinels++;
                        if (BitConverter.ToUInt32(data[Slot.MotionVectors], 4 * i) != 0) Assert.Fail($"Motion sentinel at {i}");
                    }
                    else if (motion[i] != 3) Assert.Fail($"Missing depth/motion write at {i}");
                    if (masks[Slot.ColorBeforeTransparency][i] != 3) Assert.Fail($"Missing snapshot at {i}");
                    if (!layout.sss) continue;
                    byte sss = masks[Slot.SubsurfaceScattering][i];
                    if (sss == 3)
                    {
                        scattering++;
                        ushort bits = BitConverter.ToUInt16(data[Slot.SubsurfaceScattering], 2 * i);
                        if ((bits & 0x7c00) == 0x7c00) Assert.Fail($"Nonfinite SSS at {i}");
                        if ((bits & 0x7fff) != 0) nonzero++;
                    }
                    else if (sss != 2 || BitConverter.ToUInt16(data[Slot.SubsurfaceScattering], 2 * i) != 0)
                        Assert.Fail($"Invalid SSS mask/default at {i}");
                }
                TestContext.WriteLine($"ForceNoMotion={sentinels}, SSS stencil={scattering}, nonzero={nonzero}, omitted={!layout.sss}");
                if (layout.sss) Assert.Greater(nonzero, 0);
                Assert.Greater(sentinels, 0);
                if (layout.sss) Assert.That(scattering, Is.InRange(1, motion.Length - 1));
                var mask = masks[Slot.Albedo];
                var producer = forward ? RRProducer.Forward : RRProducer.Deferred;
                Assert.AreEqual(producer, capture.scheduled & (RRProducer.Forward | RRProducer.Deferred));
                int applicable = 0, mismatches = 0;
                for (int i = 0; i < mask.Length; ++i)
                {
                    if (mask[i] == 3) applicable++;
                    else if (mask[i] != 2) Assert.Fail($"Missing surface write or invalid mask {mask[i]} at {i}");
                    float z = BitConverter.ToSingle(data[Slot.Depth], 4 * i);
                    if (unlit && motion[i] == 7 && (mask[i] != 2 || !(z > .4f && z < .6f)))
                        Assert.Fail($"Expected unsupported near Unlit pixel at {i}, depth={z}, mask={mask[i]}");
                    if ((mask[i] == 3) != (z > 0)) mismatches++;
                }
                TestContext.WriteLine($"{producer} applicable={applicable}, defaults={mask.Length - applicable}, depth mismatches={mismatches}");
                Assert.AreEqual(unlit ? sentinels : 0, mismatches, "Unexpected Sponza surface coverage gap");
                Assert.Greater(applicable, 0);
                foreach (var slot in new[] { Slot.Albedo, Slot.SpecularAlbedo, Slot.NormalRoughness })
                {
                    Assert.IsTrue(data.TryGetValue(slot, out var bytes), "Missing surface guide: " + slot);
                    var clear = RRInputCapture.ClearValue(slot);
                    for (int i = 0; i < mask.Length; ++i)
                    {
                        Color value = default;
                        for (int c = 0; c < 4; ++c)
                        {
                            float v = Mathf.HalfToFloat(BitConverter.ToUInt16(bytes, i * 8 + c * 2));
                            if (float.IsNaN(v) || float.IsInfinity(v) || v == -65504f || (mask[i] == 2 && v != clear[c]))
                                Assert.Fail($"{slot}[{i},{c}] invalid value {v}, mask={mask[i]}");
                            value[c] = v;
                        }
                        if (mask[i] != 3) continue;
                        if (slot == Slot.NormalRoughness)
                        {
                            float length = new Vector3(value.r, value.g, value.b).magnitude;
                            if (Mathf.Abs(length - 1) > .001f || value.a < 0 || value.a > 1)
                                Assert.Fail($"Invalid normal/roughness at {i}: {value}");
                        }
                        else if (value.a != 1) Assert.Fail($"{slot}[{i}] invalid alpha {value.a}");
                    }
                }
                var distances = data[Slot.SpecularHitDistance];
                int hits = 0, misses = 0;
                for (int offset = 0; offset < distances.Length; offset += sizeof(float))
                {
                    float value = BitConverter.ToSingle(distances, offset);
                    if (masks[Slot.SpecularHitDistance][offset / 4] != (value == float.MaxValue ? 2 : 3))
                        Assert.Fail($"Invalid hit mask at {offset / 4}");
                    if (value == float.MaxValue) misses++;
                    else if (value > 0 && value < float.MaxValue) hits++;
                    else Assert.Fail($"Invalid hit distance {value} at {offset / sizeof(float)}");
                }
                TestContext.WriteLine($"RTR hits={hits}, misses={misses}");
                Assert.Greater(hits, 0, "No valid reflection hit in the capture fixture");
                Assert.Greater(misses, 0, "No sky or miss in the capture fixture");
                Assert.AreEqual(layout.sss, data.ContainsKey(Slot.SubsurfaceScattering));
                Assert.AreEqual(GraphicsFormat.D32_SFloat, resources.Get(lease, Slot.Depth).rt.depthStencilFormat);
                Assert.AreEqual(GraphicsFormat.R16G16_SFloat, capture.sourceMotionFormat);
            }
            finally
            {
                RRGuideCapture.Request = null;
                if (lease != 0)
                {
                    AsyncGPUReadback.WaitAllRequests();
                    resources.Retire(lease);
                }
                CoreUtils.Destroy(material);
            }
        }

        [Test]
        public void CaptureDepthMotionDistanceSnapshotAndSignedSss()
        {
            RequireDevice();
            using var resources = new RRGuideResources();
            using var cmd = new CommandBuffer();
            Assert.IsTrue(resources.TryAcquire(Layout(), out ulong lease));
            Material material = null;
            Texture2DArray src = null, aux = null, after = null;
            RenderTexture staging = null;
            try
            {
                material = CaptureMaterial();
                src = Input(Color.black, Color.white * .25f, Color.white * .5f, Color.white);
                aux = Input(new Color(2, 0, 0, 1), new Color(.25f, -.5f, 0, 0),
                    new Color(1, .125f, 0, -1), new Color(-1, 0, 0, 1));
                after = Input(Color.white, Color.white * .25f, Color.black, Color.white);
                staging = new RenderTexture(4, 1, 0, GraphicsFormat.R32_SFloat);
                Assert.IsTrue(staging.Create());
                RenderTexture Get(Slot s) => resources.Get(lease, s).rt;
                var props = new MaterialPropertyBlock();
                props.SetTexture("_RRSource", src);
                props.SetTexture("_RRAux", aux);
                void Draw(int pass, RenderTexture target)
                {
                    if (pass == 1) cmd.SetRenderTarget(target, Get(Slot.Depth));
                    else cmd.SetRenderTarget(target);
                    cmd.SetViewport(new Rect(0, 0, 4, 1));
                    cmd.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 3, 1, props);
                }
                Draw(0, Get(Slot.ColorBeforeTransparency));
                Draw(1, Get(Slot.MotionVectors));
                Draw(3, Get(Slot.SpecularHitDistance));
                props.SetTexture("_RRFixed", Get(Slot.Depth));
                Draw(4, staging);
                props.SetTexture("_RRSource", after);
                props.SetTexture("_RRFixed", Get(Slot.ColorBeforeTransparency));
                Draw(2, Get(Slot.SubsurfaceScattering));
                Graphics.ExecuteCommandBuffer(cmd);
                T[] Read<T>(RenderTexture texture) where T : struct
                {
                    var req = AsyncGPUReadback.Request(texture, 0);
                    req.WaitForCompletion();
                    Assert.IsFalse(req.hasError);
                    return req.GetData<T>().ToArray();
                }
                CollectionAssert.AreEqual(new[] { 0f, .25f, .5f, 1f }, Read<float>(staging));
                CollectionAssert.AreEqual(new[] { float.MaxValue, .25f, float.MaxValue, 1f }, Read<float>(Get(Slot.SpecularHitDistance)));
                float[] Half(Slot s) => Array.ConvertAll(Read<ushort>(Get(s)), Mathf.HalfToFloat);
                CollectionAssert.AreEqual(new[] { 0f, 0f, .25f, -.5f, 1f, .125f, -1f, 0f }, Half(Slot.MotionVectors));
                var snapshot = Half(Slot.ColorBeforeTransparency);
                Assert.AreEqual(.5f, snapshot[8]);
                Assert.AreEqual(1f, snapshot[12]);
                Assert.That(Half(Slot.SubsurfaceScattering), Is.EqualTo(new[] { 1f, 0f, -.5f, 0f }).Within(.001f));
            }
            finally
            {
                CoreUtils.Destroy(material); CoreUtils.Destroy(staging);
                CoreUtils.Destroy(src); CoreUtils.Destroy(aux); CoreUtils.Destroy(after);
                resources.Retire(lease);
            }
        }

        static Color[] ReadGuide(RenderTexture rt, Slot slot)
        {
            Assert.AreEqual(GraphicsFormat.R16G16B16A16_SFloat, rt.graphicsFormat);
            var request = AsyncGPUReadback.Request(rt, 0);
            request.WaitForCompletion();
            Assert.IsFalse(request.hasError, rt.name);
            var raw = request.GetData<ushort>().ToArray();
            Assert.AreEqual(16, raw.Length);
            var bytes = new byte[raw.Length * 2];
            Buffer.BlockCopy(raw, 0, bytes, 0, bytes.Length);
            var dumpRoot = System.Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
            string path = System.IO.Path.Combine(dumpRoot, $"WPG_DeferredMock_{System.Guid.NewGuid():N}_4x1_{slot}.rgba16f");
            System.IO.File.WriteAllBytes(path, bytes);
            CollectionAssert.AreEqual(bytes, System.IO.File.ReadAllBytes(path));
            TestContext.WriteLine(path);
            var sky = RRInputCapture.ClearValue(slot);
            for (int c = 0; c < 4; ++c)
                Assert.AreEqual(Mathf.FloatToHalf(sky[c]), raw[12 + c], $"{slot} sky channel {c}");
            var data = new Color[4];
            for (int i = 0; i < data.Length; ++i)
            {
                for (int c = 0; c < 4; ++c)
                    data[i][c] = Mathf.HalfToFloat(raw[i * 4 + c]);
                TestContext.WriteLine($"{rt.name}[{i}] = {data[i].ToString("F6")}");
            }
            return data;
        }

        static void Near(Color expected, Color actual)
        {
            for (int i = 0; i < 4; ++i)
                Assert.That(actual[i], Is.EqualTo(expected[i]).Within(.001f), $"channel {i}");
        }

        [Test]
        public unsafe void UnpackStandardSssAnisotropyAndSky()
        {
            RequireDevice();
            const string path = "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RR/RRGuideUnpack.compute";
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(path);
            Assert.IsNotNull(asset);
            using var resources = new RRGuideResources();
            using var cmd = new CommandBuffer();
            Assert.IsTrue(resources.TryAcquire(Layout(), out ulong lease));
            ComputeShader shader = null;
            Texture2DArray g0 = null, g1 = null, g2 = null, mask = null;
            try
            {
                shader = Object.Instantiate(asset);
                // Inputs are post-sRGB-load values. Oct (2048,2048) encodes nearly +Z.
                var baseColor = new Color(.4f, .4f, .4f, 1);
                g0 = Input(Color.black, baseColor, baseColor, Color.white);
                g1 = Input(new Color(0, 0, 136f / 255, .25f), new Color(0, 0, 136f / 255, .5f),
                    new Color(0, 0, 136f / 255, .75f), Color.white);
                // Lit feature IDs 0,1,4. Profile 0 and metallic 16/31 respectively.
                g2 = Input(new Color(.5f, .5f, .5f, 0), new Color(1, 0, 0, 32f / 255),
                    new Color(.5f, 0, 16f / 255, 128f / 255), Color.white);
                mask = Input(Color.white, Color.white, Color.white, Color.black);
                ShaderVariablesGlobal globals = default;
                globals._TransmissionTintsAndFresnel0[3] = .08f;
                using var buffer = new ComputeBuffer(1, sizeof(ShaderVariablesGlobal), ComputeBufferType.Constant);
                buffer.SetData(new[] { globals });
                cmd.SetComputeConstantBufferParam(shader, Shader.PropertyToID("ShaderVariablesGlobal"),
                    buffer, 0, sizeof(ShaderVariablesGlobal));
                var view = Matrix4x4.zero;
                view.SetRow(3, new Vector4(.8f, 0, .6f, 0));
                var a = resources.Get(lease, Slot.Albedo).rt;
                var s = resources.Get(lease, Slot.SpecularAlbedo).rt;
                var n = resources.Get(lease, Slot.NormalRoughness).rt;
                new RRGuideUnpackPass(shader).Record(cmd, Layout().input, view, g0, g1, g2, mask, a, s, n);
                Graphics.ExecuteCommandBuffer(cmd);
                var albedo = ReadGuide(a, Slot.Albedo);
                var specular = ReadGuide(s, Slot.SpecularAlbedo);
                var normal = ReadGuide(n, Slot.NormalRoughness);
                Near(Color.black, albedo[0]);
                Near(baseColor, albedo[1]);
                Near(new Color(6f / 31, 6f / 31, 6f / 31, 1), albedo[2]);
                // Independent Appendix vectors at NoV=.6, p=.25/.5/.75, alpha=p^4.
                float[] expected = { .23198017f, .09211722f, .1941528f };
                for (int i = 0; i < 3; ++i)
                {
                    float f = expected[i];
                    Near(new Color(f, f, f, 1), specular[i]);
                    Near(new Color(0, 0, 1, (i + 1) * (i + 1) / 16f), normal[i]);
                }
                Near(RRInputCapture.ClearValue(Slot.Albedo), albedo[3]);
                Near(RRInputCapture.ClearValue(Slot.SpecularAlbedo), specular[3]);
                Near(RRInputCapture.ClearValue(Slot.NormalRoughness), normal[3]);
            }
            finally
            {
                resources.Retire(lease);
                CoreUtils.Destroy(shader);
                CoreUtils.Destroy(g0);
                CoreUtils.Destroy(g1);
                CoreUtils.Destroy(g2);
                CoreUtils.Destroy(mask);
            }
        }
#endif
    }
}
