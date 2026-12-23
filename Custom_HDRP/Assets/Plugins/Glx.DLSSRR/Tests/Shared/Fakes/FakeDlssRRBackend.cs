using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Tests.Fakes
{
    public sealed class FakeDlssRRBackend : IDlssRRBackend
    {
        public bool InitializeSucceeds { get; set; } = true;
        public bool SupportQuerySucceeds { get; set; } = true;
        public bool QueueSucceeds { get; set; } = true;
        public uint RenderWidth { get; set; }
        public uint RenderHeight { get; set; }
        public ulong EstimatedVramBytes { get; set; }
        public DlssRRRenderEventTicket Ticket { get; set; }
        public DlssRRExecutionOutcome SubmissionOutcome { get; set; } = DlssRRExecutionOutcome.Queued;
        public int FailureCode { get; set; }
        public string FailureReason { get; set; } = string.Empty;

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

        public bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome, out int failureCode, out string reason)
        {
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
