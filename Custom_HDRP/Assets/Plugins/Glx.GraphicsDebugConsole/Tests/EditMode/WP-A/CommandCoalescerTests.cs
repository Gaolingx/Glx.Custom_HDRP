using System.Collections.Generic;
using NUnit.Framework;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_A
{
    public sealed class CommandCoalescerTests
    {
        [Test]
        public void SameKeyUsesLastCommandAndPreservesPhaseOrder()
        {
            CommandCoalescer coalescer = new CommandCoalescer();
            coalescer.Enqueue(new DebugCommand(CommandKind.SetTargetFrameRate, CommandPhase.Immediate, "fps", 30));
            coalescer.Enqueue(new DebugCommand(CommandKind.SetTargetFrameRate, CommandPhase.Immediate, "fps", 60));
            coalescer.Enqueue(new DebugCommand(CommandKind.SetResolution, CommandPhase.Display, "res", "1280x720"));
            coalescer.Enqueue(new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:a", 1));

            IReadOnlyList<DebugCommand> all = coalescer.DrainAll();

            Assert.AreEqual(3, all.Count);
            Assert.AreEqual(CommandPhase.Immediate, all[0].Phase);
            Assert.AreEqual(60, all[0].Payload);
            Assert.AreEqual(CommandPhase.Display, all[1].Phase);
            Assert.AreEqual(CommandPhase.Pipeline, all[2].Phase);
        }

        [Test]
        public void SwitchQualityDiscardsPendingFieldEditsButKeepsOtherPipelineCommands()
        {
            CommandCoalescer coalescer = new CommandCoalescer();
            coalescer.Enqueue(new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:a", 1));
            coalescer.Enqueue(new DebugCommand(CommandKind.ApplyRpEdits, CommandPhase.Pipeline, "apply", null));
            coalescer.Enqueue(new DebugCommand(CommandKind.SwitchQualityPreset, CommandPhase.Pipeline, "preset", 2));

            IReadOnlyList<DebugCommand> commands = coalescer.DrainAll();

            Assert.AreEqual(2, commands.Count);
            Assert.AreEqual(CommandKind.ApplyRpEdits, commands[0].Kind);
            Assert.AreEqual(CommandKind.SwitchQualityPreset, commands[1].Kind);
        }

        [Test]
        public void RestoreClearsPendingPipelineRpEdits()
        {
            CommandCoalescer coalescer = new CommandCoalescer();
            coalescer.Enqueue(new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:a", 1));
            coalescer.Enqueue(new DebugCommand(CommandKind.ApplyRpEdits, CommandPhase.Pipeline, "apply", null));
            coalescer.Enqueue(new DebugCommand(CommandKind.RestoreRpOriginal, CommandPhase.Pipeline, "restore", null));

            IReadOnlyList<DebugCommand> commands = coalescer.DrainAll();

            Assert.AreEqual(1, commands.Count);
            Assert.AreEqual(CommandKind.RestoreRpOriginal, commands[0].Kind);
        }
    }
}
