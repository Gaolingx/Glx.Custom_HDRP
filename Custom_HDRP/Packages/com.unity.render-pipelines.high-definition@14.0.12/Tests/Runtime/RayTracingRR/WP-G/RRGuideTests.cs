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
        public System.Collections.IEnumerator DumpMainCameraGuides()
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
            try
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
                QualitySettings.renderPipeline = asset;
                var camera = Camera.main;
                Assert.NotNull(camera);
                Assert.AreEqual(scene, camera.gameObject.scene);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                data.allowDynamicResolution = false;
                data.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.RayTracing, FrameSettingsField.SSR })
                {
                    data.renderingPathCustomFrameSettings.SetEnabled(field, true);
                    data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                var volume = new GameObject("RR Classic capture").AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                profile = volume.profile;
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
                yield return null;
                var active = HDCamera.GetOrCreate(camera).volumeStack.GetComponent<ScreenSpaceReflection>();
                TestContext.WriteLine($"RTR {active.tracing.value} {active.mode.value} full={active.fullResolution} min={active.minSmoothness} length={active.rayLength}");
                Assert.IsTrue(active.fullResolution && active.mode.value == RayTracingMode.Performance);
                Assert.AreEqual(0f, active.minSmoothness);
                yield return CaptureCamera(camera);
            }
            finally
            {
                QualitySettings.renderPipeline = pipeline;
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(previous);
                UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
                CoreUtils.Destroy(profile);
            }
        }

        static System.Collections.IEnumerator CaptureCamera(Camera camera)
        {
            Assert.IsNull(RRGuideCapture.Request);
            using var resources = new RRGuideResources();
            var material = CaptureMaterial();
            ulong lease = 0;
            var data = new System.Collections.Generic.Dictionary<Slot, byte[]>();
            RRGuideCapture capture = null;
            RRInputCapture layout = default;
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
                    capture = new RRGuideCapture(resources, lease, material, (slot, request) =>
                    {
                        if (request.hasError || data.ContainsKey(slot)) error = "Invalid readback: " + slot;
                        else data.Add(slot, request.GetData<byte>().ToArray());
                    });
                    return capture;
                };
                camera.Render();
                for (int i = 0; i < 120 && error == null && (capture == null || data.Count < (layout.sss ? 5 : 4)); ++i)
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
                var distances = data[Slot.SpecularHitDistance];
                int hits = 0, misses = 0;
                for (int offset = 0; offset < distances.Length; offset += sizeof(float))
                {
                    float value = BitConverter.ToSingle(distances, offset);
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
