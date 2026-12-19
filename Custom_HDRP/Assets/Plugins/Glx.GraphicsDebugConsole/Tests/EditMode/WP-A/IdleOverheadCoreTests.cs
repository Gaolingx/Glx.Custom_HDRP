using System;
using NUnit.Framework;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_A
{
    public sealed class IdleOverheadCoreTests
    {
        [Test]
        public void EmptyDrainPhaseDoesNotAllocate()
        {
            var queue = new CommandCoalescer();
            queue.DrainPhase(CommandPhase.Immediate);
            queue.DrainPhase(CommandPhase.Display);
            queue.DrainPhase(CommandPhase.Pipeline);

            int total = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                total += queue.DrainPhase(CommandPhase.Immediate).Count;
                total += queue.DrainPhase(CommandPhase.Display).Count;
                total += queue.DrainPhase(CommandPhase.Pipeline).Count;
            }
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.AreEqual(0, total);
            Assert.That(after - before, Is.EqualTo(0L));
        }

        [Test]
        public void TickWithPeriodicRefreshDisabledDoesNotInvalidateOrAllocate()
        {
            var scheduler = new DebugSchedulerCore(null, null, null);
            scheduler.SetPeriodicRefresh(false);
            int invalidations = 0;
            scheduler.StateInvalidated += () => invalidations++;

            for (int i = 0; i < 100; i++)
                scheduler.Tick(i, i * 0.1f);
            Assert.AreEqual(0, invalidations);

            scheduler.Tick(200, 300f);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
                scheduler.Tick(201 + i, 300.5f + i * 0.1f);
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.AreEqual(0, invalidations);
            Assert.That(after - before, Is.EqualTo(0L));
        }

        [Test]
        public void PeriodicRefreshHonorsIntervalAndCanBeDisabled()
        {
            var scheduler = new DebugSchedulerCore(null, null, null, new DebugSchedulerConfig { StateRefreshInterval = 0.25f });
            int invalidations = 0;
            scheduler.StateInvalidated += () => invalidations++;

            scheduler.Tick(0, 0f);
            Assert.AreEqual(1, invalidations);
            scheduler.Tick(1, 0.1f);
            Assert.AreEqual(1, invalidations);
            scheduler.Tick(2, 0.26f);
            Assert.AreEqual(2, invalidations);

            scheduler.SetPeriodicRefresh(false);
            scheduler.Tick(3, 1f);
            scheduler.Tick(4, 2f);
            Assert.AreEqual(2, invalidations);

            scheduler.SetPeriodicRefresh(true);
            Assert.AreEqual(3, invalidations);
            scheduler.Tick(5, 2.1f);
            Assert.AreEqual(4, invalidations);
        }
    }
}
