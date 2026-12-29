using System;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Glx.DLSSRR.Runtime")]

namespace Glx.DLSSRR.Contracts
{
    public enum DlssRRRequestedMode
    {
        Off,
        SuperResolution,
        RayReconstruction
    }

    public enum DlssRRActiveMode
    {
        Off,
        SuperResolution,
        RayReconstruction
    }

    public enum DlssRRAvailability
    {
        Ready,
        Initializing,
        WaitingForResources,
        Unsupported,
        Faulted
    }

    public enum DlssRRExecutionOutcome
    {
        NotSubmitted,
        Queued,
        Success,
        SpatialFallback,
        QueueFailed
    }

    public enum DlssRRQualityMode
    {
        Quality = 1,
        Balanced = 2,
        Performance = 3,
        UltraPerformance = 4,
        DLAA = 5
    }

    public enum DlssRRPreset
    {
        Default,
        D,
        E,
        F
    }

    public enum DlssRRResourceSemantic
    {
        InputColor = 1,
        OutputColor = 2,
        Depth = 3,
        MotionVectors = 4,
        Albedo = 5,
        SpecularAlbedo = 6,
        NormalRoughness = 7,
        SpecularHitDistance = 8,
        ColorBeforeTransparency = 9,
        SubsurfaceScattering = 10,
        FallbackColor = 11
    }

    public enum DlssRRResourceLifetime
    {
        OnlyValidNow,
        ValidUntilEvaluate,
        ValidUntilPresent
    }

    public enum DlssRRViewportCommand
    {
        Create,
        Allocate,
        Update,
        Release
    }

    [Flags]
    public enum DlssRRRenderableClass : ulong
    {
        DeferredLit = 1UL << 0,
        StackLit = 1UL << 1,
        ForwardLit = 1UL << 2,
        Unlit = 1UL << 3,
        AlphaTest = 1UL << 4,
        Transparent = 1UL << 5,
        Particle = 1UL << 6,
        Sss = 1UL << 7,
        RtSss = 1UL << 8,
        Decal = 1UL << 9,
        Custom = 1UL << 10
    }

    public enum DlssRRTransparencyPolicy
    {
        Unsupported,
        ColorBeforeTransparency
    }

    public readonly struct DlssRRContentProfileSnapshot
    {
        public readonly ulong ProfileId;
        public readonly uint Version;
        public readonly uint ProducerVersion;
        public readonly DlssRRRenderableClass SupportedClasses;
        public readonly DlssRRTransparencyPolicy TransparencyPolicy;
        public readonly bool SssGuideExpected;
        public readonly bool RtSssGuideExpected;
        public readonly bool SpecularHitDistanceExpected;
        public readonly bool StackLitGuideCertified;

        public DlssRRContentProfileSnapshot(ulong profileId, uint version, uint producerVersion, DlssRRRenderableClass supportedClasses, DlssRRTransparencyPolicy transparencyPolicy, bool sssGuideExpected, bool rtSssGuideExpected, bool specularHitDistanceExpected, bool stackLitGuideCertified = false)
        {
            ProfileId = profileId;
            Version = version;
            ProducerVersion = producerVersion;
            SupportedClasses = supportedClasses;
            TransparencyPolicy = transparencyPolicy;
            SssGuideExpected = sssGuideExpected;
            RtSssGuideExpected = rtSssGuideExpected;
            SpecularHitDistanceExpected = specularHitDistanceExpected;
            StackLitGuideCertified = stackLitGuideCertified;
        }
    }

    public readonly struct DlssRRGuideCoverageReport
    {
        public readonly ulong ProfileId;
        public readonly uint ProfileVersion;
        public readonly uint FrameIndex;
        public readonly ulong VisibleClasses;
        public readonly ulong UnsupportedClasses;
        public readonly uint UnknownRendererCount;
        public readonly uint UnsupportedMaterialCount;
        public readonly uint RequiredProducerMask;
        public readonly uint ReadyProducerMask;
        public readonly int FailureCode;
        public readonly string FailureReason;

        public DlssRRGuideCoverageReport(ulong profileId, uint profileVersion, uint frameIndex, ulong visibleClasses, ulong unsupportedClasses, uint unknownRendererCount, uint unsupportedMaterialCount, uint requiredProducerMask, uint readyProducerMask, int failureCode, string failureReason)
        {
            ProfileId = profileId;
            ProfileVersion = profileVersion;
            FrameIndex = frameIndex;
            VisibleClasses = visibleClasses;
            UnsupportedClasses = unsupportedClasses;
            UnknownRendererCount = unknownRendererCount;
            UnsupportedMaterialCount = unsupportedMaterialCount;
            RequiredProducerMask = requiredProducerMask;
            ReadyProducerMask = readyProducerMask;
            FailureCode = failureCode;
            FailureReason = failureReason;
        }
    }

