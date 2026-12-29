using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    internal enum SrFrameRoute { Classic, SuperResolution, RayReconstruction, RayReconstructionFallback, SuppressConsumption }
    internal enum SrRrCandidate { None, Pinned, PinnedFinalFailure }
    internal enum SrTransitionState { Ready, DrainingSafe, UnknownOrFaulted }

    internal static class RrHostRetirementFence
    {
        static object s_Owner;
        static bool s_Faulted;
        static bool s_EditorRecoveryActive;
        static int? s_ReleaseFrame;

#if UNITY_EDITOR
        const string EditorSessionReservation = "Glx.DLSSRR.UnitySessionReserved";
        const string EditorResidentNgx = "Glx.DLSSRR.RetiredWithResidentNgx";
        static bool EditorSessionMayBeLive => UnityEditor.SessionState.GetBool(EditorSessionReservation, false);

        internal static bool EditorRecoveryActive => s_EditorRecoveryActive;
        internal static bool HasOrphanedEditorReservation => s_Owner == null && EditorSessionMayBeLive;

        internal static bool BeginEditorRecovery()
        {
            if (s_Owner != null || s_Faulted || s_EditorRecoveryActive)
                return false;
            s_EditorRecoveryActive = true;
            return true;
        }

        internal static void CompleteEditorRecovery(bool verified, bool? editorResidentNgx = null)
        {
            s_EditorRecoveryActive = false;
            if (!verified)
            {
                s_Faulted = true;
                return;
            }
            s_Owner = null;
            s_ReleaseFrame = UnityEngine.Time.frameCount;
            if (editorResidentNgx.HasValue)
                UnityEditor.SessionState.SetBool(EditorResidentNgx, editorResidentNgx.Value);
            UnityEditor.SessionState.EraseBool(EditorSessionReservation);
        }

        internal static void QuarantineEditorSession()
        {
            UnityEditor.SessionState.SetBool(EditorSessionReservation, true);
            s_Faulted = true;
        }

        internal static object ResumeEditorWarmSession() => Claim();
#endif

        internal static object Begin()
        {
#if UNITY_EDITOR
            if (EditorSessionMayBeLive)
                return null;
#endif
            return Claim();
        }

        static object Claim()
        {
            if (s_Owner != null || s_Faulted || NativeSR.BlocksRrHost)
                return null;
#if UNITY_EDITOR
            UnityEditor.SessionState.SetBool(EditorSessionReservation, true);
#endif
            return s_Owner = new object();
        }

        internal static void Complete(object owner, bool verified, bool? editorResidentNgx = null)
        {
            if (owner == null || !ReferenceEquals(owner, s_Owner))
                return;
            if (!verified)
            {
                s_Faulted = true;
                return;
            }
            s_Owner = null;
            s_ReleaseFrame = UnityEngine.Time.frameCount;
#if UNITY_EDITOR
            if (editorResidentNgx.HasValue)
                UnityEditor.SessionState.SetBool(EditorResidentNgx, editorResidentNgx.Value);
            UnityEditor.SessionState.EraseBool(EditorSessionReservation);
#endif
        }

        internal static SrTransitionState State
        {
            get
            {
                if (s_Faulted)
                    return SrTransitionState.UnknownOrFaulted;
#if UNITY_EDITOR
                if (s_EditorRecoveryActive)
                    return SrTransitionState.DrainingSafe;
                if (s_Owner == null && EditorSessionMayBeLive)
                    return SrTransitionState.UnknownOrFaulted;
                if (UnityEditor.SessionState.GetBool(EditorResidentNgx, false))
                    return SrTransitionState.DrainingSafe;
#endif
                return s_Owner != null || s_ReleaseFrame == UnityEngine.Time.frameCount
                    ? SrTransitionState.DrainingSafe : SrTransitionState.Ready;
            }
        }
    }

    internal sealed class DualFeatureCoordinator
    {
        sealed class CameraFrame
        {
            public ulong FrameId;
            public SrFrameRoute Route;
            public readonly HashSet<uint> Views = new HashSet<uint>();
        }

        readonly Dictionary<int, CameraFrame> m_Frames = new Dictionary<int, CameraFrame>();
        readonly List<DlssSRHostSubmission> m_SrHosts = new List<DlssSRHostSubmission>();
        static readonly TimeSpan s_RetirementTimeout = TimeSpan.FromSeconds(10);
        bool m_DrainingSr, m_SrFaulted;
        int? m_ReleaseObservedFrame;

        internal void TrackSrHost(DlssSRHostSubmission host)
        {
            if (!m_SrHosts.Contains(host))
                m_SrHosts.Add(host);
        }

        internal bool CanBorrowSrHost(int unityFrame) => !m_DrainingSr && !m_SrFaulted && m_ReleaseObservedFrame != unityFrame;

        internal SrTransitionState PollBeforeRrPin(bool rrRequested, int unityFrame)
        {
            if (m_SrFaulted || m_SrHosts.Exists(host => host.Quarantined))
            {
                m_SrFaulted = true;
                return SrTransitionState.UnknownOrFaulted;
            }
            if (!m_DrainingSr && (!rrRequested || m_SrHosts.Count == 0))
                return m_ReleaseObservedFrame == unityFrame ? SrTransitionState.DrainingSafe : SrTransitionState.Ready;

            m_DrainingSr = true;
            for (int i = m_SrHosts.Count - 1; i >= 0; --i)
            {
                var result = m_SrHosts[i].PollRetirement(s_RetirementTimeout);
                if (result == SrApiResult.Ok)
                    m_SrHosts.RemoveAt(i);
                else if (result != SrApiResult.Pending)
                {
                    m_SrFaulted = true;
                    return SrTransitionState.UnknownOrFaulted;
                }
            }
            if (m_SrHosts.Count == 0)
            {
                m_DrainingSr = false;
                m_ReleaseObservedFrame = unityFrame;
            }
            return SrTransitionState.DrainingSafe;
        }

        internal bool TryDecide(int cameraId, ulong frameId, in SrRequestSnapshot request, bool srQualified,
            SrRrCandidate rrCandidate, SrTransitionState transition, out SrFrameRoute route)
        {
            route = SrFrameRoute.Classic;
            if (frameId == 0)
                return false;
            if (!m_Frames.TryGetValue(cameraId, out var frame))
            {
                frame = new CameraFrame();
                m_Frames.Add(cameraId, frame);
            }
            if (frameId < frame.FrameId)
                return false;
            if (frameId > frame.FrameId)
            {
                frame.FrameId = frameId;
                frame.Route = Decide(in request, srQualified, rrCandidate, transition);
                frame.Views.Clear();
            }
            route = frame.Route;
            return true;
        }

        internal bool TryReserveView(int cameraId, ulong frameId, uint viewId, SrFrameRoute route) =>
            (route == SrFrameRoute.SuperResolution || route == SrFrameRoute.RayReconstruction) &&
            m_Frames.TryGetValue(cameraId, out var frame) && frame.FrameId == frameId && frame.Route == route && frame.Views.Add(viewId);

        internal bool HasReservedView(int cameraId, ulong frameId, uint viewId, SrFrameRoute route) =>
            m_Frames.TryGetValue(cameraId, out var frame) && frame.FrameId == frameId &&
            frame.Route == route && frame.Views.Contains(viewId);

        internal void RetireCamera(int cameraId) => m_Frames.Remove(cameraId);

        static SrFrameRoute Decide(in SrRequestSnapshot request, bool srQualified, SrRrCandidate rrCandidate, SrTransitionState transition)
        {
            if (rrCandidate == SrRrCandidate.PinnedFinalFailure)
                return SrFrameRoute.RayReconstructionFallback;
            if (rrCandidate == SrRrCandidate.Pinned)
                return transition == SrTransitionState.Ready ? SrFrameRoute.RayReconstruction : SrFrameRoute.SuppressConsumption;
            if (transition == SrTransitionState.UnknownOrFaulted)
                return SrFrameRoute.SuppressConsumption;
            if (transition != SrTransitionState.Ready)
                return SrFrameRoute.Classic;
            return request.Enabled && request.AssetAllowed && request.CameraAllowed && srQualified
                ? SrFrameRoute.SuperResolution : SrFrameRoute.Classic;
        }
    }
}
