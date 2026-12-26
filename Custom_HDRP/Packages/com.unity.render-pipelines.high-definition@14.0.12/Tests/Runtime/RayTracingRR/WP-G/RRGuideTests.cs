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
                if (c == lit || c == DlssRRRenderableClass.AlphaTest) continue;
                var rejected = Check(lit | c, all);
                Assert.AreNotEqual(0, rejected.FailureCode, c.ToString());
                Assert.AreNotEqual(0UL, rejected.UnsupportedClasses & (ulong)c);
            }
            var cutout = Check(lit | DlssRRRenderableClass.AlphaTest, all);
            Assert.AreEqual(0, cutout.FailureCode);
            Assert.AreEqual(0UL, cutout.UnsupportedClasses);
            Assert.AreNotEqual(0, Check(lit | DlssRRRenderableClass.AlphaTest, all & ~RRProducer.Deferred).FailureCode);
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

        [Test]
        public void ForwardCoverageRequiresForwardModeAndExplicitlySupportedClasses()
        {
            const DlssRRRenderableClass lit = DlssRRRenderableClass.ForwardLit;
            const RRProducer ready = RRProducer.DepthMotion | RRProducer.Forward | RRProducer.HitDistance |
                RRProducer.BeforeTransparency | RRProducer.Input;
            DlssRRGuideCoverageReport Check(DlssRRRenderableClass classes, LitShaderMode mode, RRProducer producers = ready,
                bool custom = false, bool decal = false) => RRGuideCoverageBuilder.Evaluate(
                    new DlssRRContentProfileSnapshot(7, 1, RRGuideCoverageBuilder.ProducerVersion, classes,
                        DlssRRTransparencyPolicy.Unsupported, false, false, true), 42, true, false, false, producers,
                    customPass: custom, decalProjector: decal, litMode: mode);
            var ok = Check(lit, LitShaderMode.Forward);
            Assert.Zero(ok.FailureCode);
            Assert.AreEqual((uint)ready, ok.RequiredProducerMask);
            Assert.AreEqual(0u, ok.RequiredProducerMask & (uint)RRProducer.Deferred);
            var missing = Check(lit, LitShaderMode.Forward, (ready & ~RRProducer.Forward) | RRProducer.Deferred);
            StringAssert.Contains("Missing RR producers: Forward", missing.FailureReason);
            Assert.AreNotEqual(0, Check(lit, LitShaderMode.Deferred, ready | RRProducer.Deferred).FailureCode);
            Assert.Zero(Check(lit | DlssRRRenderableClass.AlphaTest, LitShaderMode.Forward).FailureCode);
            foreach (DlssRRRenderableClass extra in Enum.GetValues(typeof(DlssRRRenderableClass)))
            {
                if (extra == lit || extra == DlssRRRenderableClass.AlphaTest) continue;
                var rejected = Check(lit | extra, LitShaderMode.Forward, ready | RRProducer.Deferred);
                Assert.AreNotEqual(0, rejected.FailureCode, extra.ToString());
                Assert.AreEqual((ulong)extra, rejected.UnsupportedClasses & (ulong)extra);
            }
            Assert.AreNotEqual(0, Check(lit, LitShaderMode.Forward, custom: true).FailureCode);
            Assert.AreNotEqual(0, Check(lit, LitShaderMode.Forward, decal: true).FailureCode);
            var uncertified = RRGuideCoverageBuilder.Build(null, 7, 42, true, false, false, ready,
                litMode: LitShaderMode.Forward);
            Assert.AreNotEqual(0, uncertified.FailureCode);
            Assert.AreEqual(uint.MaxValue, uncertified.UnknownRendererCount);
            Assert.AreEqual((uint)ready, uncertified.RequiredProducerMask);
        }

        [Test]
        public void MixedStackLitRequiresValidatedGuideAndBothOpaqueProducers()
        {
            const DlssRRRenderableClass classes = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.StackLit;
            const RRProducer ready = RRProducer.DepthMotion | RRProducer.Deferred | RRProducer.Forward |
                RRProducer.HitDistance | RRProducer.BeforeTransparency | RRProducer.Input;
            DlssRRGuideCoverageReport Evaluate(bool attested, RRProducer producers) => RRGuideCoverageBuilder.Evaluate(
                new DlssRRContentProfileSnapshot(7, 1, RRGuideCoverageBuilder.ProducerVersion, classes,
                    DlssRRTransparencyPolicy.Unsupported, false, false, true, stackLitGuideCertified: attested),
                42, true, false, false, producers);
            Assert.AreEqual((ulong)DlssRRRenderableClass.StackLit, Evaluate(false, ready).UnsupportedClasses);
            Assert.Zero(Evaluate(true, ready).FailureCode);
            Assert.AreEqual((uint)ready, Evaluate(true, ready).RequiredProducerMask);
            StringAssert.Contains("Missing RR producers: Forward", Evaluate(true, ready & ~RRProducer.Forward).FailureReason);
            StringAssert.Contains("Missing RR producers: Deferred", Evaluate(true, ready & ~RRProducer.Deferred).FailureReason);
        }

        [Test]
        public void SignedSponzaContentDeclarationMatchesSealedPreflightRequirements()
        {
            var signed = new DlssRRContentProfileSnapshot(1, 1, RRGuideCoverageBuilder.ProducerVersion,
                DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest |
                DlssRRRenderableClass.Transparent | DlssRRRenderableClass.Sss,
                DlssRRTransparencyPolicy.ColorBeforeTransparency, true, false, true);
            var all = (RRProducer)uint.MaxValue;
            var report = RRGuideCoverageBuilder.Evaluate(signed, 14, true, true, false, all);
            Assert.AreEqual(0, report.FailureCode);
            Assert.AreEqual(0UL, report.UnsupportedClasses);
            Assert.AreEqual(0xB1UL, report.VisibleClasses);
            // Sealed ContentPreflight02 Coverage.txt: required=95.
            Assert.AreEqual(95u, report.RequiredProducerMask);
            foreach (RRProducer producer in new[] { RRProducer.DepthMotion, RRProducer.Deferred, RRProducer.HitDistance,
                         RRProducer.BeforeTransparency, RRProducer.Sss, RRProducer.Input })
                Assert.AreNotEqual(0, RRGuideCoverageBuilder.Evaluate(signed, 14, true, true, false, all & ~producer).FailureCode,
                    producer.ToString());
            var noSss = RRGuideCoverageBuilder.Evaluate(signed, 14, true, false, false, all);
            Assert.AreNotEqual(0, noSss.FailureCode);
            Assert.AreEqual((ulong)DlssRRRenderableClass.Sss, noSss.UnsupportedClasses);
            Assert.AreNotEqual(0, RRGuideCoverageBuilder.Evaluate(signed, 14, true, true, true, all).FailureCode);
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

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12, camera and object motion with TAA")]
        public System.Collections.IEnumerator G8JitterCameraAndObject() => SceneGuides(false, moving: true, moveCamera: true, jitter: true);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires Sponza D3D12 previews")]
        public System.Collections.IEnumerator G7PreviewChannels() => SceneGuides(false, jitter: true, debugViews: true);

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator G8MixedUnlitRejected() => SceneGuides(false, unlit: true);

        [UnityEngine.TestTools.UnityTest, Category("StackLitExternal"), Explicit("Needs the external StackLit ShaderGraph and D3D12")]
        public System.Collections.IEnumerator G8StackLitMissingProducer() => StackLitGuides(false);

        [UnityEngine.TestTools.UnityTest, Category("StackLitExternal"), Explicit("Needs the external StackLit ShaderGraph and D3D12")]
        public System.Collections.IEnumerator G8StackLitPositive() => StackLitGuides(true);

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator G8DeferredAlphaCutout() => AlphaCutoutGuides(false);

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator G8ForwardAlphaCutout() => AlphaCutoutGuides(true);

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator G8DeferredLayeredAlphaCutout() => AlphaCutoutGuides(false, true);

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator G8ForwardLayeredAlphaCutout() => AlphaCutoutGuides(true, true);

        static System.Collections.IEnumerator AlphaCutoutGuides(bool forward, bool layered = false)
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.NotNull(asset);
            const int width = 320, height = 240, layer = 28;
            var pipeline = QualitySettings.renderPipeline;
            var rig = new GameObject("RR cutout fixture");
            var target = new RenderTexture(width, height, 24);
            var texture = new Texture2D(4, 1, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var back = new Material(asset.defaultMaterial);
            var cutout = layered ? new Material(Shader.Find("HDRP/LayeredLit")) : new Material(asset.defaultMaterial);
            var clone = UnityEngine.Object.Instantiate(asset);
            try
            {
                var settings = clone.currentPlatformRenderPipelineSettings;
                settings.supportedLitShaderMode = forward ? RenderPipelineSettings.SupportedLitShaderMode.ForwardOnly : RenderPipelineSettings.SupportedLitShaderMode.DeferredOnly;
                clone.currentPlatformRenderPipelineSettings = settings;
                QualitySettings.renderPipeline = clone;
                var camera = rig.AddComponent<Camera>();
                camera.enabled = false;
                camera.targetTexture = target;
                camera.cullingMask = 1 << layer;
                camera.orthographic = true;
                camera.orthographicSize = 2;
                camera.nearClipPlane = .3f;
                camera.farClipPlane = 20;
                var hd = rig.AddComponent<HDAdditionalCameraData>();
                hd.xrRendering = false;
                hd.allowDynamicResolution = false;
                hd.hasPersistentHistory = true;
                hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                hd.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.ObjectMotionVectors,
                    FrameSettingsField.RayTracing, FrameSettingsField.SSR, FrameSettingsField.SSGI, FrameSettingsField.SubsurfaceScattering,
                    FrameSettingsField.TransparentObjects, FrameSettingsField.Postprocess })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.MotionVectors || field == FrameSettingsField.ObjectMotionVectors);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                Assert.AreEqual(layered ? "HDRP/LayeredLit" : "HDRP/Lit", cutout.shader.name);
                back.SetColor("_BaseColor", Color.blue);
                cutout.SetFloat("_AlphaCutoffEnable", 1);
                cutout.SetFloat("_AlphaCutoff", .5f);
                if (layered)
                {
                    cutout.SetFloat("_LayerCount", 2);
                    cutout.SetFloat("_UseMainLayerInfluence", 0);
                    cutout.SetFloat("_UseHeightBasedBlend", 0);
                    cutout.SetColor("_BaseColor0", Color.green);
                    cutout.SetColor("_BaseColor1", Color.red);
                    for (int i = 0; i < 2; i++)
                    {
                        cutout.SetFloat("_Metallic" + i, 0);
                        cutout.SetFloat("_Smoothness" + i, .5f);
                    }
                    texture.SetPixels(new[] { Color.red, Color.clear, Color.clear, new Color(0, 0, 0, 1) });
                    cutout.SetTexture("_LayerMaskMap", texture);
                }
                else
                {
                    cutout.SetColor("_BaseColor", Color.green);
                    cutout.SetFloat("_Metallic", 0);
                    cutout.SetFloat("_Smoothness", .5f);
                    cutout.SetFloat("_CoatMask", 0);
                    texture.SetPixels(new[] { Color.white, new Color(1, 1, 1, 0), new Color(1, 1, 1, 0), Color.white });
                    cutout.SetTexture("_BaseColorMap", texture);
                }
                texture.Apply(false, true);
                if (layered) LayeredLitAPI.ValidateMaterial(cutout);
                else LitAPI.ValidateMaterial(cutout);
                Assert.IsTrue(cutout.IsKeywordEnabled("_ALPHATEST_ON"));
                var background = GameObject.CreatePrimitive(PrimitiveType.Cube);
                background.layer = layer;
                background.transform.SetParent(rig.transform, false);
                background.transform.localPosition = new Vector3(0, 0, 6);
                background.transform.localScale = new Vector3(4, 3, .1f);
                background.GetComponent<MeshRenderer>().sharedMaterial = back;
                var foreground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                foreground.layer = layer;
                foreground.transform.SetParent(rig.transform, false);
                foreground.transform.localPosition = new Vector3(.5f, 0, 2);
                foreground.transform.localScale = new Vector3(1.2f, 1.2f, .1f);
                var renderer = foreground.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = cutout;
                var min = camera.WorldToViewportPoint(renderer.bounds.min);
                var max = camera.WorldToViewportPoint(renderer.bounds.max);
                var gpuVP = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix;
                float nearDepth = gpuVP.MultiplyPoint(renderer.bounds.min).z;
                var expected = new byte[width * height];
                for (int y = 0; y < height; ++y)
                    for (int x = 0; x < width; ++x)
                    {
                        float u = (x + .5f) / width, v = (y + .5f) / height;
                        if (u <= min.x || u >= max.x || v <= min.y || v >= max.y) continue;
                        float stripe = (u - min.x) / (max.x - min.x);
                        // The visible face of the built-in Cube maps increasing U toward screen left.
                        expected[y * width + x] = stripe < .25f ? (byte)(layered ? 3 : 1) : stripe > .75f ? (byte)1 : (byte)2;
                    }
                foreground.SetActive(false);
                yield return null;
                string fixture = (forward ? "Forward" : "Deferred") + (layered ? "LayeredCutout" : "Cutout");
                var control = new SurfaceCapture();
                var capture = CaptureSurfaces(camera, control, fixture, "Control", expected, forward);
                while (capture.MoveNext()) yield return capture.Current;
                foreground.SetActive(true);
                yield return null;
                var tested = new SurfaceCapture();
                capture = CaptureSurfaces(camera, tested, fixture, "Cutout", expected, forward);
                while (capture.MoveNext()) yield return capture.Current;
                var fields = new[] { new Color(0, 1, 0, 1), new Color(.0401426f, .0401426f, .0401426f, 1), new Color(0, 0, -1, .25f) };
                int visible = 0, holes = 0, sky = 0, mainLayer = 0;
                for (int i = 0; i < expected.Length; ++i)
                {
                    float before = BitConverter.ToSingle(control.raw[Slot.Depth], i * 4);
                    float after = BitConverter.ToSingle(tested.raw[Slot.Depth], i * 4);
                    bool solid = expected[i] == 1 || expected[i] == 3;
                    if (solid)
                    {
                        if (expected[i] == 3) ++mainLayer;
                        ++visible;
                        if (before <= 0 || Mathf.Abs(after - nearDepth) > .00001f || after <= before || tested.coverage[i] != 3)
                            Assert.Fail($"{fixture} solid {i}: depth {before:R} -> {after:R}, expected {nearDepth:R}; mask {tested.coverage[i]}");
                    }
                    else
                    {
                        if (expected[i] == 2) ++holes;
                        if (before == 0) ++sky;
                        if (before != after || control.coverage[i] != tested.coverage[i] || (expected[i] == 2 && before <= 0))
                            Assert.Fail($"{fixture} occlusion changed at {i}; region={expected[i]} depth={before:R}/{after:R}");
                    }
                    if (!forward)
                    {
                        uint previous = BitConverter.ToUInt32(control.stencil, i * 4), current = BitConverter.ToUInt32(tested.stencil, i * 4);
                        if (solid ? (current & (uint)StencilUsage.RequiresDeferredLighting) == 0 : previous != current)
                            Assert.Fail($"{fixture} stencil changed unexpectedly at {i}: {previous}/{current}");
                    }
                    for (int guide = 0; guide < s_SurfaceSlots.Length; ++guide)
                    {
                        var slot = s_SurfaceSlots[guide];
                        for (int c = 0; c < 4; ++c)
                        {
                            int offset = i * 8 + c * 2;
                            ushort bits = BitConverter.ToUInt16(tested.raw[slot], offset);
                            float value = Mathf.HalfToFloat(bits);
                            if (float.IsNaN(value) || float.IsInfinity(value) || value == -65504)
                                Assert.Fail($"{fixture} invalid {slot} at {i}/{c}: {value}");
                            var reference = layered && guide == 0 && expected[i] == 1 ? Color.red : fields[guide];
                            if (solid ? Mathf.Abs(value - reference[c]) > .003f : bits != BitConverter.ToUInt16(control.raw[slot], offset))
                                Assert.Fail($"{fixture} wrong {slot} at {i}/{c}, region {expected[i]}, value {value:R}");
                        }
                    }
                }
                Assert.AreEqual(2592, visible);
                Assert.AreEqual(layered ? 1296 : 0, mainLayer);
                Assert.AreEqual(2592, holes);
                Assert.AreEqual(33600, sky);
                TestContext.WriteLine($"{fixture} visible={visible} holes={holes} sky={sky} preserved={expected.Length - visible}");
            }
            finally
            {
                rig.SetActive(false);
                QualitySettings.renderPipeline = pipeline;
                CoreUtils.Destroy(rig);
                CoreUtils.Destroy(target);
                CoreUtils.Destroy(texture);
                CoreUtils.Destroy(back);
                CoreUtils.Destroy(cutout);
                CoreUtils.Destroy(clone);
            }
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator G8SponzaBricksPixelDisplacement()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            const string materialPath = "Assets/Art/ClassicSponza/Art/Sponza/Materials/Bricks.mat";
            var source = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.NotNull(source);
            Assert.NotNull(asset);
            Assert.AreEqual("HDRP/Lit", source.shader.name);
            Assert.IsTrue(source.IsKeywordEnabled("_PIXEL_DISPLACEMENT"));
            Assert.IsTrue(source.IsKeywordEnabled("_HEIGHTMAP"));
            Assert.IsFalse(source.IsKeywordEnabled("_DEPTHOFFSET_ON"));
            Assert.AreEqual(0, source.GetInt("_DepthOffsetEnable"));
            foreach (var property in new[] { "_BaseColorMap", "_HeightMap", "_MaskMap", "_NormalMap" })
                Assert.NotNull(source.GetTexture(property), property);
            TestContext.WriteLine($"Bricks source asset={materialPath}, detail={UnityEditor.AssetDatabase.GetAssetPath(source.GetTexture("_DetailMap"))}, detailKeyword={source.IsKeywordEnabled("_DETAIL_MAP")}");
            const int width = 320, height = 240, layer = 28;
            var previous = QualitySettings.renderPipeline;
            var target = new RenderTexture(width, height, 24);
            var rig = new GameObject("Sponza Bricks Guide fixture");
            var flat = new Material(source);
            var deferred = UnityEngine.Object.Instantiate(asset);
            var forward = UnityEngine.Object.Instantiate(asset);
            try
            {
                void SetRoute(HDRenderPipelineAsset clone, RenderPipelineSettings.SupportedLitShaderMode mode)
                {
                    var settings = clone.currentPlatformRenderPipelineSettings;
                    settings.supportedLitShaderMode = mode;
                    clone.currentPlatformRenderPipelineSettings = settings;
                }
                SetRoute(deferred, RenderPipelineSettings.SupportedLitShaderMode.DeferredOnly);
                SetRoute(forward, RenderPipelineSettings.SupportedLitShaderMode.ForwardOnly);
                flat.SetFloat("_DisplacementMode", 0);
                LitAPI.ValidateMaterial(flat);
                Assert.IsFalse(flat.IsKeywordEnabled("_PIXEL_DISPLACEMENT"));
                var camera = rig.AddComponent<Camera>();
                camera.enabled = false;
                camera.targetTexture = target;
                camera.cullingMask = 1 << layer;
                camera.fieldOfView = 2 * Mathf.Atan(.5f) * Mathf.Rad2Deg;
                camera.nearClipPlane = .3f;
                camera.farClipPlane = 20;
                var hd = rig.AddComponent<HDAdditionalCameraData>();
                hd.xrRendering = false;
                hd.allowDynamicResolution = false;
                hd.hasPersistentHistory = true;
                hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                hd.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.ObjectMotionVectors,
                    FrameSettingsField.RayTracing, FrameSettingsField.SSR, FrameSettingsField.SSGI, FrameSettingsField.SubsurfaceScattering,
                    FrameSettingsField.TransparentObjects, FrameSettingsField.Postprocess })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.MotionVectors || field == FrameSettingsField.ObjectMotionVectors);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.layer = layer;
                quad.transform.SetParent(rig.transform, false);
                quad.transform.localPosition = new Vector3(0, 0, 4);
                quad.transform.localScale = new Vector3(3, 2, 1);
                var renderer = quad.GetComponent<MeshRenderer>();
                var expected = new byte[width * height];
                for (int y = 60; y < 180; y++)
                    for (int x = 70; x < 250; x++) expected[y * width + x] = 1;
                float z = (GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix).MultiplyPoint(quad.transform.position).z;
                var measured = new SurfaceCapture[2, 2];
                for (int route = 0; route < 2; route++)
                {
                    QualitySettings.renderPipeline = route == 0 ? deferred : forward;
                    yield return null;
                    for (int phase = 0; phase < 2; phase++)
                    {
                        renderer.sharedMaterial = phase == 0 ? flat : source;
                        yield return null;
                        var capture = measured[route, phase] = new SurfaceCapture();
                        var read = CaptureSurfaces(camera, capture, route == 0 ? "DeferredBricks" : "ForwardBricks",
                            phase == 0 ? "Flat" : "Displaced", expected, route != 0);
                        while (read.MoveNext()) yield return read.Current;
                        for (int i = 0; i < expected.Length; i++)
                        {
                            bool covered = expected[i] != 0;
                            float depth = BitConverter.ToSingle(capture.raw[Slot.Depth], i * 4);
                            if (!(Mathf.Abs(depth - (covered ? z : 0)) <= .00001f) || capture.coverage[i] != (covered ? 3 : 2))
                                Assert.Fail($"Bricks route={route}, phase={phase}, pixel={i}, depth={depth:R}, coverage={capture.coverage[i]}");
                            if (route == 0 && ((BitConverter.ToUInt32(capture.stencil, i * 4) & (uint)StencilUsage.RequiresDeferredLighting) != 0) != covered)
                                Assert.Fail($"Bricks stencil disagrees with geometry at {i}");
                            foreach (var slot in s_SurfaceSlots)
                            for (int c = 0; c < 4; c++)
                            {
                                float value = Mathf.HalfToFloat(BitConverter.ToUInt16(capture.raw[slot], i * 8 + c * 2));
                                if (float.IsNaN(value) || float.IsInfinity(value) || value == -65504 ||
                                    (!covered && value != RRInputCapture.ClearValue(slot)[c]))
                                    Assert.Fail($"Bricks invalid {slot} at {i}/{c}: {value:R}");
                            }
                        }
                    }
                    var before = measured[route, 0];
                    var after = measured[route, 1];
                    CollectionAssert.AreEqual(before.raw[Slot.Depth], after.raw[Slot.Depth]);
                    CollectionAssert.AreEqual(before.coverage, after.coverage);
                    int albedoChanged = 0;
                    for (int i = 0; i < expected.Length; i++)
                    {
                        if (expected[i] == 0) continue;
                        if (BitConverter.ToUInt64(before.raw[Slot.Albedo], i * 8) != BitConverter.ToUInt64(after.raw[Slot.Albedo], i * 8))
                            albedoChanged++;
                    }
                    Assert.Greater(albedoChanged, 1000, "Actual source texture must exercise the displacement sampling path");
                    TestContext.WriteLine($"Bricks route={route} geometricPixels={180 * 120} displacedAlbedoChanged={albedoChanged}");
                }
                for (int phase = 0; phase < 2; phase++)
                {
                    var deferredRead = measured[0, phase];
                    var forwardRead = measured[1, phase];
                    CollectionAssert.AreEqual(deferredRead.raw[Slot.Depth], forwardRead.raw[Slot.Depth]);
                    CollectionAssert.AreEqual(deferredRead.coverage, forwardRead.coverage);
                    foreach (var slot in s_SurfaceSlots)
                    {
                        float max = 0;
                        var a = deferredRead.raw[slot];
                        var b = forwardRead.raw[slot];
                        for (int offset = 0; offset < a.Length; offset += 2)
                            max = Mathf.Max(max, Mathf.Abs(Mathf.HalfToFloat(BitConverter.ToUInt16(a, offset)) -
                                Mathf.HalfToFloat(BitConverter.ToUInt16(b, offset))));
                        Assert.LessOrEqual(max, .01f, $"Bricks route difference, phase={phase}, field={slot}");
                        TestContext.WriteLine($"Bricks phase={phase} {slot} crossRouteMax={max:R}");
                    }
                }
            }
            finally
            {
                rig.SetActive(false);
                QualitySettings.renderPipeline = previous;
                CoreUtils.Destroy(rig);
                CoreUtils.Destroy(target);
                CoreUtils.Destroy(flat);
                CoreUtils.Destroy(deferred);
                CoreUtils.Destroy(forward);
            }
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator G8TransparentComposition() => TransparentFixture(false);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires D3D12 transparent depth and object motion")]
        public System.Collections.IEnumerator G3bTransparentDepthAndMotion() => TransparentFixture(true);

        static System.Collections.IEnumerator TransparentFixture(bool depthAndMotion)
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.NotNull(asset);
            const int width = 320, height = 240, layer = 28;
            var previous = QualitySettings.renderPipeline;
            var clone = UnityEngine.Object.Instantiate(asset);
            var rig = new GameObject("RR transparent fixture");
            var target = new RenderTexture(width, height, 24);
            var shader = Shader.Find("HDRP/Unlit");
            Assert.NotNull(shader);
            var glass = depthAndMotion ? new Material(asset.defaultMaterial) : new Material(shader);
            var particleMaterial = new Material(shader);
            var opaque = new Material(asset.defaultMaterial);
            try
            {
                var settings = clone.currentPlatformRenderPipelineSettings;
                settings.supportedLitShaderMode = RenderPipelineSettings.SupportedLitShaderMode.DeferredOnly;
                settings.colorBufferFormat = RenderPipelineSettings.ColorBufferFormat.R16G16B16A16;
                settings.allowDLSSRayReconstruction = false;
                clone.currentPlatformRenderPipelineSettings = settings;
                QualitySettings.renderPipeline = clone;
                var camera = rig.AddComponent<Camera>();
                camera.enabled = depthAndMotion;
                camera.targetTexture = target;
                camera.cullingMask = 1 << layer;
                camera.orthographic = true;
                camera.orthographicSize = 2;
                camera.nearClipPlane = .3f;
                camera.farClipPlane = 20;
                var hd = rig.AddComponent<HDAdditionalCameraData>();
                hd.xrRendering = false;
                hd.allowDynamicResolution = false;
                hd.hasPersistentHistory = true;
                hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                hd.backgroundColorHDR = Color.black;
                hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                hd.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.ObjectMotionVectors,
                    FrameSettingsField.TransparentObjects, FrameSettingsField.TransparentPrepass, FrameSettingsField.TransparentPostpass,
                    FrameSettingsField.RayTracing, FrameSettingsField.Postprocess, FrameSettingsField.ExposureControl,
                    FrameSettingsField.SubsurfaceScattering, FrameSettingsField.SSR, FrameSettingsField.SSGI, FrameSettingsField.Distortion,
                    FrameSettingsField.LowResTransparent })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.MotionVectors ||
                        field == FrameSettingsField.ObjectMotionVectors || field == FrameSettingsField.TransparentObjects);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                void ConfigureBlend(Material material, Color color)
                {
                    material.SetFloat("_SurfaceType", 1);
                    material.SetFloat("_BlendMode", 0);
                    material.SetFloat("_TransparentZWrite", 0);
                    material.SetFloat("_DoubleSidedEnable", 1);
                    material.SetColor("_UnlitColor", color);
                    UnlitAPI.ValidateMaterial(material);
                    Assert.IsTrue(material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"));
                    Assert.AreEqual((int)BlendMode.OneMinusSrcAlpha, material.GetInt("_DstBlend"));
                    Assert.AreEqual(.5f, material.GetColor("_UnlitColor").a);
                }
                if (depthAndMotion)
                {
                    glass.SetFloat("_SurfaceType", 1);
                    glass.SetFloat("_TransparentZWrite", 0);
                    glass.SetFloat("_TransparentDepthPostpassEnable", 1);
                    glass.SetFloat("_TransparentWritingMotionVec", 1);
                    glass.SetFloat("_DoubleSidedEnable", 1);
                    LitAPI.ValidateMaterial(glass);
                    Assert.IsTrue(glass.GetShaderPassEnabled("TransparentDepthPostpass"));
                    hd.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.TransparentPostpass, true);
                    hd.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.TransparentsWriteMotionVector, true);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.TransparentsWriteMotionVector] = true;
                }
                else ConfigureBlend(glass, new Color(1, 0, 0, .5f));
                ConfigureBlend(particleMaterial, new Color(0, 1, 0, .5f));
                var back = GameObject.CreatePrimitive(PrimitiveType.Cube);
                back.layer = layer;
                back.transform.SetParent(rig.transform, false);
                back.transform.localPosition = new Vector3(0, 0, 6);
                back.transform.localScale = new Vector3(4, 3, .1f);
                opaque.SetColor("_BaseColor", Color.blue);
                opaque.SetColor("_EmissiveColor", new Color(0, 0, .25f, 1));
                back.GetComponent<MeshRenderer>().sharedMaterial = opaque;
                var pane = GameObject.CreatePrimitive(PrimitiveType.Quad);
                pane.layer = layer;
                pane.transform.SetParent(rig.transform, false);
                pane.transform.localPosition = new Vector3(-1.25f, 0, 2);
                var paneRenderer = pane.GetComponent<MeshRenderer>();
                paneRenderer.sharedMaterial = glass;
                if (depthAndMotion)
                {
                    paneRenderer.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                    yield return null;
                    camera.Render();
                    yield return null;
                    pane.transform.localPosition += Vector3.right * .5f;
                    var paneMask = new byte[width * height];
                    for (int y = 90; y < 150; ++y)
                        for (int x = 85; x < 145; ++x) paneMask[y * width + x] = 1;
                    var captured = new SurfaceCapture();
                    var witness = CaptureSurfaces(camera, captured, "TransparentDepthMotion", "Moved", paneMask, motionPair: true);
                    while (witness.MoveNext()) yield return witness.Current;
                    var currentSettings = HDCamera.GetOrCreate(camera).frameSettings;
                    Assert.IsTrue(currentSettings.IsEnabled(FrameSettingsField.TransparentPostpass));
                    Assert.IsTrue(currentSettings.IsEnabled(FrameSettingsField.TransparentsWriteMotionVector));
                    float paneDepth = (20f - 2f) / (20f - .3f);
                    float maxDepthError = 0, maxMotionError = 0;
                    int paneCount = 0;
                    for (int i = 0; i < paneMask.Length; ++i)
                    {
                        var depth = BitConverter.ToSingle(captured.raw[Slot.Depth], 4 * i);
                        var motion = BitConverter.ToUInt32(captured.raw[Slot.MotionVectors], 4 * i);
                        if (paneMask[i] == 1)
                        {
                            paneCount++;
                            maxDepthError = Mathf.Max(maxDepthError, Mathf.Abs(depth - paneDepth));
                            var x = Mathf.HalfToFloat((ushort)(motion & 0xffff));
                            var y = Mathf.HalfToFloat((ushort)(motion >> 16));
                            Assert.IsTrue(float.IsFinite(x) && float.IsFinite(y));
                            maxMotionError = Mathf.Max(maxMotionError, Mathf.Abs(x - .09375f), Mathf.Abs(y));
                        }
                        else if (!(depth < paneDepth - .1f) || (motion & 0x7fff7fffu) != 0)
                            Assert.Fail($"Unexpected transparent depth/MV outside pane at {i % width},{i / width}: {depth:R}, {motion:X8}");
                    }
                    Assert.AreEqual(3600, paneCount);
                    TestContext.WriteLine($"Transparent pane pixels={paneCount}; depth={paneDepth:R} maxError={maxDepthError:R}; motion=(0.09375,0) maxError={maxMotionError:R}");
                    Assert.Less(maxDepthError, .00001f);
                    Assert.Less(maxMotionError, .0002f);
                    yield break;
                }
                var emitter = new GameObject("RR one billboard particle") { layer = layer };
                emitter.SetActive(false);
                emitter.transform.SetParent(rig.transform, false);
                emitter.transform.localPosition = new Vector3(1.25f, 0, 2);
                var particles = emitter.AddComponent<ParticleSystem>();
                var main = particles.main;
                main.playOnAwake = false;
                main.startSpeed = 0;
                main.startSize = 1;
                main.startLifetime = 10000;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                var emission = particles.emission;
                emission.enabled = false;
                var pr = emitter.GetComponent<ParticleSystemRenderer>();
                pr.renderMode = ParticleSystemRenderMode.Billboard;
                pr.alignment = ParticleSystemRenderSpace.View;
                pr.sharedMaterial = particleMaterial;
                pr.minParticleSize = 0;
                pr.maxParticleSize = 1;
                pane.SetActive(false);
                yield return null;
                var control = new SurfaceCapture();
                var mask = new byte[width * height];
                var capture = CaptureSurfaces(camera, control, "Transparency", "Control", mask, colorPair: true);
                while (capture.MoveNext()) yield return capture.Current;
                pane.SetActive(true);
                emitter.SetActive(true);
                particles.Play();
                particles.Emit(new ParticleSystem.EmitParams { position = Vector3.zero, startColor = Color.white }, 1);
                yield return null;
                for (int phase = 0; phase < 2; ++phase)
                {
                    if (phase == 1)
                    {
                        pane.transform.localPosition += new Vector3(0, 1.1f, 0);
                        emitter.transform.localPosition -= new Vector3(0, 1.1f, 0);
                        yield return null;
                    }
                    Assert.IsFalse(HDCamera.GetOrCreate(camera).frameSettings.IsEnabled(FrameSettingsField.LowResTransparent));
                    Assert.AreEqual(1, particles.particleCount);
                    var bounds = pr.bounds;
                    TestContext.WriteLine($"Particle phase={phase} queue={particleMaterial.renderQueue} center={bounds.center:R} size={bounds.size:R}");
                    Assert.IsTrue(GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera), bounds));
                    var frameMask = new byte[mask.Length];
                    int glassFirstRow = Mathf.RoundToInt(camera.WorldToViewportPoint(pane.transform.position).y * height) - 30;
                    int particleFirstRow = Mathf.RoundToInt(camera.WorldToViewportPoint(emitter.transform.position).y * height) - 30;
                    for (int y = 0; y < height; ++y)
                        for (int x = 0; x < width; ++x)
                            frameMask[y * width + x] = x >= 55 && x < 115 && y >= glassFirstRow && y < glassFirstRow + 60 ? (byte)1 :
                                x >= 205 && x < 265 && y >= particleFirstRow && y < particleFirstRow + 60 ? (byte)2 : (byte)0;
                    var blended = new SurfaceCapture();
                    capture = CaptureSurfaces(camera, blended, "Transparency", phase == 0 ? "Static" : "Moved", frameMask, colorPair: true);
                    while (capture.MoveNext()) yield return capture.Current;
                    foreach (var slot in new[] { Slot.Depth, Slot.Albedo, Slot.SpecularAlbedo, Slot.NormalRoughness })
                        CollectionAssert.AreEqual(control.raw[slot], blended.raw[slot], $"Phase {phase} changed {slot}");
                    CollectionAssert.AreEqual(control.coverage, blended.coverage);
                    CollectionAssert.AreEqual(control.stencil, blended.stencil);
                    var before = blended.raw[Slot.ColorBeforeTransparency];
                    var after = blended.composited;
                    int panePixels = 0, particlePixels = 0;
                    float maxError = 0;
                    for (int i = 0; i < frameMask.Length; ++i)
                    {
                        int region = frameMask[i];
                        if (region == 1) ++panePixels;
                        if (region == 2) ++particlePixels;
                        for (int c = 0; c < 3; ++c)
                        {
                            int offset = i * 8 + c * 2;
                            ushort original = BitConverter.ToUInt16(before, offset), output = BitConverter.ToUInt16(after, offset);
                            if (region == 0)
                            {
                                if (output != original) Assert.Fail($"Phase {phase}: unexpected blended pixel {i % width},{i / width}, channel {c}");
                                continue;
                            }
                            float reference = .5f * (Mathf.HalfToFloat(original) + (c == region - 1 ? 1 : 0));
                            float value = Mathf.HalfToFloat(output);
                            float error = Mathf.Abs(value - reference);
                            if (float.IsNaN(value) || error > .002f)
                                Assert.Fail($"Phase {phase}: blend {i % width},{i / width}, channel {c}, region {region}: {value:R}, expected {reference:R}");
                            maxError = Mathf.Max(maxError, error);
                        }
                    }
                    Assert.AreEqual(3600, panePixels);
                    Assert.AreEqual(3600, particlePixels);
                    TestContext.WriteLine($"Transparency phase={phase} pane={panePixels} particle={particlePixels} preserved={mask.Length - panePixels - particlePixels} RGB maxError={maxError:R}");
                }
                for (int i = 0; i < control.composited.Length; ++i)
                    if (i % 8 < 6) Assert.AreEqual(control.raw[Slot.ColorBeforeTransparency][i], control.composited[i]);
            }
            finally
            {
                rig.SetActive(false);
                QualitySettings.renderPipeline = previous;
                CoreUtils.Destroy(rig);
                CoreUtils.Destroy(target);
                CoreUtils.Destroy(glass);
                CoreUtils.Destroy(particleMaterial);
                CoreUtils.Destroy(opaque);
                CoreUtils.Destroy(clone);
            }
        }

        [UnityEngine.TestTools.UnityTest, Explicit("Requires D3D12 fixed exposure texture and HDR readback")]
        public System.Collections.IEnumerator C5FixedExposureColorDomain() => ExposureColorDomain(false);

        [UnityEngine.TestTools.UnityTest, Explicit("Requires D3D12 automatic exposure reset readback")]
        public System.Collections.IEnumerator C5AutoResetExposureColorDomain() => ExposureColorDomain(true);

        static System.Collections.IEnumerator ExposureColorDomain(bool autoReset)
        {
            RequireDevice();
            var previous = QualitySettings.renderPipeline;
            var asset = UnityEngine.Object.Instantiate((HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline);
            var rig = new GameObject("C5 fixed exposure witness") { layer = 28 };
            var target = new RenderTexture(128, 96, 24, RenderTextureFormat.ARGBHalf);
            var emitter = new Material(Shader.Find("HDRP/Unlit"));
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var exposure = profile.Add<Exposure>(true);
            try
            {
                var settings = asset.currentPlatformRenderPipelineSettings;
                settings.allowDLSSRayReconstruction = false;
                settings.supportRayTracing = false;
                settings.colorBufferFormat = RenderPipelineSettings.ColorBufferFormat.R16G16B16A16;
                settings.postProcessSettings.bufferFormat = PostProcessBufferFormat.R16G16B16A16;
                asset.currentPlatformRenderPipelineSettings = settings;
                QualitySettings.renderPipeline = asset;
                var camera = rig.AddComponent<Camera>();
                camera.enabled = false;
                camera.targetTexture = target;
                camera.cullingMask = 1 << rig.layer;
                camera.orthographic = true;
                camera.orthographicSize = 2;
                var hd = rig.AddComponent<HDAdditionalCameraData>();
                hd.xrRendering = false;
                hd.allowDynamicResolution = false;
                hd.allowDeepLearningSuperSampling = false;
                hd.hasPersistentHistory = true;
                hd.volumeLayerMask = 1 << rig.layer;
                hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                hd.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.CustomPass, FrameSettingsField.Postprocess, FrameSettingsField.ExposureControl, FrameSettingsField.StopNaN })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, field != FrameSettingsField.StopNaN);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                var volume = rig.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.sharedProfile = profile;
                exposure.mode.Override(autoReset ? ExposureMode.Automatic : ExposureMode.Fixed);
                exposure.compensation.Override(0);
                var custom = rig.AddComponent<CustomPassVolume>();
                custom.isGlobal = true;
                custom.targetCamera = camera;
                custom.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
                var probe = new FixedExposureWitness { targetColorBuffer = CustomPass.TargetBuffer.Camera, targetDepthBuffer = CustomPass.TargetBuffer.None };
                custom.customPasses.Add(probe);
                var pane = GameObject.CreatePrimitive(PrimitiveType.Quad);
                pane.layer = rig.layer;
                pane.transform.SetParent(rig.transform, false);
                pane.transform.localPosition = Vector3.forward * 2;
                emitter.SetColor("_UnlitColor", Color.black);
                emitter.SetColor("_EmissiveColor", new Color(.25f, .5f, 1, 1));
                emitter.SetFloat("_EmissiveExposureWeight", 1);
                emitter.SetFloat("_DoubleSidedEnable", 1);
                UnlitAPI.ValidateMaterial(emitter);
                pane.GetComponent<MeshRenderer>().sharedMaterial = emitter;
                yield return null;
                if (autoReset)
                {
                    var auto = CheckAutomaticExposureReset(camera, probe, exposure);
                    try { while (auto.MoveNext()) yield return auto.Current; }
                    finally { (auto as IDisposable)?.Dispose(); }
                    yield break;
                }
                int previousFrame = -1;
                foreach (float ev in new[] { 2f, -2f, 2f })
                {
                    exposure.fixedExposure.Override(ev);
                    probe.exposure = null;
                    probe.color = null;
                    probe.error = false;
                    camera.Render();
                    for (int i = 0; i < 120 && !probe.error && (probe.exposure == null || probe.color == null); i++) yield return null;
                    Assert.IsFalse(probe.error);
                    Assert.AreEqual(2, probe.exposure?.Length);
                    Assert.AreEqual(4, probe.color?.Length);
                    Assert.Greater(probe.frame, previousFrame);
                    previousFrame = probe.frame;
                    float expected = 1f / (ColorUtils.lensImperfectionExposureScale * Mathf.Pow(2f, ev));
                    Assert.AreEqual(ev, probe.exposure[1], 1e-6f);
                    Assert.AreEqual(expected, probe.exposure[0], 1e-6f);
                    var rgb = new Vector3(Mathf.HalfToFloat(probe.color[0]), Mathf.HalfToFloat(probe.color[1]), Mathf.HalfToFloat(probe.color[2]));
                    var reference = new Vector3(.25f, .5f, 1) * expected;
                    Assert.Less((rgb - reference).magnitude, expected * .002f);
                    Assert.IsFalse(HDCamera.GetOrCreate(camera).IsDLSSRREnabled());
                    TestContext.WriteLine($"Fixed exposure frame={probe.frame} EV100={ev:R}; GPU multiplier={probe.exposure[0]:R}; reference={expected:R}; HDR RGB={rgb:R}");
                }
            }
            finally
            {
                AsyncGPUReadback.WaitAllRequests();
                rig.SetActive(false);
                QualitySettings.renderPipeline = previous;
                CoreUtils.Destroy(rig);
                CoreUtils.Destroy(target);
                CoreUtils.Destroy(emitter);
                foreach (var component in profile.components) CoreUtils.Destroy(component);
                CoreUtils.Destroy(profile);
                CoreUtils.Destroy(asset);
            }
        }

        static System.Collections.IEnumerator CheckAutomaticExposureReset(Camera camera, FixedExposureWitness probe, Exposure exposure)
        {
            Assert.IsNull(HDRenderPipeline.exposureResetWitness);
            ushort[] before = null, after = null;
            float[] immediate = null;
            int frame = -1, calls = 0;
            Vector3 ToRgb(ushort[] bits) => new Vector3(Mathf.HalfToFloat(bits[0]), Mathf.HalfToFloat(bits[1]), Mathf.HalfToFloat(bits[2]));
            HDRenderPipeline.exposureResetWitness = (hd, cmd, source, next, destination) =>
            {
                if (hd.camera != camera) return;
                calls++;
                frame = Time.frameCount;
                int x = hd.actualWidth / 2, y = hd.actualHeight / 2;
                cmd.RequestAsyncReadback(source.rt, 0, x, 1, y, 1, 0, 1, r =>
                {
                    if (r.hasError) probe.error = true;
                    else before = r.GetData<ushort>().ToArray();
                });
                cmd.RequestAsyncReadback(next.rt, 0, r =>
                {
                    if (r.hasError) probe.error = true;
                    else immediate = r.GetData<float>().ToArray();
                });
                cmd.RequestAsyncReadback(destination.rt, 0, x, 1, y, 1, 0, 1, r =>
                {
                    if (r.hasError) probe.error = true;
                    else after = r.GetData<ushort>().ToArray();
                });
            };
            try
            {
                float last = 0;
                foreach (float compensation in new[] { -3f, 3f })
                {
                    before = after = probe.color = null;
                    immediate = probe.exposure = null;
                    probe.error = false;
                    exposure.compensation.Override(compensation);
                    HDCamera.GetOrCreate(camera).resetPostProcessingHistory = true;
                    camera.Render();
                    for (int i = 0; i < 120 && !probe.error &&
                        (probe.exposure == null || probe.color == null || before == null || after == null || immediate == null); i++) yield return null;
                    Assert.IsFalse(probe.error);
                    Assert.AreEqual(2, probe.exposure?.Length);
                    Assert.AreEqual(2, immediate?.Length);
                    Assert.AreEqual(4, probe.color?.Length);
                    Assert.AreEqual(4, before?.Length);
                    Assert.AreEqual(4, after?.Length);
                    Assert.AreEqual(probe.frame, frame);
                    Assert.AreEqual(compensation < 0 ? 1 : 2, calls);
                    var source = ToRgb(before);
                    TestContext.WriteLine($"Auto reset frame={frame}; compensation={compensation:R}; late exposure lookup={probe.exposure[0]:R}; immediate={immediate[0]:R}; source={source:R}; output={ToRgb(after):R}");
                    Assert.AreEqual(new Vector3(.25f, .5f, 1), source);
                    Assert.AreEqual(source, ToRgb(probe.color));
                    Assert.IsTrue(float.IsFinite(immediate[0]) && immediate[0] > 0);
                    Assert.Greater(Mathf.Abs(immediate[0] - 1), .05f);
                    if (last != 0) Assert.Greater(immediate[0] / last, 2f);
                    last = immediate[0];
                    var output = ToRgb(after);
                    Assert.Less((output - source * immediate[0]).magnitude, immediate[0] * .002f);
                    Assert.IsFalse(HDCamera.GetOrCreate(camera).IsDLSSRREnabled());

                }
                HDCamera.GetOrCreate(camera).resetPostProcessingHistory = false;
                camera.Render();
                Assert.AreEqual(2, calls, "A normal automatic exposure frame must not reapply next exposure.");
                TestContext.WriteLine($"Automatic non-reset frame={Time.frameCount}; immediate application calls unchanged={calls}");
            }
            finally
            {
                HDRenderPipeline.exposureResetWitness = null;
            }
        }

        [Serializable]
        sealed class FixedExposureWitness : CustomPass
        {
            internal float[] exposure;
            internal ushort[] color;
            internal bool error;
            internal int frame;

            protected override void Execute(CustomPassContext ctx)
            {
                frame = Time.frameCount;
                var exposureTexture = HDRenderPipeline.currentPipeline.GetExposureTexture(ctx.hdCamera).rt;
                ctx.cmd.RequestAsyncReadback(exposureTexture, 0, result =>
                {
                    if (result.hasError) error = true;
                    else exposure = result.GetData<float>().ToArray();
                });
                ctx.cmd.RequestAsyncReadback(ctx.cameraColorBuffer.rt, 0, ctx.hdCamera.actualWidth / 2, 1,
                    ctx.hdCamera.actualHeight / 2, 1, 0, 1, result =>
                    {
                        if (result.hasError) error = true;
                        else color = result.GetData<ushort>().ToArray();
                    });
            }
        }

        static readonly Slot[] s_SurfaceSlots = { Slot.Albedo, Slot.SpecularAlbedo, Slot.NormalRoughness };

        sealed class SurfaceCapture
        {
            internal readonly System.Collections.Generic.Dictionary<Slot, byte[]> raw = new();
            internal byte[] stencil, coverage, composited;
        }

        static System.Collections.IEnumerator StackLitGuides(bool expectGuide)
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            const string stackGraph = "Assets/RRStack.shadergraph";
            if (expectGuide)
                UnityEditor.AssetDatabase.ImportAsset(stackGraph, UnityEditor.ImportAssetOptions.ForceUpdate | UnityEditor.ImportAssetOptions.ForceSynchronousImport);
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(stackGraph);
            Assert.NotNull(shader, "Copy the original external RRStack.shadergraph into the isolated project's Assets");
            Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(shader));
            var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            Assert.NotNull(asset);
            const int width = 320, height = 240;
            const int layer = 28;
            var pipeline = QualitySettings.renderPipeline;
            var rig = new GameObject("RR StackLit fixture");
            var target = new RenderTexture(width, height, 24);
            var stack = new Material(shader);
            stack.SetShaderPassEnabled("RRStackLitGuide", expectGuide);
            var lit = new Material(asset.defaultMaterial);
            try
            {
                QualitySettings.renderPipeline = asset;
                var camera = rig.AddComponent<Camera>();
                camera.enabled = false;
                camera.targetTexture = target;
                camera.cullingMask = 1 << layer;
                camera.orthographic = true;
                camera.orthographicSize = 2;
                camera.nearClipPlane = .3f;
                camera.farClipPlane = 20;
                var hd = rig.AddComponent<HDAdditionalCameraData>();
                hd.xrRendering = false;
                hd.allowDynamicResolution = false;
                hd.hasPersistentHistory = true;
                hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                hd.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.MotionVectors, FrameSettingsField.ObjectMotionVectors,
                    FrameSettingsField.RayTracing, FrameSettingsField.SSR, FrameSettingsField.SubsurfaceScattering,
                    FrameSettingsField.TransparentObjects, FrameSettingsField.Postprocess })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.MotionVectors || field == FrameSettingsField.ObjectMotionVectors);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                var background = GameObject.CreatePrimitive(PrimitiveType.Cube);
                background.layer = layer;
                background.transform.SetParent(rig.transform, false);
                background.transform.localPosition = new Vector3(0, 0, 6);
                background.transform.localScale = new Vector3(4, 3, .1f);
                lit.SetColor("_BaseColor", new Color(.12f, .27f, .61f, 1));
                background.GetComponent<MeshRenderer>().sharedMaterial = lit;
                var foreground = GameObject.CreatePrimitive(PrimitiveType.Cube);
                foreground.layer = layer;
                foreground.transform.SetParent(rig.transform, false);
                foreground.transform.localPosition = new Vector3(.5f, 0, 2);
                foreground.transform.localScale = new Vector3(1, 1.2f, .1f);
                foreground.GetComponent<MeshRenderer>().sharedMaterial = stack;
                var bounds = foreground.GetComponent<MeshRenderer>().bounds;
                var min = camera.WorldToViewportPoint(bounds.min);
                var max = camera.WorldToViewportPoint(bounds.max);
                var gpuVP = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true) * camera.worldToCameraMatrix;
                float nearDepth = gpuVP.MultiplyPoint(bounds.min).z;
                var expected = new byte[width * height];
                for (int y = 0; y < height; ++y)
                    for (int x = 0; x < width; ++x)
                    {
                        float u = (x + .5f) / width, v = (y + .5f) / height;
                        if (u > min.x && u < max.x && v > min.y && v < max.y) expected[y * width + x] = 1;
                    }
                foreground.SetActive(false);
                yield return null;
                var baseline = new SurfaceCapture();
                var capture = CaptureSurfaces(camera, baseline, "StackLit", "Control", expected);
                while (capture.MoveNext()) yield return capture.Current;
                foreground.SetActive(true);
                yield return null;
                var mixed = new SurfaceCapture();
                capture = CaptureSurfaces(camera, mixed, "StackLit", expectGuide ? "Positive" : "Rejected", expected, mixedStackLit: true);
                while (capture.MoveNext()) yield return capture.Current;
                var snapshot = new DlssRRContentProfileSnapshot(7, 3, RRGuideCoverageBuilder.ProducerVersion,
                    DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.StackLit,
                    DlssRRTransparencyPolicy.Unsupported, true, false, false);
                var report = RRGuideCoverageBuilder.Evaluate(snapshot, (uint)Time.frameCount, true, false, false, (RRProducer)uint.MaxValue);
                Assert.AreNotEqual(0, report.FailureCode);
                Assert.AreEqual((ulong)DlssRRRenderableClass.StackLit, report.UnsupportedClasses);
                TestContext.WriteLine($"StackLit production rejection: {report.FailureReason}");
                int inside = 0, outside = 0, foregroundWrites = 0;
                float diffuseReference = Mathf.GammaToLinearSpace(.5f);
                const float specularReference = .0401426f;
                var stackReference = new[] { new Color(diffuseReference, diffuseReference, diffuseReference, 1),
                    new Color(specularReference, specularReference, specularReference, 1), new Color(0, 0, -1, .25f) };
                const uint deferred = (uint)StencilUsage.RequiresDeferredLighting;
                for (int i = 0; i < expected.Length; ++i)
                {
                    uint before = BitConverter.ToUInt32(baseline.stencil, i * 4), after = BitConverter.ToUInt32(mixed.stencil, i * 4);
                    float z0 = BitConverter.ToSingle(baseline.raw[Slot.Depth], i * 4), z1 = BitConverter.ToSingle(mixed.raw[Slot.Depth], i * 4);
                    if (expected[i] == 1)
                    {
                        inside++;
                        if (baseline.coverage[i] != 3 || (before & deferred) == 0 || (after & deferred) != 0 ||
                            z0 <= 0 || z1 <= z0 || Mathf.Abs(z1 - nearDepth) > .00001f)
                            Assert.Fail($"StackLit visibility at {i}: depth {z0:R} -> {z1:R}, expected {nearDepth:R}, stencil {before} -> {after}");
                        if (mixed.coverage[i] == 3) foregroundWrites++;
                        else if (mixed.coverage[i] != 2) Assert.Fail($"Invalid StackLit mask at {i}: {mixed.coverage[i]}");
                    }
                    else
                    {
                        if (before != after || z0 != z1 || baseline.coverage[i] != mixed.coverage[i])
                            Assert.Fail($"Unexpected depth/stencil/mask change outside StackLit at {i}");
                        if (mixed.coverage[i] == 3) outside++;
                    }
                    for (int guide = 0; guide < s_SurfaceSlots.Length; ++guide)
                    {
                        var slot = s_SurfaceSlots[guide];
                        var original = baseline.raw[slot];
                        var current = mixed.raw[slot];
                        var clear = RRInputCapture.ClearValue(slot);
                        bool changed = false;
                        for (int c = 0; c < 4; c++)
                        {
                            int offset = i * 8 + c * 2;
                            ushort bits = BitConverter.ToUInt16(current, offset);
                            changed |= bits != BitConverter.ToUInt16(original, offset);
                            float value = Mathf.HalfToFloat(bits);
                            if (float.IsNaN(value) || float.IsInfinity(value) || value == -65504f)
                                Assert.Fail($"Invalid {slot} at {i},{c}: {value}");
                            if (expected[i] != 1) continue;
                            if (mixed.coverage[i] == 2 && value != clear[c])
                                Assert.Fail($"StackLit inherited {slot} at {i},{c}");
                            if (mixed.coverage[i] == 3 && Mathf.Abs(value - stackReference[guide][c]) > .0005f)
                                Assert.Fail($"StackLit {slot} at {i},{c}: actual {value:R}, expected {stackReference[guide][c]:R}");
                        }
                        if (expected[i] == 0 && changed) Assert.Fail($"Unrelated {slot} changed at {i}");
                    }
                }
                Assert.Greater(inside, 0);
                Assert.Greater(outside, 0);
                TestContext.WriteLine($"StackLit geometry={inside}, retained Deferred={outside}, Forward surface writes={foregroundWrites}");
                Assert.AreEqual(expectGuide ? inside : 0, foregroundWrites, "StackLit visible surface producer coverage");
            }
            finally
            {
                rig.SetActive(false);
                QualitySettings.renderPipeline = pipeline;
                CoreUtils.Destroy(rig);
                CoreUtils.Destroy(target);
                CoreUtils.Destroy(stack);
                CoreUtils.Destroy(lit);
            }
        }

        static System.Collections.IEnumerator CaptureSurfaces(Camera camera, SurfaceCapture result, string fixture, string label,
            byte[] expected, bool forward = false, bool mixedStackLit = false, bool colorPair = false, bool motionPair = false)
        {
            Assert.IsNull(RRGuideCapture.Request);
            using var resources = new RRGuideResources();
            var material = CaptureMaterial();
            const string path = "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RR/RRGuideUnpack.compute";
            var unpack = new RRGuideUnpackPass(UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(path));
            RRGuideCapture capture = null;
            RRInputCapture layout = default;
            ulong lease = 0;
            int frame = -1;
            bool error = false;
            byte[] resolvedMotion = null;
            try
            {
                RRGuideCapture.Request = (hd, format) =>
                {
                    if (hd.camera != camera || capture != null) return null;
                    var size = new Vector2Int(hd.actualWidth, hd.actualHeight);
                    layout = new RRInputCapture(size, size, format, false);
                    if (!resources.TryAcquire(layout, out lease)) { error = true; return null; }
                    frame = Time.frameCount;
                    capture = new RRGuideCapture(resources, lease, material, (slot, request) =>
                    {
                        if (slot != Slot.Depth && Array.IndexOf(s_SurfaceSlots, slot) < 0 &&
                            !(colorPair && slot == Slot.ColorBeforeTransparency) && !(motionPair && slot == Slot.MotionVectors)) return;
                        if (request.hasError || result.raw.ContainsKey(slot)) error = true;
                        else result.raw.Add(slot, request.GetData<byte>().ToArray());
                    }, unpack, (slot, request) =>
                    {
                        if (slot != Slot.Albedo) return;
                        if (request.hasError || result.coverage != null) error = true;
                        else result.coverage = Array.ConvertAll(request.GetData<uint>().ToArray(), value => checked((byte)value));
                    });
                    capture.stackLitGuide = mixedStackLit;
                    if (motionPair)
                        capture.resolvedMotion = request =>
                        {
                            if (request.hasError || resolvedMotion != null) error = true;
                            else resolvedMotion = request.GetData<byte>().ToArray();
                        };
                    if (colorPair)
                    {
                        if (format != GraphicsFormat.R16G16B16A16_SFloat) error = true;
                        capture.compositedColor = request =>
                        {
                            if (request.hasError || result.composited != null) error = true;
                            else result.composited = request.GetData<byte>().ToArray();
                        };
                    }
                    if (!forward)
                        capture.opaqueStencil = request =>
                        {
                            if (request.hasError || result.stencil != null) error = true;
                            else result.stencil = request.GetData<byte>().ToArray();
                        };
                    return capture;
                };
                camera.Render();
                var hdCamera = HDCamera.GetOrCreate(camera);
                Assert.AreEqual(forward ? LitShaderMode.Forward : LitShaderMode.Deferred, hdCamera.frameSettings.litShaderMode);
                Assert.IsFalse(hdCamera.IsDLSSRREnabled());
                int guideCount = 4 + (colorPair ? 1 : 0) + (motionPair ? 1 : 0);
                for (int i = 0; i < 120 && !error && (result.raw.Count != guideCount || (!forward && result.stencil == null) ||
                    result.coverage == null || (colorPair && result.composited == null) || (motionPair && resolvedMotion == null)); ++i)
                    yield return null;
                Assert.IsFalse(error, $"Invalid {fixture} readback");
                Assert.NotNull(capture, $"No eligible camera capture for {fixture}");
                Assert.AreEqual(expected.Length, layout.input.x * layout.input.y);
                var root = Environment.GetEnvironmentVariable("GLX_RR_TEST_DUMP_DIR") ?? Application.temporaryCachePath;
                var dir = System.IO.Path.Combine(root, $"WPG_{fixture}_{label}_{frame}_{Guid.NewGuid():N}");
                System.IO.Directory.CreateDirectory(dir);
                TestContext.WriteLine($"{fixture} {label} frame={frame} {layout.input.x}x{layout.input.y} {capture.scheduled}: {dir}");
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"Expected{fixture}.mask"), expected);
                if (result.stencil != null) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "OpaqueStencil.raw"), result.stencil);
                if (result.coverage != null) System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "Albedo.mask"), result.coverage);
                Assert.AreEqual(guideCount, result.raw.Count);
                if (!forward) Assert.AreEqual(expected.Length * 4, result.stencil?.Length);
                Assert.AreEqual(expected.Length, result.coverage?.Length);
                if (colorPair)
                {
                    Assert.AreEqual(expected.Length * 8, result.composited?.Length);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "CompositedColor.raw"), result.composited);
                }
                if (motionPair)
                {
                    Assert.AreEqual(GraphicsFormat.R16G16_SFloat, capture.sourceMotionFormat);
                    Assert.AreEqual(expected.Length * 4, resolvedMotion?.Length);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "ResolvedMotionBeforeCopy.raw"), resolvedMotion);
                    CollectionAssert.AreEqual(resolvedMotion, result.raw[Slot.MotionVectors]);
                }
                foreach (var item in result.raw)
                {
                    Assert.AreEqual(expected.Length * (item.Key == Slot.Depth || item.Key == Slot.MotionVectors ? 4 : 8), item.Value.Length);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, item.Key + ".raw"), item.Value);
                }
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
                if (forward || (moving && moveCamera))
                {
                    asset = UnityEngine.Object.Instantiate(asset);
                    var settings = asset.currentPlatformRenderPipelineSettings;
                    if (forward) settings.supportedLitShaderMode = RenderPipelineSettings.SupportedLitShaderMode.ForwardOnly;
                    settings.allowDLSSRayReconstruction = false;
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
                    camera.enabled = moving && moveCamera;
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
                    movingRenderer.motionVectorGenerationMode = moving ? MotionVectorGenerationMode.Object : MotionVectorGenerationMode.Camera;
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
                        var displacement = mover.position - center;
                        camera.transform.position += moving ? displacement * .5f : displacement;
                        if (moving) mover.position -= displacement * .5f;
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
                var capture = CaptureCamera(camera, forward, scattering, expectedMotion, moveCamera, jitter ? previousJitter : (Vector4?)null, unlit, moving && moveCamera);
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
                if (forward || (moving && moveCamera)) CoreUtils.Destroy(asset);
            }
        }

        static System.Collections.IEnumerator CaptureCamera(Camera camera, bool forward, RRProducer expectedSss, Vector2? expectedMotion, bool moveCamera, Vector4? previousJitter, bool unlit, bool combinedMotion)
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
            byte[] sourceMotion = null;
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
                    if (combinedMotion)
                        capture.resolvedMotion = request =>
                        {
                            if (request.hasError || sourceMotion != null) error = "Invalid resolved motion source readback";
                            else sourceMotion = request.GetData<byte>().ToArray();
                        };
                    return capture;
                };
                camera.Render();
                for (int i = 0; i < 120 && error == null && (masks.Count < (layout.sss ? 5 : 4) || data.Count < (layout.sss ? 8 : 7) ||
                    (combinedMotion && sourceMotion == null)); ++i)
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
                if (combinedMotion)
                {
                    Assert.AreEqual(GraphicsFormat.R16G16_SFloat, capture.sourceMotionFormat);
                    Assert.NotNull(sourceMotion);
                    Assert.AreEqual(motion.Length * 4, sourceMotion.Length);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "ResolvedMotionBeforeCopy.raw"), sourceMotion);
                    var guide = data[Slot.MotionVectors];
                    int sentinelsConverted = 0;
                    int mismatch = 0;
                    for (int i = 0; i < motion.Length; i++)
                    {
                        int offset = i * 4;
                        uint sourceBits = BitConverter.ToUInt32(sourceMotion, offset);
                        bool sentinel = Mathf.HalfToFloat((ushort)(sourceBits & 0xffff)) > 1f;
                        if (sentinel) sentinelsConverted++;
                        if (BitConverter.ToUInt32(guide, offset) != (sentinel ? 0u : sourceBits) ||
                            (motion[i] == 7) != sentinel) mismatch++;
                    }
                    TestContext.WriteLine($"Resolved MV to guide frame={frame}: pixels={motion.Length}, sentinels={sentinelsConverted}, mismatches={mismatch}");
                    Assert.Greater(sentinelsConverted, 0);
                    Assert.Zero(mismatch);
                }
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
                    if (combinedMotion) offset *= .5f;
                    float worst = 0;
                    int checkedPixels = 0;
                    for (int i = 0; i < motion.Length; i++)
                    {
                        if (motion[i] == 7) continue;
                        // Exclude the mover's projected bounds plus a margin for raster jitter.
                        if (combinedMotion && Math.Abs(2 * (i % layout.input.x) - layout.input.x) < layout.input.x / 5 &&
                            Math.Abs(2 * (i / layout.input.x) - layout.input.y) < layout.input.y / 5) continue;
                        checkedPixels++;
                        float z = BitConverter.ToSingle(data[Slot.Depth], 4 * i);
                        // Pure lateral translation scales with reciprocal eye depth, including the far plane.
                        var reference = offset * (z / near + (1f - z) / far);
                        float x = Mathf.HalfToFloat(BitConverter.ToUInt16(data[Slot.MotionVectors], 4 * i));
                        float y = Mathf.HalfToFloat(BitConverter.ToUInt16(data[Slot.MotionVectors], 4 * i + 2));
                        if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z)) Assert.Fail($"Nonfinite sample at {i}");
                        worst = Mathf.Max(worst, Mathf.Max(Mathf.Abs(x - reference.x), Mathf.Abs(y - reference.y)));
                    }
                    if (combinedMotion) Assert.Greater(checkedPixels, motion.Length * .9f);
                    TestContext.WriteLine($"Jitter MV near={near:R} far={far:R} maxError={worst:R}; pixels={checkedPixels}; combined={combinedMotion}");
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
