using System;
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

        public SrHostDispatchTicket(ulong batchId, int dispatchTicket, uint opMask, IntPtr callback, int eventId)
        {
            BatchId = batchId;
            DispatchTicket = dispatchTicket;
            OpMask = opMask;
            Callback = callback;
            EventId = eventId;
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
        public readonly ulong[] LeaseIds;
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
        bool m_Disposed, m_Stopped;

        public DlssSRHostSubmission(ISrNativeDispatchAdapter native, DlssSRResourceLeaseTable leases,
            Func<ISrHostCommandBuffer> createBuffer, ISrHostHandoffExecutor executor)
        {
            m_Native = native ?? throw new ArgumentNullException(nameof(native));
            m_Leases = leases ?? throw new ArgumentNullException(nameof(leases));
            m_CreateBuffer = createBuffer ?? throw new ArgumentNullException(nameof(createBuffer));
            m_Executor = executor ?? throw new ArgumentNullException(nameof(executor));
        }

        public DlssSRResourceLeaseTable Leases => m_Leases;
        public bool Accepting => !m_Disposed && !m_Stopped;
        public bool Quarantined => m_Stopped;

        public bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource,
            out SrResourceBinding binding)
        {
            binding = default;
            return Accepting && m_Leases.TryBind(in request, in resource, out binding);
        }

        public bool TryRetireResourceLease(ulong leaseId) => !m_Disposed && m_Leases.TryRetire(leaseId);

        public bool TryPrepare(in SrFrameSnapshot frame, out SrHostPreparedBatch batch, out SrOutcomeSnapshot outcome)
        {
            batch = null;
            outcome = default;
            if (m_Disposed)
            {
                outcome = Reject(frame.FrameId, SrApiResult.Unavailable);
                return false;
            }
            if (m_Stopped)
            {
                outcome = Fault(frame.FrameId, 0, SrHandoff.Unknown, SrApiResult.InvalidState);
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

            bool prepared = false;
            SrHostDispatchTicket ticket = default;
            SrApiResult prepareFailure = SrApiResult.Ok;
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
            if (!prepared)
            {
                Retire(leaseIds);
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
            return true;
        }

        public bool TryRecord(SrHostPreparedBatch batch, out SrOutcomeSnapshot outcome)
        {
            outcome = default;
            if (batch == null || batch.State != SrHostBatchState.Prepared)
            {
                outcome = Reject(batch?.Frame.FrameId ?? 0, SrApiResult.InvalidState);
                return false;
            }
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
            outcome = default;
            if (batch == null || batch.State != SrHostBatchState.Recorded || batch.CommandBuffer == null)
            {
                outcome = Reject(batch?.Frame.FrameId ?? 0, SrApiResult.InvalidState);
                return false;
            }

            bool begun = false;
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
            if (!completed)
            {
                // The batch was handed off, but the Native state contradicts the completed handoff.
                m_Stopped = true;
                Quarantine(batch.LeaseIds);
                batch.State = SrHostBatchState.Handed;
                outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Handed, SrApiResult.InvalidState);
                return false;
            }
            batch.State = SrHostBatchState.Handed;
            outcome = new SrOutcomeSnapshot(true, batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Handed,
                SrOutcome.Pending, SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Ok, 0);
            return true;
        }

        public bool TryCancelUnhanded(SrHostPreparedBatch batch)
        {
            if (batch == null ||
                (batch.State != SrHostBatchState.Prepared && batch.State != SrHostBatchState.Recorded))
                return false;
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
                m_Stopped = true;
                batch.State = SrHostBatchState.Unknown;
                return false;
            }
            Retire(batch.LeaseIds);
            batch.State = SrHostBatchState.Cancelled;
            return true;
        }

        public SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame)
        {
            if (!TryPrepare(in frame, out var batch, out var outcome))
                return outcome;
            if (!TryRecord(batch, out outcome))
                return outcome;
            TryExecuteHandoff(batch, out outcome);
            return outcome;
        }

        bool CancelPrepared(SrHostPreparedBatch batch, SrApiResult failure, out SrOutcomeSnapshot outcome)
        {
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
                m_Stopped = true;
                batch.State = SrHostBatchState.Unknown;
                outcome = Fault(batch.Frame.FrameId, batch.Ticket.BatchId, SrHandoff.Unknown,
                    failure == SrApiResult.Ok ? SrApiResult.InvalidState : failure);
                return false;
            }
            Retire(batch.LeaseIds);
            batch.State = SrHostBatchState.Cancelled;
            outcome = Reject(batch.Frame.FrameId, failure == SrApiResult.Ok ? SrApiResult.InvalidState : failure);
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
                    view.Binding.LogicalDxgi != binding.LogicalDxgi)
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
            ReleaseBuffer(batch);
            Quarantine(batch.LeaseIds);
            batch.State = SrHostBatchState.Unknown;
            m_Stopped = true;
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

        void Retire(ulong[] leaseIds)
        {
            foreach (var leaseId in leaseIds)
                m_Leases.TryRetire(leaseId);
        }

        void Quarantine(ulong[] leaseIds)
        {
            foreach (var leaseId in leaseIds)
                m_Leases.TryQuarantine(leaseId);
        }

        void Stop() => m_Stopped = true;

        static SrOutcomeSnapshot Reject(ulong frameId, SrApiResult failure) =>
            new SrOutcomeSnapshot(true, frameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected, SrDisposition.None,
                SrSdkObservation.NoCall, failure == SrApiResult.Ok ? SrApiResult.InvalidState : failure, 0);

        static SrOutcomeSnapshot Fault(ulong frameId, ulong batchId, SrHandoff handoff, SrApiResult failure) =>
            new SrOutcomeSnapshot(true, frameId, batchId, handoff, SrOutcome.Faulted, SrDisposition.SuppressConsumption,
                SrSdkObservation.NoCall, failure, 0);

        public void Dispose() => m_Disposed = true;
    }
}
