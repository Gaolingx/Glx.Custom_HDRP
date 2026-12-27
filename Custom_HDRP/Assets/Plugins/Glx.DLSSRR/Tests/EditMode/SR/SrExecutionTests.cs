using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;

namespace Glx.DLSSRR.Tests.EditMode
{
    public sealed class SrExecutionTests
    {
        const string HdrpPassType = "UnityEngine.Rendering.HighDefinition.DLSSPass, Unity.RenderPipelines.HighDefinition.Runtime";
        const BindingFlags StaticAny = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static readonly SrSettings DefaultSettings = new SrSettings(SrQuality.Quality, SrPreset.Default,
            SrExposurePolicy.SdkAuto, true, true, false, 1920, 1080, 7);
        static readonly SrResourceBinding InputBinding = new SrResourceBinding(11, 0, 0, 1280, 720, 10);
        static readonly SrResourceBinding OutputBinding = new SrResourceBinding(12, 0, 0, 1920, 1080, 10);
        static readonly SrResourceBinding DepthBinding = new SrResourceBinding(13, 0, 0, 1280, 720, 40);
        static readonly SrResourceBinding MotionBinding = new SrResourceBinding(14, 0, 0, 1280, 720, 34);

        sealed class ExecutionBackend : ISrBackend, ISrExecutionBackend
        {
            public SrCapabilitySnapshot Capability { get; set; } =
                new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.AdmittedEditor, 1, 2, 2, 14, 16, SrApiResult.Ok);
            public int Queries, Submits;
            public SrFrameSnapshot LastFrame;
            public Func<SrFrameSnapshot, SrOutcomeSnapshot> Respond = f => Success(f);

            public SrOptimalSize GetOptimalSettings(in SrSettings settings)
            {
                ++Queries;
                return new SrOptimalSize(1280, 720, 960, 540, 1600, 900, settings.Revision, SrApiResult.Ok);
            }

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

        sealed class QueryOnlyBackend : ISrBackend
        {
            public SrCapabilitySnapshot Capability { get; set; } =
                new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.AdmittedEditor, 1, 2, 2, 14, 16, SrApiResult.Ok);
            public SrOptimalSize GetOptimalSettings(in SrSettings settings) =>
                new SrOptimalSize(1280, 720, 960, 540, 1600, 900, settings.Revision, SrApiResult.Ok);
        }

        static SrCameraConstants Constants(uint flags = 0x07, Vector2? jitter = null) =>
            new SrCameraConstants(Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity,
                jitter ?? new Vector2(0.25f, -0.5f), Vector2.One, Vector2.Zero,
                new Vector3(0f, 1f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 0f, 1f),
                0.1f, 1000f, 60f, 16f / 9f, 65000f, flags);

        static SrFrameSnapshot Frame(
            SrSettings? settings = null, SrCameraConstants? constants = null,
            float preExposure = 1f, float exposureScale = 1f,
            SrResourceBinding? input = null, SrResourceBinding? output = null,
            SrResourceBinding? depth = null, SrResourceBinding? motion = null,
            SrResourceBinding? exposure = null, SrResourceBinding? bias = null,
            ulong frameId = 10, ulong resourceGeneration = 5, ulong requestRevision = 3,
            int cameraId = 42, uint viewId = 1, uint sdkFrameIndex = 100) =>
            new SrFrameSnapshot(cameraId, viewId, frameId, sdkFrameIndex, resourceGeneration, requestRevision,
                settings ?? DefaultSettings, constants ?? Constants(), preExposure, exposureScale,
                input ?? InputBinding, output ?? OutputBinding, depth ?? DepthBinding, motion ?? MotionBinding,
                exposure ?? default, bias ?? default);

