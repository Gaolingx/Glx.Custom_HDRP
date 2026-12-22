using System.Collections;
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

namespace Glx.DLSSRR.Tests.PlayMode.WPB
{
    public sealed class RRUnsupportedTests
    {
        [UnityTest, Category("W2SRFallback"), Explicit("Requires NVIDIA-enabled SR asset")]
        public IEnumerator UnavailableRRDoesNotFallThroughToSR()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var previous = SceneManager.GetActiveScene();
            yield return SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            var scene = SceneManager.GetSceneByName("Sponza_2");
            var saved = DlssRRServiceRegistry.Service;
            var backend = new FakeDlssRRBackend { SupportQuerySucceeds = false, FailureCode = 3, FailureReason = "RR unsupported" };
            int errors = 0;
            using var service = new DLSSRRRuntimeService(backend, log: message => { errors++; Debug.Log(message); });
            try
            {
                SceneManager.SetActiveScene(scene);
                var camera = Camera.main;
                Assert.AreEqual(scene, camera.gameObject.scene);
                var data = camera.GetComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                data.allowDynamicResolution = data.allowDeepLearningSuperSampling = true;
                DlssRRServiceRegistry.Register(service);
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var enabled = typeof(HDAdditionalCameraData).GetField("cameraCanRenderDLSS", flags);
                foreach (var request in new[] { DlssRRRequestedMode.SuperResolution, DlssRRRequestedMode.RayReconstruction,
                    DlssRRRequestedMode.RayReconstruction, DlssRRRequestedMode.SuperResolution })
                {
                    service.RequestedMode = request;
                    camera.Render();
                    var hd = HDCamera.GetOrCreate(camera);
                    var state = service.GetCameraSnapshot(camera.GetInstanceID());
                    Assert.AreEqual(request == DlssRRRequestedMode.SuperResolution, enabled.GetValue(data));
                    Assert.AreEqual(false, typeof(HDCamera).GetProperty("RRRequestedCandidate", flags).GetValue(hd));
                    if (request == DlssRRRequestedMode.RayReconstruction)
                    {
                        Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                        Assert.AreEqual(DlssRRAvailability.Unsupported, state.Availability);
                        Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, state.LastExecutionOutcome);
                        Assert.AreEqual(3, state.FailureCode);
                    }
                    Debug.Log($"[W2] request={request} SR={enabled.GetValue(data)} RR availability={state.Availability} code={state.FailureCode}");
                    yield return null;
                }
                Assert.AreEqual(1, errors);
                Assert.AreEqual(0, backend.FrameAttempts + backend.ViewportAttempts);
            }
            finally
            {
                DlssRRServiceRegistry.Unregister(service);
                if (saved != null) DlssRRServiceRegistry.Register(saved);
                SceneManager.SetActiveScene(previous);
                SceneManager.UnloadSceneAsync(scene);
            }
        }
    }
}
