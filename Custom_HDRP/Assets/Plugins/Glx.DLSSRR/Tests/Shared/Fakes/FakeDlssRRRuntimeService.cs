using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Tests.Fakes
{
    public sealed class FakeDlssRRRuntimeService : IDlssRRRuntimeService
    {
        private readonly IDlssRRBackend backend;
        private readonly System.Collections.Generic.Dictionary<int, DlssRRServiceSnapshot> snapshots =
            new System.Collections.Generic.Dictionary<int, DlssRRServiceSnapshot>();
        private DlssRRContentProfileSnapshot profile;
        private bool hasProfile;

        public FakeDlssRRRuntimeService(IDlssRRBackend backend)
        {
            this.backend = backend;
        }

        public DlssRRRequestedMode RequestedMode { get; set; }
        public DlssRRQualityMode RequestedQuality { get; set; } = DlssRRQualityMode.Quality;
        public DlssRRPreset RequestedPreset { get; set; } = DlssRRPreset.Default;

        public void SetCoverageProfile(DlssRRContentProfileSnapshot value)
        {
            profile = value;
            hasProfile = true;
        }

        public bool QuerySupport(out int failureCode, out string reason)
        {
            return backend.QuerySupport(out failureCode, out reason);
        }

        public bool TryGetOptimalSettings(uint outputWidth, uint outputHeight, DlssRRQualityMode mode, out uint renderWidth, out uint renderHeight, out int failureCode, out string reason)
        {
            return backend.TryGetOptimalSettings(outputWidth, outputHeight, mode, out renderWidth, out renderHeight, out failureCode, out reason);
        }

        public bool TryGetCoverageProfile(int cameraId, out DlssRRContentProfileSnapshot coverageProfile, out int failureCode, out string reason)
        {
            coverageProfile = profile;
            failureCode = hasProfile ? 0 : 1;
            reason = hasProfile ? string.Empty : "No fake content profile configured";
            return hasProfile;
        }

        public bool TryGetVram(int cameraId, out ulong estimatedVramBytes, out int failureCode, out string reason)
        {
            return backend.TryGetVram(cameraId, out estimatedVramBytes, out failureCode, out reason);
        }

        public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
        {
            return backend.TryQueueViewportCommand(command, cameraId, viewport, out ticket, out failureCode, out reason);
        }

        public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
        {
            return backend.TryQueueFrame(submission, out ticket, out failureCode, out reason);
        }

        public bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome, out int failureCode, out string reason)
        {
            return backend.TryGetSubmissionResult(submissionId, out outcome, out failureCode, out reason);
        }

        public DlssRRServiceSnapshot GetCameraSnapshot(int cameraId)
        {
            snapshots.TryGetValue(cameraId, out var snapshot);
            return new DlssRRServiceSnapshot(RequestedMode, snapshot.ActiveMode, snapshot.Availability,
                snapshot.LastExecutionOutcome, snapshot.LastCompletedFrame, snapshot.FailureCode,
                snapshot.FailureReason ?? string.Empty, snapshot.Revision, snapshot.EstimatedVramBytes);
        }

        public void RequestResetHistory(int cameraId)
        {
            var snapshot = GetCameraSnapshot(cameraId);
            snapshots[cameraId] = new DlssRRServiceSnapshot(RequestedMode, snapshot.ActiveMode, snapshot.Availability, snapshot.LastExecutionOutcome, snapshot.LastCompletedFrame, snapshot.FailureCode, snapshot.FailureReason, snapshot.Revision + 1, snapshot.EstimatedVramBytes);
        }

        public void RequestRetry(int cameraId)
        {
            var snapshot = GetCameraSnapshot(cameraId);
            snapshots[cameraId] = new DlssRRServiceSnapshot(RequestedMode, DlssRRActiveMode.Off, DlssRRAvailability.Ready, DlssRRExecutionOutcome.NotSubmitted, snapshot.LastCompletedFrame, 0, string.Empty, snapshot.Revision + 1, snapshot.EstimatedVramBytes);
        }

        public void ReportCameraState(int cameraId, DlssRRActiveMode activeMode, DlssRRAvailability availability, DlssRRExecutionOutcome outcome, int failureCode, string reason)
        {
            var snapshot = GetCameraSnapshot(cameraId);
            snapshots[cameraId] = new DlssRRServiceSnapshot(RequestedMode, activeMode, availability, outcome, snapshot.LastCompletedFrame, failureCode, reason, snapshot.Revision, snapshot.EstimatedVramBytes);
        }
    }
}
