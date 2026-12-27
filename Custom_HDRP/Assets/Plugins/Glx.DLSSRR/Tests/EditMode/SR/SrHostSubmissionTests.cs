using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;
using GraphicsFormat = UnityEngine.Experimental.Rendering.GraphicsFormat;

namespace Glx.DLSSRR.Tests.EditMode
{
    public sealed class SrHostSubmissionTests
    {
        const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const string HdrpRuntime = ", Unity.RenderPipelines.HighDefinition.Runtime";
        const string CoreRuntime = ", Unity.RenderPipelines.Core.Runtime";

        static readonly SrSettings DefaultSettings = new SrSettings(SrQuality.Quality, SrPreset.Default,
            SrExposurePolicy.SdkAuto, true, true, false, 1920, 1080, 7);

        static SrCameraConstants Constants(uint flags = 0x0B) =>
            new SrCameraConstants(Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity,
                new Vector2(0.25f, -0.5f), Vector2.One, Vector2.Zero,
                new Vector3(0f, 1f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f),
                0.1f, 1000f, 60f, 16f / 9f, 65000f, flags);

        static SrResolvedResource Resolved(IntPtr pointer, ulong generation, uint width, uint height,
            uint dxgi = 10, uint entryState = 0x40,
            SrResourceLifecycle lifecycle = SrResourceLifecycle.UntilEvaluate) =>
            new SrResolvedResource(pointer, generation, width, height, 0, 0, width, height, dxgi, dxgi, 0,
                entryState, lifecycle);

        static SrResourceBinding Bind(DlssSRResourceLeaseTable leases, ulong frameId, uint viewId, ulong generation,
            SrResourceSlot slot, int pointer, uint width, uint height, uint dxgi = 10,
            SrResourceLifecycle lifecycle = SrResourceLifecycle.UntilEvaluate)
        {
            var request = new SrLeaseRequest(frameId, viewId, generation, slot);
            var resource = Resolved(new IntPtr(pointer), generation, width, height, dxgi, 0x40, lifecycle);
            Assert.IsTrue(leases.TryBind(in request, in resource, out var binding), slot.ToString());
            return binding;
        }

        static SrFrameSnapshot BoundFrame(DlssSRResourceLeaseTable leases, ulong frameId = 10, ulong generation = 5,
            int cameraId = 42, uint viewId = 1, bool optional = false, int outputPointer = 22, int inputPointer = 11)
        {
            var input = Bind(leases, frameId, viewId, generation, SrResourceSlot.InputColor, inputPointer, 1280, 720, 10,
                SrResourceLifecycle.UntilPresent);
            var output = Bind(leases, frameId, viewId, generation, SrResourceSlot.OutputColor, outputPointer, 1920, 1080, 26,
                SrResourceLifecycle.UntilPresent);
            var depth = Bind(leases, frameId, viewId, generation, SrResourceSlot.Depth, 33, 1280, 720, 40);
            var motion = Bind(leases, frameId, viewId, generation, SrResourceSlot.MotionVectors, 44, 1280, 720, 34);
            SrResourceBinding exposure = default, bias = default;
            if (optional)
            {
                exposure = Bind(leases, frameId, viewId, generation, SrResourceSlot.Exposure, 55, 1, 1, 54);
                bias = Bind(leases, frameId, viewId, generation, SrResourceSlot.BiasHint, 66, 1280, 720, 28);
            }
            return new SrFrameSnapshot(cameraId, viewId, frameId, 100, generation, 3, DefaultSettings, Constants(),
                1f, 1f, input, output, depth, motion, exposure, bias);
        }

        sealed class FakeNative : ISrNativeDispatchAdapter
        {
            public readonly List<string> Calls = new List<string>();
            public SrHostDispatchTicket Ticket = new SrHostDispatchTicket(41, 9, 4, new IntPtr(1234), 7);
            public SrApiResult PrepareFailure = SrApiResult.SdkError;
            public bool PrepareSucceeds = true, BeginSucceeds = true, CompleteSucceeds = true, CancelSucceeds = true;

            public bool TryPrepare(in SrFrameSnapshot frame, out SrHostDispatchTicket dispatch, out SrApiResult failure)
            {
                Calls.Add("prepare");
                if (!PrepareSucceeds)
                {
                    dispatch = default;
                    failure = PrepareFailure;
                    return false;
                }
                dispatch = Ticket;
                failure = SrApiResult.Ok;
                return true;
            }

            public bool TryBeginHandoff(in SrHostDispatchTicket dispatch)
            {
                Calls.Add("begin");
                return BeginSucceeds;
            }

            public bool TryCompleteHandoff(in SrHostDispatchTicket dispatch, SrHandoff handoff)
            {
                Calls.Add("complete:" + handoff);
                return CompleteSucceeds;
            }

            public bool TryCancelUnhanded(in SrHostDispatchTicket dispatch)
            {
                Calls.Add("cancel");
                return CancelSucceeds;
            }
        }

        static SrKeyV1 RetirementKey() => new SrKeyV1
        {
            header = NativeSR.Header<SrKeyV1>(), sessionGeneration = 3, deviceGeneration = 4,
            resourceGeneration = 5, cameraId = 42, viewId = 1, viewportId = 6, featureKind = 1
        };

        sealed class FakeRetirement : ISrNativeRetirement
        {
            public readonly List<string> Calls = new List<string>();
            public SrApiResult Prepare = SrApiResult.Ok, Read = SrApiResult.Ok, Ack = SrApiResult.Ok;
            public Func<SrReceiptV1, SrReceiptV1> ChangeReceipt = receipt => receipt;
            public SrReceiptV1 Returned, Acknowledged;

            public SrApiResult Begin(in SrKeyV1 key)
            {
                Calls.Add("stop");
                Assert.That(key.viewportId, Is.EqualTo(6));
                return SrApiResult.Ok;
            }

            public SrApiResult PrepareRelease(in SrKeyV1 key, out int ticket)
            {
                Calls.Add("drain");
                ticket = Prepare == SrApiResult.Ok ? 31 : 0;
                return Prepare;
            }

            public SrApiResult PrepareClose(ulong session, ulong device, out int ticket) { ticket = 0; return SrApiResult.Unavailable; }
            public SrApiResult GetClose(ulong session, ulong device, int ticket, ref SrCloseV1 result) => SrApiResult.Unavailable;

            public SrApiResult GetEvent(uint kind, out IntPtr callback, out int eventId)
            {
                callback = new IntPtr(5678);
                eventId = 12;
                return SrApiResult.Ok;
            }

            public SrApiResult BeginHandoff(in SrDispatchV1 dispatch)
            {
                Calls.Add("release-begin");
                Assert.That(dispatch.eventKind, Is.EqualTo(2));
                Assert.That(dispatch.sessionGeneration, Is.EqualTo(3));
                Assert.That(dispatch.deviceGeneration, Is.EqualTo(4));
                Assert.That(dispatch.dispatchTicket, Is.EqualTo(31));
                return SrApiResult.Ok;
            }

            public SrApiResult CompleteHandoff(in SrDispatchV1 dispatch, SrHandoff handoff)
            {
                Calls.Add("release:" + handoff);
                return SrApiResult.Ok;
            }