        static void AssertRejected(SrOutcomeSnapshot outcome, ulong frameId, SrApiResult failure)
        {
            Assert.IsTrue(outcome.Requested);
            Assert.IsFalse(outcome.Active);
            Assert.That(outcome.FrameId, Is.EqualTo(frameId));
            Assert.That(outcome.BatchId, Is.Zero);
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.NotHanded));
            Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Rejected));
            Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.None));
            Assert.That(outcome.Observation, Is.EqualTo(SrSdkObservation.NoCall));
            Assert.That(outcome.Failure, Is.EqualTo(failure));
            Assert.That(outcome.SdkResult, Is.Zero);
        }

        static void AssertFaulted(SrOutcomeSnapshot outcome, ulong frameId, SrApiResult failure)
        {
            Assert.IsTrue(outcome.Requested);
            Assert.IsFalse(outcome.Active);
            Assert.That(outcome.FrameId, Is.EqualTo(frameId));
            Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Unknown));
            Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Faulted));
            Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.SuppressConsumption));
            Assert.That(outcome.Observation, Is.EqualTo(SrSdkObservation.NoCall));
            Assert.That(outcome.Failure, Is.EqualTo(failure));
        }

        static Type HdrpPass() => Type.GetType(HdrpPassType, true);

        static MethodInfo HdrpPassMethod(string name, int parameterCount)
        {
            var matches = HdrpPass().GetMethods(StaticAny)
                .Where(m => m.Name == name && m.GetParameters().Length == parameterCount).ToArray();
            Assert.That(matches.Length, Is.EqualTo(1), name);
            return matches[0];
        }

        [Test]
        public void MissingProviderRejectsSubmissionWithoutPublishingService()
        {
            Assert.IsNull(DlssSRServiceRegistry.Service);
            var frame = Frame();
            var outcome = DlssSRBackendRegistry.SubmitFrame(in frame);
            AssertRejected(outcome, frame.FrameId, SrApiResult.Unavailable);
            Assert.IsNull(DlssSRServiceRegistry.Service);
        }

        [Test]
        public void QueryOnlyRegistrationRejectsSubmission()
        {
            var backend = new QueryOnlyBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
            {
                Assert.IsFalse(service.LastOutcome.Requested);
                Assert.That(service.LastOutcome.FrameId, Is.Zero);
                var frame = Frame();
                var outcome = service.SubmitFrame(in frame);
                AssertRejected(outcome, frame.FrameId, SrApiResult.Unavailable);
                Assert.That(service.LastOutcome, Is.EqualTo(outcome));
            }
            Assert.IsNull(DlssSRServiceRegistry.Service);
        }

        [Test]
        public void CapabilityGatesRejectBeforeExecution()
        {
            var frame = Frame();
            var cases = new[]
            {
                (new SrCapabilitySnapshot(false, SrAvailability.Available, SrHostScope.AdmittedEditor, 1, 2, 2, 14, 16, SrApiResult.Unavailable), SrApiResult.Unavailable),
                (new SrCapabilitySnapshot(true, SrAvailability.Unavailable, SrHostScope.AdmittedEditor, 1, 2, 2, 14, 16, SrApiResult.SdkError), SrApiResult.SdkError),
                (new SrCapabilitySnapshot(true, SrAvailability.Available, default, 1, 2, 2, 14, 16, SrApiResult.Ok), SrApiResult.InvalidState)
            };
            foreach (var (capability, expected) in cases)
            {
                var backend = new ExecutionBackend { Capability = capability };
                Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
                using (service)
                {
                    var outcome = service.SubmitFrame(in frame);
                    AssertRejected(outcome, frame.FrameId, expected);
                    Assert.That(backend.Submits, Is.Zero);
                    Assert.That(backend.Queries, Is.Zero);
                }
            }
        }

        [Test]
        public void NonDefaultPresetRequiresDiagnosticScope()
        {
            var settings = new SrSettings(SrQuality.Quality, SrPreset.J, SrExposurePolicy.SdkAuto, true, true, false, 1920, 1080, 7);
            var frame = Frame(settings: settings);
            var admitted = new ExecutionBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(admitted, out var service));
            using (service)
            {
                var outcome = service.SubmitFrame(in frame);
                AssertRejected(outcome, frame.FrameId, SrApiResult.Unsupported);
                Assert.That(admitted.Submits, Is.Zero);
                Assert.That(service.LastOutcome.Failure, Is.EqualTo(SrApiResult.Unsupported));
            }
            var diagnostic = new ExecutionBackend
            {
                Capability = new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.Synthetic, 1, 2, 2, 14, 16, SrApiResult.Ok)
            };
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(diagnostic, out var diagnosticService));
            using (diagnosticService)
            {
                var outcome = diagnosticService.SubmitFrame(in frame);
                Assert.IsTrue(outcome.Active);
                Assert.That(diagnostic.Submits, Is.EqualTo(1));
            }
        }

        [Test]
        public void InvalidFramesRejectBeforeSubmitting()
        {
            var backend = new ExecutionBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
            {
                void Reject(string name, SrFrameSnapshot frame)
                {
                    var outcome = service.SubmitFrame(in frame);
                    AssertRejected(outcome, frame.FrameId, SrApiResult.InvalidArgument);
                    Assert.That(service.LastOutcome.Failure, Is.EqualTo(SrApiResult.InvalidArgument), name);
                }
                Reject("frame id", Frame(frameId: 0));
                Reject("request revision", Frame(requestRevision: 0));
                Reject("resource generation", Frame(resourceGeneration: 0));
                Reject("settings revision", Frame(settings: new SrSettings(SrQuality.Quality, SrPreset.Default, SrExposurePolicy.SdkAuto, true, true, false, 1920, 1080, 0)));
                Reject("quality", Frame(settings: new SrSettings((SrQuality)99, SrPreset.Default, SrExposurePolicy.SdkAuto, true, true, false, 1920, 1080, 7)));
                Reject("preset", Frame(settings: new SrSettings(SrQuality.Quality, (SrPreset)99, SrExposurePolicy.SdkAuto, true, true, false, 1920, 1080, 7)));
                Reject("exposure policy", Frame(settings: new SrSettings(SrQuality.Quality, SrPreset.Default, (SrExposurePolicy)99, true, true, false, 1920, 1080, 7)));
                Reject("settings extent", Frame(settings: new SrSettings(SrQuality.Quality, SrPreset.Default, SrExposurePolicy.SdkAuto, true, true, false, 0, 1080, 7)));
                Reject("input lease", Frame(input: new SrResourceBinding(0, 0, 0, 1280, 720, 10)));
                Reject("output extent", Frame(output: new SrResourceBinding(12, 0, 0, 1919, 1080, 10)));
                Reject("input larger than output", Frame(input: new SrResourceBinding(11, 0, 0, 2000, 720, 10),
                    depth: new SrResourceBinding(13, 0, 0, 2000, 720, 40), motion: new SrResourceBinding(14, 0, 0, 2000, 720, 34)));
                Reject("depth extent", Frame(depth: new SrResourceBinding(13, 0, 0, 1279, 720, 40)));
                Reject("motion extent", Frame(motion: new SrResourceBinding(14, 0, 0, 1280, 719, 34)));
                Reject("required format absent", Frame(depth: new SrResourceBinding(13, 0, 0, 1280, 720, 0)));
                Reject("required format invalid", Frame(depth: new SrResourceBinding(13, 0, 0, 1280, 720, uint.MaxValue)));
                Reject("binding overflow", Frame(input: new SrResourceBinding(11, uint.MaxValue, 0, 1280, 720, 10)));
                Reject("absent exposure residue", Frame(exposure: new SrResourceBinding(0, 1, 0, 0, 0, 0)));
                Reject("absent bias residue", Frame(bias: new SrResourceBinding(0, 0, 0, 0, 0, 10)));
                Reject("exposure extent", Frame(exposure: new SrResourceBinding(15, 0, 0, 2, 1, 28)));
                Reject("bias extent", Frame(bias: new SrResourceBinding(16, 0, 0, 640, 360, 28)));
                Reject("output aliases input", Frame(output: new SrResourceBinding(11, 0, 0, 1920, 1080, 10)));
                Reject("output aliases depth", Frame(output: new SrResourceBinding(13, 0, 0, 1920, 1080, 10)));
                Reject("output aliases motion", Frame(output: new SrResourceBinding(14, 0, 0, 1920, 1080, 10)));
                Reject("reserved flags", Frame(constants: Constants(0x47)));
                Reject("non-finite jitter", Frame(constants: Constants(jitter: new Vector2(float.NaN, 0f))));
                Reject("non-finite pre exposure", Frame(preExposure: float.NaN));
                Reject("non-finite exposure scale", Frame(exposureScale: float.PositiveInfinity));
                Assert.That(backend.Submits, Is.Zero);
                Assert.That(backend.Queries, Is.Zero);
            }
        }

        [Test]
        public void BoundOptionalSlotsAreAccepted()
        {
            var backend = new ExecutionBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
            {
                var frame = Frame(exposure: new SrResourceBinding(15, 0, 0, 1, 1, 28),
                    bias: new SrResourceBinding(16, 0, 0, 1280, 720, 28));
                var outcome = service.SubmitFrame(in frame);
                Assert.IsTrue(outcome.Active);
                Assert.That(backend.Submits, Is.EqualTo(1));
                Assert.That(backend.LastFrame.Exposure.LeaseId, Is.EqualTo(15UL));
                Assert.That(backend.LastFrame.BiasHint.LeaseId, Is.EqualTo(16UL));
            }
        }

        [Test]
        public void CorrelatedSuccessPublishesActiveOutcome()
        {
            var backend = new ExecutionBackend
            {
                Respond = f => new SrOutcomeSnapshot(false, f.FrameId, 55, SrHandoff.Handed, SrOutcome.Evaluated,
                    SrDisposition.SrOutput, SrSdkObservation.CorrelatedSuccess, SrApiResult.Ok, 5)
            };
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
            {
                var frame = Frame();
                var outcome = service.SubmitFrame(in frame);
                Assert.IsTrue(outcome.Requested);
                Assert.IsTrue(outcome.Active);
                Assert.That(outcome.FrameId, Is.EqualTo(frame.FrameId));
                Assert.That(outcome.BatchId, Is.EqualTo(55UL));
                Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Handed));
                Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Evaluated));
                Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.SrOutput));
                Assert.That(outcome.Observation, Is.EqualTo(SrSdkObservation.CorrelatedSuccess));
                Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.Ok));
                Assert.That(outcome.SdkResult, Is.EqualTo(5));
                Assert.That(service.LastOutcome, Is.EqualTo(outcome));
                Assert.That(backend.Submits, Is.EqualTo(1));
                Assert.That(backend.LastFrame.CameraId, Is.EqualTo(frame.CameraId));
                Assert.That(backend.LastFrame.Settings.Revision, Is.EqualTo(frame.Settings.Revision));
                Assert.That(backend.LastFrame.InputColor.LeaseId, Is.EqualTo(frame.InputColor.LeaseId));
            }
        }

        [Test]
        public void SpatialFallbackRequiresHandedCorrelatedFailure()
        {
            var frame = Frame();
            var accepted = new ExecutionBackend
            {
                Respond = f => new SrOutcomeSnapshot(true, f.FrameId, 66, SrHandoff.Handed, SrOutcome.SpatialFallback,
                    SrDisposition.SpatialOutput, SrSdkObservation.CorrelatedFailure, SrApiResult.SdkError, -1)
            };
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(accepted, out var service));
            using (service)
            {
                var outcome = service.SubmitFrame(in frame);
                Assert.IsTrue(outcome.Requested);
                Assert.IsFalse(outcome.Active);
                Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Handed));
                Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.SpatialFallback));
                Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.SpatialOutput));
                Assert.That(outcome.Observation, Is.EqualTo(SrSdkObservation.CorrelatedFailure));
                Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.SdkError));
                Assert.That(outcome.BatchId, Is.EqualTo(66UL));
            }

            var invalid = new[]
            {
                new SrOutcomeSnapshot(true, frame.FrameId, 67, SrHandoff.NotHanded, SrOutcome.SpatialFallback,
                    SrDisposition.SpatialOutput, SrSdkObservation.CorrelatedFailure, SrApiResult.SdkError, -1),
                new SrOutcomeSnapshot(true, frame.FrameId, 68, SrHandoff.Handed, SrOutcome.SpatialFallback,
                    SrDisposition.SpatialOutput, SrSdkObservation.CorrelatedSuccess, SrApiResult.SdkError, -1),
                new SrOutcomeSnapshot(true, frame.FrameId, 69, SrHandoff.Handed, SrOutcome.SpatialFallback,
                    SrDisposition.SpatialOutput, SrSdkObservation.CorrelatedFailure, SrApiResult.Ok, -1)
            };
            foreach (var response in invalid)
            {
                var backend = new ExecutionBackend { Respond = _ => response };
                Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var invalidService));
                using (invalidService)
                {
                    var outcome = invalidService.SubmitFrame(in frame);
                    AssertFaulted(outcome, frame.FrameId, SrApiResult.InvalidState);
                    Assert.That(outcome.BatchId, Is.EqualTo(response.BatchId));
                }
            }
        }

        [Test]
        public void UncorrelatedOrMismatchedOutcomesAreIsolated()
        {
            var frame = Frame();
            var cases = new (string name, Func<SrFrameSnapshot, SrOutcomeSnapshot> respond, SrApiResult failure)[]
            {
                ("outer result only", f => new SrOutcomeSnapshot(true, f.FrameId, 1, SrHandoff.Handed, SrOutcome.Evaluated,
                    SrDisposition.SrOutput, SrSdkObservation.OuterResultOnly, SrApiResult.Ok, 0), SrApiResult.InvalidState),
                ("mismatched frame", f => new SrOutcomeSnapshot(true, f.FrameId + 1, 2, SrHandoff.Handed, SrOutcome.Evaluated,
                    SrDisposition.SrOutput, SrSdkObservation.CorrelatedSuccess, SrApiResult.Ok, 0), SrApiResult.InvalidState),
                ("evaluated without disposition", f => new SrOutcomeSnapshot(true, f.FrameId, 3, SrHandoff.Handed, SrOutcome.Evaluated,
                    SrDisposition.None, SrSdkObservation.CorrelatedSuccess, SrApiResult.Ok, 0), SrApiResult.InvalidState),
                ("rejected without failure", f => new SrOutcomeSnapshot(true, f.FrameId, 4, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Ok, 0), SrApiResult.InvalidState),
                ("unknown disposition", f => new SrOutcomeSnapshot(true, f.FrameId, 5, SrHandoff.Handed, SrOutcome.Evaluated,
                    (SrDisposition)99, SrSdkObservation.CorrelatedSuccess, SrApiResult.Ok, 0), SrApiResult.InvalidState),
                ("throw", f => throw new InvalidOperationException("boom"), SrApiResult.Internal)
            };
            foreach (var (name, respond, failure) in cases)
            {
                var backend = new ExecutionBackend { Respond = respond };
                Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service), name);
                using (service)
                {
                    var outcome = service.SubmitFrame(in frame);
                    AssertFaulted(outcome, frame.FrameId, failure);
                    Assert.That(service.LastOutcome.Failure, Is.EqualTo(failure), name);
                }
            }
        }

        [Test]
        public void SuppressConsumptionAndBackendRejectionArePublished()
        {
            var frame = Frame();
            var suppress = new ExecutionBackend
            {
                Respond = f => new SrOutcomeSnapshot(true, f.FrameId, 88, SrHandoff.Unknown, SrOutcome.Faulted,
                    SrDisposition.SuppressConsumption, SrSdkObservation.NoCall, SrApiResult.DeviceLost, 0)
            };
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(suppress, out var service));
            using (service)
            {
                var outcome = service.SubmitFrame(in frame);
                Assert.IsFalse(outcome.Active);
                Assert.That(outcome.BatchId, Is.EqualTo(88UL));
                Assert.That(outcome.Handoff, Is.EqualTo(SrHandoff.Unknown));
                Assert.That(outcome.Outcome, Is.EqualTo(SrOutcome.Faulted));
                Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.SuppressConsumption));
                Assert.That(outcome.Failure, Is.EqualTo(SrApiResult.DeviceLost));
            }

            var reject = new ExecutionBackend
            {
                Respond = f => new SrOutcomeSnapshot(true, f.FrameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Busy, 0)
            };
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(reject, out var rejectService));
            using (rejectService)
            {
                var outcome = rejectService.SubmitFrame(in frame);
                AssertRejected(outcome, frame.FrameId, SrApiResult.Busy);
                Assert.That(rejectService.LastOutcome, Is.EqualTo(outcome));
            }
        }

        [Test]
        public void DisposedServiceRejectsFurtherSubmissions()
        {
            var backend = new ExecutionBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            var frame = Frame();
            Assert.IsTrue(service.SubmitFrame(in frame).Active);
            service.Dispose();
            Assert.IsNull(DlssSRServiceRegistry.Service);
            var rejected = service.SubmitFrame(in frame);
            AssertRejected(rejected, frame.FrameId, SrApiResult.Unavailable);
            Assert.That(backend.Submits, Is.EqualTo(1));
            Assert.That(service.LastOutcome, Is.EqualTo(rejected));
        }

        [Test]
        public void PlayerHostProviderStaysClosedUntilAdmitted()
        {
            Assert.IsNull(DlssSRServiceRegistry.Service);
            Assert.IsFalse(DlssSRPlayerHost.HostAdmissionSigned);
            Assert.IsFalse(DlssSRPlayerHost.TryProvide(out var backend, out var service, out var reason));
            Assert.IsNull(backend);
            Assert.IsNull(service);
            Assert.That(reason, Does.Contain("SR-HOST-P"));
            Assert.IsNull(DlssSRServiceRegistry.Service);
        }

        [Test]
        public void EditorHostProviderStaysClosedUntilAdmitted()
        {
            Assert.IsNull(DlssSRServiceRegistry.Service);
            var type = Type.GetType("Glx.DLSSRR.Editor.DlssSREditorHost, Assembly-CSharp-Editor-firstpass", true);
            Assert.That((bool)type.GetField("HostAdmissionSigned", StaticAny).GetValue(null), Is.False);
            var tryProvide = type.GetMethod("TryProvide", StaticAny);
            Assert.IsNotNull(tryProvide);
            var args = new object[] { null, null, null };
            Assert.IsFalse((bool)tryProvide.Invoke(null, args));
            Assert.IsNull(args[0]);
            Assert.IsNull(args[1]);
            Assert.That(args[2], Does.Contain("SR-HOST-E"));
            Assert.IsNull(DlssSRServiceRegistry.Service);
        }

        [Test]
        public void HdrpPassMapsLegacyQualityValuesToSrQuality()
        {
            var map = HdrpPassMethod("TryMapStreamlineSRQuality", 2);
            var outType = map.GetParameters()[1].ParameterType.GetElementType();
            var expected = new[] { "Performance", "Balanced", "Quality", "UltraPerformance", "DLAA" };
            for (uint value = 0; value <= 4; ++value)
            {
                var args = new object[] { value, Enum.ToObject(outType, 0) };
                Assert.IsTrue((bool)map.Invoke(null, args), value.ToString());
                Assert.That(args[1].ToString(), Is.EqualTo(expected[value]));
            }
            foreach (var value in new[] { 5u, 99u, uint.MaxValue })
            {
                var args = new object[] { value, Enum.ToObject(outType, 4) };
                Assert.IsFalse((bool)map.Invoke(null, args), value.ToString());
                Assert.That(args[1].ToString(), Is.EqualTo("Performance"));
            }
        }

        [Test]
        public void HdrpPassSettingsMapQualityAndRejectInvalidInput()
        {
            var create = HdrpPassMethod("TryCreateStreamlineSRSettings", 8);
            var settingsType = create.GetParameters()[7].ParameterType.GetElementType();
            object[] Args(uint quality, SrExposurePolicy exposure = SrExposurePolicy.SdkAuto, uint width = 1920,
                uint height = 1080, ulong revision = 5) =>
                new object[] { quality, exposure, true, false, width, height, revision, Activator.CreateInstance(settingsType) };

            var args = Args(2);
            Assert.IsTrue((bool)create.Invoke(null, args));
            var settings = (SrSettings)args[7];
            Assert.That(settings.Quality, Is.EqualTo(SrQuality.Quality));
            Assert.That(settings.Preset, Is.EqualTo(SrPreset.Default));
            Assert.That(settings.ExposurePolicy, Is.EqualTo(SrExposurePolicy.SdkAuto));
            Assert.IsTrue(settings.UseOptimalSettings);
            Assert.IsTrue(settings.ColorHdr);
            Assert.IsFalse(settings.AlphaUpscaling);
            Assert.That(settings.Width, Is.EqualTo(1920u));
            Assert.That(settings.Height, Is.EqualTo(1080u));
            Assert.That(settings.Revision, Is.EqualTo(5UL));

            Assert.IsFalse((bool)create.Invoke(null, Args(5)));
            Assert.IsFalse((bool)create.Invoke(null, Args(2, width: 0)));
            Assert.IsFalse((bool)create.Invoke(null, Args(2, height: 0)));
            Assert.IsFalse((bool)create.Invoke(null, Args(2, revision: 0)));
            Assert.IsFalse((bool)create.Invoke(null, Args(2, exposure: (SrExposurePolicy)99)));
        }

        [Test]
        public void HdrpPassSubmitsFrozenFrameThroughServiceFacade()
        {
            var submit = HdrpPass().GetMethods(StaticAny).Single(m => m.Name == "SubmitStreamlineSRFrame" &&
                m.GetParameters()[0].ParameterType.IsByRef &&
                m.GetParameters()[0].ParameterType.GetElementType() == typeof(SrFrameSnapshot));
            Assert.That(submit.GetParameters()[0].ParameterType.IsByRef, Is.True);
            var frame = Frame();

            var rejected = (SrOutcomeSnapshot)submit.Invoke(null, new object[] { frame });
            AssertRejected(rejected, frame.FrameId, SrApiResult.Unavailable);

            var backend = new ExecutionBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            using (service)
            {
                var outcome = (SrOutcomeSnapshot)submit.Invoke(null, new object[] { frame });
                Assert.IsTrue(outcome.Requested);
                Assert.IsTrue(outcome.Active);
                Assert.That(outcome.FrameId, Is.EqualTo(frame.FrameId));
                Assert.That(outcome.BatchId, Is.EqualTo(77UL));
                Assert.That(outcome.Disposition, Is.EqualTo(SrDisposition.SrOutput));
                Assert.That(backend.Submits, Is.EqualTo(1));
            }
        }

        [Test]
        public void HdrpPassBuildsFrozenSnapshotFromSubmitInput()
        {
            var pass = HdrpPass();
            var inputType = pass.GetNestedType("StreamlineSRSubmitInput", BindingFlags.NonPublic | BindingFlags.Public);
            Assert.IsNotNull(inputType);
            var ctor = inputType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Single();
            var method = pass.GetMethods(StaticAny).Single(m => m.Name == "SubmitStreamlineSRFrame" &&
                m.GetParameters()[0].ParameterType.IsByRef &&
                m.GetParameters()[0].ParameterType.GetElementType() == inputType);
            var frame = Frame();
            var capture = new ExecutionBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(capture, out var service));
            using (service)
            {
                var input = ctor.Invoke(new object[] { frame.CameraId, frame.ViewId, frame.FrameId, frame.SdkFrameIndex,
                    frame.ResourceGeneration, frame.RequestRevision, frame.Settings, frame.Constants, frame.PreExposure,
                    frame.ExposureScale, frame.InputColor, frame.OutputColor, frame.Depth, frame.MotionVectors,
                    frame.Exposure, frame.BiasHint });
                var outcome = (SrOutcomeSnapshot)method.Invoke(null, new object[] { input });
                Assert.IsTrue(outcome.Active);
                Assert.That(capture.Submits, Is.EqualTo(1));
                Assert.That(capture.LastFrame.FrameId, Is.EqualTo(frame.FrameId));
                Assert.That(capture.LastFrame.Settings.Quality, Is.EqualTo(frame.Settings.Quality));
                Assert.That(capture.LastFrame.InputColor.LeaseId, Is.EqualTo(frame.InputColor.LeaseId));
                Assert.That(capture.LastFrame.Depth.LogicalDxgi, Is.EqualTo(frame.Depth.LogicalDxgi));
            }
        }

        [Test]
        public void HdrpPassDrsHelpersConsumeValidatedOptimalSettings()
        {
            var pass = HdrpPass();
            var scale = HdrpPassMethod("GetStreamlineSRScale", 2);
            var rect = new UnityEngine.Rect(0f, 0f, 1920f, 1080f);
            var optimal = new SrOptimalSize(1280, 720, 960, 540, 1600, 900, 7, SrApiResult.Ok);
            Assert.That((float)scale.Invoke(null, new object[] { optimal, rect }), Is.EqualTo(66.66667f).Within(0.001f));
            Assert.That((float)scale.Invoke(null, new object[] { new SrOptimalSize(0, 0, 0, 0, 0, 0, 7, SrApiResult.SdkError), rect }),
                Is.EqualTo(100f));
            Assert.That((float)scale.Invoke(null, new object[] { new SrOptimalSize(2000, 720, 960, 540, 2000, 900, 7, SrApiResult.Ok), rect }),
                Is.EqualTo(100f));
            Assert.That((float)scale.Invoke(null, new object[] { optimal, new UnityEngine.Rect(0f, 0f, 0f, 1080f) }),
                Is.EqualTo(100f));

            var apply = HdrpPassMethod("TryApplyStreamlineSRLimits", 3);
            var drsType = apply.GetParameters()[2].ParameterType.GetElementType();
            var minField = drsType.GetField("minPercentage");
            var maxField = drsType.GetField("maxPercentage");
            var args = new object[] { optimal, rect, Activator.CreateInstance(drsType) };
            Assert.IsTrue((bool)apply.Invoke(null, args));
            Assert.That((float)minField.GetValue(args[2]), Is.EqualTo(50f).Within(0.001f));
            Assert.That((float)maxField.GetValue(args[2]), Is.EqualTo(83.33333f).Within(0.001f));

            var untouched = Activator.CreateInstance(drsType);
            float beforeMin = (float)minField.GetValue(untouched);
            float beforeMax = (float)maxField.GetValue(untouched);
            var invalid = new object[] { new SrOptimalSize(1280, 720, 960, 540, 1921, 900, 7, SrApiResult.Ok), rect, untouched };
            Assert.IsFalse((bool)apply.Invoke(null, invalid));
            Assert.That((float)minField.GetValue(invalid[2]), Is.EqualTo(beforeMin));
            Assert.That((float)maxField.GetValue(invalid[2]), Is.EqualTo(beforeMax));

            var rejected = new object[] { new SrOptimalSize(0, 0, 0, 0, 0, 0, 7, SrApiResult.SdkError), rect, untouched };
            Assert.IsFalse((bool)apply.Invoke(null, rejected));
        }
    }
}
