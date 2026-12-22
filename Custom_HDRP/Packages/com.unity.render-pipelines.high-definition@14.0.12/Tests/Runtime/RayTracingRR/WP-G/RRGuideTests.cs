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
