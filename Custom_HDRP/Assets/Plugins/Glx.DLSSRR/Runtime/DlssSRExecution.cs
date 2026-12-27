using System.Numerics;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    // Optional execution capability of a registered SR backend. Only an admitted host provider
    // implements this; query-only backends keep the Classic route.
    public interface ISrExecutionBackend
    {
        // Runtime validates the frozen frame and capability before calling this method.
        // The outcome must carry the submitted FrameId; inconsistent outcomes are isolated.
        SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame);
    }

    // Optional lease capability of a registered SR backend. The host provider owns lease
    // identity, lifetime and quarantine; query-only backends reject binding.
    public interface ISrResourceLeaseBackend
    {
        bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource, out SrResourceBinding binding);
        bool TryRetireResourceLease(ulong leaseId);
    }

    internal static class SrFrameRules
    {
        const uint k_ReservedFlags = ~0x3Fu;

        internal static SrApiResult Validate(in SrFrameSnapshot frame)
        {
            if (frame.FrameId == 0 || frame.RequestRevision == 0 || frame.ResourceGeneration == 0)
                return SrApiResult.InvalidArgument;
            var settings = frame.Settings;
            if (settings.Revision == 0 || settings.Width == 0 || settings.Height == 0 ||
                (uint)settings.Quality > (uint)SrQuality.DLAA ||
                (uint)settings.Preset > (uint)SrPreset.M ||
                (uint)settings.ExposurePolicy > (uint)SrExposurePolicy.ExternalTexture)
                return SrApiResult.InvalidArgument;
            if (!Required(frame.InputColor) || !Required(frame.OutputColor) ||
                !Required(frame.Depth) || !Required(frame.MotionVectors))
                return SrApiResult.InvalidArgument;
            if (frame.OutputColor.Width != settings.Width || frame.OutputColor.Height != settings.Height ||
                frame.InputColor.Width > frame.OutputColor.Width || frame.InputColor.Height > frame.OutputColor.Height)
                return SrApiResult.InvalidArgument;
            if (frame.Depth.Width != frame.InputColor.Width || frame.Depth.Height != frame.InputColor.Height ||
                frame.MotionVectors.Width != frame.InputColor.Width || frame.MotionVectors.Height != frame.InputColor.Height)
                return SrApiResult.InvalidArgument;
            if (!Optional(frame.Exposure) || !Optional(frame.BiasHint))
                return SrApiResult.InvalidArgument;
            if (frame.Exposure.LeaseId != 0 && (frame.Exposure.Width != 1 || frame.Exposure.Height != 1))
                return SrApiResult.InvalidArgument;
            if (frame.BiasHint.LeaseId != 0 &&
                (frame.BiasHint.Width != frame.InputColor.Width || frame.BiasHint.Height != frame.InputColor.Height))
                return SrApiResult.InvalidArgument;
            // Output must not alias the required inputs, depth or motion vectors.
            if (frame.OutputColor.LeaseId == frame.InputColor.LeaseId ||
                frame.OutputColor.LeaseId == frame.Depth.LeaseId ||
                frame.OutputColor.LeaseId == frame.MotionVectors.LeaseId)
                return SrApiResult.InvalidArgument;
            if (!ValidConstants(frame.Constants) || !Finite(frame.PreExposure) || !Finite(frame.ExposureScale))
                return SrApiResult.InvalidArgument;
            return SrApiResult.Ok;
        }

        internal static bool Consistent(in SrOutcomeSnapshot outcome)
        {
            switch (outcome.Disposition)
            {
                case SrDisposition.SrOutput:
                    return outcome.Active;
                case SrDisposition.SpatialOutput:
                    return outcome.Handoff == SrHandoff.Handed && outcome.Outcome == SrOutcome.SpatialFallback &&
                        outcome.Observation == SrSdkObservation.CorrelatedFailure && outcome.Failure != SrApiResult.Ok;
                case SrDisposition.SuppressConsumption:
                    return true;
                case SrDisposition.None:
                    if (outcome.Handoff == SrHandoff.NotHanded)
                        return (outcome.Outcome == SrOutcome.Rejected || outcome.Outcome == SrOutcome.Pending) &&
                            outcome.Observation == SrSdkObservation.NoCall &&
                            (outcome.Outcome != SrOutcome.Rejected || outcome.Failure != SrApiResult.Ok);
                    // A handed batch may still be pending on CPU; it is never Active without a correlated result.
                    return outcome.Handoff == SrHandoff.Handed && outcome.Outcome == SrOutcome.Pending &&
                        outcome.Observation == SrSdkObservation.NoCall && outcome.Failure == SrApiResult.Ok;
                default:
                    return false;
            }
        }

        static bool Required(in SrResourceBinding binding) =>
            binding.LeaseId != 0 && binding.Width > 0 && binding.Height > 0 &&
            binding.LogicalDxgi != 0 && binding.LogicalDxgi != uint.MaxValue &&
            (ulong)binding.X + binding.Width <= uint.MaxValue &&
            (ulong)binding.Y + binding.Height <= uint.MaxValue;

        static bool Optional(in SrResourceBinding binding) =>
            binding.LeaseId == 0
                ? binding.X == 0 && binding.Y == 0 && binding.Width == 0 && binding.Height == 0 && binding.LogicalDxgi == 0
                : binding.Width > 0 && binding.Height > 0 && binding.LogicalDxgi != 0 && binding.LogicalDxgi != uint.MaxValue &&
                  (ulong)binding.X + binding.Width <= uint.MaxValue && (ulong)binding.Y + binding.Height <= uint.MaxValue;

        static bool ValidConstants(in SrCameraConstants constants)
        {
            if ((constants.Flags & k_ReservedFlags) != 0)
                return false;
            return Finite(constants.CameraViewToClip) && Finite(constants.ClipToCameraView) &&
                Finite(constants.ClipToPrevClip) && Finite(constants.PrevClipToClip) &&
                Finite(constants.JitterOffset) && Finite(constants.MvecScale) && Finite(constants.CameraPinholeOffset) &&
                Finite(constants.CameraPosition) && Finite(constants.CameraUp) &&
                Finite(constants.CameraRight) && Finite(constants.CameraForward) &&
                Finite(constants.Near) && Finite(constants.Far) && Finite(constants.Fov) &&
                Finite(constants.Aspect) && Finite(constants.MotionVectorsInvalidValue);
        }

        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        static bool Finite(in Matrix4x4 m) =>
            Finite(m.M11) && Finite(m.M12) && Finite(m.M13) && Finite(m.M14) &&
            Finite(m.M21) && Finite(m.M22) && Finite(m.M23) && Finite(m.M24) &&
            Finite(m.M31) && Finite(m.M32) && Finite(m.M33) && Finite(m.M34) &&
            Finite(m.M41) && Finite(m.M42) && Finite(m.M43) && Finite(m.M44);

        static bool Finite(in Vector2 v) => Finite(v.X) && Finite(v.Y);

        static bool Finite(in Vector3 v) => Finite(v.X) && Finite(v.Y) && Finite(v.Z);
    }
}
