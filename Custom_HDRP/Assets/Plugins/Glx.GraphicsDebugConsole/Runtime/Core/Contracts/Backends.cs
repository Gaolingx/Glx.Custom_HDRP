using System;
using System.Collections.Generic;

namespace Glx.GraphicsDebug.Core
{
    public enum QualityApplyResult
    {
        NoOp,
        NeedsRebuild,
        RebuildTriggered
    }

    public enum PipelineApplyStatus
    {
        NoOp,
        NeedsRebuild,
        RebuildTriggered
    }

    public readonly struct ApplyResult
    {
        public PipelineApplyStatus Status { get; }
        public int ExpectedAssetId { get; }
        public bool IsRebuildExpected
        {
            get { return Status == PipelineApplyStatus.NeedsRebuild || Status == PipelineApplyStatus.RebuildTriggered; }
        }

        public ApplyResult(PipelineApplyStatus status, int expectedAssetId = 0)
        {
            Status = status;
            ExpectedAssetId = expectedAssetId;
        }

        public static ApplyResult NoOp
        {
            get { return new ApplyResult(PipelineApplyStatus.NoOp); }
        }

        public static ApplyResult NeedsRebuild(int expectedAssetId = 0)
        {
            return new ApplyResult(PipelineApplyStatus.NeedsRebuild, expectedAssetId);
        }

        public static ApplyResult RebuildTriggered(int expectedAssetId = 0)
        {
            return new ApplyResult(PipelineApplyStatus.RebuildTriggered, expectedAssetId);
        }
    }

    public interface IQualityBackend
    {
        IReadOnlyList<QualityPresetInfo> ReadPresets();
        int GetCurrentIndex();
        QualityApplyResult SwitchTo(int qualityIndex);
        void ApplyProfile(PresetProfile profile);
    }

    public interface IImmediateCommandHandler
    {
        void Apply(DebugCommand command);
    }

    public interface IDisplayBackend
    {
        void Apply(IReadOnlyList<DebugCommand> commands);
    }

    public interface IPipelineBackend
    {
        ApplyResult ApplyBatch(IReadOnlyList<DebugCommand> commands);
        bool VerifyRebuild(int expectedAssetId, int frame, float now);
    }

    public interface IStateInvalidationSink
    {
        void Invalidate();
        void Warn(string message);
    }

    public interface IDebugConsole
    {
        void Install();
        void Shutdown();
        ICommandBus Commands { get; }
        IStateSource States { get; }
    }

    public interface ICommandBus
    {
        void Send(in DebugCommand command);
    }

    public interface IStateSource
    {
        DebugStateSnapshot Current { get; }
        event Action<DebugStateSnapshot> Changed;
    }
}
