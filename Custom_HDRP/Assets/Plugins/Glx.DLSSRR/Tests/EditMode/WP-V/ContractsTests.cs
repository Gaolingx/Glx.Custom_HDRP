using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;

namespace Glx.DLSSRR.Tests.EditMode.WPV
{
    [Category("WPVContracts")]
    public sealed class ContractsTests
    {
        [Test]
        public void StaleUnregisterCannotRemoveReplacement()
        {
            var previous = DlssRRServiceRegistry.Service;
            var first = new FakeDlssRRRuntimeService(new FakeDlssRRBackend());
            var second = new FakeDlssRRRuntimeService(new FakeDlssRRBackend());
            try
            {
                DlssRRServiceRegistry.Register(first);
                Assert.AreSame(first, DlssRRServiceRegistry.Service);
                DlssRRServiceRegistry.Register(second);
                DlssRRServiceRegistry.Unregister(first);
                Assert.AreSame(second, DlssRRServiceRegistry.Service);
                DlssRRServiceRegistry.Unregister(second);
                Assert.IsNull(DlssRRServiceRegistry.Service);
            }
            finally
            {
                DlssRRServiceRegistry.Unregister(first);
                DlssRRServiceRegistry.Unregister(second);
                if (previous != null)
                    DlssRRServiceRegistry.Register(previous);
            }
        }

        [Test]
        public void RequestIsNotActivationAndRetryIsCameraLocal()
        {
            var service = new FakeDlssRRRuntimeService(new FakeDlssRRBackend())
                { RequestedMode = DlssRRRequestedMode.RayReconstruction };
            Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.GetCameraSnapshot(1).RequestedMode);
            Assert.AreEqual(DlssRRActiveMode.Off, service.GetCameraSnapshot(1).ActiveMode);
            Assert.IsFalse(service.TryGetCoverageProfile(1, out _, out var code, out var reason));
            Assert.AreNotEqual(0, code);
            Assert.IsNotEmpty(reason);
            service.ReportCameraState(1, DlssRRActiveMode.Off, DlssRRAvailability.Faulted,
                DlssRRExecutionOutcome.QueueFailed, 42, "queue full");
            service.RequestResetHistory(1);
            var fault = service.GetCameraSnapshot(1);
            Assert.AreEqual(DlssRRAvailability.Faulted, fault.Availability);
            Assert.AreEqual(42, fault.FailureCode);
            Assert.AreEqual("queue full", fault.FailureReason);
            Assert.AreEqual(1u, fault.Revision);
            Assert.AreEqual(DlssRRAvailability.Ready, service.GetCameraSnapshot(2).Availability);
            service.RequestRetry(1);
            var retry = service.GetCameraSnapshot(1);
            Assert.AreEqual(2u, retry.Revision);
            Assert.AreEqual(DlssRRAvailability.Ready, retry.Availability);
            Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, retry.LastExecutionOutcome);
            Assert.AreEqual(0, retry.FailureCode);
            Assert.AreEqual(0u, service.GetCameraSnapshot(2).Revision);
        }

        [Test]
        public void InitializationAndSupportFailuresAreIndependent()
        {
            var backend = new FakeDlssRRBackend { InitializeSucceeds = false, FailureCode = 17, FailureReason = "injected" };
            Assert.IsFalse(backend.TryInitialize(out var code, out var reason));
            Assert.AreEqual(17, code);
            Assert.AreEqual("injected", reason);
            backend.InitializeSucceeds = true;
            backend.SupportQuerySucceeds = false;
            Assert.IsTrue(backend.TryInitialize(out code, out reason));
            Assert.AreEqual(0, code);
            Assert.IsEmpty(reason);
            IDlssRRRuntimeService service = new FakeDlssRRRuntimeService(backend);
            Assert.IsFalse(service.QuerySupport(out code, out reason));
            Assert.AreEqual(17, code);
            Assert.AreEqual("injected", reason);
            Assert.AreEqual(0, backend.FrameAttempts);
        }
    }
}
