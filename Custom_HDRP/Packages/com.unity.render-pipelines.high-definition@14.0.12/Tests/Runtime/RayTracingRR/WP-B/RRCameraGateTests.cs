using System;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using NUnit.Framework;
using UnityEngine.Experimental.Rendering;

namespace UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB
{
    public class RRCameraGateTests
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        [TestCase(CameraType.Game, true, false, false, true)]
        [TestCase(CameraType.Game, false, false, false, false)]
        [TestCase(CameraType.Game, true, true, false, false)]
        [TestCase(CameraType.Game, true, false, true, false)]
        [TestCase(CameraType.Reflection, true, false, false, false)]
        [TestCase(CameraType.SceneView, true, false, false, false)]
        [TestCase(CameraType.Preview, true, false, false, false)]
        public void PrimaryGameOnly(CameraType type, bool main, bool xr, bool pathTracing, bool expected)
        {
            Assert.AreEqual(expected, HDRenderPipeline.IsRRCameraEligible(type, main, xr, pathTracing));
        }

        [TestCase(1920, 1080, 1280, 720)]
        [TestCase(3840, 2160, 1920, 1080)]
        [TestCase(2560, 1440, 1706, 960)]
        [TestCase(1919, 1079, 1919, 1079)]
        public void PinnedSizeMatchesCoreEveryFrame(int w, int h, int x, int y)
        {
            var output = new Vector2Int(w, h);
            var target = new Vector2Int(x, y);
            // Use a private handler so the test never switches the editor's current camera/scaler.
            var handler = (DynamicResolutionHandler)Activator.CreateInstance(typeof(DynamicResolutionHandler), true);
            var process = typeof(DynamicResolutionHandler).GetMethod("ProcessSettings", Instance);
            handler.SetCurrentCameraRequest(true);
            float first = 0;
            for (int frame = 0; frame < 32; ++frame)
            {
                var settings = new GlobalDynamicResolutionSettings { forcedPercentage = frame + 20 };
                Assert.IsTrue(HDRenderPipeline.TryPinSoftwareDrsSize(output, target, ref settings));
                Assert.IsTrue(settings.enabled && settings.forceResolution);
                Assert.AreEqual(DynamicResolutionType.Software, settings.dynResType);
                if (frame == 0) first = settings.forcedPercentage;
                Assert.AreEqual(first, settings.forcedPercentage);
                process.Invoke(handler, new object[] { settings });
                Assert.AreEqual(target, handler.GetScaledSize(output));
            }
        }

        [TestCase(0, 720)]
        [TestCase(1279, 720)]
        [TestCase(1280, 722)]
        [TestCase(1922, 1080)]
        [TestCase(96, 54)]
        public void UnrepresentablePinLeavesSettingsUntouched(int x, int y)
        {
            var settings = new GlobalDynamicResolutionSettings { forcedPercentage = 87f };
            var original = settings;
            Assert.IsFalse(HDRenderPipeline.TryPinSoftwareDrsSize(new Vector2Int(1920, 1080), new Vector2Int(x, y), ref settings));
            Assert.AreEqual(original, settings);
        }

        [Test]
        public void CandidateJittersWithoutAAOrBypassAndRequiresExactFinalSize()
        {
            var go = new GameObject("RR gate test");
            var hd = new HDCamera(go.AddComponent<Camera>());
            try
            {
                typeof(HDCamera).GetProperty("xr", Instance).SetValue(hd, XRSystem.emptyPass);
                typeof(HDCamera).GetProperty("actualWidth", Instance).SetValue(hd, 1280);
                typeof(HDCamera).GetProperty("actualHeight", Instance).SetValue(hd, 720);
                var data = go.AddComponent<HDAdditionalCameraData>();
                typeof(HDCamera).GetField("m_AdditionalCameraData", Instance).SetValue(hd, data);
                hd.BeginRRFrame(default);
                Assert.IsFalse(hd.IsAnyDLSSEnabled());
                data.streamlineSRRouteActive = true;
                Assert.IsTrue(hd.IsDLSSEnabled());
                Assert.IsTrue(hd.IsAnyDLSSEnabled());
                Assert.IsFalse(hd.IsDLSSRREnabled());
                hd.BeginRRFrame(new Vector2Int(1280, 720));
                Assert.IsFalse(hd.IsAnyDLSSEnabled());
                Assert.IsFalse(hd.IsTAAUEnabled());
                Assert.IsTrue(hd.RequiresCameraJitter());
                Assert.AreEqual(DynamicResolutionHandler.UpsamplerScheduleType.BeforePost, hd.UpsampleSyncPoint());
                hd.taaJitterScale = 0;
                hd.taaFrameIndex = 8;
                hd.GetJitteredProjectionMatrix(hd.camera.projectionMatrix);
                Assert.AreEqual(0.0625f, hd.taaJitter.x, 1e-6f);
                Assert.AreEqual(1f / 27 - 0.5f, hd.taaJitter.y, 1e-6f);
                Assert.AreEqual(hd.taaJitter.x / 1280, hd.taaJitter.z);
                Assert.AreEqual(hd.taaJitter.y / 720, hd.taaJitter.w);
                hd.ApplyRRPreflight(DlssRRActiveMode.Off);
                Assert.IsFalse(hd.IsDLSSRREnabled());
                Assert.IsTrue(hd.RequiresCameraJitter());
                hd.ApplyRRPreflight(DlssRRActiveMode.SuperResolution);
                Assert.IsFalse(hd.IsDLSSRREnabled());
                hd.ApplyRRPreflight(DlssRRActiveMode.RayReconstruction);
                Assert.IsTrue(hd.IsDLSSRREnabled());
                Assert.IsTrue(hd.IsAnyDLSSEnabled());
                Assert.IsFalse(hd.IsDLSSEnabled());
                foreach (var size in new[] { new Vector2Int(1279, 720), new Vector2Int(1280, 721), Vector2Int.zero })
                {
                    hd.BeginRRFrame(size);
                    Assert.IsFalse(hd.IsDLSSRREnabled());
                    hd.ApplyRRPreflight(DlssRRActiveMode.RayReconstruction);
                    Assert.IsFalse(hd.IsDLSSRREnabled());
                }
            }
            finally
            {
                typeof(HDCamera).GetMethod("Dispose", Instance).Invoke(hd, null);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
