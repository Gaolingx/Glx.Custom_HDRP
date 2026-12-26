using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Tests.Fakes
{
    public sealed class FakeDlssRRBackend : IDlssRRFrameBatchBackend, IDlssRRRenderSizeRangeBackend
    {
        public bool InitializeSucceeds { get; set; } = true;
        public bool SupportQuerySucceeds { get; set; } = true;
        public bool QueueSucceeds { get; set; } = true;
        public uint RenderWidth { get; set; }
        public uint RenderHeight { get; set; }
        public uint MinRenderWidth { get; set; }
        public uint MinRenderHeight { get; set; }
        public uint MaxRenderWidth { get; set; }
        public uint MaxRenderHeight { get; set; }
        public DlssRRPreset LastOptimalPreset { get; private set; }
        public ulong EstimatedVramBytes { get; set; }
        public DlssRRRenderEventTicket Ticket { get; set; }
        public DlssRRExecutionOutcome SubmissionOutcome { get; set; } = DlssRRExecutionOutcome.Queued;
        public int FailureCode { get; set; }
        public string FailureReason { get; set; } = string.Empty;

        readonly HashSet<DlssRRFrameBatch> reservedBatches = new HashSet<DlssRRFrameBatch>();
        readonly HashSet<int> recordedTickets = new HashSet<int>();
        int issuedBatchTickets;
        public int BatchCapacity { get; set; }
        public int BatchAttempts { get; private set; }
        public int BatchCancellations { get; private set; }
        public int ReservedBatchTickets { get; private set; }
        public int IssuedBatchTickets => issuedBatchTickets;

        public int InitializationAttempts { get; private set; }
        public int ViewportAttempts { get; private set; }
        public int FrameAttempts { get; private set; }
        public uint LastCameraId { get; private set; }
        public DlssRRViewportCommand LastCommand { get; private set; }
        public DlssRRViewportDesc LastViewport { get; private set; }

        public bool TryInitialize(out int failureCode, out string reason)
        {
            InitializationAttempts++;
            return Complete(InitializeSucceeds, out failureCode, out reason);
        }

        public bool QuerySupport(out int failureCode, out string reason)
        {
            return Complete(SupportQuerySucceeds, out failureCode, out reason);
        }

        public bool TryGetOptimalSettings(uint outputWidth, uint outputHeight, DlssRRQualityMode mode, out uint renderWidth, out uint renderHeight, out int failureCode, out string reason)
        {
            renderWidth = RenderWidth;
            renderHeight = RenderHeight;
            return Complete(RenderWidth > 0 && RenderHeight > 0, out failureCode, out reason);
        }

        public bool TryGetOptimalSettingsRange(uint outputWidth, uint outputHeight, DlssRRQualityMode mode, DlssRRPreset preset,
            out uint optimalWidth, out uint optimalHeight, out uint minWidth, out uint minHeight,
            out uint maxWidth, out uint maxHeight, out int failureCode, out string reason)
        {
            optimalWidth = RenderWidth;
            optimalHeight = RenderHeight;
            LastOptimalPreset = preset;
            minWidth = MinRenderWidth != 0 ? MinRenderWidth : RenderWidth;
            minHeight = MinRenderHeight != 0 ? MinRenderHeight : RenderHeight;
            maxWidth = MaxRenderWidth != 0 ? MaxRenderWidth : RenderWidth;
            maxHeight = MaxRenderHeight != 0 ? MaxRenderHeight : RenderHeight;
            return Complete(RenderWidth > 0 && RenderHeight > 0, out failureCode, out reason);
        }

        public bool TryGetVram(int cameraId, out ulong estimatedVramBytes, out int failureCode, out string reason)
        {
            estimatedVramBytes = EstimatedVramBytes;
            return Complete(true, out failureCode, out reason);
        }

        public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
        {
            ViewportAttempts++;
            LastCameraId = cameraId;
            LastCommand = command;
            LastViewport = viewport;
            ticket = QueueSucceeds ? Ticket : default;
            return Complete(QueueSucceeds, out failureCode, out reason);
        }

        public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
        {
            FrameAttempts++;
            ticket = QueueSucceeds ? Ticket : default;
            return Complete(QueueSucceeds, out failureCode, out reason);
        }

        public bool TryCommitFrameBatch(DlssRRFrameBatchRequest request, out DlssRRFrameBatch batch, out int failureCode, out string reason)
        {
            BatchAttempts++;
            int count = request.FirstFrame ? 3 : 1;
            batch = null;
            if (BatchCapacity - ReservedBatchTickets < count)
            {
                failureCode = -1;
                reason = "Fake RR frame batch capacity exhausted.";
                return false;
            }
            batch = new DlssRRFrameBatch(request, request.FirstFrame ? MakeTicket(1) : default,
                request.FirstFrame ? MakeTicket(3) : default, MakeTicket(5));
            reservedBatches.Add(batch);
            ReservedBatchTickets += count;
            return Complete(true, out failureCode, out reason);

            DlssRRRenderEventTicket MakeTicket(int kind) => new DlssRRRenderEventTicket(new IntPtr(1), kind, ++issuedBatchTickets, request.FrameIndex);
        }

        public bool TryCancelUnhandedFrameBatch(DlssRRFrameBatch batch)
        {
            BatchCancellations++;
            if (!reservedBatches.Remove(batch)) return false;
            ReservedBatchTickets -= batch.Request.FirstFrame ? 3 : 1;
            return true;
        }

        public void SimulateRecordedBatch(DlssRRFrameBatch batch)
        {
            if (!reservedBatches.Remove(batch)) throw new InvalidOperationException("Batch is not reserved.");
            ReservedBatchTickets -= batch.Request.FirstFrame ? 3 : 1;
            if (batch.Request.FirstFrame)
            {
                recordedTickets.Add(batch.Create.SubmissionId);
                recordedTickets.Add(batch.Allocate.SubmissionId);
            }
            recordedTickets.Add(batch.Evaluate.SubmissionId);
        }

        public bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome, out int failureCode, out string reason)
        {
            if (recordedTickets.Remove(submissionId))
            {
                outcome = DlssRRExecutionOutcome.Success;
                return Complete(true, out failureCode, out reason);
            }
            outcome = SubmissionOutcome;
            var success = submissionId == Ticket.SubmissionId;
            return Complete(success, out failureCode, out reason);
        }

        private bool Complete(bool success, out int failureCode, out string reason)
        {
            failureCode = success ? 0 : FailureCode;
            reason = success ? string.Empty : FailureReason;
            return success;
        }
    }
}
