using System.Reflection;
using System.Text.RegularExpressions;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.EditMode
{
    public sealed class DlssLogTests
    {
        [Test]
        public void GateSuppressesRepeatsUntilSignatureChangesOrClear()
        {
            var gate = new DlssLogGate();
            Assert.IsTrue(gate.ShouldLog("scope", "a"));
            Assert.IsFalse(gate.ShouldLog("scope", "a"));
            Assert.IsTrue(gate.ShouldLog("other", "a"));
            Assert.IsTrue(gate.ShouldLog("scope", "b"));
            Assert.IsFalse(gate.ShouldLog("scope", "b"));
            Assert.IsTrue(gate.ShouldLog("scope", "a"));
            Assert.IsTrue(gate.Clear("scope"));
            Assert.IsFalse(gate.Clear("scope"));
            Assert.IsTrue(gate.ShouldLog("scope", "a"));
            gate.ClearAll();
            Assert.IsTrue(gate.ShouldLog("other", "a"));
        }

        [Test]
        public void WarnScopedEmitsSingleTaggedWarningPerEpisode()
        {
            var gate = new DlssLogGate();
            LogAssert.Expect(LogType.Warning, "[Glx.DLSSRR][SR] Frame Debugger is enabled test.");
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(i == 0, gate.WarnScoped(true, "fd", "enabled", "Frame Debugger is enabled test."));

            Assert.IsFalse(gate.WarnScoped(true, "fd", "enabled", "Frame Debugger is enabled test."));

            LogAssert.Expect(LogType.Warning, "[Glx.DLSSRR][RR] Frame Debugger is enabled test.");
            gate.WarnScoped(false, "rr-fd", "enabled", "Frame Debugger is enabled test.");

            gate.Clear("fd");
            LogAssert.Expect(LogType.Warning, "[Glx.DLSSRR][SR] Frame Debugger is enabled test.");
            gate.WarnScoped(true, "fd", "enabled", "Frame Debugger is enabled test.");
        }

        [Test]
        public void DefaultRuntimeServiceLoggerUsesWarningForUnavailableBackend()
        {
            using var service = new DLSSRRRuntimeService();
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[Glx\.DLSSRR\]\[RR\] support "));
            Assert.IsFalse(service.QuerySupport(out _, out _));
        }

        [Test]
        public void HdrpSrRejectionDedupUsesFullDetail()
        {
            const string hdrp = ", Unity.RenderPipelines.HighDefinition.Runtime";
            var pipelineType = System.Type.GetType("UnityEngine.Rendering.HighDefinition.HDRenderPipeline" + hdrp, true);
            var dataType = System.Type.GetType("UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData" + hdrp, true);
            var report = pipelineType.GetMethod("ReportStreamlineSRRejection", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(report);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var rejectionField = dataType.GetField("streamlineSRRejection", flags);
            var detailField = dataType.GetField("streamlineSRRejectionDetail", flags);
            var go = new GameObject("SR log dedup fixture");
            try
            {
                var camera = go.AddComponent<Camera>();
                var data = go.AddComponent(dataType);
                object rejection = System.Enum.Parse(rejectionField.FieldType, "InvalidQuality");
                rejectionField.SetValue(data, rejection);
                string common = new string('x', 120);

                detailField.SetValue(data, common + "A");
                LogAssert.Expect(LogType.Warning, new Regex(@"^\[Glx\.DLSSRR\]\[SR\] Classic fallback for camera 'SR log dedup fixture' \(InvalidQuality\)"));
                report.Invoke(null, new object[] { data, camera });
                report.Invoke(null, new object[] { data, camera });

                detailField.SetValue(data, common + "B");
                LogAssert.Expect(LogType.Warning, new Regex(@"^\[Glx\.DLSSRR\]\[SR\] Classic fallback for camera 'SR log dedup fixture' \(InvalidQuality\)"));
                report.Invoke(null, new object[] { data, camera });
                report.Invoke(null, new object[] { data, camera });
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
