using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;

namespace Glx.DLSSRR.Tests.EditMode
{
    public sealed class RrRetirementRecoveryTests
    {
        const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const string ReservationKey = "Glx.DLSSRR.UnitySessionReserved";
        const string ResidentNgxKey = "Glx.DLSSRR.RetiredWithResidentNgx";
        const string RrUnverifiedKey = "Glx.DLSSRR.RrRetirementUnverified";
        const string SrQuarantineKey = "Glx.DLSSRR.SrRetirementUnverified";
        const string NativeQuarantineKey = "Glx.DLSSRR.NativeSessionQuarantined";

        static readonly string[] Keys =
            { ReservationKey, ResidentNgxKey, RrUnverifiedKey, SrQuarantineKey, NativeQuarantineKey };

        readonly Dictionary<string, bool> m_SavedKeys = new Dictionary<string, bool>();
        object m_SavedOwner;
        bool m_SavedFaulted, m_SavedRecoveryActive;
        int? m_SavedReleaseFrame;

        static object Field(string name) => typeof(RrHostRetirementFence).GetField(name, AnyStatic).GetValue(null);
        static void SetField(string name, object value) => typeof(RrHostRetirementFence).GetField(name, AnyStatic).SetValue(null, value);

        static SrTransitionState SrHandoffState()
        {
            var host = Type.GetType("Glx.DLSSRR.Editor.DlssSREditorHost, Assembly-CSharp-Editor-firstpass", true);
            return (SrTransitionState)host.GetProperty("RrHandoffState", AnyStatic).GetValue(null);
        }

        static void ResetToCleanReady()
        {
            SetField("s_Owner", null);
            SetField("s_Faulted", false);
            SetField("s_EditorRecoveryActive", false);
            SetField("s_ReleaseFrame", null);
            foreach (var key in Keys) UnityEditor.SessionState.EraseBool(key);
        }

        [SetUp]
        public void SetUp()
        {
            m_SavedOwner = Field("s_Owner");
            m_SavedFaulted = (bool)Field("s_Faulted");
            m_SavedRecoveryActive = (bool)Field("s_EditorRecoveryActive");
            m_SavedReleaseFrame = (int?)Field("s_ReleaseFrame");
            foreach (var key in Keys) m_SavedKeys[key] = UnityEditor.SessionState.GetBool(key, false);
            ResetToCleanReady();
        }

        [TearDown]
        public void TearDown()
        {
            SetField("s_Owner", m_SavedOwner);
            SetField("s_Faulted", m_SavedFaulted);
            SetField("s_EditorRecoveryActive", m_SavedRecoveryActive);
            SetField("s_ReleaseFrame", m_SavedReleaseFrame);
            foreach (var key in Keys) UnityEditor.SessionState.SetBool(key, m_SavedKeys[key]);
        }

        [Test]
        public void ResidentNgxRetirementStaysDrainingSafeForSrButAllowsRrRestart()
        {
            var owner = RrHostRetirementFence.Begin();
            Assert.IsNotNull(owner);
            RrHostRetirementFence.Complete(owner, true, true);

            Assert.IsFalse(UnityEditor.SessionState.GetBool(ReservationKey, false));
            Assert.IsTrue(UnityEditor.SessionState.GetBool(ResidentNgxKey, true));
            SetField("s_ReleaseFrame", null);
            Assert.AreEqual(SrTransitionState.DrainingSafe, RrHostRetirementFence.State);
            Assert.AreNotEqual(SrTransitionState.UnknownOrFaulted, SrHandoffState());
            Assert.IsFalse(RrHostRetirementFence.HasOrphanedEditorReservation);

            var next = RrHostRetirementFence.Begin();
            Assert.IsNotNull(next, "Resident NGX DrainingSafe must not block an RR restart.");
            RrHostRetirementFence.Complete(next, true, false);
            Assert.IsFalse(UnityEditor.SessionState.GetBool(ResidentNgxKey, false));
            SetField("s_ReleaseFrame", null);
            Assert.AreEqual(SrTransitionState.Ready, RrHostRetirementFence.State);
        }

