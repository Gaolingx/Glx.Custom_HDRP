using System;
using System.Numerics;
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

    internal sealed class SrNativeFrameDispatch : ISrNativeDispatchAdapter
    {
        const uint FrameEvent = 1;
        readonly SrKeyV1 m_Key;
        readonly DlssSRResourceLeaseTable m_Leases;

        internal SrNativeFrameDispatch(in SrKeyV1 key, DlssSRResourceLeaseTable leases)
        {
            m_Key = key;
            m_Leases = leases;
        }

        public bool TryPrepare(in SrFrameSnapshot frame, out SrHostDispatchTicket dispatch, out SrApiResult failure)
        {
            dispatch = default;
            failure = NativeSR.glx_sr_get_render_event_v1(FrameEvent, out var callback, out int eventId);
            if (failure != SrApiResult.Ok)
                return false;
            if (callback == IntPtr.Zero || eventId <= 0)
            {
                failure = SrApiResult.InvalidState;
                return false;
            }
            failure = NativeSR.PrepareFrame(in m_Key, in frame, m_Leases, out var batch);
            if (failure != SrApiResult.Ok)
                return false;

            dispatch = new SrHostDispatchTicket(in batch, callback, eventId);
            if (!Matches(in dispatch) || batch.hostFrameId != frame.FrameId)
                throw new InvalidOperationException("Native prepared a batch without a matching SR identity.");
            return true;
        }

        public bool TryBeginHandoff(in SrHostDispatchTicket dispatch) => Matches(in dispatch) &&
            NativeSR.glx_sr_begin_handoff_v1(HandoffDescriptor(in dispatch)) == SrApiResult.Ok;

        public bool TryCompleteHandoff(in SrHostDispatchTicket dispatch, SrHandoff handoff) => Matches(in dispatch) &&
            NativeSR.glx_sr_complete_handoff_v1(HandoffDescriptor(in dispatch), handoff) == SrApiResult.Ok;

        public bool TryCancelUnhanded(in SrHostDispatchTicket dispatch) => Matches(in dispatch) &&
            NativeSR.glx_sr_cancel_unhanded_batch_v1(in dispatch.NativeBatch) == SrApiResult.Ok;

        internal SrApiResult PollResult(in SrHostDispatchTicket dispatch, out SrOutcomeSnapshot outcome)
        {
            outcome = default;
            if (!Matches(in dispatch))
                return SrApiResult.StaleIdentity;
            var result = new SrResultV1 { header = NativeSR.Header<SrResultV1>() };
            var status = NativeSR.glx_sr_get_frame_result_v1(in dispatch.NativeBatch, ref result);
            return status == SrApiResult.Ok ? DecodeCompletedResult(in dispatch.NativeBatch, in result, out outcome) : status;
        }

        internal static SrApiResult DecodeCompletedResult(in SrBatchV1 batch, in SrResultV1 result, out SrOutcomeSnapshot outcome)
        {
            outcome = default;
            if (!NativeSR.SameHeader(result.header, NativeSR.Header<SrResultV1>()) || result.batchId != batch.batchId ||
                result.hostFrameId != batch.hostFrameId || result.dispatchTicket != batch.dispatchTicket)
                return SrApiResult.StaleIdentity;
            if (result.fenceObserved == ulong.MaxValue)
                return SrApiResult.DeviceLost;
            if (result.reserved != 0 || result.handoff != (uint)SrHandoff.Handed || result.failureCode > (uint)SrApiResult.Internal)
                return SrApiResult.InvalidState;

            var kind = (SrOutcome)result.outcome;
            var disposition = (SrDisposition)result.disposition;
            var observation = (SrSdkObservation)result.sdkObservation;
            var failure = (SrApiResult)result.failureCode;
            if (kind == SrOutcome.Pending && disposition == SrDisposition.None && observation == SrSdkObservation.NoCall && failure == SrApiResult.Ok)
                return SrApiResult.Pending;
            if (kind == SrOutcome.Faulted && disposition == SrDisposition.SuppressConsumption && failure != SrApiResult.Ok && failure != SrApiResult.Pending)
                return failure;
            bool sr = kind == SrOutcome.Evaluated && disposition == SrDisposition.SrOutput &&
                observation == SrSdkObservation.CorrelatedSuccess && failure == SrApiResult.Ok && result.sdkResult == 0;
            bool spatial = kind == SrOutcome.SpatialFallback && disposition == SrDisposition.SpatialOutput &&
                observation == SrSdkObservation.CorrelatedFailure && failure != SrApiResult.Ok && failure != SrApiResult.Pending;
            if ((!sr && !spatial) || result.fenceTarget == 0 || result.fenceTarget == ulong.MaxValue)
                return SrApiResult.InvalidState;
            if (result.fenceObserved < result.fenceTarget)
                return SrApiResult.Pending;

            outcome = new SrOutcomeSnapshot(true, batch.hostFrameId, batch.batchId, SrHandoff.Handed, kind,
                disposition, observation, failure, result.sdkResult);
            return SrApiResult.Ok;
        }

        bool Matches(in SrHostDispatchTicket dispatch) => dispatch.Valid && dispatch.NativeBatch.hostFrameId != 0 &&
            NativeSR.SameHeader(dispatch.NativeBatch.header, NativeSR.Header<SrBatchV1>()) &&
            NativeSR.SameKey(in dispatch.NativeBatch.key, in m_Key);

        static SrDispatchV1 HandoffDescriptor(in SrHostDispatchTicket dispatch) => new SrDispatchV1
        {
            header = NativeSR.Header<SrDispatchV1>(), sessionGeneration = dispatch.NativeBatch.key.sessionGeneration,
            deviceGeneration = dispatch.NativeBatch.key.deviceGeneration, dispatchTicket = dispatch.DispatchTicket, eventKind = FrameEvent
        };
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    internal delegate void SrRenderEvent(int eventId, IntPtr data);

    internal sealed class SrUnitySessionOwnership
    {
        bool m_Reserved;
        SrSessionStateV1 m_Session;
        int? m_CloseObservedFrame;

        internal bool BlocksRrHost(int unityFrame) => m_Reserved || m_CloseObservedFrame == unityFrame;
        internal bool Reserved => m_Reserved;

        internal void Reset()
        {
            m_Session = default;
            m_Reserved = false;
            m_CloseObservedFrame = null;
        }

        internal bool TryReserve(int unityFrame)
        {
            if (BlocksRrHost(unityFrame))
                return false;
            m_Reserved = true;
            return true;
        }

        internal SrApiResult ObserveOpen(in SrSessionOpenV1 request, SrApiResult status, in SrSessionStateV1 state)
        {
            if (status == SrApiResult.Ok)
            {
                if (!NativeSR.SameHeader(state.header, NativeSR.Header<SrSessionStateV1>()) || state.sessionGeneration == 0 ||
                    state.deviceGeneration != request.deviceGeneration || state.enabledMask != request.profileMask || state.hostScope != request.hostScope)
                    return SrApiResult.InvalidState;
                m_Session = state;
            }
            else if ((status == SrApiResult.InvalidArgument || status == SrApiResult.Unavailable) &&
                state.sessionGeneration == 0 && state.deviceGeneration == 0 && state.enabledMask == 0 && state.hostScope == 0)
            {
                m_Reserved = false;
            }
            return status;
        }

        internal bool ObserveClose(in SrCloseV1 receipt, int unityFrame)
        {
            if (m_Session.sessionGeneration == 0 || receipt.sessionGeneration != m_Session.sessionGeneration ||
                receipt.deviceGeneration != m_Session.deviceGeneration || receipt.closeTicket <= 0 ||
                !NativeSR.SameHeader(receipt.header, NativeSR.Header<SrCloseV1>()) || receipt.stopStatus != (uint)SrApiResult.Ok ||
                receipt.fenceTarget == 0 || receipt.fenceObserved < receipt.fenceTarget || receipt.fenceObserved == ulong.MaxValue)
                return false;
            m_Session = default;
            m_Reserved = false;
            m_CloseObservedFrame = unityFrame;
            return true;
        }
    }

    internal static class NativeSR
    {
#if UNITY_EDITOR
        const string Library = "GlxDLSSRREditorHost";
#else
        const string Library = "GlxDLSSRR";
#endif
        const CallingConvention Call = CallingConvention.StdCall;
        static readonly SrUnitySessionOwnership s_SessionOwnership = new SrUnitySessionOwnership();

#if UNITY_EDITOR
        const string EditorSessionReservation = "Glx.DLSSSR.UnitySessionReserved";
#endif

        internal static bool BlocksRrHost => s_SessionOwnership.BlocksRrHost(UnityEngine.Time.frameCount)
#if UNITY_EDITOR
            || UnityEditor.SessionState.GetBool(EditorSessionReservation, false)
#endif
            ;

        internal static bool HasStaleReservation => s_SessionOwnership.Reserved
#if UNITY_EDITOR
            || UnityEditor.SessionState.GetBool(EditorSessionReservation, false)
#endif
            ;

        internal static SrApiResult ForceReset()
        {
            SrApiResult status;
            try { status = ForceResetNative(); }
            catch (DllNotFoundException) { return SrApiResult.Unavailable; }
            catch (EntryPointNotFoundException) { return SrApiResult.Unavailable; }
            s_SessionOwnership.Reset();
            ClearEditorSessionReservation();
            return status;
        }

        static bool TryReserveUnitySession()
        {
            if (RrHostRetirementFence.State != SrTransitionState.Ready || BlocksRrHost ||
                !s_SessionOwnership.TryReserve(UnityEngine.Time.frameCount))
                return false;
#if UNITY_EDITOR
            UnityEditor.SessionState.SetBool(EditorSessionReservation, true);
#endif
            return true;
        }

        internal static void ObserveUnitySessionClose(in SrCloseV1 result)
        {
            if (s_SessionOwnership.ObserveClose(in result, UnityEngine.Time.frameCount))
                ClearEditorSessionReservation();
        }

        static void ClearEditorSessionReservation()
        {
#if UNITY_EDITOR
            UnityEditor.SessionState.EraseBool(EditorSessionReservation);
#endif
        }

        internal static SrHeaderV1 Header<T>() where T : unmanaged =>
            new SrHeaderV1 { structSize = (uint)Marshal.SizeOf<T>(), abiVersion = 1 };

        internal static bool SameHeader(SrHeaderV1 a, SrHeaderV1 b) => a.structSize == b.structSize && a.abiVersion == b.abiVersion;

        internal static bool SameKey(in SrKeyV1 a, in SrKeyV1 b) => SameHeader(a.header, b.header) &&
            a.sessionGeneration == b.sessionGeneration && a.deviceGeneration == b.deviceGeneration &&
            a.resourceGeneration == b.resourceGeneration && a.cameraId == b.cameraId && a.viewId == b.viewId &&
            a.viewportId == b.viewportId && a.featureKind == b.featureKind;

        internal static SrApiResult PrepareFrame(in SrKeyV1 key, in SrFrameSnapshot frame,
            DlssSRResourceLeaseTable leases, out SrBatchV1 batch)
        {
            batch = default;
            var valid = MarshalFrame(in key, in frame, leases, out var descriptor);
            if (valid != SrApiResult.Ok)
                return valid;
            var prepared = new SrBatchV1 { header = Header<SrBatchV1>() };
            var status = glx_sr_prepare_frame_v1(in descriptor, ref prepared);
            if (status == SrApiResult.Ok)
                batch = prepared;
            return status;
        }

        internal static SrApiResult MarshalFrame(in SrKeyV1 key, in SrFrameSnapshot frame,
            DlssSRResourceLeaseTable leases, out SrFrameV1 result)
        {
            result = default;
            var valid = SrFrameRules.Validate(in frame);
            if (valid != SrApiResult.Ok)
                return valid;
            var header = Header<SrKeyV1>();
            if (key.header.abiVersion != header.abiVersion || key.header.structSize != header.structSize ||
                key.featureKind != 1 || key.sessionGeneration == 0 || key.deviceGeneration == 0 || key.viewportId == 0)
                return SrApiResult.InvalidArgument;
            if (key.cameraId != frame.CameraId || key.viewId != frame.ViewId || key.resourceGeneration != frame.ResourceGeneration)
                return SrApiResult.StaleIdentity;
            var settings = frame.Settings;
            if (frame.PreExposure <= 0 || frame.ExposureScale <= 0 ||
                (frame.Exposure.LeaseId != 0) != (settings.ExposurePolicy == SrExposurePolicy.ExternalTexture) ||
                (settings.Quality == SrQuality.DLAA && (frame.InputColor.Width != settings.Width || frame.InputColor.Height != settings.Height)))
                return SrApiResult.InvalidArgument;

            if (!MarshalResource(SrResourceSlot.InputColor, frame.InputColor, in frame, leases, out var input) ||
                !MarshalResource(SrResourceSlot.OutputColor, frame.OutputColor, in frame, leases, out var output) ||
                !MarshalResource(SrResourceSlot.Depth, frame.Depth, in frame, leases, out var depth) ||
                !MarshalResource(SrResourceSlot.MotionVectors, frame.MotionVectors, in frame, leases, out var motion) ||
                !MarshalResource(SrResourceSlot.Exposure, frame.Exposure, in frame, leases, out var exposure) ||
                !MarshalResource(SrResourceSlot.BiasHint, frame.BiasHint, in frame, leases, out var bias))
                return SrApiResult.StaleIdentity;
            if (output.nativeResource == input.nativeResource || output.nativeResource == depth.nativeResource ||
                output.nativeResource == motion.nativeResource || output.nativeResource == exposure.nativeResource ||
                output.nativeResource == bias.nativeResource)
                return SrApiResult.InvalidArgument;

            result = new SrFrameV1
            {
                header = Header<SrFrameV1>(), key = key, hostFrameId = frame.FrameId,
                requestRevision = frame.RequestRevision, sdkFrameIndex = frame.SdkFrameIndex,
                fallbackPolicy = 1,
                options = new SrOptionsV1
                {
                    header = Header<SrOptionsV1>(), optionsRevision = settings.Revision, quality = (uint)settings.Quality,
                    preset = (uint)settings.Preset, outputWidth = settings.Width, outputHeight = settings.Height,
                    colorHdr = settings.ColorHdr ? 1u : 0u, alphaUpscaling = settings.AlphaUpscaling ? 1u : 0u,
                    exposurePolicy = (uint)settings.ExposurePolicy
                },
                constants = MarshalConstants(frame.Constants), preExposure = frame.PreExposure, exposureScale = frame.ExposureScale,
                inputColor = input, outputColor = output, depth = depth, motionVectors = motion, exposure = exposure, biasHint = bias
            };
            return SrApiResult.Ok;
        }

        static bool MarshalResource(SrResourceSlot slot, in SrResourceBinding binding, in SrFrameSnapshot frame,
            DlssSRResourceLeaseTable leases, out SrResourceV1 result)
        {
            result = new SrResourceV1 { semantic = (uint)slot };
            if (binding.LeaseId == 0)
                return true;
            if (!leases.TryGetPinned(binding.LeaseId, out var lease) || lease.Request.FrameId != frame.FrameId ||
                lease.Request.ViewId != frame.ViewId || lease.Request.ResourceGeneration != frame.ResourceGeneration ||
                lease.Request.Slot != slot || lease.Binding.X != binding.X || lease.Binding.Y != binding.Y ||
                lease.Binding.Width != binding.Width || lease.Binding.Height != binding.Height ||
                lease.Binding.LogicalDxgi != binding.LogicalDxgi)
                return false;
            var resource = lease.Resource;
            result.present = 1;
            result.nativeResource = unchecked((ulong)resource.NativeResource.ToInt64());
            result.resourceGeneration = resource.ResourceGeneration;
            result.allocationWidth = resource.AllocationWidth;
            result.allocationHeight = resource.AllocationHeight;
            result.x = resource.X;
            result.y = resource.Y;
            result.width = resource.Width;
            result.height = resource.Height;
            result.logicalDxgi = resource.LogicalDxgi;
            result.backingDxgi = resource.BackingDxgi;
            result.subresource = resource.Subresource;
            result.entryState = resource.EntryState;
            result.lifecycle = (uint)resource.Lifecycle;
            result.viewProofId = lease.ViewProofId;
            return true;
        }

        static unsafe SrConstantsV1 MarshalConstants(in SrCameraConstants source)
        {
            var result = new SrConstantsV1
            {
                cameraNear = source.Near, cameraFar = source.Far, cameraFov = source.Fov, cameraAspect = source.Aspect,
                flags = source.Flags, motionVectorsInvalidValue = source.MotionVectorsInvalidValue
            };
            WriteMatrix(result.cameraViewToClip, source.CameraViewToClip);
            WriteMatrix(result.clipToCameraView, source.ClipToCameraView);
            WriteMatrix(result.clipToPrevClip, source.ClipToPrevClip);
            WriteMatrix(result.prevClipToClip, source.PrevClipToClip);
            WriteVector(result.jitterOffset, source.JitterOffset);
            WriteVector(result.mvecScale, source.MvecScale);
            WriteVector(result.cameraPinholeOffset, source.CameraPinholeOffset);
            WriteVector(result.cameraPos, source.CameraPosition);
            WriteVector(result.cameraUp, source.CameraUp);
            WriteVector(result.cameraRight, source.CameraRight);
            WriteVector(result.cameraForward, source.CameraForward);
            return result;
        }

        static unsafe void WriteMatrix(float* target, in Matrix4x4 m)
        {
            target[0] = m.M11; target[1] = m.M12; target[2] = m.M13; target[3] = m.M14;
            target[4] = m.M21; target[5] = m.M22; target[6] = m.M23; target[7] = m.M24;
            target[8] = m.M31; target[9] = m.M32; target[10] = m.M33; target[11] = m.M34;
            target[12] = m.M41; target[13] = m.M42; target[14] = m.M43; target[15] = m.M44;
        }

        static unsafe void WriteVector(float* target, in Vector2 v)
        {
            target[0] = v.X; target[1] = v.Y;
        }

        static unsafe void WriteVector(float* target, in Vector3 v)
        {
            target[0] = v.X; target[1] = v.Y; target[2] = v.Z;
        }

        internal static SrApiResult glx_sr_session_open_v1(in SrSessionOpenV1 desc, ref SrSessionStateV1 state)
        {
            if (!TryReserveUnitySession())
                return SrApiResult.Busy;
            SrApiResult result;
            try { result = OpenSessionNative(in desc, ref state); }
            catch (DllNotFoundException) { result = SrApiResult.Unavailable; }
            catch (EntryPointNotFoundException) { result = SrApiResult.Unavailable; }
            result = s_SessionOwnership.ObserveOpen(in desc, result, in state);
            if (!s_SessionOwnership.BlocksRrHost(UnityEngine.Time.frameCount))
                ClearEditorSessionReservation();
            return result;
        }

        [DllImport(Library, EntryPoint = "glx_sr_session_open_v1", CallingConvention = Call, ExactSpelling = true)]
        static extern SrApiResult OpenSessionNative(in SrSessionOpenV1 desc, ref SrSessionStateV1 state);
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
        [DllImport(Library, EntryPoint = "glx_sr_force_reset_v1", CallingConvention = Call, ExactSpelling = true)]
        static extern SrApiResult ForceResetNative();
    }
}
