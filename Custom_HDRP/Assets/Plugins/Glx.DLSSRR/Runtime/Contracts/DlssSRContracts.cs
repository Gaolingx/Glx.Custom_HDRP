using System;
using System.Numerics;

namespace Glx.DLSSRR.Contracts
{
    public enum SrApiResult : uint { Ok, Unavailable, NotInitialized, Unsupported, InvalidArgument, StaleIdentity, Busy, Pending, DeviceLost, SdkError, InvalidState, Internal }
    public enum SrQuality : uint { Performance, Balanced, Quality, UltraPerformance, DLAA }
    public enum SrPreset : uint { Default, J, K, L, M }
    public enum SrExposurePolicy : uint { SdkAuto, ExternalTexture }
    public enum SrResourceSlot : uint { InputColor = 1, OutputColor = 2, Depth = 3, MotionVectors = 4, Exposure = 5, BiasHint = 6 }
    public enum SrResourceLifecycle : uint { OnlyNow, UntilEvaluate, UntilPresent }
    public enum SrHostScope : uint { Synthetic = 1, IsolatedHDRP, AdmittedEditor, AdmittedPlayer }
    public enum SrAvailability : uint { Unknown, Available, Unsupported, Unavailable }
    public enum SrHandoff : uint { NotHanded, Handed, Unknown }
    public enum SrOutcome : uint { Pending, Evaluated, SpatialFallback, Rejected, Faulted }
    public enum SrDisposition : uint { None, SrOutput, SpatialOutput, SuppressConsumption }
    public enum SrSdkObservation : uint { NoCall, OuterResultOnly, CorrelatedSuccess, CorrelatedFailure }

    public readonly struct SrSettings
    {
        public readonly SrQuality Quality;
        public readonly SrPreset Preset;
        public readonly SrExposurePolicy ExposurePolicy;
        public readonly bool UseOptimalSettings, ColorHdr, AlphaUpscaling;
        public readonly uint Width, Height;
        public readonly ulong Revision;

        public SrSettings(SrQuality quality, SrPreset preset, SrExposurePolicy exposurePolicy, bool useOptimalSettings,
            bool colorHdr, bool alphaUpscaling, uint width, uint height, ulong revision)
        {
            Quality = quality;
            Preset = preset;
            ExposurePolicy = exposurePolicy;
            UseOptimalSettings = useOptimalSettings;
            ColorHdr = colorHdr;
            AlphaUpscaling = alphaUpscaling;
            Width = width;
            Height = height;
            Revision = revision;
        }
    }

    public readonly struct SrRequestSnapshot
    {
        public readonly bool Enabled, AssetAllowed, CameraAllowed;
        public readonly ulong RequestRevision;
        public readonly SrSettings Settings;

        public SrRequestSnapshot(bool enabled, bool assetAllowed, bool cameraAllowed, ulong requestRevision, SrSettings settings)
        {
            Enabled = enabled;
            AssetAllowed = assetAllowed;
            CameraAllowed = cameraAllowed;
            RequestRevision = requestRevision;
            Settings = settings;
        }
    }

    public readonly struct SrCapabilitySnapshot
    {
        public readonly bool BackendRegistered;
        public readonly SrAvailability Availability;
        public readonly SrHostScope Scope;
        public readonly ulong SessionGeneration, DeviceGeneration;
        public readonly uint FeatureMajor, FeatureMinor, FeaturePatch;
        public readonly SrApiResult Reason;

        public SrCapabilitySnapshot(bool backendRegistered, SrAvailability availability, SrHostScope scope,
            ulong sessionGeneration, ulong deviceGeneration, uint featureMajor, uint featureMinor, uint featurePatch, SrApiResult reason)
        {
            BackendRegistered = backendRegistered;
            Availability = availability;
            Scope = scope;
            SessionGeneration = sessionGeneration;
            DeviceGeneration = deviceGeneration;
            FeatureMajor = featureMajor;
            FeatureMinor = featureMinor;
            FeaturePatch = featurePatch;
            Reason = reason;
        }
    }