    public readonly struct DlssRRResourceDesc
    {
        public readonly IntPtr NativeResource;
        public readonly ulong ResourceGeneration;
        public readonly uint Width;
        public readonly uint Height;
        public readonly uint DxgiFormat;
        public readonly DlssRRResourceSemantic Semantic;
        public readonly int ResourceState;
        public readonly DlssRRResourceLifetime Lifetime;
        public readonly bool Optional;

        public DlssRRResourceDesc(IntPtr nativeResource, ulong resourceGeneration, uint width, uint height, uint dxgiFormat, DlssRRResourceSemantic semantic, int resourceState, DlssRRResourceLifetime lifetime, bool optional)
        {
            NativeResource = nativeResource;
            ResourceGeneration = resourceGeneration;
            Width = width;
            Height = height;
            DxgiFormat = dxgiFormat;
            Semantic = semantic;
            ResourceState = resourceState;
            Lifetime = lifetime;
            Optional = optional;
        }
    }

    public readonly struct DlssRRConstants
    {
        public readonly float[] CameraViewToClip;
        public readonly float[] ClipToCameraView;
        public readonly float[] PrevClipToClip;
        public readonly float[] ClipToPrevClip;
        public readonly float[] CameraViewToClipPrev;
        public readonly float JitterOffsetX;
        public readonly float JitterOffsetY;
        public readonly float MvecScaleX;
        public readonly float MvecScaleY;
        public readonly float[] CameraPos;
        public readonly float[] CameraUp;
        public readonly float[] CameraRight;
        public readonly float[] CameraForward;
        public readonly float CameraNear;
        public readonly float CameraFar;
        public readonly float CameraFov;
        public readonly float AspectRatio;
        public readonly bool DepthInverted;
        public readonly bool MotionVectorsJittered;
        public readonly bool Reset;

        public DlssRRConstants(float[] cameraViewToClip, float[] clipToCameraView, float[] prevClipToClip, float[] clipToPrevClip, float[] cameraViewToClipPrev, float jitterOffsetX, float jitterOffsetY, float mvecScaleX, float mvecScaleY, float[] cameraPos, float[] cameraUp, float[] cameraRight, float[] cameraForward, float cameraNear, float cameraFar, float cameraFov, float aspectRatio, bool depthInverted, bool motionVectorsJittered, bool reset)
        {
            CameraViewToClip = cameraViewToClip;
            ClipToCameraView = clipToCameraView;
            PrevClipToClip = prevClipToClip;
            ClipToPrevClip = clipToPrevClip;
            CameraViewToClipPrev = cameraViewToClipPrev;
            JitterOffsetX = jitterOffsetX;
            JitterOffsetY = jitterOffsetY;
            MvecScaleX = mvecScaleX;
            MvecScaleY = mvecScaleY;
            CameraPos = cameraPos;
            CameraUp = cameraUp;
            CameraRight = cameraRight;
            CameraForward = cameraForward;
            CameraNear = cameraNear;
            CameraFar = cameraFar;
            CameraFov = cameraFov;
            AspectRatio = aspectRatio;
            DepthInverted = depthInverted;
            MotionVectorsJittered = motionVectorsJittered;
            Reset = reset;
        }
    }

    public readonly struct DlssRRViewportDesc
    {
        public readonly uint ViewportId;
        public readonly uint InputWidth;
        public readonly uint InputHeight;
        public readonly uint OutputWidth;
        public readonly uint OutputHeight;
        public readonly DlssRRQualityMode QualityMode;
        public readonly DlssRRPreset Preset;
        public readonly bool PackedNormalRoughness;
        public readonly bool ColorBuffersHdr;
        public readonly bool AlphaUpscaling;
        public readonly float[] WorldToCameraView;
        public readonly float[] CameraViewToWorld;

        public DlssRRViewportDesc(uint viewportId, uint inputWidth, uint inputHeight, uint outputWidth, uint outputHeight, DlssRRQualityMode qualityMode, DlssRRPreset preset, bool packedNormalRoughness, bool colorBuffersHdr, bool alphaUpscaling, float[] worldToCameraView, float[] cameraViewToWorld)
        {
            ViewportId = viewportId;
            InputWidth = inputWidth;
            InputHeight = inputHeight;
            OutputWidth = outputWidth;
            OutputHeight = outputHeight;
            QualityMode = qualityMode;
            Preset = preset;
            PackedNormalRoughness = packedNormalRoughness;
            ColorBuffersHdr = colorBuffersHdr;
            AlphaUpscaling = alphaUpscaling;
            WorldToCameraView = worldToCameraView;
            CameraViewToWorld = cameraViewToWorld;
        }
    }

