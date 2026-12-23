using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    public sealed partial class DLSSRRRuntimeService
    {
        sealed class ViewportOwner
        {
            public readonly State Camera;
            public readonly uint Epoch;
            public bool ReleaseAttempted;
            public bool Accepting => !ReleaseAttempted && Epoch == Camera.Epoch;

            public ViewportOwner(State camera)
            {
                Camera = camera;
                Epoch = camera.Epoch;
            }
        }

        readonly Dictionary<uint, ViewportOwner> viewports = new Dictionary<uint, ViewportOwner>();
        readonly Dictionary<int, (State state, uint epoch, uint frame, RREvent kind, uint viewportId)> pending =
            new Dictionary<int, (State, uint, uint, RREvent, uint)>();

        static RREvent EventFor(DlssRRViewportCommand command)
        {
            switch (command)
            {
                case DlssRRViewportCommand.Create: return RREvent.Create;
                case DlssRRViewportCommand.Allocate: return RREvent.Allocate;
                case DlssRRViewportCommand.Update: return RREvent.Update;
                case DlssRRViewportCommand.Release: return RREvent.Release;
                default: return 0;
            }
        }

        void Fault(State s, DlssRRExecutionOutcome outcome, ref int code, ref string reason)
        {
            Error(ref code, ref reason, RRResult.Internal, outcome == DlssRRExecutionOutcome.QueueFailed ? "Queue failure" : "Execution failure");
            if (s.Latched) return;
            s.Latched = true;
            s.Code = code;
            s.Reason = reason;
            s.Outcome = outcome;
            s.Availability = DlssRRAvailability.Faulted;
            log($"[Glx.DLSSRR] {outcome} submission={s.Submission} code={code}: {reason}");
        }

        public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport,
            out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
        {
            var state = Camera(unchecked((int)cameraId));
            var kind = EventFor(command);
            viewports.TryGetValue(viewport.ViewportId, out var owner);
            if (kind == RREvent.Create)
            {
                if (owner != null)
                    return Reject(RRResult.InvalidArg, "RR viewport is still reserved", out ticket, out failureCode, out reason);
                foreach (var existing in viewports.Values)
                    if (existing.Camera == state)
                        return Reject(RRResult.Pending, "Previous RR viewport has not retired", out ticket, out failureCode, out reason);
            }
            else if (kind == 0 || owner?.Camera != state)
                return Reject(RRResult.InvalidArg, "Invalid viewport command or owner", out ticket, out failureCode, out reason);
            else if (kind == RREvent.Release)
            {
                if (owner.ReleaseAttempted)
                    return Reject(RRResult.Pending, "RR viewport retirement is unconfirmed", out ticket, out failureCode, out reason);
                foreach (var item in pending.Values)
                    if (item.viewportId == viewport.ViewportId)
                        return Reject(RRResult.Pending, "RR viewport has unobserved submissions", out ticket, out failureCode, out reason);
            }
            else if (!owner.Accepting)
                return Reject(RRResult.Pending, "RR viewport intake stopped", out ticket, out failureCode, out reason);

            if (!Queue(state, kind, command, cameraId, viewport, default, out ticket, out failureCode, out reason)) return false;
            if (kind == RREvent.Create) viewports.Add(viewport.ViewportId, new ViewportOwner(state));
            return true;
        }

        static bool Reject(RRResult result, string detail, out DlssRRRenderEventTicket ticket, out int code, out string reason)
        {
            ticket = default;
            code = (int)result;
            reason = detail;
            return false;
        }

        public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
        {
            if (!viewports.TryGetValue(submission.ViewportId, out var owner))
                return Reject(RRResult.InvalidArg, "No camera binding for RR viewport", out ticket, out failureCode, out reason);
            if (!owner.Accepting)
                return Reject(RRResult.Pending, "RR viewport intake stopped", out ticket, out failureCode, out reason);
            return Queue(owner.Camera, RREvent.Evaluate, default, 0, default, submission, out ticket, out failureCode, out reason);
        }

        bool Queue(State state, RREvent kind, DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport,
            DlssRRFrameSubmission frame, out DlssRRRenderEventTicket ticket, out int code, out string reason)
        {
            ticket = default;
            if (disposed || deviceInvalidated) return QuerySupport(out code, out reason);
            if (state.Latched)
            {
                code = state.Code;
                reason = state.Reason;
                return false;
            }
            if (QuerySupport(out code, out reason))
            {
                try
                {
                    uint viewportId = kind == RREvent.Evaluate ? frame.ViewportId : viewport.ViewportId;
                    // A legacy RELEASE attempt has no fence-backed receipt and never unlocks ownership.
                    if (kind == RREvent.Release) viewports[viewportId].ReleaseAttempted = true;
                    bool queued = kind == RREvent.Evaluate
                        ? backend.TryQueueFrame(frame, out ticket, out code, out reason)
                        : backend.TryQueueViewportCommand(command, cameraId, viewport, out ticket, out code, out reason);
                    if (queued && ticket.Callback != IntPtr.Zero && ticket.EventId == (int)kind && ticket.SubmissionId > 0 &&
                        (kind != RREvent.Evaluate || frame.FrameIndex == ticket.FrameIndex) && !pending.ContainsKey(ticket.SubmissionId))
                    {
                        pending.Add(ticket.SubmissionId, (state, state.Epoch, ticket.FrameIndex, kind, viewportId));
                        state.Submission = ticket.SubmissionId;
                        state.Outcome = DlssRRExecutionOutcome.Queued;
                        return true;
                    }
                    Error(ref code, ref reason, RRResult.InvalidArg, "Rejected or malformed RR ticket");
                }
                catch (Exception ex) { code = ExceptionCode(ex); reason = ex.Message; }
            }
            state.Submission = ticket.SubmissionId;
            ticket = default;
            Fault(state, DlssRRExecutionOutcome.QueueFailed, ref code, ref reason);
            return false;
        }

        public bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome, out int failureCode, out string reason)
        {
            outcome = DlssRRExecutionOutcome.NotSubmitted;
            if (!pending.TryGetValue(submissionId, out var item))
            {
                failureCode = (int)RRResult.InvalidArg;
                reason = "Unknown RR submission";
                return false;
            }
            bool complete;
            try { complete = backend.TryGetSubmissionResult(submissionId, out outcome, out failureCode, out reason); }
            catch (Exception ex) { complete = false; failureCode = ExceptionCode(ex); reason = ex.Message; }
            if ((!complete && failureCode == (int)RRResult.Pending) || (outcome == DlssRRExecutionOutcome.Queued && failureCode == 0))
            {
                outcome = DlssRRExecutionOutcome.Queued;
                failureCode = 0;
                reason = string.Empty;
                return false;
            }
            var state = item.state;
            bool current = item.epoch == state.Epoch;
            if (!complete)
            {
                // A failed query neither consumes the original ticket nor proves any GPU work was recorded.
                outcome = DlssRRExecutionOutcome.Queued;
                Error(ref failureCode, ref reason, RRResult.Internal, "Submission query failed");
                if (current && !state.Latched)
                {
                    state.Submission = submissionId;
                    Fault(state, outcome, ref failureCode, ref reason);
                }
                return false;
            }

            pending.Remove(submissionId);
            bool success = outcome == DlssRRExecutionOutcome.Success && failureCode == 0;
            bool fallbackRecorded = item.kind == RREvent.Evaluate && outcome == DlssRRExecutionOutcome.SpatialFallback;
            if (item.kind == RREvent.Evaluate && current && (success || fallbackRecorded) && item.frame > state.Completed)
                state.Completed = item.frame;
            if (!success)
            {
                if (!fallbackRecorded && outcome != DlssRRExecutionOutcome.QueueFailed) outcome = DlssRRExecutionOutcome.NotSubmitted;
                Error(ref failureCode, ref reason, RRResult.Internal, "Submission failed");
                if (current && !state.Latched)
                {
                    state.Submission = submissionId;
                    Fault(state, outcome, ref failureCode, ref reason);
                }
            }
            else if (current && !state.Latched && state.Submission == submissionId) state.Outcome = outcome;
            return true;
        }
    }
}
