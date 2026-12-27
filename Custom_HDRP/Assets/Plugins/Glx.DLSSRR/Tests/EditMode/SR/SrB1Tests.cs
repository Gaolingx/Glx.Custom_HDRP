using System;
using System.Runtime.InteropServices;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;

namespace Glx.DLSSRR.Tests.EditMode
{
    [Category("SRB1")]
    public sealed class SrB1Tests
    {
        sealed class OfflineBackend : ISrBackend
        {
            public int Queries;
            public bool InvalidRange;
            public SrCapabilitySnapshot Capability { get; set; } =
                new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.Synthetic, 1, 2, 2, 14, 16, SrApiResult.Ok);

            public SrOptimalSize GetOptimalSettings(in SrSettings settings)
            {
                Queries++;
                return new SrOptimalSize(1280, 720, 960, 540, InvalidRange ? 1024u : 1600u, 900, settings.Revision, SrApiResult.Ok);
            }
        }

        static SrRequestSnapshot Request(bool enabled = true, bool asset = true, bool camera = true, SrQuality quality = SrQuality.Quality) =>
            new SrRequestSnapshot(enabled, asset, camera, 3, new SrSettings(quality, SrPreset.Default, SrExposurePolicy.SdkAuto,
                true, true, false, 1920, 1080, 5));

        [Test]
        public void MissingProviderRejectsAndDoesNotPublishService()
        {
            Assert.IsNull(DlssSRServiceRegistry.Service);
            var result = DlssSRBackendRegistry.GetOptimalSettings(Request());
            Assert.That(result.Reason, Is.EqualTo(SrApiResult.Unavailable));
            Assert.That(result.Width, Is.Zero);
        }