    public readonly struct SrOptimalSize
    {
        public readonly uint Width, Height, MinWidth, MinHeight, MaxWidth, MaxHeight;
        public readonly ulong OptionsRevision;
        public readonly SrApiResult Reason;

        public SrOptimalSize(uint width, uint height, uint minWidth, uint minHeight, uint maxWidth, uint maxHeight,
            ulong optionsRevision, SrApiResult reason)
        {
            Width = width;
            Height = height;
            MinWidth = minWidth;
            MinHeight = minHeight;
            MaxWidth = maxWidth;
            MaxHeight = maxHeight;
            OptionsRevision = optionsRevision;
            Reason = reason;
        }
    }

    public readonly struct SrCameraConstants
    {
        public readonly Matrix4x4 CameraViewToClip, ClipToCameraView, ClipToPrevClip, PrevClipToClip;
        public readonly Vector2 JitterOffset, MvecScale, CameraPinholeOffset;
        public readonly Vector3 CameraPosition, CameraUp, CameraRight, CameraForward;
        public readonly float Near, Far, Fov, Aspect, MotionVectorsInvalidValue;
        public readonly uint Flags;

        public SrCameraConstants(Matrix4x4 cameraViewToClip, Matrix4x4 clipToCameraView, Matrix4x4 clipToPrevClip,
            Matrix4x4 prevClipToClip, Vector2 jitterOffset, Vector2 mvecScale, Vector2 cameraPinholeOffset,
            Vector3 cameraPosition, Vector3 cameraUp, Vector3 cameraRight, Vector3 cameraForward,
            float near, float far, float fov, float aspect, float motionVectorsInvalidValue, uint flags)
        {
            CameraViewToClip = cameraViewToClip;
            ClipToCameraView = clipToCameraView;
            ClipToPrevClip = clipToPrevClip;
            PrevClipToClip = prevClipToClip;
            JitterOffset = jitterOffset;
            MvecScale = mvecScale;
            CameraPinholeOffset = cameraPinholeOffset;
            CameraPosition = cameraPosition;
            CameraUp = cameraUp;
            CameraRight = cameraRight;
            CameraForward = cameraForward;
            Near = near;
            Far = far;
            Fov = fov;
            Aspect = aspect;
            MotionVectorsInvalidValue = motionVectorsInvalidValue;
            Flags = flags;
        }
    }

    public readonly struct SrResourceBinding
    {
        public readonly ulong LeaseId;
        public readonly uint X, Y, Width, Height, LogicalDxgi;

        public SrResourceBinding(ulong leaseId, uint x, uint y, uint width, uint height, uint logicalDxgi)
        {
            LeaseId = leaseId;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            LogicalDxgi = logicalDxgi;
        }
    }

    public readonly struct SrLeaseRequest
    {
        public readonly ulong FrameId, ResourceGeneration;
        public readonly uint ViewId;
        public readonly SrResourceSlot Slot;

        public SrLeaseRequest(ulong frameId, uint viewId, ulong resourceGeneration, SrResourceSlot slot)
        {
            FrameId = frameId;
            ViewId = viewId;
            ResourceGeneration = resourceGeneration;
            Slot = slot;
        }
    }

    // Resolved HDRP resource facts handed to the host lease owner at the execution callback.
    public readonly struct SrResolvedResource
    {
        public readonly IntPtr NativeResource;
        public readonly ulong ResourceGeneration;
        public readonly uint AllocationWidth, AllocationHeight, X, Y, Width, Height;
        public readonly uint LogicalDxgi, BackingDxgi, Subresource, EntryState;
        public readonly SrResourceLifecycle Lifecycle;

        public SrResolvedResource(IntPtr nativeResource, ulong resourceGeneration, uint allocationWidth, uint allocationHeight,
            uint x, uint y, uint width, uint height, uint logicalDxgi, uint backingDxgi, uint subresource,
            uint entryState, SrResourceLifecycle lifecycle)
        {
            NativeResource = nativeResource;
            ResourceGeneration = resourceGeneration;
            AllocationWidth = allocationWidth;
            AllocationHeight = allocationHeight;
            X = x;
            Y = y;
            Width = width;
            Height = height;
            LogicalDxgi = logicalDxgi;
            BackingDxgi = backingDxgi;
            Subresource = subresource;
            EntryState = entryState;
            Lifecycle = lifecycle;
        }
    }

