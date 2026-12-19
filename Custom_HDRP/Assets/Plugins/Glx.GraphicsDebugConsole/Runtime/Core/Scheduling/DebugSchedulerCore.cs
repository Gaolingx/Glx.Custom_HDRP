using System;
using System.Collections.Generic;

namespace Glx.GraphicsDebug.Core
{
    public sealed class DebugSchedulerConfig
    {
        public int DisplaySettleFrames = 2;
        public int TimeoutFrames = 15;
        public float StateRefreshInterval = 0.25f;
    }

    public sealed class DebugSchedulerCore
    {
        private readonly CommandCoalescer _queue;
        private readonly IImmediateCommandHandler _immediate;
        private readonly IDisplayBackend _display;
        private readonly IPipelineBackend _pipeline;
        private readonly IStateInvalidationSink _sink;
        private readonly DebugSchedulerConfig _config;
        private int _rebuildStartFrame;
        private int _expectedAssetId;
        private int _displaySettleUntilFrame = -1;
        private float _lastStateRefreshTime = float.NegativeInfinity;
        private bool _ticking;
        private bool _periodicRefreshEnabled = true;

        public SchedulerState State { get; private set; }
        public event Action StateInvalidated;
        public event Action<string> Warning;
        public int PendingCommandCount { get { return _queue.Count; } }
        public bool IsBusy { get { return State == SchedulerState.Rebuilding || State == SchedulerState.Verifying; } }
        public bool PeriodicRefreshEnabled { get { return _periodicRefreshEnabled; } }

        public void SetPeriodicRefresh(bool enabled)
        {
            if (_periodicRefreshEnabled == enabled)
            {
                return;
            }
            _periodicRefreshEnabled = enabled;
            if (enabled)
            {
                _lastStateRefreshTime = float.NegativeInfinity;
                Invalidate();
            }
        }

        public DebugSchedulerCore(IPipelineBackend pipeline)
            : this(null, null, pipeline, null, null, null)
        {
        }

        public DebugSchedulerCore(IImmediateCommandHandler immediate, IDisplayBackend display, IPipelineBackend pipeline, DebugSchedulerConfig config = null, CommandCoalescer queue = null, IStateInvalidationSink sink = null)
        {
            _queue = queue ?? new CommandCoalescer();
            _immediate = immediate;
            _display = display;
            _pipeline = pipeline;
            _config = config ?? new DebugSchedulerConfig();
            _sink = sink;
            State = SchedulerState.Idle;
        }

        public void Enqueue(DebugCommand command)
        {
            if (State == SchedulerState.Suspended)
            {
                return;
            }
            _queue.Enqueue(command);
            if (command.Phase == CommandPhase.Pipeline && State == SchedulerState.Idle)
            {
                State = SchedulerState.PendingPipeline;
            }
        }

        public void Send(in DebugCommand command)
        {
            Enqueue(command);
        }

        public void Suspend()
        {
            State = SchedulerState.Suspended;
        }

        public void Resume()
        {
            if (State == SchedulerState.Suspended)
            {
                State = _queue.Count == 0 ? SchedulerState.Idle : SchedulerState.PendingPipeline;
            }
        }

        public void ClearPendingCommands()
        {
            _queue.Clear();
            if (State == SchedulerState.PendingPipeline)
            {
                State = SchedulerState.Idle;
            }
        }

        public void Tick(int frame, float now)
        {
            if (State == SchedulerState.Suspended || _ticking)
            {
                return;
            }
            _ticking = true;
            try
            {
                VerifyPipeline(frame, now);
                IReadOnlyList<DebugCommand> immediate = _queue.DrainPhase(CommandPhase.Immediate);
                ApplyImmediate(immediate);
                ApplyDisplayIfReady(frame);
                if (State == SchedulerState.Idle || State == SchedulerState.PendingPipeline)
                {
                    IReadOnlyList<DebugCommand> pipeline = _queue.DrainPhase(CommandPhase.Pipeline);
                    if (pipeline.Count != 0)
                    {
                        BeginPipelineApply(pipeline, frame);
                    }
                    else if (State == SchedulerState.PendingPipeline)
                    {
                        State = SchedulerState.Idle;
                    }
                }
                RefreshState(now);
            }
            finally
            {
                _ticking = false;
            }
        }

        private void ApplyImmediate(IReadOnlyList<DebugCommand> commands)
        {
            if (_immediate == null)
            {
                return;
            }
            for (int i = 0; i < commands.Count; ++i)
            {
                _immediate.Apply(commands[i]);
            }
        }

        private void ApplyDisplayIfReady(int frame)
        {
            if (_display == null || frame <= _displaySettleUntilFrame)
            {
                return;
            }
            IReadOnlyList<DebugCommand> display = _queue.DrainPhase(CommandPhase.Display);
            if (display.Count == 0)
            {
                return;
            }
            _display.Apply(display);
            _displaySettleUntilFrame = frame + Math.Max(0, _config.DisplaySettleFrames);
        }

        private void BeginPipelineApply(IReadOnlyList<DebugCommand> commands, int frame)
        {
            if (_pipeline == null)
            {
                State = SchedulerState.Idle;
                return;
            }
            ApplyResult result = _pipeline.ApplyBatch(commands);
            if (result.IsRebuildExpected)
            {
                _expectedAssetId = result.ExpectedAssetId;
                _rebuildStartFrame = frame;
                State = SchedulerState.Rebuilding;
            }
            else
            {
                State = SchedulerState.Idle;
                Invalidate();
            }
        }

        private void VerifyPipeline(int frame, float now)
        {
            if (State != SchedulerState.Rebuilding && State != SchedulerState.Verifying)
            {
                return;
            }
            bool verified = _pipeline != null && _pipeline.VerifyRebuild(_expectedAssetId, frame, now);
            if (verified)
            {
                State = SchedulerState.Idle;
                Invalidate();
                return;
            }
            if (frame - _rebuildStartFrame >= Math.Max(1, _config.TimeoutFrames))
            {
                Warn("Pipeline apply not confirmed");
                State = SchedulerState.Idle;
                Invalidate();
                return;
            }
            State = SchedulerState.Verifying;
        }

        private void RefreshState(float now)
        {
            if (!_periodicRefreshEnabled)
            {
                return;
            }
            if (now - _lastStateRefreshTime >= _config.StateRefreshInterval)
            {
                _lastStateRefreshTime = now;
                Invalidate();
            }
        }

        private void Invalidate()
        {
            if (_sink != null)
            {
                _sink.Invalidate();
            }
            Action callback = StateInvalidated;
            if (callback != null)
            {
                callback();
            }
        }

        private void Warn(string message)
        {
            if (_sink != null)
            {
                _sink.Warn(message);
            }
            Action<string> callback = Warning;
            if (callback != null)
            {
                callback(message);
            }
        }
    }
}