        [Test]
        public void RrAndSrUnverifiedKeysDoNotCrossContaminate()
        {
            Assert.AreEqual(SrTransitionState.Ready, RrHostRetirementFence.State);
            Assert.AreEqual(SrTransitionState.Ready, SrHandoffState());

            UnityEditor.SessionState.SetBool(RrUnverifiedKey, true);
            Assert.AreEqual(SrTransitionState.Ready, SrHandoffState());
            UnityEditor.SessionState.EraseBool(RrUnverifiedKey);

            UnityEditor.SessionState.SetBool(SrQuarantineKey, true);
            Assert.AreEqual(SrTransitionState.UnknownOrFaulted, SrHandoffState());
            Assert.AreEqual(SrTransitionState.Ready, RrHostRetirementFence.State);
        }

        [Test]
        public void OrphanReservationIsFailClosedUntilRecoveryAndSurvivesFailedCompletion()
        {
            UnityEditor.SessionState.SetBool(ReservationKey, true);
            Assert.IsTrue(RrHostRetirementFence.HasOrphanedEditorReservation);
            Assert.AreEqual(SrTransitionState.UnknownOrFaulted, RrHostRetirementFence.State);
            Assert.IsNull(RrHostRetirementFence.Begin());

            Assert.IsTrue(RrHostRetirementFence.BeginEditorRecovery());
            Assert.IsFalse(RrHostRetirementFence.BeginEditorRecovery());
            Assert.IsTrue(RrHostRetirementFence.EditorRecoveryActive);
            Assert.AreEqual(SrTransitionState.DrainingSafe, RrHostRetirementFence.State);

            RrHostRetirementFence.CompleteEditorRecovery(false);
            Assert.IsFalse(RrHostRetirementFence.EditorRecoveryActive);
            Assert.AreEqual(SrTransitionState.UnknownOrFaulted, RrHostRetirementFence.State);
            Assert.IsTrue(UnityEditor.SessionState.GetBool(ReservationKey, false), "Unverified recovery must keep the reservation.");
            Assert.IsNull(RrHostRetirementFence.Begin());
        }

        [Test]
        public void VerifiedEditorRecoveryClearsReservationAndTracksResidentNgx()
        {
            UnityEditor.SessionState.SetBool(ReservationKey, true);
            Assert.IsTrue(RrHostRetirementFence.BeginEditorRecovery());
            RrHostRetirementFence.CompleteEditorRecovery(true, true);
            Assert.IsFalse(UnityEditor.SessionState.GetBool(ReservationKey, false));
            Assert.IsTrue(UnityEditor.SessionState.GetBool(ResidentNgxKey, false));
            SetField("s_ReleaseFrame", null);
            Assert.AreEqual(SrTransitionState.DrainingSafe, RrHostRetirementFence.State);

            UnityEditor.SessionState.SetBool(ReservationKey, true);
            Assert.IsTrue(RrHostRetirementFence.BeginEditorRecovery());
            RrHostRetirementFence.CompleteEditorRecovery(true, null);
            Assert.IsTrue(UnityEditor.SessionState.GetBool(ResidentNgxKey, false), "Omitting residentNgx preserves the prior flag.");
            Assert.IsFalse(UnityEditor.SessionState.GetBool(ReservationKey, false));
        }

        [Test]
        public void NativeRetirementSnapshotExportMatchesManagedAbi()
        {
            int size = Marshal.SizeOf(typeof(NativeRREditorHost.RetirementSnapshot));
            var snapshot = new NativeRREditorHost.RetirementSnapshot { structSize = (ulong)size };
            Assert.AreEqual(RRResult.Ok, NativeRREditorHost.glx_rr_editor_host_retirement_snapshot_v1(ref snapshot));
            Assert.AreEqual((ulong)size, snapshot.structSize);
            Assert.GreaterOrEqual(snapshot.issueKind, 0);
            Assert.LessOrEqual(snapshot.issueKind, 6);

            var wrongSize = new NativeRREditorHost.RetirementSnapshot { structSize = (ulong)(size - 8) };
            Assert.AreEqual(RRResult.InvalidArg, NativeRREditorHost.glx_rr_editor_host_retirement_snapshot_v1(ref wrongSize));
        }
    }
}
