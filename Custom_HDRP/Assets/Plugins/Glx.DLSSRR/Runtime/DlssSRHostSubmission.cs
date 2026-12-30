using System;
using System.Collections.Generic;
using System.Diagnostics;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    public readonly struct SrHostDispatchTicket
    {
        public readonly ulong BatchId;
        public readonly int DispatchTicket;
        public readonly uint OpMask;
        public readonly IntPtr Callback;
        public readonly int EventId;
        internal readonly SrBatchV1 NativeBatch;

        internal SrHostDispatchTicket(in SrBatchV1 batch, IntPtr callback, int eventId)
            : this(batch.batchId, batch.dispatchTicket, batch.opMask, callback, eventId)
        {
            NativeBatch = batch;
        }

        public SrHostDispatchTicket(ulong batchId, int dispatchTicket, uint opMask, IntPtr callback, int eventId)
        {
            BatchId = batchId;
            DispatchTicket = dispatchTicket;
            OpMask = opMask;
            Callback = callback;
            EventId = eventId;
            NativeBatch = default;
        }

        internal bool Valid => BatchId != 0 && DispatchTicket > 0 && (OpMask == 4 || OpMask == 7) &&
            Callback != IntPtr.Zero && EventId > 0;
    }

    // Native adapter seam: one dispatch event per prepared frame batch (CREATE+ALLOCATE+EVALUATE on
    // first frame, EVALUATE otherwise). The real adapter maps these calls to glx_sr_*_v1.
    public interface ISrNativeDispatchAdapter
    {
        bool TryPrepare(in SrFrameSnapshot frame, out SrHostDispatchTicket dispatch, out SrApiResult failure);
        bool TryBeginHandoff(in SrHostDispatchTicket dispatch);
        bool TryCompleteHandoff(in SrHostDispatchTicket dispatch, SrHandoff handoff);
        bool TryCancelUnhanded(in SrHostDispatchTicket dispatch);
    }

    public interface ISrHostCommandBuffer
    {
        void IssuePluginEventAndData(IntPtr callback, int eventId, IntPtr data);
        void Release();
    }

    public interface ISrHostHandoffExecutor
    {
        // The host's unique Unity handoff point executes the private command buffer once.
        // Throwing does not prove the batch was never handed.
        void Execute(ISrHostCommandBuffer commandBuffer);
    }

    public enum SrHostBatchState { Prepared, Recorded, Handed, Cancelled, Unknown, Faulted }

    public sealed class SrHostPreparedBatch
    {
        public readonly SrFrameSnapshot Frame;
        public readonly SrHostDispatchTicket Ticket;
        internal readonly ulong[] LeaseIds;
        internal SrDispatchHandoff Handoff;
        internal ISrHostCommandBuffer CommandBuffer;
        public SrHostBatchState State { get; internal set; }

        internal SrHostPreparedBatch(in SrFrameSnapshot frame, in SrHostDispatchTicket ticket, ulong[] leaseIds)
        {
            Frame = frame;
            Ticket = ticket;
            LeaseIds = leaseIds;
            State = SrHostBatchState.Prepared;
        }
    }

    // Host submission handoff: owns resource leases and dispatch tickets, records the
    // IssuePluginEventAndData command privately, and hands the complete batch to Unity once.
    // Only a proven unhanded prepared/recorded batch may be cancelled; an unknown handoff stops
    // intake, quarantines leases, never cancels or resends.
    public sealed class DlssSRHostSubmission : ISrExecutionBackend, ISrResourceLeaseBackend, IDisposable
    {
        readonly ISrNativeDispatchAdapter m_Native;
        readonly DlssSRResourceLeaseTable m_Leases;
        readonly Func<ISrHostCommandBuffer> m_CreateBuffer;
        readonly ISrHostHandoffExecutor m_Executor;
        readonly HashSet<SrHostPreparedBatch> m_Prepared = new HashSet<SrHostPreparedBatch>();
        readonly List<ulong[]> m_HandedLeases = new List<ulong[]>();
        readonly ISrNativeRetirement m_Retirement;
        readonly SrKeyV1 m_Key;
        readonly SrOwnedViewportTextures m_OwnedTextures;
        readonly Func<bool> m_PollHostResourcesReleased;
        SrReceiptV1 m_Receipt;
        SrCloseV1 m_Close;
        int m_CloseTicket;
        Stopwatch m_CloseClock;
        TimeSpan m_CloseTimeout;
        Stopwatch m_RetirementClock;
        TimeSpan m_RetirementTimeout;
        SrApiResult m_RetirementResult;
        int m_ReleaseTicket;
        SrHostPreparedBatch m_PendingGraphBatch;
        bool m_Disposed, m_Stopped, m_RecoveryRetire, m_RetirementFailed, m_AdvancingRetirement, m_RetirementBegun, m_FrameHandoff, m_ReleaseAcked;

        public DlssSRHostSubmission(ISrNativeDispatchAdapter native, DlssSRResourceLeaseTable leases,
            Func<ISrHostCommandBuffer> createBuffer, ISrHostHandoffExecutor executor)
        {
            m_Native = native ?? throw new ArgumentNullException(nameof(native));
            m_Leases = leases ?? throw new ArgumentNullException(nameof(leases));
            m_CreateBuffer = createBuffer ?? throw new ArgumentNullException(nameof(createBuffer));
            m_Executor = executor ?? throw new ArgumentNullException(nameof(executor));
        }

        internal DlssSRHostSubmission(ISrNativeDispatchAdapter native, DlssSRResourceLeaseTable leases,
            Func<ISrHostCommandBuffer> createBuffer, ISrHostHandoffExecutor executor, ISrNativeRetirement retirement,
            in SrKeyV1 key, Func<bool> pollHostResourcesReleased)
            : this(native, leases, createBuffer, executor)
        {
            if (!NativeSR.SameHeader(key.header, NativeSR.Header<SrKeyV1>()) || key.sessionGeneration == 0 ||
                key.deviceGeneration == 0 || key.resourceGeneration == 0 ||
                key.viewportId == 0 || key.featureKind != 1)
                throw new ArgumentException("Expected a reserved SR viewport key.", nameof(key));
            m_Key = key;
            m_Retirement = retirement ?? throw new ArgumentNullException(nameof(retirement));
            m_PollHostResourcesReleased = pollHostResourcesReleased ?? throw new ArgumentNullException(nameof(pollHostResourcesReleased));
        }

        internal DlssSRHostSubmission(ISrNativeDispatchAdapter native, DlssSRResourceLeaseTable leases,
            Func<ISrHostCommandBuffer> createBuffer, ISrHostHandoffExecutor executor, ISrNativeRetirement retirement,
            in SrKeyV1 key, SrOwnedViewportTextures textures)
            : this(native, leases, createBuffer, executor, retirement, in key,
                (textures ?? throw new ArgumentNullException(nameof(textures))).PollReleased)
        {
            m_OwnedTextures = textures;
        }

        internal DlssSRHostSubmission(DlssSRResourceLeaseTable leases, Func<ISrHostCommandBuffer> createBuffer,
            ISrHostHandoffExecutor executor, in SrKeyV1 key, SrOwnedViewportTextures textures)
            : this(new SrNativeFrameDispatch(in key, leases), leases, createBuffer, executor, new SrNativeRetirement(), in key, textures)
        {
        }

        public DlssSRResourceLeaseTable Leases => m_Leases;
        public bool Accepting => !m_Disposed && !m_Stopped && m_RetirementClock == null;
        internal bool RetirementTimedOut { get; private set; }
        public bool Quarantined => m_Stopped;

        internal bool CanStage(int cameraId, uint viewId, in SrCapabilitySnapshot capability) =>
            Accepting && !m_FrameHandoff && m_Prepared.Count == 0 && m_OwnedTextures != null &&
            cameraId == m_Key.cameraId && viewId == m_Key.viewId && m_Key.sessionGeneration == capability.SessionGeneration &&
            m_Key.deviceGeneration == capability.DeviceGeneration;

        internal ulong ResourceGeneration => m_Key.resourceGeneration;
        internal SrOwnedViewportTextures OwnedTextures => m_OwnedTextures;

        public bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource,
            out SrResourceBinding binding)
        {
            binding = default;
            return Accepting && (m_Retirement == null || (request.ViewId == m_Key.viewId &&
                request.ResourceGeneration == m_Key.resourceGeneration)) &&
                (m_OwnedTextures == null || m_OwnedTextures.Matches(request.Slot, in resource)) &&
                m_Leases.TryBind(in request, in resource, out binding);
        }

        public bool TryRetireResourceLease(ulong leaseId) => !m_Disposed && m_Leases.TryRetire(leaseId);

        public bool TryPrepare(in SrFrameSnapshot frame, out SrHostPreparedBatch batch, out SrOutcomeSnapshot outcome)
        {
            batch = null;
            outcome = default;
            if (m_Stopped)
            {
                outcome = Fault(frame.FrameId, 0, SrHandoff.Unknown, SrApiResult.InvalidState);
                return false;
            }
            if (m_Disposed || m_RetirementClock != null || m_FrameHandoff || m_PendingGraphBatch != null)
            {
                outcome = Reject(frame.FrameId, SrApiResult.Unavailable);
                return false;
            }
            var invalid = SrFrameRules.Validate(in frame);
            if (invalid != SrApiResult.Ok)
            {
                outcome = Reject(frame.FrameId, invalid);
                return false;
            }
            if (!TryVerifyLeases(in frame, out var leaseIds, out var leaseFailure))
            {
                outcome = Reject(frame.FrameId, leaseFailure);
                return false;
            }

            if ((m_Retirement != null && (frame.CameraId != m_Key.cameraId || frame.ViewId != m_Key.viewId ||
                frame.ResourceGeneration != m_Key.resourceGeneration)) || !m_Leases.TryPin(leaseIds))
            {
                outcome = Reject(frame.FrameId, SrApiResult.StaleIdentity);
                return false;
            }

            bool prepared;
            SrHostDispatchTicket ticket;
            SrApiResult prepareFailure;
            m_FrameHandoff = true;
            try
            {
                prepared = m_Native.TryPrepare(in frame, out ticket, out prepareFailure);
            }
            catch (Exception)
            {
                Quarantine(leaseIds);
                Stop();
                outcome = Fault(frame.FrameId, 0, SrHandoff.Unknown, SrApiResult.Internal);
                return false;
            }
            finally
            {
                m_FrameHandoff = false;
            }
            if (!prepared)
            {
                m_Leases.RetirePinned(leaseIds);
                outcome = Reject(frame.FrameId, prepareFailure == SrApiResult.Ok ? SrApiResult.InvalidState : prepareFailure);
                return false;
            }
            if (!ticket.Valid)
            {
                Quarantine(leaseIds);
                Stop();
                outcome = Fault(frame.FrameId, ticket.BatchId, SrHandoff.Unknown, SrApiResult.InvalidState);
                return false;
            }
            batch = new SrHostPreparedBatch(in frame, in ticket, leaseIds);
            m_Prepared.Add(batch);
            return true;
        }

        public bool TryRecord(SrHostPreparedBatch batch, out SrOutcomeSnapshot outcome)
        {
            if (!Accepting || m_FrameHandoff || batch == null || !m_Prepared.Contains(batch) || batch.State != SrHostBatchState.Prepared)
            {
                outcome = Reject(batch?.Frame.FrameId ?? 0, SrApiResult.InvalidState);
                return false;
            }
            m_FrameHandoff = true;
            try
            {
                return Record(batch, out outcome);
            }
            finally
            {
                m_FrameHandoff = false;
            }
        }

        bool Record(SrHostPreparedBatch batch, out SrOutcomeSnapshot outcome)
        {
            ISrHostCommandBuffer buffer;
            try
            {
                buffer = m_CreateBuffer();
                if (buffer == null)
                    return CancelPrepared(batch, SrApiResult.Internal, out outcome);
                batch.CommandBuffer = buffer;
                buffer.IssuePluginEventAndData(batch.Ticket.Callback, batch.Ticket.EventId,
                    new IntPtr(batch.Ticket.DispatchTicket));
            }
            catch (Exception)
            {
                return CancelPrepared(batch, SrApiResult.Internal, out outcome);
            }
            batch.State = SrHostBatchState.Recorded;
            outcome = default;
            return true;
        }

        public bool TryExecuteHandoff(SrHostPreparedBatch batch, out SrOutcomeSnapshot outcome)
        {
            if (!Accepting || m_FrameHandoff || batch == null || !m_Prepared.Contains(batch) ||
                batch.State != SrHostBatchState.Recorded || batch.CommandBuffer == null)
            {
                outcome = Reject(batch?.Frame.FrameId ?? 0, SrApiResult.InvalidState);
                return false;
            }
            m_FrameHandoff = true;
            try
            {
                return ExecuteHandoff(batch, out outcome);
            }
            finally
            {
                m_FrameHandoff = false;
            }
        }

        bool ExecuteHandoff(SrHostPreparedBatch batch, out SrOutcomeSnapshot outcome)
        {
            bool begun;
            try
            {
                begun = m_Native.TryBeginHandoff(in batch.Ticket);
            }
            catch (Exception)
            {
                FaultStatement(batch);
                outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Unknown, SrApiResult.Internal);
                return false;
            }
            if (!begun)
            {
                return CancelPrepared(batch, SrApiResult.InvalidState, out outcome);
            }
            if (!batch.Handoff.TryBegin())
            {
                FaultStatement(batch);
                outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Unknown, SrApiResult.InvalidState);
                return false;
            }

            try
            {
                m_Executor.Execute(batch.CommandBuffer);
            }
            catch (Exception)
            {
                // Handoff result is unknown: stop intake, keep leases, never cancel or resend.
                FaultStatement(batch);
                batch.State = SrHostBatchState.Unknown;
                outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Unknown, SrApiResult.Internal);
                return false;
            }
            finally
            {
                ReleaseBuffer(batch);
            }

            batch.Handoff.TryObserveDispatch();
            bool completed;
            try
            {
                completed = m_Native.TryCompleteHandoff(in batch.Ticket, SrHandoff.Handed);
            }
            catch (Exception)
            {
                completed = false;
            }
            m_Prepared.Remove(batch);
            if (!completed)
            {
                // The batch was handed off, but the Native state contradicts the completed handoff.
                Stop();
                Quarantine(batch.LeaseIds);
                batch.State = SrHostBatchState.Handed;
                outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Handed, SrApiResult.InvalidState);
                return false;
            }
            m_HandedLeases.Add(batch.LeaseIds);
            batch.State = SrHostBatchState.Handed;
            outcome = new SrOutcomeSnapshot(true, batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Handed,
                SrOutcome.Pending, SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Ok, 0);
            return true;
        }

        public bool TryCancelUnhanded(SrHostPreparedBatch batch)
        {
            if (!Accepting || m_FrameHandoff || batch == null || !m_Prepared.Contains(batch))
                return false;
            m_FrameHandoff = true;
            try
            {
                return CancelUnhanded(batch);
            }
            finally
            {
                m_FrameHandoff = false;
            }
        }

        bool CancelUnhanded(SrHostPreparedBatch batch)
        {
            m_Prepared.Remove(batch);
            ReleaseBuffer(batch);
            bool cancelled;
            try
            {
                cancelled = m_Native.TryCancelUnhanded(in batch.Ticket);
            }
            catch (Exception)
            {
                cancelled = false;
            }
            if (!cancelled)
            {
                Quarantine(batch.LeaseIds);
                Stop();
                batch.State = SrHostBatchState.Unknown;
                return false;
            }
            m_Leases.RetirePinned(batch.LeaseIds);
            batch.State = SrHostBatchState.Cancelled;
            return true;
        }

        internal SrApiResult PollRetirement(TimeSpan timeout)
        {
            if (m_ReleaseAcked)
                return SrApiResult.Ok;
            if (m_AdvancingRetirement || m_FrameHandoff)
                return SrApiResult.Busy;
            if (m_Retirement == null)
                return SrApiResult.Unavailable;
            if (m_RetirementFailed || m_Disposed || (m_Stopped && !m_RecoveryRetire))
                return m_RetirementResult == SrApiResult.Ok ? SrApiResult.InvalidState : m_RetirementResult;

            if (m_RetirementClock == null)
            {
                if (timeout <= TimeSpan.Zero)
                    return SrApiResult.InvalidArgument;
                m_RetirementTimeout = timeout;
                m_RetirementClock = Stopwatch.StartNew();
            }
            if (m_RetirementClock.Elapsed >= m_RetirementTimeout)
            {
                RetirementTimedOut = true;
                return FaultRetirement(SrApiResult.Busy);
            }

            m_AdvancingRetirement = true;
            try
            {
                return AdvanceRetirement();
            }
            catch (Exception)
            {
                return FaultRetirement(SrApiResult.Internal);
            }
            finally
            {
                m_AdvancingRetirement = false;
            }
        }

        SrApiResult AdvanceRetirement()
        {
            if (!m_RetirementBegun)
            {
                var begin = m_Retirement.Begin(in m_Key);
                if (begin == SrApiResult.Pending)
                    return begin;
                if (begin != SrApiResult.Ok)
                    return FaultRetirement(begin);
                m_RetirementBegun = true;
                foreach (var batch in new List<SrHostPreparedBatch>(m_Prepared))
                    if (!CancelUnhanded(batch))
                        return FaultRetirement(SrApiResult.InvalidState);
            }

            if (m_ReleaseTicket == 0)
            {
                var prepared = m_Retirement.PrepareRelease(in m_Key, out int ticket);
                if (prepared == SrApiResult.Pending || prepared == SrApiResult.Busy)
                    return SrApiResult.Pending;
                if (prepared != SrApiResult.Ok || ticket <= 0)
                    return FaultRetirement(prepared == SrApiResult.Ok ? SrApiResult.InvalidState : prepared);
                m_ReleaseTicket = ticket;
                var handed = DispatchLifecycle(SrNativeRetirement.ReleaseEvent, ticket);
                if (handed != SrApiResult.Ok)
                    return FaultRetirement(handed);
            }

            if (m_Receipt.releaseTicket == 0)
            {
                var result = ReadReleaseReceipt();
                if (result != SrApiResult.Ok)
                    return result;
            }
            if (m_RetirementClock.Elapsed >= m_RetirementTimeout)
            {
                RetirementTimedOut = true;
                return FaultRetirement(SrApiResult.Busy);
            }
            if (m_Disposed)
                return FaultRetirement(SrApiResult.InvalidState);
            if (!m_PollHostResourcesReleased())
                return SrApiResult.Pending;
            if (m_Disposed)
                return FaultRetirement(SrApiResult.InvalidState);
            var ack = m_Retirement.Acknowledge(in m_Receipt);
            if (ack != SrApiResult.Ok)
                return FaultRetirement(ack);
            foreach (var ids in m_HandedLeases)
                m_Leases.RetirePinned(ids);
            m_HandedLeases.Clear();
            m_ReleaseAcked = true;
            return SrApiResult.Ok;
        }

        SrApiResult ReadReleaseReceipt()
        {
            var receipt = new SrReceiptV1 { header = NativeSR.Header<SrReceiptV1>() };
            var received = m_Retirement.GetReceipt(in m_Key, m_ReleaseTicket, ref receipt);
            if (received == SrApiResult.Pending || received == SrApiResult.Busy)
                return SrApiResult.Pending;
            if (received != SrApiResult.Ok)
                return FaultRetirement(received);
            if (!NativeSR.SameHeader(receipt.header, NativeSR.Header<SrReceiptV1>()) || !NativeSR.SameKey(in receipt.key, in m_Key) ||
                receipt.releaseTicket != m_ReleaseTicket || receipt.reserved != 0)
                return FaultRetirement(SrApiResult.StaleIdentity);
            if (receipt.completed == ulong.MaxValue)
                return FaultRetirement(SrApiResult.DeviceLost);
            if (receipt.releaseTarget == 0 || receipt.lastWorkTarget > receipt.releaseTarget || receipt.completed < receipt.releaseTarget)
                return FaultRetirement(SrApiResult.InvalidState);

            m_Receipt = receipt;
            return SrApiResult.Ok;
        }

        internal SrApiResult PollSessionClose(TimeSpan timeout, out SrCloseV1 result)
        {
            result = m_Close;
            if (result.closeTicket != 0)
                return SrApiResult.Ok;
            if (m_AdvancingRetirement || m_FrameHandoff)
                return SrApiResult.Busy;
            if (m_Stopped || m_Disposed)
                return m_RetirementResult == SrApiResult.Ok ? SrApiResult.InvalidState : m_RetirementResult;
            if (!m_ReleaseAcked)
                return SrApiResult.Pending;
            if (m_CloseClock == null)
            {
                if (timeout <= TimeSpan.Zero)
                    return SrApiResult.InvalidArgument;
                m_CloseTimeout = timeout;
                m_CloseClock = Stopwatch.StartNew();
            }
            if (m_CloseClock.Elapsed >= m_CloseTimeout)
                return FaultRetirement(SrApiResult.Busy);

            m_AdvancingRetirement = true;
            try
            {
                if (m_CloseTicket == 0)
                {
                    var prepared = m_Retirement.PrepareClose(m_Key.sessionGeneration, m_Key.deviceGeneration, out var ticket);
                    if (prepared == SrApiResult.Pending || prepared == SrApiResult.Busy)
                        return SrApiResult.Pending;
                    if (prepared != SrApiResult.Ok || ticket <= 0)
                        return FaultRetirement(prepared == SrApiResult.Ok ? SrApiResult.InvalidState : prepared);
                    m_CloseTicket = ticket;
                    var handed = DispatchLifecycle(SrNativeRetirement.CloseEvent, ticket);
                    if (handed != SrApiResult.Ok)
                        return FaultRetirement(handed);
                }
                var closed = new SrCloseV1 { header = NativeSR.Header<SrCloseV1>() };
                var read = m_Retirement.GetClose(m_Key.sessionGeneration, m_Key.deviceGeneration, m_CloseTicket, ref closed);
                if (read == SrApiResult.Pending || read == SrApiResult.Busy)
                    return SrApiResult.Pending;
                if (read != SrApiResult.Ok)
                    return FaultRetirement(read);
                if (!NativeSR.SameHeader(closed.header, NativeSR.Header<SrCloseV1>()) || closed.sessionGeneration != m_Key.sessionGeneration ||
                    closed.deviceGeneration != m_Key.deviceGeneration || closed.closeTicket != m_CloseTicket)
                    return FaultRetirement(SrApiResult.StaleIdentity);
                if (closed.fenceObserved == ulong.MaxValue)
                    return FaultRetirement(SrApiResult.DeviceLost);
                if (closed.stopStatus != (uint)SrApiResult.Ok || closed.fenceTarget < m_Receipt.releaseTarget ||
                    closed.fenceObserved < closed.fenceTarget || m_Stopped || m_Disposed)
                    return FaultRetirement(SrApiResult.InvalidState);
                if (m_CloseClock.Elapsed >= m_CloseTimeout)
                    return FaultRetirement(SrApiResult.Busy);
                result = m_Close = closed;
                if (m_Retirement is SrNativeRetirement)
                    NativeSR.ObserveUnitySessionClose(in closed);
                return SrApiResult.Ok;
            }
            catch (Exception)
            {
                return FaultRetirement(SrApiResult.Internal);
            }
            finally
            {
                m_AdvancingRetirement = false;
            }
        }

        SrApiResult DispatchLifecycle(uint kind, int ticket)
        {
            var callbackResult = m_Retirement.GetEvent(kind, out var callback, out var eventId);
            if (callbackResult != SrApiResult.Ok)
                return callbackResult;
            if (callback == IntPtr.Zero || eventId <= 0)
                return SrApiResult.InvalidState;
            var dispatch = new SrDispatchV1
            {
                header = NativeSR.Header<SrDispatchV1>(), sessionGeneration = m_Key.sessionGeneration,
                deviceGeneration = m_Key.deviceGeneration, dispatchTicket = ticket, eventKind = kind
            };
            var buffer = m_CreateBuffer();
            if (buffer == null)
                return SrApiResult.Internal;
            try
            {
                buffer.IssuePluginEventAndData(callback, eventId, new IntPtr(ticket));
                var begun = m_Retirement.BeginHandoff(in dispatch);
                if (begun != SrApiResult.Ok)
                    return begun;
                try
                {
                    m_Executor.Execute(buffer);
                }
                catch (Exception)
                {
                    m_Retirement.CompleteHandoff(in dispatch, SrHandoff.Unknown);
                    throw;
                }
                return m_Retirement.CompleteHandoff(in dispatch, SrHandoff.Handed);
            }
            finally
            {
                ReleaseBuffer(buffer);
            }
        }

        SrApiResult FaultRetirement(SrApiResult failure)
        {
            m_RetirementFailed = true;
            m_RecoveryRetire = false;
            Stop();
            return m_RetirementResult = failure == SrApiResult.Pending ? SrApiResult.InvalidState : failure;
        }

        internal SrApiResult PollRecordedFrame(SrHostPreparedBatch batch, out SrOutcomeSnapshot outcome)
        {
            outcome = default;
            if (!Accepting || m_FrameHandoff || batch == null || batch.State != SrHostBatchState.Handed ||
                !m_HandedLeases.Contains(batch.LeaseIds))
                return SrApiResult.InvalidState;
            if (!(m_Native is SrNativeFrameDispatch native))
                return SrApiResult.Unavailable;
            SrApiResult status;
            try
            {
                status = native.PollRecordedResult(in batch.Ticket, out outcome);
            }
            catch (Exception)
            {
                status = SrApiResult.Internal;
            }
            if (status != SrApiResult.Ok && status != SrApiResult.Pending)
            {
                StopForRecordedFault(status);
                outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Handed, status);
            }
            return status;
        }

        // Graph main-buffer submission: the caller records the native frame event into its own
        // command buffer after the frame's producers, so GPU ordering is preserved without an
        // immediate Graphics.ExecuteCommandBuffer handoff. The prior graph frame is polled before
        // a new native frame is prepared.
        public SrOutcomeSnapshot SubmitGraphFrame(in SrFrameSnapshot frame, Action<IntPtr, int, IntPtr> recordEvent,
            out bool handed)
        {
            handed = false;
            if (recordEvent == null)
                return Reject(frame.FrameId, SrApiResult.InvalidArgument);
            if (m_Stopped)
                return Fault(frame.FrameId, 0, SrHandoff.Unknown, SrApiResult.InvalidState);
            if (m_Disposed || m_RetirementClock != null)
                return Reject(frame.FrameId, SrApiResult.Unavailable);
            if (m_PendingGraphBatch != null)
            {
                var pending = m_PendingGraphBatch;
                var polled = PollRecordedFrame(pending, out var completed);
                if (polled == SrApiResult.Pending)
                    return Reject(frame.FrameId, SrApiResult.Busy);
                m_PendingGraphBatch = null;
                if (polled != SrApiResult.Ok)
                    return completed;
            }
            if (!TryPrepare(in frame, out var batch, out var outcome))
                return outcome;
            m_FrameHandoff = true;
            try
            {
                try
                {
                    recordEvent(batch.Ticket.Callback, batch.Ticket.EventId,
                        new IntPtr(batch.Ticket.DispatchTicket));
                }
                catch (Exception)
                {
                    CancelPrepared(batch, SrApiResult.Internal, out outcome);
                    return outcome;
                }
                batch.State = SrHostBatchState.Recorded;
                bool begun;
                try { begun = m_Native.TryBeginHandoff(in batch.Ticket); }
                catch (Exception)
                {
                    FaultStatement(batch);
                    outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Unknown, SrApiResult.Internal);
                    return outcome;
                }
                if (!begun)
                {
                    CancelPrepared(batch, SrApiResult.InvalidState, out outcome);
                    return outcome;
                }
                if (!batch.Handoff.TryBegin())
                {
                    FaultStatement(batch);
                    outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Unknown, SrApiResult.InvalidState);
                    return outcome;
                }
                batch.Handoff.TryObserveDispatch();
                bool completedHandoff;
                try { completedHandoff = m_Native.TryCompleteHandoff(in batch.Ticket, SrHandoff.Handed); }
                catch (Exception) { completedHandoff = false; }
                m_Prepared.Remove(batch);
                if (!completedHandoff)
                {
                    Stop();
                    Quarantine(batch.LeaseIds);
                    batch.State = SrHostBatchState.Handed;
                    outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Handed, SrApiResult.InvalidState);
                    return outcome;
                }
                m_HandedLeases.Add(batch.LeaseIds);
                batch.State = SrHostBatchState.Handed;
                m_PendingGraphBatch = batch;
                handed = true;
                outcome = new SrOutcomeSnapshot(true, batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Handed,
                    SrOutcome.Pending, SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Ok, 0);
                return outcome;
            }
            finally
            {
                m_FrameHandoff = false;
            }
        }

        public SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame)
        {
            if (!TryPrepare(in frame, out var batch, out var outcome))
                return outcome;
            if (!TryRecord(batch, out outcome))
                return outcome;
            if (!TryExecuteHandoff(batch, out outcome))
                return outcome;
            if (m_Native is SrNativeFrameDispatch)
            {
                // The host executes the private command buffer synchronously during the handoff, so the
                // native per-frame decision is available before this call returns. GPU completion stays
                // a retirement/readback fence, not a same-frame consumption wait.
                var polled = PollRecordedFrame(batch, out var completed);
                if (polled == SrApiResult.Ok)
                    return completed;
                if (polled != SrApiResult.Pending)
                    return completed;
            }
            return outcome;
        }

        bool CancelPrepared(SrHostPreparedBatch batch, SrApiResult failure, out SrOutcomeSnapshot outcome)
        {
            outcome = CancelUnhanded(batch)
                ? Reject(batch.Frame.FrameId, failure)
                : Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Unknown, failure);
            return false;
        }

        bool TryVerifyLeases(in SrFrameSnapshot frame, out ulong[] leaseIds, out SrApiResult failure)
        {
            leaseIds = null;
            failure = SrApiResult.Ok;
            var ids = new ulong[6];
            int count = 0;
            for (uint slotValue = (uint)SrResourceSlot.InputColor; slotValue <= (uint)SrResourceSlot.BiasHint; ++slotValue)
            {
                var slot = (SrResourceSlot)slotValue;
                var binding = BindingOf(in frame, slot);
                bool required = slotValue <= (uint)SrResourceSlot.MotionVectors;
                if (binding.LeaseId == 0)
                {
                    if (required)
                    {
                        failure = SrApiResult.InvalidArgument;
                        return false;
                    }
                    continue;
                }
                if (!m_Leases.TryGet(binding.LeaseId, out var view) || view.IsQuarantined ||
                    view.Request.Slot != slot || view.Request.FrameId != frame.FrameId ||
                    view.Request.ViewId != frame.ViewId || view.Request.ResourceGeneration != frame.ResourceGeneration ||
                    view.Binding.LeaseId != binding.LeaseId || view.Binding.X != binding.X || view.Binding.Y != binding.Y ||
                    view.Binding.Width != binding.Width || view.Binding.Height != binding.Height ||
                    view.Binding.LogicalDxgi != binding.LogicalDxgi ||
                    (m_OwnedTextures != null && !m_OwnedTextures.Matches(slot, view.Resource)))
                {
                    failure = SrApiResult.StaleIdentity;
                    return false;
                }
                ids[count++] = binding.LeaseId;
            }
            if (!m_Leases.TryGet(frame.OutputColor.LeaseId, out var output))
            {
                failure = SrApiResult.StaleIdentity;
                return false;
            }
            ulong outputPointer = unchecked((ulong)output.Resource.NativeResource.ToInt64());
            for (uint slotValue = (uint)SrResourceSlot.InputColor; slotValue <= (uint)SrResourceSlot.MotionVectors; ++slotValue)
            {
                if (slotValue == (uint)SrResourceSlot.OutputColor)
                    continue;
                var binding = BindingOf(in frame, (SrResourceSlot)slotValue);
                if (!m_Leases.TryGet(binding.LeaseId, out var input))
                {
                    failure = SrApiResult.StaleIdentity;
                    return false;
                }
                if (unchecked((ulong)input.Resource.NativeResource.ToInt64()) == outputPointer)
                {
                    failure = SrApiResult.InvalidArgument;
                    return false;
                }
            }
            leaseIds = new ulong[count];
            Array.Copy(ids, leaseIds, count);
            return true;
        }

        static SrResourceBinding BindingOf(in SrFrameSnapshot frame, SrResourceSlot slot)
        {
            switch (slot)
            {
                case SrResourceSlot.InputColor: return frame.InputColor;
                case SrResourceSlot.OutputColor: return frame.OutputColor;
                case SrResourceSlot.Depth: return frame.Depth;
                case SrResourceSlot.MotionVectors: return frame.MotionVectors;
                case SrResourceSlot.Exposure: return frame.Exposure;
                case SrResourceSlot.BiasHint: return frame.BiasHint;
                default: return default;
            }
        }

        void FaultStatement(SrHostPreparedBatch batch)
        {
            m_Prepared.Remove(batch);
            ReleaseBuffer(batch);
            Quarantine(batch.LeaseIds);
            batch.State = SrHostBatchState.Unknown;
            Stop();
        }

        void ReleaseBuffer(SrHostPreparedBatch batch)
        {
            if (batch.CommandBuffer != null)
                ReleaseBuffer(batch.CommandBuffer);
            batch.CommandBuffer = null;
        }

        static void ReleaseBuffer(ISrHostCommandBuffer buffer)
        {
            if (buffer == null)
                return;
            try
            {
                buffer.Release();
            }
            catch (Exception)
            {
                // Local buffer cleanup cannot change handoff proof.
            }
        }

        void Quarantine(ulong[] leaseIds)
        {
            foreach (var leaseId in leaseIds)
                m_Leases.TryQuarantine(leaseId);
        }

        internal void StopForRecordedFault(SrApiResult status)
        {
            Stop();
            m_RecoveryRetire = status == SrApiResult.InvalidArgument || status == SrApiResult.SdkError;
        }

        void Stop()
        {
            m_Stopped = true;
            foreach (var ids in m_HandedLeases)
                Quarantine(ids);
            foreach (var batch in m_Prepared)
                Quarantine(batch.LeaseIds);
        }

        static SrOutcomeSnapshot Reject(ulong frameId, SrApiResult failure) =>
            new SrOutcomeSnapshot(true, frameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected, SrDisposition.None,
                SrSdkObservation.NoCall, failure == SrApiResult.Ok ? SrApiResult.InvalidState : failure, 0);

        static SrOutcomeSnapshot Fault(ulong frameId, ulong batchId, SrHandoff handoff, SrApiResult failure) =>
            new SrOutcomeSnapshot(true, frameId, batchId, handoff, SrOutcome.Faulted, SrDisposition.SuppressConsumption,
                SrSdkObservation.NoCall, failure, 0);

        public void Dispose()
        {
            m_Disposed = true;
            m_PendingGraphBatch = null;
            if (!m_ReleaseAcked && (m_Retirement != null || m_Prepared.Count != 0 || m_HandedLeases.Count != 0))
                Stop();
        }
    }
}