    public readonly struct DlssRRFrameSubmission
    {
        public readonly uint ViewportId;
        public readonly uint FrameIndex;
        public readonly float PreExposure;
        public readonly float ExposureScale;
        public readonly DlssRRConstants Constants;
        public readonly DlssRRResourceDesc[] Resources;
        public readonly DlssRRResourceDesc FallbackColor;
        public readonly DlssRRResourceDesc RrOutput;

        public DlssRRFrameSubmission(uint viewportId, uint frameIndex, float preExposure, float exposureScale, DlssRRConstants constants, DlssRRResourceDesc[] resources, DlssRRResourceDesc fallbackColor, DlssRRResourceDesc rrOutput)
        {
            ViewportId = viewportId;
            FrameIndex = frameIndex;
            PreExposure = preExposure;
            ExposureScale = exposureScale;
            Constants = constants;
            Resources = resources;
            FallbackColor = fallbackColor;
            RrOutput = rrOutput;
        }

        internal bool MatchesResourceTopology(uint inputWidth, uint inputHeight, uint outputWidth, uint outputHeight)
        {
            ulong generation = RrOutput.ResourceGeneration;
            uint hdr = RrOutput.DxgiFormat;
            if (Resources == null || (Resources.Length != 8 && Resources.Length != 9) || generation == 0 ||
                inputWidth == 0 || inputHeight == 0 || inputWidth > outputWidth || inputHeight > outputHeight ||
                (hdr != 10 && hdr != 26) || RrOutput.Semantic != DlssRRResourceSemantic.OutputColor ||
                FallbackColor.Semantic != DlssRRResourceSemantic.FallbackColor || RrOutput.NativeResource == FallbackColor.NativeResource ||
                !Matches(RrOutput, outputWidth, outputHeight, hdr) || !Matches(FallbackColor, outputWidth, outputHeight, hdr))
                return false;

            var last = Resources.Length == 9 ? DlssRRResourceSemantic.SubsurfaceScattering : DlssRRResourceSemantic.ColorBeforeTransparency;
            int seen = 0;
            for (int i = 0; i < Resources.Length; i++)
            {
                var resource = Resources[i];
                var slot = resource.Semantic;
                if (slot < DlssRRResourceSemantic.InputColor || slot > last || slot == DlssRRResourceSemantic.OutputColor ||
                    resource.NativeResource == RrOutput.NativeResource || resource.NativeResource == FallbackColor.NativeResource)
                    return false;
                int bit = 1 << (int)slot;
                if ((seen & bit) != 0) return false;
                seen |= bit;
                for (int j = 0; j < i; j++)
                    if (resource.NativeResource == Resources[j].NativeResource) return false;
                uint format = slot switch
                {
                    DlssRRResourceSemantic.InputColor or DlssRRResourceSemantic.ColorBeforeTransparency => hdr,
                    DlssRRResourceSemantic.Depth => 40u,
                    DlssRRResourceSemantic.MotionVectors => 34u,
                    DlssRRResourceSemantic.SpecularHitDistance => 41u,
                    DlssRRResourceSemantic.SubsurfaceScattering => 54u,
                    _ => 10u
                };
                if (!Matches(resource, inputWidth, inputHeight, format)) return false;
            }
            return true;

            bool Matches(in DlssRRResourceDesc resource, uint width, uint height, uint format) =>
                resource.NativeResource != IntPtr.Zero && resource.ResourceGeneration == generation &&
                resource.Width == width && resource.Height == height && resource.DxgiFormat == format &&
                resource.Lifetime == DlssRRResourceLifetime.ValidUntilPresent && !resource.Optional;
        }
    }

    public readonly struct DlssRRRenderEventTicket
    {
        public readonly IntPtr Callback;
        public readonly int EventId;
        public readonly int SubmissionId;
        public readonly uint FrameIndex;

        public DlssRRRenderEventTicket(IntPtr callback, int eventId, int submissionId, uint frameIndex)
        {
            Callback = callback;
            EventId = eventId;
            SubmissionId = submissionId;
            FrameIndex = frameIndex;
        }
    }

