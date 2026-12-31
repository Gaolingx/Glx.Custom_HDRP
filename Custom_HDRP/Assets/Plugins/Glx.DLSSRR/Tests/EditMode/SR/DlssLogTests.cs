using System.Reflection;
using System.Text.RegularExpressions;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;
using UnityEditor;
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
        [Test]
        public void HostDirectoryLoggingPreferenceRoundTrips()
        {
            const string key = "Glx.DLSSRR.LogHostDirectory";
            bool had = PlayerPrefs.HasKey(key);
            int prev = PlayerPrefs.GetInt(key, 0);
            try
            {
                DlssLog.HostDirectoryLogging = true;
                Assert.IsTrue(DlssLog.HostDirectoryLogging);
                DlssLog.HostDirectoryLogging = false;
                Assert.IsFalse(DlssLog.HostDirectoryLogging);
            }
            finally
            {
                if (had) PlayerPrefs.SetInt(key, prev);
                else PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void CloseFrameCooldownDoesNotFreezeWhileEditorPaused()
        {
            bool prevPaused = EditorApplication.isPaused;
            var owner = new SrUnitySessionOwnership();
            try
            {
                var hostScope = (uint)Glx.DLSSRR.Contracts.SrHostScope.AdmittedEditor;
                var request = new SrSessionOpenV1 { deviceGeneration = 8, profileMask = 1, hostScope = hostScope };
                var session = new SrSessionStateV1
                {
                    header = NativeSR.Header<SrSessionStateV1>(), sessionGeneration = 7,
                    deviceGeneration = 8, enabledMask = 1, hostScope = hostScope
                };
                Assert.IsTrue(owner.TryReserve(20));
                Assert.AreEqual(Glx.DLSSRR.Contracts.SrApiResult.Ok, owner.ObserveOpen(in request, Glx.DLSSRR.Contracts.SrApiResult.Ok, in session));
                var close = new SrCloseV1
                {
                    header = NativeSR.Header<SrCloseV1>(), sessionGeneration = 7, deviceGeneration = 8,
                    closeTicket = 13, fenceTarget = 90, fenceObserved = 90, stopStatus = (uint)Glx.DLSSRR.Contracts.SrApiResult.Ok
                };
                Assert.IsTrue(owner.ObserveClose(in close, 22));
                Assert.IsTrue(owner.BlocksRrHost(22));

                EditorApplication.isPaused = true;
                Assert.IsFalse(owner.BlocksRrHost(22));

                EditorApplication.isPaused = false;
                Assert.IsTrue(owner.BlocksRrHost(22));
            }
            finally
            {
                EditorApplication.isPaused = prevPaused;
            }
        }

    }
}
