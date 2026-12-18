using System.Collections.Generic;
using NUnit.Framework;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_A
{
    public sealed class DebugSchedulerCoreTests
    {
        private sealed class PipelineFake : IPipelineBackend
        {
            public int ApplyCount;
            public int VerifyCount;
            public bool VerifyResult;
            public bool Rebuild;
            public bool ReentrantSendObserved;
            public bool ReenterTick;
            public int ReentrantTickCount;
            public DebugSchedulerCore Scheduler;

            public ApplyResult ApplyBatch(IReadOnlyList<DebugCommand> commands)
            {
                ApplyCount++;
                if (Scheduler != null)
                {
                    if (ReenterTick)
                    {
                        ReentrantTickCount++;
                        Scheduler.Tick(2, 0.1f);
                    }
                    else
                    {
                        Scheduler.Send(new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:deferred", 2));
                        ReentrantSendObserved = true;
                    }
                }
                return Rebuild && ApplyCount == 1 ? ApplyResult.RebuildTriggered(7) : ApplyResult.NoOp;
            }

            public bool VerifyRebuild(int expectedAssetId, int frame, float now)
            {
                VerifyCount++;
                return VerifyResult;
            }
        }

        private sealed class DisplayFake : IDisplayBackend
        {
            public int ApplyCount;
            public int CommandCount;
            public void Apply(IReadOnlyList<DebugCommand> commands)
            {
                ApplyCount++;
                CommandCount += commands.Count;
            }
        }

        [Test]
        public void PipelineRebuildDefersCommandsAndAppliesAfterVerification()
        {
            PipelineFake fake = new PipelineFake { Rebuild = true, VerifyResult = false };
            DebugSchedulerCore scheduler = new DebugSchedulerCore(null, null, fake, new DebugSchedulerConfig { TimeoutFrames = 5 });
            fake.Scheduler = scheduler;

            scheduler.Enqueue(new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:first", 1));
            scheduler.Tick(1, 0f);
            Assert.AreEqual(SchedulerState.Rebuilding, scheduler.State);
            Assert.AreEqual(1, fake.ApplyCount);

            scheduler.Enqueue(new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:second", 3));
            fake.VerifyResult = true;
            scheduler.Tick(2, 0.1f);

            Assert.AreEqual(SchedulerState.Idle, scheduler.State);
            Assert.AreEqual(2, fake.ApplyCount);
            Assert.IsTrue(fake.ReentrantSendObserved);
        }

        [Test]
        public void TickIgnoresReentrantTickDuringPipelineApply()
        {
            PipelineFake fake = new PipelineFake { ReenterTick = true };
            DebugSchedulerCore scheduler = new DebugSchedulerCore(null, null, fake);
            fake.Scheduler = scheduler;

            scheduler.Enqueue(new DebugCommand(CommandKind.ApplyRpEdits, CommandPhase.Pipeline, "apply", null));
            scheduler.Tick(1, 0f);

            Assert.AreEqual(1, fake.ApplyCount);
            Assert.AreEqual(1, fake.ReentrantTickCount);
            Assert.AreEqual(SchedulerState.Idle, scheduler.State);
        }

        [Test]
        public void PipelineTimeoutReturnsToIdleAndEmitsWarning()
        {
            PipelineFake fake = new PipelineFake { Rebuild = true, VerifyResult = false };
            DebugSchedulerCore scheduler = new DebugSchedulerCore(null, null, fake, new DebugSchedulerConfig { TimeoutFrames = 2 });
            string warning = null;
            scheduler.Warning += value => warning = value;

            scheduler.Enqueue(new DebugCommand(CommandKind.ApplyRpEdits, CommandPhase.Pipeline, "apply", null));
            scheduler.Tick(10, 0f);
            scheduler.Tick(11, 0.1f);
            scheduler.Tick(12, 0.2f);

            Assert.AreEqual(SchedulerState.Idle, scheduler.State);
            StringAssert.Contains("not confirmed", warning);
        }

        [Test]
        public void DisplayCommandsAreAppliedOnceDuringSettleWindow()
        {
            DisplayFake fake = new DisplayFake();
            DebugSchedulerCore scheduler = new DebugSchedulerCore(null, fake, null, new DebugSchedulerConfig { DisplaySettleFrames = 2 });

            scheduler.Enqueue(new DebugCommand(CommandKind.SetResolution, CommandPhase.Display, "res", 1));
            scheduler.Tick(1, 0f);
            scheduler.Enqueue(new DebugCommand(CommandKind.SetResolution, CommandPhase.Display, "res", 2));
            scheduler.Tick(2, 0.1f);
            Assert.AreEqual(1, fake.ApplyCount);
            scheduler.Tick(3, 0.2f);
            Assert.AreEqual(1, fake.ApplyCount);
            scheduler.Tick(4, 0.3f);
            Assert.AreEqual(2, fake.ApplyCount);
        }
    }
}