    public sealed class DlssRRFrameBatchRequest
    {
        readonly DlssRRViewportDesc viewport;
        readonly DlssRRFrameSubmission frame;
        public ulong DeviceGeneration { get; }
        public ulong ResourceGeneration => frame.RrOutput.ResourceGeneration;
        public uint ViewportId => viewport.ViewportId;
        public uint FrameIndex => frame.FrameIndex;
        public bool FirstFrame { get; }
        public bool Reset => frame.Constants.Reset;

        public DlssRRFrameBatchRequest(ulong deviceGeneration, in DlssRRViewportDesc viewport, in DlssRRFrameSubmission frame, bool firstFrame)
            : this(deviceGeneration, viewport, frame, firstFrame, frame.Constants.Reset)
        {
        }

        DlssRRFrameBatchRequest(ulong deviceGeneration, in DlssRRViewportDesc viewport, in DlssRRFrameSubmission frame, bool firstFrame, bool reset)
        {
            DeviceGeneration = deviceGeneration;
            FirstFrame = firstFrame;
            this.viewport = CopyViewport(viewport);
            this.frame = CopyFrame(frame, reset);
        }

        public DlssRRFrameBatchRequest WithReset() => Reset ? this : new DlssRRFrameBatchRequest(DeviceGeneration, viewport, frame, FirstFrame, true);

        public bool MatchesFrameResources() => DeviceGeneration != 0 && ViewportId != 0 && FrameIndex != 0 &&
            frame.ViewportId == ViewportId && (!FirstFrame || frame.Constants.Reset) &&
            frame.PreExposure > 0f && !float.IsInfinity(frame.PreExposure) && frame.ExposureScale == 1f &&
            frame.MatchesResourceTopology(viewport.InputWidth, viewport.InputHeight, viewport.OutputWidth, viewport.OutputHeight);

        public bool MatchesViewportOptions(in DlssRRViewportDesc other) => viewport.ViewportId == other.ViewportId &&
            viewport.InputWidth == other.InputWidth && viewport.InputHeight == other.InputHeight &&
            viewport.OutputWidth == other.OutputWidth && viewport.OutputHeight == other.OutputHeight &&
            viewport.QualityMode == other.QualityMode && viewport.Preset == other.Preset &&
            viewport.PackedNormalRoughness == other.PackedNormalRoughness && viewport.ColorBuffersHdr == other.ColorBuffersHdr &&
            viewport.AlphaUpscaling == other.AlphaUpscaling;

        public DlssRRViewportDesc CopyViewport() => CopyViewport(viewport);
        public DlssRRFrameSubmission CopyFrame() => CopyFrame(frame, Reset);

        static T[] Copy<T>(T[] values) => values == null ? null : (T[])values.Clone();

        static DlssRRViewportDesc CopyViewport(in DlssRRViewportDesc v) => new DlssRRViewportDesc(v.ViewportId,
            v.InputWidth, v.InputHeight, v.OutputWidth, v.OutputHeight, v.QualityMode, v.Preset, v.PackedNormalRoughness,
            v.ColorBuffersHdr, v.AlphaUpscaling, Copy(v.WorldToCameraView), Copy(v.CameraViewToWorld));

        static DlssRRFrameSubmission CopyFrame(in DlssRRFrameSubmission f, bool reset)
        {
            var c = f.Constants;
            var constants = new DlssRRConstants(Copy(c.CameraViewToClip), Copy(c.ClipToCameraView), Copy(c.PrevClipToClip),
                Copy(c.ClipToPrevClip), Copy(c.CameraViewToClipPrev), c.JitterOffsetX, c.JitterOffsetY, c.MvecScaleX,
                c.MvecScaleY, Copy(c.CameraPos), Copy(c.CameraUp), Copy(c.CameraRight), Copy(c.CameraForward),
                c.CameraNear, c.CameraFar, c.CameraFov, c.AspectRatio, c.DepthInverted, c.MotionVectorsJittered, reset);
            return new DlssRRFrameSubmission(f.ViewportId, f.FrameIndex, f.PreExposure, f.ExposureScale, constants,
                Copy(f.Resources), f.FallbackColor, f.RrOutput);
        }
    }

    public sealed class DlssRRFrameBatch
    {
        public readonly DlssRRFrameBatchRequest Request;
        public readonly DlssRRRenderEventTicket Create, Allocate, Evaluate;

        public DlssRRFrameBatch(DlssRRFrameBatchRequest request, DlssRRRenderEventTicket create,
            DlssRRRenderEventTicket allocate, DlssRRRenderEventTicket evaluate)
        {
            Request = request;
            Create = create;
            Allocate = allocate;
            Evaluate = evaluate;
        }
    }

