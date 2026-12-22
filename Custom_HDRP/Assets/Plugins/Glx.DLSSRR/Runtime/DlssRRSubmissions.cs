using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    public sealed partial class DLSSRRRuntimeService
    {
        readonly Dictionary<uint, State> viewports = new Dictionary<uint, State>();
        readonly Dictionary<int, (State state, uint epoch, uint frame, RREvent kind)> pending =
            new Dictionary<int, (State, uint, uint, RREvent)>();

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
            if (!Queue(state, EventFor(command), command, cameraId, viewport, default, out ticket, out failureCode, out reason)) return false;
            if (command == DlssRRViewportCommand.Release) viewports.Remove(viewport.ViewportId);
            else viewports[viewport.ViewportId] = state;
            return true;
        }

        public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
        {
            if (!viewports.TryGetValue(submission.ViewportId, out var state))
            {
                ticket = default;
                failureCode = (int)RRResult.InvalidArg;
                reason = "No camera binding for RR viewport";
                return false;
            }
            return Queue(state, RREvent.Evaluate, default, 0, default, submission, out ticket, out failureCode, out reason);
        }

        bool Queue(State state, RREvent kind, DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport,
            DlssRRFrameSubmission frame, out DlssRRRenderEventTicket ticket, out int code, out string reason)
        {
            ticket = default;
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
                    if (kind == 0 || (kind != RREvent.Evaluate && viewports.TryGetValue(viewport.ViewportId, out var owner) && owner != state))
                        Error(ref code, ref reason, RRResult.InvalidArg, "Invalid viewport command or owner");
                    else
                    {
                        bool queued = kind == RREvent.Evaluate
                            ? backend.TryQueueFrame(frame, out ticket, out code, out reason)
                            : backend.TryQueueViewportCommand(command, cameraId, viewport, out ticket, out code, out reason);
                        if (queued && ticket.Callback != IntPtr.Zero && ticket.EventId == (int)kind && ticket.SubmissionId > 0 &&
                            (kind != RREvent.Evaluate || frame.FrameIndex == ticket.FrameIndex) && !pending.ContainsKey(ticket.SubmissionId))
                        {
                            pending.Add(ticket.SubmissionId, (state, state.Epoch, ticket.FrameIndex, kind));
                            state.Submission = ticket.SubmissionId;
                            state.Outcome = DlssRRExecutionOutcome.Queued;
                            return true;
                        }
                        Error(ref code, ref reason, RRResult.InvalidArg, "Rejected or malformed RR ticket");
                    }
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
            pending.Remove(submissionId);
            var state = item.state;
            bool current = item.epoch == state.Epoch;
            if (complete && item.kind == RREvent.Evaluate && current && item.frame > state.Completed) state.Completed = item.frame;
            if (!complete || failureCode != 0 || outcome != DlssRRExecutionOutcome.Success)
            {
                if (outcome != DlssRRExecutionOutcome.QueueFailed) outcome = DlssRRExecutionOutcome.SpatialFallback;
                Error(ref failureCode, ref reason, RRResult.Internal, "Submission failed");
                if (current && !state.Latched)
                {
                    state.Submission = submissionId;
                    Fault(state, outcome, ref failureCode, ref reason);
                }
            }
            else if (current && !state.Latched && state.Submission == submissionId) state.Outcome = outcome;
            return complete;
        }
    }
}