            public SrApiResult GetReceipt(in SrKeyV1 key, int ticket, ref SrReceiptV1 receipt)
            {
                Calls.Add("receipt");
                if (Read == SrApiResult.Ok)
                {
                    receipt.key = key;
                    receipt.releaseTicket = ticket;
                    receipt.lastWorkTarget = 9;
                    receipt.releaseTarget = 10;
                    receipt.completed = 11;
                    Returned = receipt = ChangeReceipt(receipt);
                }
                return Read;
            }

            public SrApiResult Acknowledge(in SrReceiptV1 receipt)
            {
                Calls.Add("ack");
                Acknowledged = receipt;
                return Ack;
            }
        }

        static DlssSRHostSubmission RetirementHost(FakeNative native, FakeRetirement retirement, FakeExecutor executor,
            Action release) => new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => new FakeBuffer(),
                executor, retirement, RetirementKey(), () => { release(); return true; });

        sealed class FakeBuffer : ISrHostCommandBuffer
        {
            public readonly List<(IntPtr callback, int eventId, IntPtr data)> Events =
                new List<(IntPtr, int, IntPtr)>();
            public bool Released, ThrowOnRecord;

            public void IssuePluginEventAndData(IntPtr callback, int eventId, IntPtr data)
            {
                if (ThrowOnRecord)
                    throw new InvalidOperationException("record");
                Events.Add((callback, eventId, data));
            }

            public void Release() => Released = true;
        }

        sealed class FakeExecutor : ISrHostHandoffExecutor
        {
            public int Executes;
            public bool Throw;
            public ISrHostCommandBuffer Last;

            public void Execute(ISrHostCommandBuffer commandBuffer)
            {
                ++Executes;
                Last = commandBuffer;
                if (Throw)
                    throw new InvalidOperationException("handoff");
            }
        }