    public interface IDlssRRFrameBatchBackend : IDlssRRBackend
    {
        // A false return commits nothing; the exact committed batch is the only cancellation unit.
        bool TryCommitFrameBatch(DlssRRFrameBatchRequest request, out DlssRRFrameBatch batch, out int failureCode, out string reason);
        bool TryCancelUnhandedFrameBatch(DlssRRFrameBatch batch);
    }

    public readonly struct DlssRRServiceSnapshot
    {
        public readonly DlssRRRequestedMode RequestedMode;
        public readonly DlssRRActiveMode ActiveMode;
        public readonly DlssRRAvailability Availability;
        public readonly DlssRRExecutionOutcome LastExecutionOutcome;
        public readonly uint LastCompletedFrame;
        public readonly int FailureCode;
        public readonly string FailureReason;
        public readonly uint Revision;
        public readonly ulong EstimatedVramBytes;

        public DlssRRServiceSnapshot(DlssRRRequestedMode requestedMode, DlssRRActiveMode activeMode, DlssRRAvailability availability, DlssRRExecutionOutcome lastExecutionOutcome, uint lastCompletedFrame, int failureCode, string failureReason, uint revision, ulong estimatedVramBytes)
        {
            RequestedMode = requestedMode;
            ActiveMode = activeMode;
            Availability = availability;
            LastExecutionOutcome = lastExecutionOutcome;
            LastCompletedFrame = lastCompletedFrame;
            FailureCode = failureCode;
            FailureReason = failureReason;
            Revision = revision;
            EstimatedVramBytes = estimatedVramBytes;
        }
    }

    public interface IDlssRRBackend
    {
        bool TryInitialize(out int failureCode, out string reason);
        bool QuerySupport(out int failureCode, out string reason);
        bool TryGetOptimalSettings(uint outputWidth, uint outputHeight, DlssRRQualityMode mode, out uint renderWidth, out uint renderHeight, out int failureCode, out string reason);
        bool TryGetVram(int cameraId, out ulong estimatedVramBytes, out int failureCode, out string reason);
        bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason);
        bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason);
        bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome, out int failureCode, out string reason);
    }

    public interface IDlssRRRenderSizeRangeBackend
    {
        bool TryGetOptimalSettingsRange(uint outputWidth, uint outputHeight, DlssRRQualityMode mode, DlssRRPreset preset,
            out uint optimalWidth, out uint optimalHeight, out uint minWidth, out uint minHeight,
            out uint maxWidth, out uint maxHeight, out int failureCode, out string reason);
    }

    public interface IDlssRRRuntimeService
    {
        DlssRRRequestedMode RequestedMode { get; set; }
        DlssRRQualityMode RequestedQuality { get; set; }
        DlssRRPreset RequestedPreset { get; set; }
        bool QuerySupport(out int failureCode, out string reason);
        bool TryGetOptimalSettings(uint outputWidth, uint outputHeight, DlssRRQualityMode mode, out uint renderWidth, out uint renderHeight, out int failureCode, out string reason);
        bool TryGetCoverageProfile(int cameraId, out DlssRRContentProfileSnapshot profile, out int failureCode, out string reason);
        bool TryGetVram(int cameraId, out ulong estimatedVramBytes, out int failureCode, out string reason);
        bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason);
        bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason);
        bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome, out int failureCode, out string reason);
        DlssRRServiceSnapshot GetCameraSnapshot(int cameraId);
        void RequestResetHistory(int cameraId);
        void RequestRetry(int cameraId);
        void ReportCameraState(int cameraId, DlssRRActiveMode activeMode, DlssRRAvailability availability, DlssRRExecutionOutcome outcome, int failureCode, string reason);
    }

    // Optional diagnostics surface used by the unified DLSS settings panel.
    public interface IDlssRRResolutionRangeService
    {
        bool TryGetInputSizeRange(uint outputWidth, uint outputHeight, DlssRRQualityMode mode,
            out uint optimalWidth, out uint optimalHeight, out uint minWidth, out uint minHeight,
            out uint maxWidth, out uint maxHeight, out int failureCode, out string reason);
    }

    public static class DlssRRServiceRegistry
    {
        public static IDlssRRRuntimeService Service { get; private set; }

        public static void Register(IDlssRRRuntimeService service)
        {
            Service = service;
        }

        public static void Unregister(IDlssRRRuntimeService service)
        {
            if (ReferenceEquals(Service, service))
                Service = null;
        }
    }
}
