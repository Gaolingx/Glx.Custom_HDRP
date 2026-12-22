using System;
using System.Collections;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.PlayMode
{
    public sealed class N0EventProbeTests
    {
        private static readonly IntPtr DataMarker = new IntPtr(0x52524E30);

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_get_render_event_id();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_get_copy_event_id();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n0_get_render_event_and_data_func();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n0_get_copy_event_func();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n0_reset_probe();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_sl_get_event_id();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n0_sl_get_event_func();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n0_sl_reset();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_sl_get_state();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_sl_get_init_result();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_sl_get_device_result();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_sl_get_requirements_result();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_sl_get_support_result();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_sl_get_version_result();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_sl_get_shutdown_result();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern uint glx_n0_sl_get_d3d12_supported();

        [DllImport("GlxDLSSRRN0SLDiagnostic", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n0_sl_get_loaded_path(uint index);

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern uint glx_n0_get_event_count();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern UIntPtr glx_n0_get_last_data();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern uint glx_n0_reset_copy_probe();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_get_copy_result();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern uint glx_n0_get_copy_restore_recorded();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n0_get_renderer();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern uint glx_n0_get_device_available();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern uint glx_n0_get_queue_available();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern uint glx_n0_get_command_list_available();

        [UnityTest, Explicit("Read the active HDRP scene camera color RT graphics format without changing rendering")]
        [Category("HDRPColorFormat")]
        public IEnumerator ReadsActiveCameraColorBufferGraphicsFormat()
        {
            CameraColorFormatProbePass.Reset();
            var previousActiveScene = SceneManager.GetActiveScene();
            var load = SceneManager.LoadSceneAsync("Sponza_2", LoadSceneMode.Additive);
            Assert.That(load, Is.Not.Null, "The HDRP measurement scene could not be loaded.");
            while (!load.isDone)
                yield return null;

            var scene = SceneManager.GetSceneByPath("Assets/Art/ClassicSponza/Scenes/Sponza_2.unity");
            Assert.That(scene.IsValid() && scene.isLoaded, Is.True, "Sponza_2 did not finish loading.");
            SceneManager.SetActiveScene(scene);
            var camera = FindEnabledSceneCamera(scene);
            Assert.That(camera, Is.Not.Null, "Sponza_2 has no active scene camera.");

            var additionalData = camera.GetComponent<HDAdditionalCameraData>();
            Assert.That(additionalData, Is.Not.Null, "The active scene camera has no HDRP camera data.");
            camera.gameObject.SetActive(true);
            camera.enabled = true;
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            additionalData.xrRendering = false;
            additionalData.customRenderingSettings = true;
            additionalData.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.CustomPass, true);
            additionalData.renderingPathCustomFrameSettingsOverrideMask.mask[(int)FrameSettingsField.CustomPass] = true;

            var volumeObject = new GameObject("DLSS-RR camera format probe volume");
            SceneManager.MoveGameObjectToScene(volumeObject, scene);
            try
            {
                var volume = volumeObject.AddComponent<CustomPassVolume>();
                volume.isGlobal = true;
                volume.targetCamera = camera;
                volume.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
                volume.AddPassOfType(typeof(CameraColorFormatProbePass));

                camera.Render();
                for (var frame = 0; frame < 60 && !CameraColorFormatProbePass.Captured; frame++)
                {
                    camera.Render();
                    yield return new WaitForEndOfFrame();
                }

                Assert.That(CameraColorFormatProbePass.Executed, Is.True,
                    $"The HDRP Custom Pass did not execute for scene camera '{camera.name}'.");
                Assert.That(CameraColorFormatProbePass.Captured, Is.True,
                    $"The active scene camera color handle {CameraColorFormatProbePass.HandleId} had no RenderTexture.");
                Assert.That(CameraColorFormatProbePass.CameraId, Is.EqualTo(camera.GetInstanceID()));
                Assert.That(CameraColorFormatProbePass.Format, Is.Not.EqualTo(GraphicsFormat.None));
                Debug.Log($"[DLSS-RR] CameraColor graphicsFormat={CameraColorFormatProbePass.Format}, " +
                          $"cameraId={CameraColorFormatProbePass.CameraId}, handleId={CameraColorFormatProbePass.HandleId}");
            }
            finally
            {
                UnityEngine.Object.Destroy(volumeObject);
                if (previousActiveScene.IsValid() && previousActiveScene.isLoaded)
                    SceneManager.SetActiveScene(previousActiveScene);
                if (scene.IsValid() && scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
            }
        }

        private static Camera FindEnabledSceneCamera(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var camera in root.GetComponentsInChildren<Camera>(true))
                {
                    if (camera.isActiveAndEnabled)
                        return camera;
                }
            }

            return null;
        }

        [UnityTest, Explicit("Run only after staging the SDK-independent N0 probe DLL on Windows D3D12")]
        [Category("N0Runtime")]
        public IEnumerator IssuePluginEventAndDataExposesD3D12RecordingState()
        {
            glx_n0_reset_probe();
            var eventId = glx_n0_get_render_event_id();
            Assert.That(eventId, Is.GreaterThanOrEqualTo(0));
            var callback = glx_n0_get_render_event_and_data_func();
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));

            var commandBuffer = new CommandBuffer { name = "DLSS-RR N0 Event Probe" };
            try
            {
                commandBuffer.IssuePluginEventAndData(callback, eventId, DataMarker);
                Graphics.ExecuteCommandBuffer(commandBuffer);
            }
            finally
            {
                commandBuffer.Release();
            }

            for (var frame = 0; frame < 8 && glx_n0_get_event_count() == 0; frame++)
                yield return null;

            Assert.That(glx_n0_get_event_count(), Is.EqualTo(1));
            Assert.That(glx_n0_get_last_data().ToUInt64(), Is.EqualTo(unchecked((ulong)DataMarker.ToInt64())));
            Assert.That(glx_n0_get_renderer(), Is.EqualTo(18));
            Assert.That(glx_n0_get_device_available(), Is.EqualTo(1));
            Assert.That(glx_n0_get_queue_available(), Is.EqualTo(1));
            Assert.That(glx_n0_get_command_list_available(), Is.EqualTo(1));
        }

        [UnityTest, Explicit("Run only after the N0 environment gates close on Windows D3D12")]
        [Category("N0Runtime")]
        public IEnumerator D3D12CopyRoundTripsDataAndRestoresProbeResourceState()
        {
            Assert.That(glx_n0_reset_copy_probe(), Is.EqualTo(1));
            var eventId = glx_n0_get_copy_event_id();
            Assert.That(eventId, Is.GreaterThanOrEqualTo(0));
            var callback = glx_n0_get_copy_event_func();
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));

            var commandBuffer = new CommandBuffer { name = "DLSS-RR N0 D3D12 Copy Probe" };
            try
            {
                for (var frame = 0; frame < 120; frame++)
                {
                    commandBuffer.Clear();
                    commandBuffer.IssuePluginEventAndData(callback, eventId, IntPtr.Zero);
                    Graphics.ExecuteCommandBuffer(commandBuffer);
                    yield return null;

                    var result = glx_n0_get_copy_result();
                    if (result != 0 && result != 1)
                        break;
                }
            }
            finally
            {
                commandBuffer.Release();
            }

            Assert.That(glx_n0_get_copy_result(), Is.EqualTo(2));
            Assert.That(glx_n0_get_copy_restore_recorded(), Is.EqualTo(1));
        }

        [UnityTest, Explicit("Run only with the frozen local Streamline runtime set on Windows D3D12")]
        [Category("N0SLDiagnostic")]
        public IEnumerator StreamlineDiagnosticInitializesQueriesAndShutsDownWithoutEvaluate()
        {
            glx_n0_sl_reset();
            var eventId = glx_n0_sl_get_event_id();
            Assert.That(eventId, Is.GreaterThanOrEqualTo(0));
            var callback = glx_n0_sl_get_event_func();
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));

            var commandBuffer = new CommandBuffer { name = "DLSS-RR N0 Streamline Diagnostic" };
            try
            {
                commandBuffer.IssuePluginEvent(callback, eventId);
                Graphics.ExecuteCommandBuffer(commandBuffer);
            }
            finally
            {
                commandBuffer.Release();
            }

            for (var frame = 0; frame < 120 && glx_n0_sl_get_state() == 0; frame++)
                yield return null;

            var state = glx_n0_sl_get_state();
            var paths = new string[5];
            for (uint index = 0; index < paths.Length; index++)
                paths[index] = Marshal.PtrToStringUni(glx_n0_sl_get_loaded_path(index));

            var diagnostic = $"[DLSS-RR] SL diagnostic state={state}, init={glx_n0_sl_get_init_result()}, " +
                             $"device={glx_n0_sl_get_device_result()}, requirements={glx_n0_sl_get_requirements_result()}, " +
                             $"support={glx_n0_sl_get_support_result()}, version={glx_n0_sl_get_version_result()}, " +
                             $"shutdown={glx_n0_sl_get_shutdown_result()}, d3d12Supported={glx_n0_sl_get_d3d12_supported()}, " +
                             $"paths=[{string.Join(";", paths)}]";
            Debug.Log(diagnostic);
            Assert.That(state, Is.Not.EqualTo(0), diagnostic);
            Assert.That(state, Is.EqualTo(2), diagnostic);

            Assert.That(glx_n0_sl_get_init_result(), Is.EqualTo(0));
            Assert.That(glx_n0_sl_get_device_result(), Is.EqualTo(0));
            Assert.That(glx_n0_sl_get_requirements_result(), Is.Not.EqualTo(-1));
            Assert.That(glx_n0_sl_get_support_result(), Is.Not.EqualTo(-1));
            Assert.That(glx_n0_sl_get_version_result(), Is.Not.EqualTo(-1));
            Assert.That(glx_n0_sl_get_shutdown_result(), Is.EqualTo(0));
            Assert.That(paths[0], Is.Not.Null.And.Not.Empty);
            Assert.That(paths[1], Is.Not.Null.And.Not.Empty);
            Assert.That(paths[2], Is.Not.Null.And.Not.Empty);
            Assert.That(paths[3], Is.Not.Null.And.Not.Empty);
        }
    }

    public sealed class CameraColorFormatProbePass : CustomPass
    {
        public static bool Executed { get; private set; }
        public static bool Captured { get; private set; }
        public static GraphicsFormat Format { get; private set; }
        public static int CameraId { get; private set; }
        public static int HandleId { get; private set; }

        public static void Reset()
        {
            Executed = false;
            Captured = false;
            Format = GraphicsFormat.None;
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
