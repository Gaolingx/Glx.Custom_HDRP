using System;
using System.Collections;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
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

        [UnityTest, Explicit("Read the active HDRP camera color RT graphics format without changing rendering")]
        [Category("HDRPColorFormat")]
        public IEnumerator ReadsActiveCameraColorBufferGraphicsFormat()
        {
            CameraColorFormatProbePass.Reset();
            var cameraObject = new GameObject("DLSS-RR camera format probe camera");
            var volumeObject = new GameObject("DLSS-RR camera format probe volume");
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                var additionalData = cameraObject.AddComponent<HDAdditionalCameraData>();
                additionalData.customRenderingSettings = true;
                additionalData.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.CustomPass, true);
                additionalData.renderingPathCustomFrameSettingsOverrideMask.mask[(int)FrameSettingsField.CustomPass] = true;
                camera.cullingMask = 0;
                camera.enabled = true;

                var volume = volumeObject.AddComponent<CustomPassVolume>();
                volume.targetCamera = camera;
                volume.injectionPoint = CustomPassInjectionPoint.BeforePostProcess;
                volume.AddPassOfType(typeof(CameraColorFormatProbePass));

                for (var frame = 0; frame < 60 && !CameraColorFormatProbePass.Captured; frame++)
                    yield return new WaitForEndOfFrame();

                Assert.That(CameraColorFormatProbePass.Captured, Is.True,
                    "HDRP did not expose an allocated camera color RenderTexture to the Custom Pass.");
                Assert.That(CameraColorFormatProbePass.CameraId, Is.EqualTo(camera.GetInstanceID()));
                Assert.That(CameraColorFormatProbePass.Format, Is.Not.EqualTo(GraphicsFormat.None));
                Debug.Log($"[DLSS-RR] CameraColor graphicsFormat={CameraColorFormatProbePass.Format}, " +
                          $"cameraId={CameraColorFormatProbePass.CameraId}");
            }
            finally
            {
                UnityEngine.Object.Destroy(cameraObject);
                UnityEngine.Object.Destroy(volumeObject);
            }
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
                yield return new WaitForEndOfFrame();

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
                    yield return new WaitForEndOfFrame();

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
    }

    public sealed class CameraColorFormatProbePass : CustomPass
    {
        public static bool Captured { get; private set; }
        public static GraphicsFormat Format { get; private set; }
        public static int CameraId { get; private set; }

        public static void Reset()
        {
            Captured = false;
            Format = GraphicsFormat.None;
            CameraId = 0;
        }

        protected override void Execute(CustomPassContext ctx)
        {
            var renderTexture = ctx.cameraColorBuffer?.rt;
            if (renderTexture == null)
                return;

            Captured = true;
            Format = renderTexture.graphicsFormat;
            CameraId = ctx.hdCamera.camera.GetInstanceID();
        }
    }
}
