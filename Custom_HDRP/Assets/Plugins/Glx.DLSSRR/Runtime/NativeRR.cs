using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Glx.DLSSRR.Contracts;

[assembly: InternalsVisibleTo("Glx.DLSSRR.EditModeTests")]

namespace Glx.DLSSRR.Runtime
{
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NativeRRInitDesc
    {
        public uint structSize;
        public IntPtr pluginDir, logDir, appId, engineVersion; // borrowed UTF-8, init only
        public uint logLevel, flags;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct NativeRRAdapterInfo
    {
        public uint structSize;
        public fixed byte deviceLuid[8];
        public uint luidSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct NativeRRSupport
    {
        public uint structSize;
        public int supported, result;
        public uint maxViewports;
        public ulong driverVersion;
        public fixed byte reason[256];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct NativeRRViewportDesc
    {
        public uint structSize, viewportId, inputWidth, inputHeight, outputWidth, outputHeight;
        public int dlssMode, preset, normalRoughnessMode, colorBuffersHDR, alphaUpscaling;
        public fixed float worldToCameraView[16];
        public fixed float cameraViewToWorld[16];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct NativeRRConstants
    {
        public fixed float cameraViewToClip[16];
        public fixed float clipToCameraView[16];
        public fixed float prevClipToClip[16];
        public fixed float clipToPrevClip[16];
        public fixed float cameraViewToClipPrev[16];
        public float jitterOffsetX, jitterOffsetY, mvecScaleX, mvecScaleY;
        public fixed float cameraPos[3];
        public fixed float cameraUp[3];
        public fixed float cameraRight[3];
        public fixed float cameraForward[3];
        public float cameraNear, cameraFar, cameraFOV, aspectRatio;
        public int depthInverted, motionVectorsJittered, reset;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NativeRRResourceDesc
    {
        public ulong nativeResource, resourceGeneration;
        public uint width, height, dxgiFormat, semantic;
        public int resourceState, lifecycle, optional;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct NativeRRFrameDesc
    {
        public uint structSize, viewportId, frameIndex;
        public float preExposure, exposureScale;
        public NativeRRConstants constants;
        public NativeRRResourceDesc* resources;
        public uint resourceCount;
        public NativeRRResourceDesc fallbackColor, rrOutput;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NativeRRGenerationKey
    {
        public ulong deviceGeneration, resourceGeneration;
        public uint viewportId, reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NativeRRReleaseReceipt
    {
        public ulong lastWorkTarget, releaseTarget, completed;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct NativeRRAllocationTickets
    {
        public int create, allocate;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate void NativeRRRenderEventFunc(int eventId, IntPtr data);

    internal enum RRResult { Ok, Unavailable, NotInitialized, Unsupported, InvalidArg, Device, Streamline, Internal, Pending }
    internal enum RREvent { Create = 1, Update, Allocate, Release, Evaluate }

    // Declarations only. No loader, static initializer or invocation in W1.
    internal static class NativeRR
    {
        const string Library = "GlxDLSSRR";
        const CallingConvention Call = CallingConvention.StdCall;

        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_init(in NativeRRInitDesc desc);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_shutdown();
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_set_d3d12_device(IntPtr device);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_query_support(in NativeRRAdapterInfo adapter, ref NativeRRSupport support);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_create_viewport(in NativeRRViewportDesc desc, out uint handle, out int submissionId);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_allocate_viewport(uint handle, out int submissionId);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_update_viewport(uint handle, in NativeRRViewportDesc desc, out int submissionId);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_destroy_viewport(uint handle, out int submissionId);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_optimal_settings(in NativeRRViewportDesc desc, out uint width, out uint height);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_state(uint handle, out ulong bytes);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_submit_frame(in NativeRRFrameDesc frame, out int submissionId);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_submission_result(int id, out DlssRRExecutionOutcome outcome, out int failureCode);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_last_error(IntPtr buffer, uint size);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_host_device_generation(out ulong generation);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern unsafe RRResult glx_rr_register_resource_generation(in NativeRRGenerationKey key,
            in NativeRRViewportDesc viewport, NativeRRResourceDesc* resources, uint count);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern unsafe RRResult glx_rr_cancel_unhanded_batch(in NativeRRGenerationKey key, int* ids, uint count);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern unsafe RRResult glx_rr_prepare_allocation_only(in NativeRRGenerationKey key,
            in NativeRRFrameDesc frame, out uint handle, out NativeRRAllocationTickets tickets);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_prepare_shutdown(ulong deviceGeneration, out int ticket);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_begin_retirement(in NativeRRGenerationKey key, uint handle);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_prepare_release(in NativeRRGenerationKey key, uint handle, out int releaseTicket);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_release_receipt(in NativeRRGenerationKey key, uint handle, int releaseTicket, out NativeRRReleaseReceipt receipt);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_ack_host_retired(in NativeRRGenerationKey key, uint handle, int releaseTicket);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.FunctionPtr)]
        internal static extern NativeRRRenderEventFunc glx_rr_get_render_event_func();
    }

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
    internal static class NativeRREditorHost
    {
#if UNITY_EDITOR_WIN
        const string Library = "GlxDLSSRREditorHost";
#else
        const string Library = "GlxDLSSRR";
#endif
        const CallingConvention Call = CallingConvention.StdCall;

        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern IntPtr glx_rr_editor_host_observation_event(out int id, out ulong generation);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_host_device_generation(out ulong generation);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_present_observe(ulong generation, IntPtr window,
            [MarshalAs(UnmanagedType.LPWStr)] string path);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_present_candidate(ulong generation);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_present_stop();
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_reset();
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_set_info_queue_logging(uint enabled);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_end_user_execution(ulong generation);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_stage_sdk_start_v2(ulong generation, in NativeRRInitDesc config,
            out int eventId, out int startTicket, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_stage_sdk_stop_v2(ulong generation, int startTicket,
            out int eventId, out int stopTicket, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_sdk_result_v2(ulong generation, int ticket,
            out ulong target, out ulong completed);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_sdk_unload_result_v2(ulong generation, int stopTicket);

        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_query_support(ulong generation, ref NativeRRSupport support);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_optimal_settings(in NativeRRViewportDesc desc, out uint width, out uint height);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_get_optimal_settings_range(in NativeRRViewportDesc desc,
            out uint optimalWidth, out uint optimalHeight, out uint minWidth, out uint minHeight,
            out uint maxWidth, out uint maxHeight);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern unsafe RRResult glx_rr_editor_host_stage_registration(in NativeRRGenerationKey key,
            in NativeRRViewportDesc desc, NativeRRResourceDesc* resources, IntPtr* buffers, uint count,
            out int eventId, out int ticket, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_cancel_unhanded_registration(in NativeRRGenerationKey key, int ticket);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_registration_result(in NativeRRGenerationKey key, int ticket,
            out ulong target, out ulong completed);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_discard_unpublished_registration(in NativeRRGenerationKey key, int ticket);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern unsafe RRResult glx_rr_editor_host_stage_allocation_registration(in NativeRRGenerationKey key,
            in NativeRRViewportDesc desc, NativeRRResourceDesc* resources, IntPtr* buffers, uint count,
            out int eventId, out int ticket, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_prepare_allocation(in NativeRRGenerationKey key, int registrationTicket,
            in NativeRRFrameDesc frame, out uint handle, out NativeRRAllocationTickets tickets, out int allocationEvent,
            out int boundaryEvent, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_cancel_unhanded_allocation(in NativeRRGenerationKey key, int registrationTicket,
            uint handle, in NativeRRAllocationTickets tickets);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_cancelled_allocation_result(in NativeRRGenerationKey key, int registrationTicket,
            uint handle, in NativeRRAllocationTickets tickets, out ulong target, out ulong completed);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_allocation_result(in NativeRRGenerationKey key, int registrationTicket,
            uint handle, int allocationTicket, out ulong target, out ulong boundary, out ulong completed, out RRResult sdkResult, out int sdkCode);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern unsafe RRResult glx_rr_editor_host_stage_frame_control_registration(in NativeRRGenerationKey key,
            in NativeRRViewportDesc desc, NativeRRResourceDesc* resources, IntPtr* buffers, uint count,
            out int eventId, out int ticket, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_prepare_frame_control(in NativeRRGenerationKey key, int registrationTicket,
            in NativeRRFrameDesc frame, out uint handle, out int create, out int allocate, out int evaluate,
            out int batchEvent, out int boundaryEvent, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_cancel_unhanded_frame_control(in NativeRRGenerationKey key,
            int registrationTicket, uint handle, int create, int allocate, int evaluate);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_frame_control_result(in NativeRRGenerationKey key,
            int registrationTicket, uint handle, uint frame, int evaluate, out ulong target, out ulong boundary, out ulong completed,
            out DlssRRExecutionOutcome outcome, out int failure, out uint sdkCalled);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_begin_execution(ulong generation, uint stage);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_admit_execution_render(ulong generation, uint ordinal, uint unityFrame, uint rrViewport);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_execution_counts(ulong generation, out uint frames, out uint evaluates);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern unsafe RRResult glx_rr_editor_host_stage_execution_registration(in NativeRRGenerationKey key,
            in NativeRRViewportDesc desc, NativeRRResourceDesc* resources, IntPtr* buffers, uint count,
            out int eventId, out int ticket, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_prepare_execution(in NativeRRGenerationKey key, int registrationTicket,
            uint ordinal, in NativeRRFrameDesc frame, out uint handle, out int create, out int allocate, out int evaluate,
            out int batchEvent, out int boundaryEvent, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_cancel_unhanded_execution(in NativeRRGenerationKey key,
            int registrationTicket, uint handle, int create, int allocate, int evaluate);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_stop_execution_intake(in NativeRRGenerationKey key,
            int registrationTicket, uint handle, uint ordinal, int evaluate);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_execution_result(in NativeRRGenerationKey key,
            int registrationTicket, uint handle, uint ordinal, uint frame, int evaluate, out ulong target, out ulong boundary,
            out ulong completed, out DlssRRExecutionOutcome outcome, out int failure, out uint sdkCalled, out int sdkResult);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_prepare_allocation_release(in NativeRRGenerationKey key, int registrationTicket,
            uint handle, out int releaseTicket, out int releaseEvent, out IntPtr callback);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_allocation_release_receipt(in NativeRRGenerationKey key, int registrationTicket,
            uint handle, int releaseTicket, out NativeRRReleaseReceipt receipt);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_ack_allocation_retired(in NativeRRGenerationKey key, int registrationTicket,
            uint handle, int releaseTicket);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern RRResult glx_rr_editor_host_retirement_snapshot_v1(ref RetirementSnapshot snapshot);

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        internal struct RetirementSnapshot
        {
            public ulong structSize, completedFence, hostGeneration, sdkGeneration;
            public ulong keyDeviceGeneration, keyResourceGeneration, regTarget, allocTarget, allocBoundary;
            public ulong sdkStartFenceTarget, sdkEndFenceTarget;
            public IntPtr registerCallback, allocCallback, sdkStartCallback, sdkEndCallback;
            public int presentState, hostStopped, hostEventId, sessionModule, sessionBound, sessionInitialized;
            public int sdkStartId, sdkStartTicket, sdkStartResult, sdkEndId, sdkEndTicket, sdkEndResult;
            public int regTicket, regResult, regStorage;
            public uint keyViewportId, allocHandle;
            public int allocCreate, allocAllocate, allocEvaluate, allocRelease, allocFlags, sdkUnloadResult;
            public int issueKind, issueEventId, issueSecondaryEventId, issueReserved;
            public IntPtr issueCallback;
            public IntPtr issuePayload;
        }
    }
#endif

    internal static unsafe class NativeRRConvert
    {
        internal static NativeRRInitDesc Init() => new NativeRRInitDesc { structSize = (uint)sizeof(NativeRRInitDesc) };
        internal static NativeRRAdapterInfo Adapter() => new NativeRRAdapterInfo { structSize = (uint)sizeof(NativeRRAdapterInfo) };
        internal static NativeRRSupport Support() => new NativeRRSupport { structSize = (uint)sizeof(NativeRRSupport) };

        static bool Copy(float[] values, float* destination, int count)
        {
            if (values == null || values.Length != count) return false;
            for (int i = 0; i < count; ++i) destination[i] = values[i];
            return true;
        }

        internal static bool OptionsValid(DlssRRQualityMode mode, DlssRRPreset preset) =>
            mode >= DlssRRQualityMode.Quality && mode <= DlssRRQualityMode.DLAA &&
            preset >= DlssRRPreset.Default && preset <= DlssRRPreset.F;

        internal static bool OptimalSettings(uint width, uint height, DlssRRQualityMode mode, DlssRRPreset preset,
            out NativeRRViewportDesc result)
        {
            result = default;
            if (width == 0 || height == 0 || width > 16384 || height > 16384 || !OptionsValid(mode, preset)) return false;
            NativeRRViewportDesc desc = default;
            desc.structSize = (uint)sizeof(NativeRRViewportDesc);
            desc.outputWidth = width;
            desc.outputHeight = height;
            desc.dlssMode = (int)mode;
            desc.preset = (int)preset;
            desc.normalRoughnessMode = desc.colorBuffersHDR = 1;
            for (int i = 0; i < 16; i += 5) desc.worldToCameraView[i] = desc.cameraViewToWorld[i] = 1;
            result = desc;
            return true;
        }

        internal static bool Viewport(in DlssRRViewportDesc v, out NativeRRViewportDesc result)
        {
            result = default;
            NativeRRViewportDesc d = default;
            if (!OptionsValid(v.QualityMode, v.Preset) || !v.ColorBuffersHdr || v.AlphaUpscaling ||
                !Copy(v.WorldToCameraView, d.worldToCameraView, 16) || !Copy(v.CameraViewToWorld, d.cameraViewToWorld, 16)) return false;
            d.structSize = (uint)sizeof(NativeRRViewportDesc);
            d.viewportId = v.ViewportId;
            d.inputWidth = v.InputWidth;
            d.inputHeight = v.InputHeight;
            d.outputWidth = v.OutputWidth;
            d.outputHeight = v.OutputHeight;
            d.dlssMode = (int)v.QualityMode;
            d.preset = (int)v.Preset;
            d.normalRoughnessMode = v.PackedNormalRoughness ? 1 : 0;
            d.colorBuffersHDR = 1;
            result = d;
            return true;
        }

        internal static bool Constants(in DlssRRConstants c, out NativeRRConstants result)
        {
            result = default;
            NativeRRConstants d = default;
            if (!Copy(c.CameraViewToClip, d.cameraViewToClip, 16) || !Copy(c.ClipToCameraView, d.clipToCameraView, 16) ||
                !Copy(c.PrevClipToClip, d.prevClipToClip, 16) || !Copy(c.ClipToPrevClip, d.clipToPrevClip, 16) ||
                !Copy(c.CameraPos, d.cameraPos, 3) || !Copy(c.CameraUp, d.cameraUp, 3) ||
                !Copy(c.CameraRight, d.cameraRight, 3) || !Copy(c.CameraForward, d.cameraForward, 3) ||
                c.CameraViewToClipPrev == null || c.CameraViewToClipPrev.Length != 16) return false;
            for (int i = 0; i < 16; ++i) if (c.CameraViewToClipPrev[i] != 0) return false;
            d.jitterOffsetX = c.JitterOffsetX;
            d.jitterOffsetY = c.JitterOffsetY;
            d.mvecScaleX = c.MvecScaleX;
            d.mvecScaleY = c.MvecScaleY;
            d.cameraNear = c.CameraNear;
            d.cameraFar = c.CameraFar;
            d.cameraFOV = c.CameraFov;
            d.aspectRatio = c.AspectRatio;
            d.depthInverted = c.DepthInverted ? 1 : 0;
            d.motionVectorsJittered = c.MotionVectorsJittered ? 1 : 0;
            d.reset = c.Reset ? 1 : 0;
            result = d;
            return true;
        }

        internal static bool Resource(in DlssRRResourceDesc r, out NativeRRResourceDesc result)
        {
            result = default;
            if (r.Semantic < DlssRRResourceSemantic.InputColor || r.Semantic > DlssRRResourceSemantic.FallbackColor ||
                r.Lifetime < 0 || r.Lifetime > DlssRRResourceLifetime.ValidUntilPresent) return false;
            result.nativeResource = unchecked((ulong)r.NativeResource.ToInt64());
            result.resourceGeneration = r.ResourceGeneration;
            result.width = r.Width;
            result.height = r.Height;
            result.dxgiFormat = r.DxgiFormat;
            result.semantic = (uint)r.Semantic;
            result.resourceState = r.ResourceState;
            result.lifecycle = (int)r.Lifetime;
            result.optional = r.Optional ? 1 : 0;
            return true;
        }

        // Caller owns scratch and must keep it fixed for the entire descriptor lifetime.
        internal static bool Frame(in DlssRRFrameSubmission f, NativeRRResourceDesc* scratch, int capacity, out NativeRRFrameDesc result)
        {
            result = default;
            NativeRRFrameDesc d = default;
            if (scratch == null || f.Resources == null || f.Resources.Length == 0 || f.Resources.Length > capacity ||
                f.ViewportId == 0 || f.FrameIndex == 0 || !DlssRRExposure.Valid(f.PreExposure) || f.ExposureScale != 1 ||
                !f.MatchesResourceTopology(f.Resources[0].Width, f.Resources[0].Height, f.RrOutput.Width, f.RrOutput.Height) ||
                !Constants(f.Constants, out d.constants) ||
                !Resource(f.FallbackColor, out d.fallbackColor) || !Resource(f.RrOutput, out d.rrOutput)) return false;
            for (int i = 0; i < f.Resources.Length; ++i)
                if (!Resource(f.Resources[i], out scratch[i])) return false;
            d.structSize = (uint)sizeof(NativeRRFrameDesc);
            d.viewportId = f.ViewportId;
            d.frameIndex = f.FrameIndex;
            d.preExposure = f.PreExposure;
            d.exposureScale = f.ExposureScale;
            d.resources = scratch;
            d.resourceCount = (uint)f.Resources.Length;
            result = d;
            return true;
        }
    }
}
