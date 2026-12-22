using System;
using System.Collections;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.PlayMode.WPV
{
    [Category("WPVFakeBackend")]
    public sealed class FakeBackendTests
    {
        // Logical camera only. Never publish a fake to a running pipeline or issue a plugin event.
        [UnityTest]
        public IEnumerator ViewportLifecycleAcrossRequestChanges()
        {
            const int camera = 7;
            var backend = new FakeDlssRRBackend { RenderWidth = 1280, RenderHeight = 720 };
            using var service = new Glx.DLSSRR.Runtime.DLSSRRRuntimeService(backend);
            Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
            Assert.IsTrue(service.QuerySupport(out _, out _));
            service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
            Assert.IsTrue(service.TryGetOptimalSettings(1920, 1080, service.RequestedQuality,
                out uint width, out uint height, out _, out _));
            var identity = new float[] { 1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1 };
            var viewport = new DlssRRViewportDesc(camera, width, height, 1920, 1080,
                service.RequestedQuality, service.RequestedPreset, true, true, false, identity, identity);
            int step = 0;
            foreach (var command in new[] { DlssRRViewportCommand.Create, DlssRRViewportCommand.Allocate, DlssRRViewportCommand.Release })
            {
                if (command == DlssRRViewportCommand.Release)
                    service.RequestedMode = DlssRRRequestedMode.Off;
                step++;
                int eventId = command == DlssRRViewportCommand.Create ? 1 : command == DlssRRViewportCommand.Allocate ? 3 : 4;
                backend.SubmissionOutcome = DlssRRExecutionOutcome.Queued;
                backend.Ticket = new DlssRRRenderEventTicket(new IntPtr(1), eventId, step, (uint)step);
                Assert.IsTrue(service.TryQueueViewportCommand(command, camera, viewport, out var ticket, out _, out _));
                Assert.AreEqual(step, backend.ViewportAttempts);
                Assert.AreEqual(command, backend.LastCommand);
                Assert.AreEqual(7u, backend.LastCameraId);
                Assert.AreEqual(1280u, backend.LastViewport.InputWidth);
                Assert.AreEqual(720u, backend.LastViewport.InputHeight);
                Assert.AreEqual(step, ticket.SubmissionId);
                yield return null;
                Assert.IsFalse(service.TryGetSubmissionResult(ticket.SubmissionId, out var outcome, out _, out _));
                Assert.AreEqual(DlssRRExecutionOutcome.Queued, outcome);
                backend.SubmissionOutcome = DlssRRExecutionOutcome.Success;
                Assert.IsTrue(service.TryGetSubmissionResult(ticket.SubmissionId, out outcome, out _, out _));
                Assert.AreEqual(DlssRRExecutionOutcome.Success, outcome);
                var state = service.GetCameraSnapshot(camera);
                Assert.AreEqual(DlssRRActiveMode.Off, state.ActiveMode);
                UnityEngine.Debug.Log($"[WPV/mock] step={step} camera={camera} request={state.RequestedMode} command={command} outcome={outcome}");
            }
            Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
            Assert.AreEqual(0, backend.FrameAttempts);
        }

        [Test]
        public void RejectedViewportDoesNotLeakConfiguredTicket()
        {
            var backend = new FakeDlssRRBackend
            {
                QueueSucceeds = false, FailureCode = 9, FailureReason = "busy",
                Ticket = new DlssRRRenderEventTicket(IntPtr.Zero, 1, 23, 2)
            };
            var service = new FakeDlssRRRuntimeService(backend);
            Assert.IsFalse(service.TryQueueViewportCommand(DlssRRViewportCommand.Release, 7, default,
                out var ticket, out var code, out var reason));
            Assert.AreEqual(default(DlssRRRenderEventTicket), ticket);
            Assert.AreEqual(9, code);
            Assert.AreEqual("busy", reason);
            Assert.AreEqual(1, backend.ViewportAttempts);
            Assert.AreEqual(0, backend.FrameAttempts);
        }
    }
}