        sealed class HostBackend : ISrBackend, ISrExecutionBackend, ISrResourceLeaseBackend
        {
            public DlssSRHostSubmission Host;
            public SrCapabilitySnapshot Capability { get; set; } =
                new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.AdmittedEditor, 1, 2, 2, 14, 16, SrApiResult.Ok);
            public SrOptimalSize GetOptimalSettings(in SrSettings settings) =>
                new SrOptimalSize(1280, 720, 960, 540, 1600, 900, settings.Revision, SrApiResult.Ok);
            public SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame) => Host.SubmitFrame(in frame);
            public bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource,
                out SrResourceBinding binding) => Host.TryBindResourceLease(in request, in resource, out binding);
            public bool TryRetireResourceLease(ulong leaseId) => Host.TryRetireResourceLease(leaseId);
        }

        sealed class CaptureBackend : ISrBackend, ISrExecutionBackend, ISrResourceLeaseBackend
        {
            public readonly DlssSRResourceLeaseTable Leases = new DlssSRResourceLeaseTable();
            public SrCapabilitySnapshot Capability { get; set; } =
                new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.AdmittedEditor, 1, 2, 2, 14, 16, SrApiResult.Ok);
            public int Submits;
            public SrFrameSnapshot LastFrame;
            public SrResourceSlot? FailSlot;
            public Func<SrFrameSnapshot, SrOutcomeSnapshot> Respond = Success;

            public SrOptimalSize GetOptimalSettings(in SrSettings settings) =>
                new SrOptimalSize(1280, 720, 960, 540, 1600, 900, settings.Revision, SrApiResult.Ok);

            public bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource,
                out SrResourceBinding binding)
            {
                binding = default;
                return FailSlot != request.Slot && Leases.TryBind(in request, in resource, out binding);
            }

            public bool TryRetireResourceLease(ulong leaseId) => Leases.TryRetire(leaseId);

            public SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame)
            {
                ++Submits;
                LastFrame = frame;
                return Respond(frame);
            }

            public static SrOutcomeSnapshot Success(SrFrameSnapshot f) =>
                new SrOutcomeSnapshot(true, f.FrameId, 77, SrHandoff.Handed, SrOutcome.Evaluated,
                    SrDisposition.SrOutput, SrSdkObservation.CorrelatedSuccess, SrApiResult.Ok, 0);
        }

        static Type HdrpPass() => Type.GetType("UnityEngine.Rendering.HighDefinition.DLSSPass" + HdrpRuntime, true);

        static Type ScheduleType() =>
            Type.GetType("UnityEngine.Rendering.DynamicResolutionHandler+UpsamplerScheduleType" + CoreRuntime, true);

        [Test]
        public void LeaseTableBindsValidResourcesAndNeverReusesIds()
        {
            var leases = new DlssSRResourceLeaseTable();
            var input = Bind(leases, 10, 1, 5, SrResourceSlot.InputColor, 11, 1280, 720, 10);
            var output = Bind(leases, 10, 1, 5, SrResourceSlot.OutputColor, 22, 1920, 1080, 26);
            var depth = Bind(leases, 10, 1, 5, SrResourceSlot.Depth, 33, 1280, 720, 40);
            var motion = Bind(leases, 10, 1, 5, SrResourceSlot.MotionVectors, 44, 1280, 720, 34);
            var exposure = Bind(leases, 10, 1, 5, SrResourceSlot.Exposure, 55, 1, 1, 54);
            var bias = Bind(leases, 10, 1, 5, SrResourceSlot.BiasHint, 66, 1280, 720, 28);
            Assert.That(new[] { input, output, depth, motion, exposure, bias }.Select(b => b.LeaseId).Distinct().Count(),
                Is.EqualTo(6));
            Assert.That(input.LeaseId, Is.EqualTo(1UL));
            Assert.That(leases.Count, Is.EqualTo(6));
            Assert.IsTrue(leases.TryGet(input.LeaseId, out var view));
            Assert.That(view.Request.Slot, Is.EqualTo(SrResourceSlot.InputColor));
            Assert.That(view.Resource.NativeResource, Is.EqualTo(new IntPtr(11)));
            Assert.That(view.Binding.Width, Is.EqualTo(1280u));
            Assert.That(view.Binding.LogicalDxgi, Is.EqualTo(10u));
            Assert.AreNotEqual(0u, view.ViewProofId);
            Assert.IsTrue(leases.TryGet(output.LeaseId, out var outputView));
            Assert.AreNotEqual(view.ViewProofId, outputView.ViewProofId);

            Assert.IsTrue(leases.TryRetire(input.LeaseId));
            Assert.IsFalse(leases.TryRetire(input.LeaseId));
            Assert.IsFalse(leases.TryGet(input.LeaseId, out _));
            Assert.That(leases.Count, Is.EqualTo(5));
            var replacement = Bind(leases, 10, 1, 5, SrResourceSlot.InputColor, 12, 1280, 720, 10);
            Assert.That(replacement.LeaseId, Is.GreaterThan(6UL));
        }

        [Test]
        public void LeaseTableRejectsInvalidRequestsAndResources()
        {
            var leases = new DlssSRResourceLeaseTable();
            void Reject(string name, SrLeaseRequest request, SrResolvedResource resource)
            {
                Assert.IsFalse(leases.TryBind(in request, in resource, out var binding), name);
                Assert.That(binding.LeaseId, Is.Zero, name);
            }
            var request = new SrLeaseRequest(10, 1, 5, SrResourceSlot.InputColor);
            var valid = Resolved(new IntPtr(11), 5, 1280, 720);
            Reject("zero frame", new SrLeaseRequest(0, 1, 5, SrResourceSlot.InputColor), valid);
            Reject("zero generation", new SrLeaseRequest(10, 1, 0, SrResourceSlot.InputColor), valid);
            Reject("invalid slot", new SrLeaseRequest(10, 1, 5, (SrResourceSlot)0), valid);
            Reject("invalid slot high", new SrLeaseRequest(10, 1, 5, (SrResourceSlot)7), valid);
            Reject("zero native", request, Resolved(IntPtr.Zero, 5, 1280, 720));
            Reject("generation mismatch", request, Resolved(new IntPtr(11), 6, 1280, 720));
            Reject("zero allocation", request, new SrResolvedResource(new IntPtr(11), 5, 0, 720, 0, 0, 1280, 720, 10, 10, 0, 0x40, SrResourceLifecycle.UntilEvaluate));
            Reject("zero extent", request, new SrResolvedResource(new IntPtr(11), 5, 1280, 720, 0, 0, 0, 720, 10, 10, 0, 0x40, SrResourceLifecycle.UntilEvaluate));
            Reject("extent overflow", request, new SrResolvedResource(new IntPtr(11), 5, 1280, 720, 1, 0, 1280, 720, 10, 10, 0, 0x40, SrResourceLifecycle.UntilEvaluate));
            Reject("y overflow", request, new SrResolvedResource(new IntPtr(11), 5, 1280, 720, 0, 1, 1280, 720, 10, 10, 0, 0x40, SrResourceLifecycle.UntilEvaluate));
            Reject("logical zero", request, Resolved(new IntPtr(11), 5, 1280, 720, 0));
            Reject("logical max", request, Resolved(new IntPtr(11), 5, 1280, 720, uint.MaxValue));
            Reject("backing max", request, new SrResolvedResource(new IntPtr(11), 5, 1280, 720, 0, 0, 1280, 720, 10, uint.MaxValue, 0, 0x40, SrResourceLifecycle.UntilEvaluate));
            Reject("entry state max", request, Resolved(new IntPtr(11), 5, 1280, 720, 10, uint.MaxValue));
            Reject("invalid lifecycle", request, Resolved(new IntPtr(11), 5, 1280, 720, 10, 0x40, (SrResourceLifecycle)99));
            Reject("exposure extent", new SrLeaseRequest(10, 1, 5, SrResourceSlot.Exposure), Resolved(new IntPtr(11), 5, 2, 1));
            Assert.That(leases.Count, Is.Zero);
        }

        [Test]
        public void HostSubmissionHandsOffCompleteBatchOnce()
        {
            var native = new FakeNative();
            var executor = new FakeExecutor();
            var buffers = new List<FakeBuffer>();
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () =>
            {
                var buffer = new FakeBuffer();
                buffers.Add(buffer);
                return buffer;
            }, executor);
            var frame = BoundFrame(host.Leases);
            var outcome = host.SubmitFrame(in frame);
            Assert.IsTrue(outcome.Requested);
            Assert.IsFalse(outcome.Active);
            Assert.That(outcome.FrameId, Is.EqualTo(frame.FrameId));
            Assert.That(outcome.BatchId, Is.EqualTo(41UL));
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Handed));
            Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Pending));
            Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.None));
            Assert.That(outcome.Observation, Is.EqualTo(SrSdkObservation.NoCall));
            Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.Ok));
            Assert.That(native.Calls, Is.EqualTo(new[] { "prepare", "begin", "complete:Handed" }));
            Assert.That(executor.Executes, Is.EqualTo(1));
            Assert.That(buffers.Count, Is.EqualTo(1));
            Assert.That(buffers[0].Events.Count, Is.EqualTo(1));
            Assert.That(buffers[0].Events[0].callback, Is.EqualTo(new IntPtr(1234)));
            Assert.That(buffers[0].Events[0].eventId, Is.EqualTo(7));
            Assert.That(buffers[0].Events[0].data, Is.EqualTo(new IntPtr(9)));
            Assert.IsTrue(buffers[0].Released);
            Assert.That(host.Leases.Count, Is.EqualTo(4));
            Assert.IsTrue(host.Accepting);
        }

        [Test]
        public void PrepareFailureRetiresFrameLeasesWithoutNativeHandoff()
        {
            var native = new FakeNative { PrepareSucceeds = false, PrepareFailure = SrApiResult.SdkError };
            var executor = new FakeExecutor();
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => new FakeBuffer(), executor);
            var frame = BoundFrame(host.Leases);
            var outcome = host.SubmitFrame(in frame);
            Assert.IsFalse(outcome.Active);
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.NotHanded));
            Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Rejected));
            Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.None));
            Assert.That(outcome.Observation, Is.EqualTo(SrSdkObservation.NoCall));
            Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.SdkError));
            Assert.That(native.Calls, Is.EqualTo(new[] { "prepare" }));
            Assert.That(executor.Executes, Is.Zero);
            Assert.That(host.Leases.Count, Is.Zero);
        }

        [Test]
        public void RecordFailureCancelsUnhandedBatchAndRetiresLeases()
        {
            var native = new FakeNative();
            var executor = new FakeExecutor();
            var buffer = new FakeBuffer { ThrowOnRecord = true };
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => buffer, executor);
            var frame = BoundFrame(host.Leases);
            var outcome = host.SubmitFrame(in frame);
            Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Rejected));
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.NotHanded));
            Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.None));
            Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.Internal));
            Assert.That(native.Calls, Is.EqualTo(new[] { "prepare", "cancel" }));
            Assert.IsTrue(buffer.Released);
            Assert.That(executor.Executes, Is.Zero);
            Assert.That(host.Leases.Count, Is.Zero);
            Assert.IsTrue(host.Accepting);
        }

        [Test]
        public void BeginFailureCancelsPreparedBatchAndFailedCancelQuarantines()
        {
            var native = new FakeNative { BeginSucceeds = false };
            var executor = new FakeExecutor();
            var buffer = new FakeBuffer();
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => buffer, executor);
            var frame = BoundFrame(host.Leases);
            var outcome = host.SubmitFrame(in frame);
            Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Rejected));
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.NotHanded));
            Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.InvalidState));
            Assert.That(native.Calls, Is.EqualTo(new[] { "prepare", "begin", "cancel" }));
            Assert.That(executor.Executes, Is.Zero);
            Assert.IsTrue(buffer.Released);
            Assert.That(host.Leases.Count, Is.Zero);
            Assert.IsTrue(host.Accepting);

            var failedNative = new FakeNative
            {
                Ticket = new SrHostDispatchTicket(42, 10, 7, new IntPtr(1), 1),
                BeginSucceeds = false, CancelSucceeds = false
            };
            var failedHost = new DlssSRHostSubmission(failedNative, new DlssSRResourceLeaseTable(),
                () => new FakeBuffer(), new FakeExecutor());
            var failFrame = BoundFrame(failedHost.Leases);
            var fault = failedHost.SubmitFrame(in failFrame);
            Assert.That(fault.Handoff, Is.EqualTo(SrHandoff.Unknown));
            Assert.That(fault.Outcome, Is.EqualTo(SrOutcome.Faulted));
            Assert.That(fault.Disposition, Is.EqualTo(SrDisposition.SuppressConsumption));
            Assert.IsFalse(failedHost.Accepting);
            Assert.IsTrue(failedHost.Quarantined);
            Assert.That(failedHost.Leases.Count, Is.EqualTo(4));
            Assert.IsTrue(failedHost.Leases.TryGet(1, out var view));
            Assert.IsTrue(view.IsQuarantined);
            Assert.IsFalse(failedHost.Leases.TryRetire(1));
            var rejectedAgain = failedHost.SubmitFrame(in failFrame);
            Assert.That(rejectedAgain.Outcome, Is.EqualTo(SrOutcome.Faulted));
            Assert.That(rejectedAgain.Disposition, Is.EqualTo(SrDisposition.SuppressConsumption));
            Assert.That(failedNative.Calls, Is.EqualTo(new[] { "prepare", "begin", "cancel" }));
        }

        [Test]
        public void ExecutorExceptionLeavesHandoffUnknownAndQuarantines()
        {
            var native = new FakeNative();
            var executor = new FakeExecutor { Throw = true };
            var buffer = new FakeBuffer();
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => buffer, executor);
            var frame = BoundFrame(host.Leases);
            var outcome = host.SubmitFrame(in frame);
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Unknown));
            Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Faulted));
            Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.SuppressConsumption));
            Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.Internal));
            Assert.That(native.Calls, Is.EqualTo(new[] { "prepare", "begin" }));
            Assert.That(executor.Executes, Is.EqualTo(1));
            Assert.IsTrue(buffer.Released);
            Assert.IsFalse(host.Accepting);
            Assert.IsTrue(host.Quarantined);
            Assert.That(host.Leases.Count, Is.EqualTo(4));
            Assert.IsTrue(host.Leases.TryGet(1, out var v1));
            Assert.IsTrue(v1.IsQuarantined);
            Assert.IsFalse(host.TryBindResourceLease(new SrLeaseRequest(99, 0, 9, SrResourceSlot.InputColor),
                Resolved(new IntPtr(77), 9, 1280, 720), out _));
            Assert.IsTrue(host.Leases.TryGet(2, out var v2));
            Assert.IsTrue(host.Leases.TryGet(3, out var v3));
            Assert.IsTrue(host.Leases.TryGet(4, out var v4));
            var next = new SrFrameSnapshot(42, 1, 10, 100, 5, 3, DefaultSettings, Constants(), 1f, 1f,
                v1.Binding, v2.Binding, v3.Binding, v4.Binding, default, default);
            var fault = host.SubmitFrame(in next);
            Assert.That(fault.Outcome, Is.EqualTo(SrOutcome.Faulted));
            Assert.That(fault.Disposition, Is.EqualTo(SrDisposition.SuppressConsumption));
            Assert.That(native.Calls, Is.EqualTo(new[] { "prepare", "begin" }));
        }

        [Test]
        public void CompleteHandoffContradictionIsolatesHandedBatch()
        {
            var native = new FakeNative { CompleteSucceeds = false };
            var executor = new FakeExecutor();
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => new FakeBuffer(), executor);
            var frame = BoundFrame(host.Leases);
            var outcome = host.SubmitFrame(in frame);
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Handed));
            Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Faulted));
            Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.SuppressConsumption));
            Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.InvalidState));
            Assert.That(executor.Executes, Is.EqualTo(1));
            Assert.That(native.Calls, Is.EqualTo(new[] { "prepare", "begin", "complete:Handed" }));
            Assert.IsFalse(host.Accepting);
            Assert.That(host.Leases.Count, Is.EqualTo(4));
            Assert.IsTrue(host.Leases.TryGet(1, out var view));
            Assert.IsTrue(view.IsQuarantined);
        }

        [Test]
        public void CancelUnhandedAllowedOnlyBeforeUnityHandoff()
        {
            var native = new FakeNative();
            var executor = new FakeExecutor();
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => new FakeBuffer(), executor);
            var frame = BoundFrame(host.Leases);
            Assert.IsTrue(host.TryPrepare(in frame, out var batch, out _));
            Assert.IsTrue(host.TryRecord(batch, out _));
            Assert.IsTrue(host.TryCancelUnhanded(batch));
            Assert.That(batch.State, Is.EqualTo(SrHostBatchState.Cancelled));
            Assert.That(native.Calls, Is.EqualTo(new[] { "prepare", "cancel" }));
            Assert.That(host.Leases.Count, Is.Zero);
            Assert.IsFalse(host.TryExecuteHandoff(batch, out _));
            Assert.That(executor.Executes, Is.Zero);

            var handedNative = new FakeNative();
            var handedExecutor = new FakeExecutor();
            var handedHost = new DlssSRHostSubmission(handedNative, new DlssSRResourceLeaseTable(),
                () => new FakeBuffer(), handedExecutor);
            var handedFrame = BoundFrame(handedHost.Leases);
            Assert.IsTrue(handedHost.TryPrepare(in handedFrame, out var handedBatch, out _));
            Assert.IsTrue(handedHost.TryRecord(handedBatch, out _));
            Assert.IsTrue(handedHost.TryExecuteHandoff(handedBatch, out var outcome));
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Handed));
            Assert.IsFalse(handedHost.TryCancelUnhanded(handedBatch));
            Assert.That(handedNative.Calls, Is.EqualTo(new[] { "prepare", "begin", "complete:Handed" }));
            Assert.That(handedExecutor.Executes, Is.EqualTo(1));
            Assert.That(handedHost.Leases.Count, Is.EqualTo(4));
        }

        [Test]
        public void RetirementCancelsOnlyUnhandedWorkAndAcksTheMatchingReceiptOnce()
        {
            var native = new FakeNative();
            var retirement = new FakeRetirement { Prepare = SrApiResult.Pending, Read = SrApiResult.Pending };
            var executor = new FakeExecutor();
            var timeout = TimeSpan.FromSeconds(10);
            using var host = RetirementHost(native, retirement, executor, () => retirement.Calls.Add("host-release"));
            var handed = BoundFrame(host.Leases);
            Assert.That(host.SubmitFrame(in handed).Handoff, Is.EqualTo(SrHandoff.Handed));
            var unhanded = BoundFrame(host.Leases, frameId: 11);
            Assert.IsTrue(host.TryPrepare(in unhanded, out var batch, out _));
            Assert.IsTrue(host.TryRecord(batch, out _));
            Assert.IsFalse(host.TryRetireResourceLease(handed.OutputColor.LeaseId));
            Assert.IsFalse(host.TryRetireResourceLease(unhanded.OutputColor.LeaseId));

            Assert.That(host.PollRetirement(timeout), Is.EqualTo(SrApiResult.Pending));
            Assert.IsFalse(host.Accepting);
            Assert.That(batch.State, Is.EqualTo(SrHostBatchState.Cancelled));
            Assert.That(native.Calls.Count(call => call == "cancel"), Is.EqualTo(1));
            Assert.That(host.Leases.Count, Is.EqualTo(4));
            Assert.That(executor.Executes, Is.EqualTo(1));
            Assert.IsFalse(host.TryExecuteHandoff(batch, out _));
            Assert.That(host.SubmitFrame(in handed).Failure, Is.EqualTo(SrApiResult.Unavailable));

            retirement.Prepare = SrApiResult.Ok;
            Assert.That(host.PollRetirement(timeout), Is.EqualTo(SrApiResult.Pending));
            Assert.That(host.PollRetirement(timeout), Is.EqualTo(SrApiResult.Pending));
            Assert.That(executor.Executes, Is.EqualTo(2));
            var releaseBuffer = (FakeBuffer)executor.Last;
            Assert.That(releaseBuffer.Events, Is.EqualTo(new[] { (new IntPtr(5678), 12, new IntPtr(31)) }));
            Assert.IsTrue(releaseBuffer.Released);
            Assert.That(host.Leases.Count, Is.EqualTo(4));
            Assert.That(retirement.Calls, Does.Not.Contain("host-release"));

            retirement.Read = SrApiResult.Ok;
            Assert.That(host.PollRetirement(timeout), Is.EqualTo(SrApiResult.Ok));
            Assert.That(host.PollRetirement(timeout), Is.EqualTo(SrApiResult.Ok));
            Assert.That(host.Leases.Count, Is.Zero);
            Assert.That(retirement.Acknowledged, Is.EqualTo(retirement.Returned));
            Assert.That(retirement.Calls, Is.EqualTo(new[] { "stop", "drain", "drain", "release-begin",
                "release:Handed", "receipt", "receipt", "receipt", "host-release", "ack" }));
        }

        [TestCase("session", SrApiResult.StaleIdentity)]
        [TestCase("device", SrApiResult.StaleIdentity)]
        [TestCase("generation", SrApiResult.StaleIdentity)]
        [TestCase("viewport", SrApiResult.StaleIdentity)]
        [TestCase("ticket", SrApiResult.StaleIdentity)]
        [TestCase("header", SrApiResult.StaleIdentity)]
        [TestCase("short-fence", SrApiResult.InvalidState)]
        [TestCase("device-lost", SrApiResult.DeviceLost)]
        public void InvalidRetirementReceiptNeverReleasesHostResources(string fault, SrApiResult expected)
        {
            var retirement = new FakeRetirement
            {
                ChangeReceipt = receipt =>
                {
                    switch (fault)
                    {
                        case "session": ++receipt.key.sessionGeneration; break;
                        case "device": ++receipt.key.deviceGeneration; break;
                        case "generation": ++receipt.key.resourceGeneration; break;
                        case "viewport": ++receipt.key.viewportId; break;
                        case "ticket": --receipt.releaseTicket; break;
                        case "header": ++receipt.header.abiVersion; break;
                        case "short-fence": receipt.completed = receipt.releaseTarget - 1; break;
                        case "device-lost": receipt.completed = ulong.MaxValue; break;
                    }
                    return receipt;
                }
            };
            using var host = RetirementHost(new FakeNative(), retirement, new FakeExecutor(),
                () => retirement.Calls.Add("host-release"));
            var frame = BoundFrame(host.Leases);
            Assert.That(host.SubmitFrame(in frame).Handoff, Is.EqualTo(SrHandoff.Handed));
            var timeout = TimeSpan.FromSeconds(10);
            Assert.That(host.PollRetirement(timeout), Is.EqualTo(expected));
            retirement.ChangeReceipt = receipt => receipt;
            Assert.That(host.PollRetirement(timeout), Is.EqualTo(expected));
            Assert.That(retirement.Calls, Does.Not.Contain("host-release").And.Not.Contain("ack"));
            Assert.That(host.SubmitFrame(in frame).Disposition, Is.EqualTo(SrDisposition.SuppressConsumption));
            Assert.IsTrue(host.Leases.TryGet(frame.OutputColor.LeaseId, out var lease));
            Assert.IsTrue(lease.IsQuarantined);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedRetirementNeverResendsReleaseOrRepeatsHostDestruction(bool unknownHandoff)
        {
            var retirement = new FakeRetirement { Ack = SrApiResult.SdkError };
            var executor = new FakeExecutor();
            using var host = RetirementHost(new FakeNative(), retirement, executor, () => retirement.Calls.Add("host-release"));
            var frame = BoundFrame(host.Leases);
            Assert.That(host.SubmitFrame(in frame).Handoff, Is.EqualTo(SrHandoff.Handed));
            executor.Throw = unknownHandoff;
            var expected = unknownHandoff ? SrApiResult.Internal : SrApiResult.SdkError;
            Assert.That(host.PollRetirement(TimeSpan.FromSeconds(10)), Is.EqualTo(expected));
            Assert.That(host.PollRetirement(TimeSpan.FromSeconds(10)), Is.EqualTo(expected));
            Assert.That(executor.Executes, Is.EqualTo(2));
            Assert.That(retirement.Calls, Is.EqualTo(unknownHandoff
                ? new[] { "stop", "drain", "release-begin", "release:Unknown" }
                : new[] { "stop", "drain", "release-begin", "release:Handed", "receipt", "host-release", "ack" }));
            Assert.IsTrue(host.Leases.TryGet(frame.OutputColor.LeaseId, out var lease));
            Assert.IsTrue(lease.IsQuarantined);
        }

        [Test]
        public void RetirementTimeoutQuarantinesWithoutReleasingOrAcknowledging()
        {
            var retirement = new FakeRetirement { Read = SrApiResult.Pending };
            using var host = RetirementHost(new FakeNative(), retirement, new FakeExecutor(),
                () => retirement.Calls.Add("host-release"));
            var frame = BoundFrame(host.Leases);
            Assert.That(host.SubmitFrame(in frame).Handoff, Is.EqualTo(SrHandoff.Handed));
            var timeout = TimeSpan.FromTicks(1);
            host.PollRetirement(timeout);
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => host.PollRetirement(timeout) == SrApiResult.Busy, 1000));
            Assert.IsTrue(host.RetirementTimedOut);
            Assert.IsTrue(host.Quarantined);
            Assert.That(retirement.Calls, Does.Not.Contain("host-release").And.Not.Contain("ack"));
            Assert.IsFalse(host.TryRetireResourceLease(frame.OutputColor.LeaseId));
        }

        [Test]
        public void DisposingDuringPendingReleaseQuarantinesWithoutAcceptingLateReceipt()
        {
            var retirement = new FakeRetirement { Read = SrApiResult.Pending };
            using var host = RetirementHost(new FakeNative(), retirement, new FakeExecutor(),
                () => retirement.Calls.Add("host-release"));
            var frame = BoundFrame(host.Leases);
            Assert.That(host.SubmitFrame(in frame).Handoff, Is.EqualTo(SrHandoff.Handed));
            var timeout = TimeSpan.FromSeconds(10);
            Assert.That(host.PollRetirement(timeout), Is.EqualTo(SrApiResult.Pending));
            host.Dispose();
            retirement.Read = SrApiResult.Ok;
            Assert.That(host.PollRetirement(timeout), Is.EqualTo(SrApiResult.InvalidState));
            Assert.That(retirement.Calls, Does.Not.Contain("host-release").And.Not.Contain("ack"));
            Assert.IsTrue(host.Leases.TryGet(frame.OutputColor.LeaseId, out var lease));
            Assert.IsTrue(lease.IsQuarantined);
        }

        [Test]
        public void UnboundOrMismatchedLeaseBindingsAreRejectedBeforePrepare()
        {
            var native = new FakeNative();
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => new FakeBuffer(), new FakeExecutor());
            var valid = BoundFrame(host.Leases);
            var unknown = new SrFrameSnapshot(valid.CameraId, valid.ViewId, valid.FrameId, valid.SdkFrameIndex,
                valid.ResourceGeneration, valid.RequestRevision, valid.Settings, valid.Constants, valid.PreExposure,
                valid.ExposureScale, new SrResourceBinding(999, 0, 0, 1280, 720, 10), valid.OutputColor, valid.Depth,
                valid.MotionVectors, default, default);
            var stale = host.SubmitFrame(in unknown);
            Assert.That(stale.Outcome, Is.EqualTo(SrOutcome.Rejected));
            Assert.That(stale.Handoff, Is.EqualTo(SrHandoff.NotHanded));
            Assert.That(stale.Failure, Is.EqualTo(SrApiResult.StaleIdentity));
            Assert.That(native.Calls, Is.Empty);

            var otherView = BoundFrame(host.Leases, frameId: 15, viewId: 2);
            var wrongView = new SrFrameSnapshot(otherView.CameraId, 3, otherView.FrameId, otherView.SdkFrameIndex,
                otherView.ResourceGeneration, otherView.RequestRevision, otherView.Settings, otherView.Constants,
                otherView.PreExposure, otherView.ExposureScale, otherView.InputColor, otherView.OutputColor,
                otherView.Depth, otherView.MotionVectors, default, default);
            var viewOutcome = host.SubmitFrame(in wrongView);
            Assert.That(viewOutcome.Failure, Is.EqualTo(SrApiResult.StaleIdentity));
            Assert.That(native.Calls, Is.Empty);

            var aliasNative = new FakeNative();
            var aliasLeases = new DlssSRResourceLeaseTable();
            var aliasFrame = BoundFrame(aliasLeases, outputPointer: 11, inputPointer: 11);
            var aliasHost = new DlssSRHostSubmission(aliasNative, aliasLeases, () => new FakeBuffer(), new FakeExecutor());
            var aliasOutcome = aliasHost.SubmitFrame(in aliasFrame);
            Assert.That(aliasOutcome.Outcome, Is.EqualTo(SrOutcome.Rejected));
            Assert.That(aliasOutcome.Failure, Is.EqualTo(SrApiResult.InvalidArgument));
            Assert.That(aliasNative.Calls, Is.Empty);
        }

        [Test]
        public void ServiceFacadeAcceptsHandedPendingBatchOutcome()
        {
            var native = new FakeNative();
            var executor = new FakeExecutor();
            var host = new DlssSRHostSubmission(native, new DlssSRResourceLeaseTable(), () => new FakeBuffer(), executor);
            var backend = new HostBackend { Host = host };
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
            {
                var inputReq = new SrLeaseRequest(10, 1, 5, SrResourceSlot.InputColor);
                Assert.IsTrue(service.TryBindResourceLease(in inputReq,
                    Resolved(new IntPtr(11), 5, 1280, 720, 10, 0x40, SrResourceLifecycle.UntilPresent), out var input));
                var outputReq = new SrLeaseRequest(10, 1, 5, SrResourceSlot.OutputColor);
                Assert.IsTrue(service.TryBindResourceLease(in outputReq,
                    Resolved(new IntPtr(22), 5, 1920, 1080, 26, 0x40, SrResourceLifecycle.UntilPresent), out var output));
                var depthReq = new SrLeaseRequest(10, 1, 5, SrResourceSlot.Depth);
                Assert.IsTrue(service.TryBindResourceLease(in depthReq, Resolved(new IntPtr(33), 5, 1280, 720), out var depth));
                var motionReq = new SrLeaseRequest(10, 1, 5, SrResourceSlot.MotionVectors);
                Assert.IsTrue(service.TryBindResourceLease(in motionReq, Resolved(new IntPtr(44), 5, 1280, 720, 34), out var motion));
                var frame = new SrFrameSnapshot(42, 1, 10, 100, 5, 3, DefaultSettings, Constants(), 1f, 1f,
                    input, output, depth, motion, default, default);
                var outcome = service.SubmitFrame(in frame);
                Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Handed));
                Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Pending));
                Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.None));
                Assert.That(outcome.Observation, Is.EqualTo(SrSdkObservation.NoCall));
                Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.Ok));
                Assert.IsFalse(outcome.Active);
                Assert.That(service.LastOutcome, Is.EqualTo(outcome));
                Assert.That(executor.Executes, Is.EqualTo(1));
                Assert.That(native.Calls, Is.EqualTo(new[] { "prepare", "begin", "complete:Handed" }));
            }
            Assert.IsNull(DlssSRServiceRegistry.Service);
        }

        [Test]
        public void HdrpGraphAdmissionStaysClosed()
        {
            var pipeline = Type.GetType("UnityEngine.Rendering.HighDefinition.HDRenderPipeline" + HdrpRuntime, true);
            var admitted = pipeline.GetField("StreamlineSRGraphAdmitted", AnyStatic);
            Assert.IsNotNull(admitted);
            Assert.IsFalse((bool)admitted.GetValue(null));

            var shouldDeclare = HdrpPass().GetMethod("ShouldDeclareStreamlineSRPass", AnyStatic);
            Assert.IsNotNull(shouldDeclare);
            var args = new object[] { null, Enum.Parse(ScheduleType(), "BeforePost") };
            Assert.IsFalse((bool)shouldDeclare.Invoke(null, args));

            var dataType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData" + HdrpRuntime, true);
            var go = new UnityEngine.GameObject("SR graph gate fixture");
            try
            {
                go.AddComponent<UnityEngine.Camera>();
                var data = go.AddComponent(dataType);
                Assert.IsFalse((bool)dataType.GetField("streamlineSRRouteActive", AnyInstance).GetValue(data));
                Assert.That((ulong)dataType.GetField("streamlineSRResourceGeneration", AnyInstance).GetValue(data), Is.Zero);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void HdrpInjectionPointAndConstantsMapping()
        {
            var pass = HdrpPass();
            var scheduleType = ScheduleType();
            var map = pass.GetMethod("TryMapStreamlineSRInjectionPoint", AnyStatic);
            Assert.IsNotNull(map);
            var pointType = map.GetParameters()[1].ParameterType.GetElementType();
            foreach (var name in new[] { "BeforePost", "AfterDepthOfField", "AfterPost" })
            {
                var args = new object[] { Enum.Parse(scheduleType, name), Enum.Parse(pointType, "BeforePost") };
                Assert.IsTrue((bool)map.Invoke(null, args), name);
                Assert.That(args[1].ToString(), Is.EqualTo(name));
            }
            var invalidArgs = new object[] { Enum.ToObject(scheduleType, 99), Enum.Parse(pointType, "BeforePost") };
            Assert.IsFalse((bool)map.Invoke(null, invalidArgs));
            Assert.That(invalidArgs[1].ToString(), Is.EqualTo("BeforePost"));

            var flags = pass.GetMethod("ComposeStreamlineSRFlags", AnyStatic);
            Assert.IsNotNull(flags);
            Assert.That((uint)flags.Invoke(null, new object[] { true, true, true, true, false }), Is.EqualTo(0x0Fu));
            Assert.That((uint)flags.Invoke(null, new object[] { false, false, false, false, true }), Is.EqualTo(0x10u));

            var build = pass.GetMethod("BuildStreamlineSRConstants", AnyStatic);
            Assert.IsNotNull(build);
            var built = (SrCameraConstants)build.Invoke(null, new object[]
            {
                Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity,
                new Vector2(0.25f, -0.5f), new Vector3(1, 2, 3), new Vector3(0, 1, 0), new Vector3(1, 0, 0),
                new Vector3(0, 0, 1), 0.1f, 1000f, 60f, 16f / 9f, true, true, true, true, false
            });
            Assert.That(built.JitterOffset, Is.EqualTo(new Vector2(-0.25f, 0.5f)));
            Assert.That(built.MvecScale, Is.EqualTo(Vector2.One));
            Assert.That(built.CameraPinholeOffset, Is.EqualTo(Vector2.Zero));
            Assert.That(built.MotionVectorsInvalidValue, Is.EqualTo(65000f));
            Assert.That(built.Flags, Is.EqualTo(0x0Fu));
            Assert.That(built.CameraPosition, Is.EqualTo(new Vector3(1, 2, 3)));

            var dxgi = pass.GetMethod("TryMapStreamlineSRDxgi", AnyStatic);
            Assert.IsNotNull(dxgi);
            var dxgiCases = new (GraphicsFormat format, uint expected)[]
            {
                (GraphicsFormat.B10G11R11_UFloatPack32, 26), (GraphicsFormat.R16G16B16A16_SFloat, 10),
                (GraphicsFormat.D32_SFloat, 40), (GraphicsFormat.R16G16_SFloat, 34), (GraphicsFormat.R8G8B8A8_UNorm, 28)
            };
            foreach (var (format, expected) in dxgiCases)
            {
                var args = new object[] { format, 0u };
                Assert.IsTrue((bool)dxgi.Invoke(null, args), format.ToString());
                Assert.That((uint)args[1], Is.EqualTo(expected), format.ToString());
            }
            var unknownFormat = new object[] { GraphicsFormat.None, 0u };
            Assert.IsFalse((bool)dxgi.Invoke(null, unknownFormat));
            Assert.That((uint)unknownFormat[1], Is.Zero);
        }

        [Test]
        public void HdrpOutcomeClassificationRequiresConfirmedOutput()
        {
            var classify = HdrpPass().GetMethod("ClassifyStreamlineSROutcome", AnyStatic);
            Assert.IsNotNull(classify);
            string Classify(SrOutcomeSnapshot outcome) => classify.Invoke(null, new object[] { outcome }).ToString();

            Assert.That(Classify(new SrOutcomeSnapshot(true, 10, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Busy, 0)), Is.EqualTo("RejectClassic"));
            Assert.That(Classify(new SrOutcomeSnapshot(true, 10, 41, SrHandoff.Handed, SrOutcome.Evaluated,
                SrDisposition.SrOutput, SrSdkObservation.CorrelatedSuccess, SrApiResult.Ok, 0)), Is.EqualTo("ConsumeSrOutput"));
            Assert.That(Classify(new SrOutcomeSnapshot(true, 10, 42, SrHandoff.Handed, SrOutcome.SpatialFallback,
                SrDisposition.SpatialOutput, SrSdkObservation.CorrelatedFailure, SrApiResult.SdkError, -1)),
                Is.EqualTo("ConsumeSpatialFallback"));

            foreach (var unconfirmed in new[]
            {
                new SrOutcomeSnapshot(true, 10, 41, SrHandoff.Handed, SrOutcome.Pending,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Ok, 0),
                new SrOutcomeSnapshot(true, 10, 41, SrHandoff.Handed, SrOutcome.Evaluated,
                    SrDisposition.SrOutput, SrSdkObservation.OuterResultOnly, SrApiResult.Ok, 0),
                new SrOutcomeSnapshot(true, 10, 0, SrHandoff.Handed, SrOutcome.Evaluated,
                    SrDisposition.SrOutput, SrSdkObservation.CorrelatedSuccess, SrApiResult.Ok, 0),
                new SrOutcomeSnapshot(true, 10, 42, SrHandoff.Handed, SrOutcome.SpatialFallback,
                    SrDisposition.SpatialOutput, SrSdkObservation.OuterResultOnly, SrApiResult.SdkError, -1),
                new SrOutcomeSnapshot(true, 10, 43, SrHandoff.Unknown, SrOutcome.Faulted,
                    SrDisposition.SuppressConsumption, SrSdkObservation.NoCall, SrApiResult.DeviceLost, 0),
                default
            })
                Assert.That(Classify(unconfirmed), Is.EqualTo("SuppressConsumption"));
        }

        static object MakeDeclaration(SrSettings? settings = null, SrCameraConstants? constants = null,
            ulong frameId = 10, ulong generation = 5, uint inputWidth = 1280, uint inputHeight = 720,
            uint outputWidth = 1920, uint outputHeight = 1080, bool hasExposure = false, bool hasBiasHint = false)
        {
            var pass = HdrpPass();
            var declarationType = pass.GetNestedType("StreamlineSRDeclaration", BindingFlags.NonPublic | BindingFlags.Public);
            var pointType = pass.GetNestedType("StreamlineSRInjectionPoint", BindingFlags.NonPublic | BindingFlags.Public);
            Assert.IsNotNull(declarationType);
            Assert.IsNotNull(pointType);
            var ctor = declarationType.GetConstructors(AnyInstance).Single();
            return ctor.Invoke(new object[]
            {
                42, 1u, 100u, frameId, generation, 3UL, settings ?? DefaultSettings, constants ?? Constants(),
                1f, 1f, Enum.ToObject(pointType, 0), inputWidth, inputHeight, outputWidth, outputHeight,
                hasExposure, hasBiasHint
            });
        }

        static object MakeResources(SrResolvedResource input, SrResolvedResource output, SrResolvedResource depth,
            SrResolvedResource motion, bool hasExposure = false, SrResolvedResource exposure = default,
            bool hasBiasHint = false, SrResolvedResource biasHint = default)
        {
            var type = HdrpPass().GetNestedType("StreamlineSRPassResources", BindingFlags.NonPublic | BindingFlags.Public);
            Assert.IsNotNull(type);
            var ctor = type.GetConstructors(AnyInstance).Single();
            return ctor.Invoke(new object[]
            {
                input, output, depth, motion, hasExposure, exposure, hasBiasHint, biasHint
            });
        }

        static (bool submitted, SrOutcomeSnapshot outcome, string action) InvokeCore(object declaration, object resources)
        {
            var method = HdrpPass().GetMethods(AnyStatic).Single(m => m.Name == "TryExecuteStreamlineSRPassCore");
            var actionType = method.GetParameters()[4].ParameterType.GetElementType();
            var args = new object[]
            {
                declaration, resources, default(SrFrameSnapshot), default(SrOutcomeSnapshot), Enum.ToObject(actionType, 0)
            };
            bool submitted = (bool)method.Invoke(null, args);
            return (submitted, (SrOutcomeSnapshot)args[3], args[4].ToString());
        }

        static object ValidResources(ulong generation = 5, bool optional = false)
        {
            var input = Resolved(new IntPtr(11), generation, 1280, 720, 10);
            var output = Resolved(new IntPtr(22), generation, 1920, 1080, 26, 0x8);
            var depth = Resolved(new IntPtr(33), generation, 1280, 720, 40);
            var motion = Resolved(new IntPtr(44), generation, 1280, 720, 34);
            var exposure = Resolved(new IntPtr(55), generation, 1, 1, 54);
            var bias = Resolved(new IntPtr(66), generation, 1280, 720, 28);
            return MakeResources(input, output, depth, motion, optional, exposure, optional, bias);
        }

        static void WithBackend(CaptureBackend backend, Action<DlssSRRuntimeService> action)
        {
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
                action(service);
            Assert.IsNull(DlssSRServiceRegistry.Service);
        }

        [Test]
        public void HdrpExecutionCoreBindsLeasesAndSubmitsFrozenFrame()
        {
            var backend = new CaptureBackend();
            WithBackend(backend, _ =>
            {
                var declaration = MakeDeclaration(hasExposure: true, hasBiasHint: true);
                var resources = ValidResources(optional: true);
                var (submitted, outcome, action) = InvokeCore(declaration, resources);
                Assert.IsTrue(submitted);
                Assert.That(action, Is.EqualTo("ConsumeSrOutput"));
                Assert.IsTrue(outcome.Active);
                Assert.That(backend.Submits, Is.EqualTo(1));
                Assert.That(backend.Leases.Count, Is.EqualTo(6));
                var frame = backend.LastFrame;
                Assert.That(frame.CameraId, Is.EqualTo(42));
                Assert.That(frame.ViewId, Is.EqualTo(1u));
                Assert.That(frame.FrameId, Is.EqualTo(10UL));
                Assert.That(frame.ResourceGeneration, Is.EqualTo(5UL));
                Assert.That(frame.Settings.Width, Is.EqualTo(1920u));
                Assert.That(frame.Settings.Height, Is.EqualTo(1080u));
                Assert.That(frame.InputColor.LeaseId, Is.Not.Zero);
                Assert.That(frame.OutputColor.LeaseId, Is.Not.Zero);
                Assert.That(frame.Depth.LeaseId, Is.Not.Zero);
                Assert.That(frame.MotionVectors.LeaseId, Is.Not.Zero);
                Assert.That(frame.Exposure.LeaseId, Is.Not.Zero);
                Assert.That(frame.BiasHint.LeaseId, Is.Not.Zero);
                Assert.That(frame.OutputColor.Width, Is.EqualTo(1920u));
                Assert.That(frame.OutputColor.Height, Is.EqualTo(1080u));
                Assert.That(frame.InputColor.LogicalDxgi, Is.EqualTo(10u));
                Assert.That(frame.Exposure.Width, Is.EqualTo(1u));
                Assert.That(frame.Constants.Flags, Is.EqualTo(0x0Bu));
            });
        }

        [Test]
        public void HdrpExecutionCoreRejectsMalformedResourcesWithoutBinding()
        {
            Assert.IsNull(DlssSRServiceRegistry.Service);
            var declaration = MakeDeclaration();
            var resources = ValidResources();
            var (noServiceSubmitted, noServiceOutcome, noServiceAction) = InvokeCore(declaration, resources);
            Assert.IsFalse(noServiceSubmitted);
            Assert.That(noServiceAction, Is.EqualTo("RejectClassic"));
            Assert.That(noServiceOutcome.Failure, Is.EqualTo(SrApiResult.Unavailable));

            var backend = new CaptureBackend();
            WithBackend(backend, _ =>
            {
                var input = Resolved(new IntPtr(11), 5, 1280, 720, 10);
                var output = Resolved(new IntPtr(22), 5, 1920, 1080, 26, 0x8);
                var depth = Resolved(new IntPtr(33), 5, 1280, 720, 40);
                var motion = Resolved(new IntPtr(44), 5, 1280, 720, 34);
                var cases = new (string name, object resources)[]
                {
                    ("extent", MakeResources(Resolved(new IntPtr(11), 5, 1279, 720), output, depth, motion)),
                    ("zero ptr", MakeResources(input, Resolved(IntPtr.Zero, 5, 1920, 1080, 26, 0x8), depth, motion)),
                    ("alias", MakeResources(input, Resolved(new IntPtr(11), 5, 1920, 1080, 26, 0x8), depth, motion)),
                    ("generation", MakeResources(Resolved(new IntPtr(11), 4, 1280, 720), output, depth, motion)),
                    ("dxgi", MakeResources(input, output, Resolved(new IntPtr(33), 5, 1280, 720, 0), motion))
                };
                foreach (var (name, candidate) in cases)
                {
                    var (submitted, outcome, action) = InvokeCore(declaration, candidate);
                    Assert.IsFalse(submitted, name);
                    Assert.That(action, Is.EqualTo("RejectClassic"), name);
                    Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Rejected), name);
                    Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.NotHanded), name);
                    Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.InvalidArgument), name);
                }
                Assert.That(backend.Submits, Is.Zero);
                Assert.That(backend.Leases.Count, Is.Zero);
            });
        }

        [Test]
        public void HdrpExecutionCoreRetiresLeasesForRejectedAndKeepsForUnknown()
        {
            var cases = new (string name, Func<SrFrameSnapshot, SrOutcomeSnapshot> respond, string action,
                int expectedLeases, bool active)[]
            {
                ("rejected", f => new SrOutcomeSnapshot(true, f.FrameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Busy, 0), "RejectClassic", 0, false),
                ("spatial", f => new SrOutcomeSnapshot(true, f.FrameId, 66, SrHandoff.Handed, SrOutcome.SpatialFallback,
                    SrDisposition.SpatialOutput, SrSdkObservation.CorrelatedFailure, SrApiResult.SdkError, -1),
                    "ConsumeSpatialFallback", 4, false),
                ("unknown", f => new SrOutcomeSnapshot(true, f.FrameId, 67, SrHandoff.Unknown, SrOutcome.Faulted,
                    SrDisposition.SuppressConsumption, SrSdkObservation.NoCall, SrApiResult.DeviceLost, 0),
                    "SuppressConsumption", 4, false),
                ("pending handed", f => new SrOutcomeSnapshot(true, f.FrameId, 68, SrHandoff.Handed, SrOutcome.Pending,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Ok, 0), "SuppressConsumption", 4, false),
                ("stale rejection", f => new SrOutcomeSnapshot(true, f.FrameId - 1, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Busy, 0), "SuppressConsumption", 4, false),
                ("outer only", f => new SrOutcomeSnapshot(true, f.FrameId, 69, SrHandoff.Handed, SrOutcome.Evaluated,
                    SrDisposition.SrOutput, SrSdkObservation.OuterResultOnly, SrApiResult.Ok, 0),
                    "SuppressConsumption", 4, false)
            };
            foreach (var (name, respond, action, expectedLeases, active) in cases)
            {
                var backend = new CaptureBackend { Respond = respond };
                WithBackend(backend, _ =>
                {
                    var (submitted, outcome, actualAction) = InvokeCore(MakeDeclaration(), ValidResources());
                    Assert.IsTrue(submitted, name);
                    Assert.That(actualAction, Is.EqualTo(action), name);
                    Assert.That(outcome.Active, Is.EqualTo(active), name);
                    Assert.That(backend.Submits, Is.EqualTo(1), name);
                    Assert.That(backend.Leases.Count, Is.EqualTo(expectedLeases), name);
                });
            }
        }

        [Test]
        public void HdrpExecutionCoreFailsClosedOnPartialLeaseBindingFailure()
        {
            foreach (var failSlot in new[] { SrResourceSlot.Depth, SrResourceSlot.MotionVectors, SrResourceSlot.BiasHint })
            {
                var backend = new CaptureBackend { FailSlot = failSlot };
                WithBackend(backend, _ =>
                {
                    var optional = failSlot == SrResourceSlot.BiasHint;
                    var declaration = MakeDeclaration(hasExposure: optional, hasBiasHint: optional);
                    var (submitted, outcome, action) = InvokeCore(declaration, ValidResources(optional: optional));
                    Assert.IsFalse(submitted, failSlot.ToString());
                    Assert.That(action, Is.EqualTo("RejectClassic"), failSlot.ToString());
                    Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Rejected), failSlot.ToString());
                    Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.Unavailable), failSlot.ToString());
                    Assert.That(backend.Submits, Is.Zero, failSlot.ToString());
                    Assert.That(backend.Leases.Count, Is.Zero, failSlot.ToString());
                });
            }
        }
    }
}