    public readonly struct SrFrameSnapshot
    {
        public readonly int CameraId;
        public readonly uint ViewId, SdkFrameIndex;
        public readonly ulong FrameId, ResourceGeneration, RequestRevision;
        public readonly SrSettings Settings;
        public readonly SrCameraConstants Constants;
        public readonly float PreExposure, ExposureScale;
        public readonly SrResourceBinding InputColor, OutputColor, Depth, MotionVectors, Exposure, BiasHint;

        public SrFrameSnapshot(int cameraId, uint viewId, ulong frameId, uint sdkFrameIndex, ulong resourceGeneration,
            ulong requestRevision, SrSettings settings, SrCameraConstants constants, float preExposure, float exposureScale,
            SrResourceBinding inputColor, SrResourceBinding outputColor, SrResourceBinding depth, SrResourceBinding motionVectors,
            SrResourceBinding exposure, SrResourceBinding biasHint)
        {
            CameraId = cameraId;
            ViewId = viewId;
            FrameId = frameId;
            SdkFrameIndex = sdkFrameIndex;
            ResourceGeneration = resourceGeneration;
            RequestRevision = requestRevision;
            Settings = settings;
            Constants = constants;
            PreExposure = preExposure;
            ExposureScale = exposureScale;
            InputColor = inputColor;
            OutputColor = outputColor;
            Depth = depth;
            MotionVectors = motionVectors;
            Exposure = exposure;
            BiasHint = biasHint;
        }
    }

    public readonly struct SrOutcomeSnapshot
    {
        public readonly bool Requested, Active;
        public readonly ulong FrameId, BatchId;
        public readonly SrHandoff Handoff;
        public readonly SrOutcome Outcome;
        public readonly SrDisposition Disposition;
        public readonly SrSdkObservation Observation;
        public readonly SrApiResult Failure;
        public readonly int SdkResult;

        public SrOutcomeSnapshot(bool requested, ulong frameId, ulong batchId, SrHandoff handoff, SrOutcome outcome,
            SrDisposition disposition, SrSdkObservation observation, SrApiResult failure, int sdkResult)
        {
            Requested = requested;
            Active = handoff == SrHandoff.Handed && outcome == SrOutcome.Evaluated && disposition == SrDisposition.SrOutput &&
                observation == SrSdkObservation.CorrelatedSuccess && failure == SrApiResult.Ok;
            FrameId = frameId;
            BatchId = batchId;
            Handoff = handoff;
            Outcome = outcome;
            Disposition = disposition;
            Observation = observation;
            Failure = failure;
            SdkResult = sdkResult;
        }
    }

    public interface ISrRuntimeService
    {
        SrCapabilitySnapshot Capability { get; }
        SrOptimalSize GetOptimalSettings(in SrRequestSnapshot request);
        // Last outcome published by Runtime; rejected, faulted or pending submissions are never active.
        SrOutcomeSnapshot LastOutcome { get; }
        // Execution facade: HDRP hands over a frozen frame snapshot; the host owns handoff and tickets.
        SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame);
        // Host-owned resource leases: bind resolved HDRP resources before freezing a frame snapshot.
        bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource, out SrResourceBinding binding);
        bool TryRetireResourceLease(ulong leaseId);
    }

    public static class DlssSRServiceRegistry
    {
        public static ISrRuntimeService Service { get; private set; }

        internal static bool Register(ISrRuntimeService service)
        {
            if (Service != null)
                return false;
            Service = service;
            return true;
        }

        internal static void Unregister(ISrRuntimeService service)
        {
            if (ReferenceEquals(Service, service))
                Service = null;
        }
    }
}
