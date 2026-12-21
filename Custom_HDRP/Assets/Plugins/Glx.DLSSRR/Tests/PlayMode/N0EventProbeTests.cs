using System;
using System.Collections;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.PlayMode
{
    public sealed class N0EventProbeTests
    {
        private const int ProbeEventId = 0x47584E30;
        private static readonly IntPtr DataMarker = new IntPtr(0x52524E30);

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n0_get_render_event_and_data_func();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n0_reset_probe();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern uint glx_n0_get_event_count();

        [DllImport("GlxDLSSRRN0Probe", CallingConvention = CallingConvention.StdCall)]
        private static extern UIntPtr glx_n0_get_last_data();

        [UnityTest, Explicit("Run only after staging the SDK-independent N0 probe DLL on Windows D3D12")]
        [Category("N0Runtime")]
        public IEnumerator IssuePluginEventAndDataReachesRenderThreadCallback()
        {
            glx_n0_reset_probe();
            var callback = glx_n0_get_render_event_and_data_func();
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));

            var commandBuffer = new CommandBuffer { name = "DLSS-RR N0 Event Probe" };
            commandBuffer.IssuePluginEventAndData(callback, ProbeEventId, DataMarker);
            Graphics.ExecuteCommandBuffer(commandBuffer);
            commandBuffer.Release();

            for (var frame = 0; frame < 8 && glx_n0_get_event_count() == 0; frame++)
                yield return new WaitForEndOfFrame();

            Assert.That(glx_n0_get_event_count(), Is.EqualTo(1));
            Assert.That(glx_n0_get_last_data().ToUInt64(), Is.EqualTo(unchecked((ulong)DataMarker.ToInt64())));
        }
    }
}
