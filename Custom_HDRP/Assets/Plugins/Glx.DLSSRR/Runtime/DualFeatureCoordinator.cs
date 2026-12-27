using System.Collections.Generic;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    internal enum SrFrameRoute { Classic, SuperResolution, RayReconstruction, RayReconstructionFallback, SuppressConsumption }
    internal enum SrRrCandidate { None, Pinned, PinnedFinalFailure }
    internal enum SrTransitionState { Ready, DrainingSafe, UnknownOrFaulted }

    internal sealed class DualFeatureCoordinator
    {
        sealed class CameraFrame
        {
            public ulong FrameId;
            public SrFrameRoute Route;
            public readonly HashSet<uint> Views = new HashSet<uint>();
        }

        readonly Dictionary<int, CameraFrame> m_Frames = new Dictionary<int, CameraFrame>();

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