        [TestCase(false, true, true)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        public void GateRejectsBeforeOptimalQuery(bool enabled, bool asset, bool camera)
        {
            var backend = new OfflineBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
            {
                Assert.That(service.GetOptimalSettings(Request(enabled, asset, camera)).Reason, Is.EqualTo(SrApiResult.Unavailable));
                Assert.That(backend.Queries, Is.Zero);
            }
            Assert.IsNull(DlssSRServiceRegistry.Service);
        }

        [Test]
        public void RegistrationDoesNotReplaceProviderAndRangesAreValidated()
        {
            var backend = new OfflineBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
            {
                Assert.IsFalse(DlssSRBackendRegistry.TryRegister(new OfflineBackend(), out var ignored));
                Assert.IsNull(ignored);
                Assert.AreSame(service, DlssSRServiceRegistry.Service);
                Assert.That(service.GetOptimalSettings(Request(quality: (SrQuality)99)).Reason, Is.EqualTo(SrApiResult.InvalidArgument));
                Assert.That(backend.Queries, Is.Zero);
                Assert.That(service.GetOptimalSettings(Request()).Width, Is.EqualTo(1280u));
                Assert.That(service.GetOptimalSettings(Request(quality: SrQuality.DLAA)).Reason, Is.EqualTo(SrApiResult.InvalidState));
                backend.InvalidRange = true;
                Assert.That(service.GetOptimalSettings(Request()).Reason, Is.EqualTo(SrApiResult.InvalidState));
            }
            Assert.IsNull(DlssSRServiceRegistry.Service);
        }

        [Test]
        public void RouteIsFrozenPerCameraFrameAndViewsCannotReenter()
        {
            var coordinator = new DualFeatureCoordinator();
            var request = Request();
            Assert.IsTrue(coordinator.TryDecide(5, 10, in request, true, SrRrCandidate.None, SrTransitionState.Ready, out var route));
            Assert.That(route, Is.EqualTo(SrFrameRoute.SuperResolution));
            Assert.IsFalse(coordinator.TryReserveView(5, 10, 0, SrFrameRoute.RayReconstruction));
            Assert.IsTrue(coordinator.TryReserveView(5, 10, 0, route));
            Assert.IsFalse(coordinator.TryReserveView(5, 10, 0, route));
            Assert.IsTrue(coordinator.TryReserveView(5, 10, 1, route));
            Assert.IsTrue(coordinator.TryDecide(5, 10, in request, true, SrRrCandidate.Pinned, SrTransitionState.Ready, out var same));
            Assert.That(same, Is.EqualTo(route));
            Assert.IsTrue(coordinator.TryDecide(6, 10, in request, true, SrRrCandidate.Pinned, SrTransitionState.Ready, out var other));
            Assert.That(other, Is.EqualTo(SrFrameRoute.RayReconstruction));
            Assert.IsFalse(coordinator.TryDecide(5, 9, in request, true, SrRrCandidate.None, SrTransitionState.Ready, out _));
        }

        [Test]
        public void DrainingAndPinnedFailureNeverStartSr()
        {
            var coordinator = new DualFeatureCoordinator();
            var request = Request();
            Assert.IsTrue(coordinator.TryDecide(5, 10, in request, true, SrRrCandidate.None, SrTransitionState.DrainingSafe, out var draining));
            Assert.That(draining, Is.EqualTo(SrFrameRoute.Classic));
            Assert.IsTrue(coordinator.TryDecide(5, 11, in request, true, SrRrCandidate.PinnedFinalFailure, SrTransitionState.Ready, out var failed));
            Assert.That(failed, Is.EqualTo(SrFrameRoute.RayReconstructionFallback));
            Assert.IsFalse(coordinator.TryReserveView(5, 11, 0, failed));
            Assert.IsTrue(coordinator.TryDecide(5, 12, in request, true, SrRrCandidate.None, SrTransitionState.UnknownOrFaulted, out var unknown));
            Assert.That(unknown, Is.EqualTo(SrFrameRoute.SuppressConsumption));
            Assert.IsFalse(coordinator.TryReserveView(5, 12, 0, unknown));
        }

        [TestCase(SrHandoff.Handed, SrOutcome.Evaluated, SrDisposition.SrOutput, SrSdkObservation.OuterResultOnly)]
        [TestCase(SrHandoff.Handed, SrOutcome.SpatialFallback, SrDisposition.SpatialOutput, SrSdkObservation.CorrelatedFailure)]
        [TestCase(SrHandoff.Unknown, SrOutcome.Faulted, SrDisposition.SuppressConsumption, SrSdkObservation.NoCall)]
        public void NonCorrelatedOrNonSrOutputIsNeverActive(SrHandoff handoff, SrOutcome outcome, SrDisposition disposition, SrSdkObservation observation)
        {
            var result = new SrOutcomeSnapshot(true, 10, 5, handoff, outcome, disposition, observation, SrApiResult.Ok, 0);
            Assert.IsTrue(result.Requested);
            Assert.IsFalse(result.Active);
        }

        [Test]
        public void UnknownHandoffCannotBeCancelledOrResentAndOriginalCanFinish()
        {
            var handoff = new SrDispatchHandoff();
            Assert.IsTrue(handoff.TryBegin());
            Assert.That(handoff.State, Is.EqualTo(SrHandoff.Unknown));
            Assert.IsFalse(handoff.TryCancelFrame());
            Assert.IsFalse(handoff.TryBegin());
            Assert.IsTrue(handoff.TryObserveDispatch());
            Assert.IsFalse(handoff.TryObserveDispatch());
            Assert.IsTrue(handoff.TryComplete(SrHandoff.Unknown));
            Assert.That(handoff.State, Is.EqualTo(SrHandoff.Handed));
            Assert.IsFalse(handoff.TryComplete(SrHandoff.NotHanded));
            Assert.IsTrue(handoff.Quarantined);
        }

        [Test]
        public void OnlyProvenUnhandedFrameCanCancel()
        {
            var handoff = new SrDispatchHandoff();
            Assert.IsTrue(handoff.TryBegin());
            Assert.IsTrue(handoff.TryComplete(SrHandoff.NotHanded));
            Assert.IsTrue(handoff.TryCancelFrame());
            Assert.IsFalse(handoff.TryBegin());
            Assert.IsFalse(handoff.TryObserveDispatch());
        }

        [Test, Explicit("Run with only the local GlxDLSSRR bridge in an isolated SDK-free EditMode project")]
        public unsafe void ColdNativeAbiRejectsWithoutIssuingSessionViewportOrTicket()
        {
            Assert.That(IntPtr.Size, Is.EqualTo(8));
            Assert.That(UnityEngine.SystemInfo.graphicsDeviceType, Is.EqualTo(UnityEngine.Rendering.GraphicsDeviceType.Null));

            byte* fixture = stackalloc byte[] { (byte)'x' };
            var session = new SrSessionOpenV1
            {
                header = NativeSR.Header<SrSessionOpenV1>(), profileMask = 1, hostScope = 1, deviceGeneration = 2,
                runtimeRoot = (IntPtr)fixture, runtimeRootBytes = 1,
                authorizationRef = (IntPtr)fixture, authorizationRefBytes = 1
            };
            var state = new SrSessionStateV1 { header = NativeSR.Header<SrSessionStateV1>() };
            Assert.That(NativeSR.glx_sr_session_open_v1(in session, ref state), Is.EqualTo(SrApiResult.Unavailable));
            Assert.That(state.sessionGeneration, Is.Zero);
            Assert.That(state.enabledMask, Is.Zero);
            session.header.abiVersion++;
            Assert.That(NativeSR.glx_sr_session_open_v1(in session, ref state), Is.EqualTo(SrApiResult.InvalidArgument));

            var support = new SrSupportV1 { header = NativeSR.Header<SrSupportV1>(), reasonCode = 99 };
            Assert.That(NativeSR.glx_sr_query_support_v1(1, 1, ref support), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(NativeSR.glx_sr_query_support_v1(1, 2, ref support), Is.EqualTo(SrApiResult.InvalidArgument));
            Assert.That(support.reasonCode, Is.EqualTo(99u));
            var options = new SrOptionsV1 { header = NativeSR.Header<SrOptionsV1>(), optionsRevision = 5, outputWidth = 64, outputHeight = 64 };
            var optimal = new SrOptimalV1 { header = NativeSR.Header<SrOptimalV1>(), optimalWidth = 99 };
            Assert.That(NativeSR.glx_sr_get_optimal_settings_v1(1, in options, ref optimal), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(optimal.optimalWidth, Is.EqualTo(99u));

            var key = new SrKeyV1
            {
                header = NativeSR.Header<SrKeyV1>(), sessionGeneration = 1, deviceGeneration = 2, resourceGeneration = 3,
                cameraId = 4, featureKind = 1
            };
            var reserved = new SrKeyV1 { header = NativeSR.Header<SrKeyV1>() };
            Assert.That(NativeSR.glx_sr_reserve_viewport_v1(in key, ref reserved), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(reserved.viewportId, Is.Zero);
            key.viewportId = 8;
            var batch = new SrBatchV1 { header = NativeSR.Header<SrBatchV1>() };
            var frame = new SrFrameV1 { header = NativeSR.Header<SrFrameV1>(), key = key, options = options };
            Assert.That(NativeSR.glx_sr_prepare_frame_v1(in frame, ref batch), Is.EqualTo(SrApiResult.InvalidArgument));
            Assert.That(batch.dispatchTicket, Is.Zero);

            for (uint kind = 1; kind <= 3; kind++)
            {
                Assert.That(NativeSR.glx_sr_get_render_event_v1(kind, out var callback, out var eventId), Is.EqualTo(SrApiResult.Unavailable));
                Assert.That(callback, Is.EqualTo(IntPtr.Zero));
                Assert.That(eventId, Is.Zero);
            }

            var dispatch = new SrDispatchV1
            {
                header = NativeSR.Header<SrDispatchV1>(), sessionGeneration = 1, deviceGeneration = 2, dispatchTicket = 9, eventKind = 1
            };
            Assert.That(NativeSR.glx_sr_begin_handoff_v1(in dispatch), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(NativeSR.glx_sr_complete_handoff_v1(in dispatch, SrHandoff.NotHanded), Is.EqualTo(SrApiResult.NotInitialized));
            batch.key = key;
            batch.batchId = 10;
            batch.hostFrameId = 11;
            batch.dispatchTicket = 9;
            batch.opMask = 7;
            Assert.That(NativeSR.glx_sr_cancel_unhanded_batch_v1(in batch), Is.EqualTo(SrApiResult.NotInitialized));
            var result = new SrResultV1 { header = NativeSR.Header<SrResultV1>(), batchId = 99 };
            Assert.That(NativeSR.glx_sr_get_frame_result_v1(in batch, ref result), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(result.batchId, Is.EqualTo(99UL));

            Assert.That(NativeSR.glx_sr_begin_retirement_v1(in key), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(NativeSR.glx_sr_prepare_release_v1(in key, out var releaseTicket), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(releaseTicket, Is.Zero);
            var receipt = new SrReceiptV1 { header = NativeSR.Header<SrReceiptV1>(), completed = 99 };
            Assert.That(NativeSR.glx_sr_get_release_receipt_v1(in key, 9, ref receipt), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(receipt.completed, Is.EqualTo(99UL));
            Assert.That(NativeSR.glx_sr_ack_host_retired_v1(in receipt), Is.EqualTo(SrApiResult.InvalidArgument));
            Assert.That(NativeSR.glx_sr_prepare_close_v1(1, 2, out var closeTicket), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(closeTicket, Is.Zero);
            var close = new SrCloseV1 { header = NativeSR.Header<SrCloseV1>(), stopStatus = 99 };
            Assert.That(NativeSR.glx_sr_get_close_result_v1(1, 2, 9, ref close), Is.EqualTo(SrApiResult.NotInitialized));
            Assert.That(close.stopStatus, Is.EqualTo(99u));
        }

        [Test]
        public void Win64AbiUsesFixedLayoutsWithoutLoadingDll()
        {
            Assert.That(IntPtr.Size, Is.EqualTo(8));
            Assert.That(Marshal.SizeOf<SrSessionOpenV1>(), Is.EqualTo(96));
            Assert.That(Marshal.SizeOf<SrFrameV1>(), Is.EqualTo(920));
            Assert.That(Marshal.SizeOf<SrResourceV1>(), Is.EqualTo(72));
            Assert.That(Marshal.OffsetOf<SrFrameV1>("inputColor").ToInt32(), Is.EqualTo(488));
            Assert.That(Marshal.OffsetOf<SrFrameV1>("biasHint").ToInt32(), Is.EqualTo(848));
            Assert.That(Marshal.SizeOf<SrDispatchV1>(), Is.EqualTo(32));
            Assert.That(Marshal.SizeOf<SrReceiptV1>(), Is.EqualTo(88));
            var header = NativeSR.Header<SrResultV1>();
            Assert.That(header.structSize, Is.EqualTo(72u));
            Assert.That(header.abiVersion, Is.EqualTo(1u));
        }
    }
}
