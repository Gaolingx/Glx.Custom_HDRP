using System;
using System.Runtime.InteropServices;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrHeaderV1 {
        public uint structSize;
        public uint abiVersion;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrSessionOpenV1 {
        public SrHeaderV1 header;
        public uint profileMask;
        public uint hostScope;
        public ulong adapterLuid;
        public ulong deviceGeneration;
        public IntPtr runtimeRoot;
        public uint runtimeRootBytes;
        public uint authorizationRefBytes;
        public IntPtr authorizationRef;
        public fixed byte runtimeSetDigest[32];
        public uint appId;
        public uint reserved;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrSessionStateV1 {
        public SrHeaderV1 header;
        public ulong sessionGeneration;
        public ulong deviceGeneration;
        public uint enabledMask;
        public uint hostScope;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrSupportV1 {
        public SrHeaderV1 header;
        public ulong sessionGeneration;
        public uint featureKind;
        public uint availability;
        public uint reasonCode;
        public uint sdkMajor;
        public uint sdkMinor;
        public uint sdkPatch;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrOptionsV1 {
        public SrHeaderV1 header;
        public ulong optionsRevision;
        public uint quality;
        public uint preset;
        public uint outputWidth;
        public uint outputHeight;
        public uint colorHdr;
        public uint alphaUpscaling;
        public uint exposurePolicy;
        public uint reserved;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrOptimalV1 {
        public SrHeaderV1 header;
        public uint optimalWidth;
        public uint optimalHeight;
        public uint minWidth;
        public uint minHeight;
        public uint maxWidth;
        public uint maxHeight;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrKeyV1 {
        public SrHeaderV1 header;
        public ulong sessionGeneration;
        public ulong deviceGeneration;
        public ulong resourceGeneration;
        public int cameraId;
        public uint viewId;
        public uint viewportId;
        public uint featureKind;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrConstantsV1 {
        public fixed float cameraViewToClip[16];
        public fixed float clipToCameraView[16];
        public fixed float clipToPrevClip[16];
        public fixed float prevClipToClip[16];
        public fixed float jitterOffset[2];
        public fixed float mvecScale[2];
        public fixed float cameraPos[3];
        public fixed float cameraUp[3];
        public fixed float cameraRight[3];
        public fixed float cameraForward[3];
        public float cameraNear;
        public float cameraFar;
        public float cameraFov;
        public float cameraAspect;
        public fixed float cameraPinholeOffset[2];
        public uint flags;
        public float motionVectorsInvalidValue;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrResourceV1 {
        public ulong nativeResource;
        public ulong resourceGeneration;
        public uint semantic;
        public uint present;
        public uint allocationWidth;
        public uint allocationHeight;
        public uint x;
        public uint y;
        public uint width;
        public uint height;
        public uint logicalDxgi;
        public uint backingDxgi;
        public uint subresource;
        public uint entryState;
        public uint lifecycle;
        public uint viewProofId;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrFrameV1 {
        public SrHeaderV1 header;
        public SrKeyV1 key;
        public ulong hostFrameId;
        public ulong requestRevision;
        public uint sdkFrameIndex;
        public uint fallbackPolicy;
        public SrOptionsV1 options;
        public SrConstantsV1 constants;
        public float preExposure;
        public float exposureScale;
        public SrResourceV1 inputColor;
        public SrResourceV1 outputColor;
        public SrResourceV1 depth;
        public SrResourceV1 motionVectors;
        public SrResourceV1 exposure;
        public SrResourceV1 biasHint;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrBatchV1 {
        public SrHeaderV1 header;
        public SrKeyV1 key;
        public ulong hostFrameId;
        public ulong batchId;
        public int dispatchTicket;
        public uint opMask;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrDispatchV1 {
        public SrHeaderV1 header;
        public ulong sessionGeneration;
        public ulong deviceGeneration;
        public int dispatchTicket;
        public uint eventKind;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrResultV1 {
        public SrHeaderV1 header;
        public ulong batchId;
        public ulong hostFrameId;
        public int dispatchTicket;
        public uint outcome;
        public uint handoff;
        public uint disposition;
        public int sdkResult;
        public uint sdkObservation;
        public uint failureCode;
        public uint reserved;
        public ulong fenceTarget;
        public ulong fenceObserved;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrReceiptV1 {
        public SrHeaderV1 header;
        public SrKeyV1 key;
        public int releaseTicket;
        public uint reserved;
        public ulong lastWorkTarget;
        public ulong releaseTarget;
        public ulong completed;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal unsafe struct SrCloseV1 {
        public SrHeaderV1 header;
        public ulong sessionGeneration;
        public ulong deviceGeneration;
        public int closeTicket;
        public uint stopStatus;
        public ulong fenceTarget;
        public ulong fenceObserved;
    }

    internal interface ISrNativeRetirement
    {
        SrApiResult Begin(in SrKeyV1 key);
        SrApiResult PrepareRelease(in SrKeyV1 key, out int ticket);
        SrApiResult GetEvent(uint kind, out IntPtr callback, out int eventId);
        SrApiResult PrepareClose(ulong session, ulong device, out int ticket);
        SrApiResult GetClose(ulong session, ulong device, int ticket, ref SrCloseV1 result);
        SrApiResult BeginHandoff(in SrDispatchV1 dispatch);
        SrApiResult CompleteHandoff(in SrDispatchV1 dispatch, SrHandoff handoff);
        SrApiResult GetReceipt(in SrKeyV1 key, int ticket, ref SrReceiptV1 receipt);
        SrApiResult Acknowledge(in SrReceiptV1 receipt);
    }

    internal sealed class SrNativeRetirement : ISrNativeRetirement
    {
        internal const uint ReleaseEvent = 2;

        public SrApiResult Begin(in SrKeyV1 key) => NativeSR.glx_sr_begin_retirement_v1(in key);
        public SrApiResult PrepareRelease(in SrKeyV1 key, out int ticket) =>
            NativeSR.glx_sr_prepare_release_v1(in key, out ticket);
        internal const uint CloseEvent = 3;

        public SrApiResult GetEvent(uint kind, out IntPtr callback, out int eventId) =>
            NativeSR.glx_sr_get_render_event_v1(kind, out callback, out eventId);
        public SrApiResult PrepareClose(ulong session, ulong device, out int ticket) =>
            NativeSR.glx_sr_prepare_close_v1(session, device, out ticket);
        public SrApiResult GetClose(ulong session, ulong device, int ticket, ref SrCloseV1 result) =>
            NativeSR.glx_sr_get_close_result_v1(session, device, ticket, ref result);
        public SrApiResult BeginHandoff(in SrDispatchV1 dispatch) => NativeSR.glx_sr_begin_handoff_v1(in dispatch);
        public SrApiResult CompleteHandoff(in SrDispatchV1 dispatch, SrHandoff handoff) =>
            NativeSR.glx_sr_complete_handoff_v1(in dispatch, handoff);
        public SrApiResult GetReceipt(in SrKeyV1 key, int ticket, ref SrReceiptV1 receipt) =>
            NativeSR.glx_sr_get_release_receipt_v1(in key, ticket, ref receipt);
        public SrApiResult Acknowledge(in SrReceiptV1 receipt) => NativeSR.glx_sr_ack_host_retired_v1(in receipt);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate void SrRenderEvent(int eventId, IntPtr data);

    internal static class NativeSR
    {
        const string Library = "GlxDLSSRR";
        const CallingConvention Call = CallingConvention.StdCall;

        internal static SrHeaderV1 Header<T>() where T : unmanaged =>
            new SrHeaderV1 { structSize = (uint)Marshal.SizeOf<T>(), abiVersion = 1 };

        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_session_open_v1(in SrSessionOpenV1 desc, ref SrSessionStateV1 state);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_query_support_v1(ulong sessionGeneration, uint featureKind, ref SrSupportV1 support);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_get_optimal_settings_v1(ulong sessionGeneration, in SrOptionsV1 options, ref SrOptimalV1 optimal);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_reserve_viewport_v1(in SrKeyV1 request, ref SrKeyV1 reserved);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_prepare_frame_v1(in SrFrameV1 frame, ref SrBatchV1 batch);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_get_render_event_v1(uint eventKind, out IntPtr callback, out int eventId);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_begin_handoff_v1(in SrDispatchV1 dispatch);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_complete_handoff_v1(in SrDispatchV1 dispatch, SrHandoff handoff);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_cancel_unhanded_batch_v1(in SrBatchV1 batch);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_get_frame_result_v1(in SrBatchV1 batch, ref SrResultV1 result);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_begin_retirement_v1(in SrKeyV1 key);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_prepare_release_v1(in SrKeyV1 key, out int releaseTicket);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_get_release_receipt_v1(in SrKeyV1 key, int releaseTicket, ref SrReceiptV1 receipt);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_ack_host_retired_v1(in SrReceiptV1 receipt);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_prepare_close_v1(ulong sessionGeneration, ulong deviceGeneration, out int closeTicket);
        [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
        internal static extern SrApiResult glx_sr_get_close_result_v1(ulong sessionGeneration, ulong deviceGeneration, int closeTicket, ref SrCloseV1 result);
    }
}
