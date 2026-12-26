using System;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using NUnit.Framework;
using Inputs = UnityEngine.Rendering.HighDefinition.HDRenderPipeline.RRPreflightInputs;

namespace UnityEngine.Rendering.HighDefinition.Tests
{
    public class RRPreflightTests
    {
        sealed class Service : IDlssRRRuntimeService
        {
            public DlssRRRequestedMode RequestedMode { get; set; } = DlssRRRequestedMode.RayReconstruction;
            public DlssRRQualityMode RequestedQuality { get; set; } = DlssRRQualityMode.Quality;
            public DlssRRPreset RequestedPreset { get; set; }
            public bool supported = true, certified = true;
            public DlssRRRenderableClass classes = DlssRRRenderableClass.DeferredLit;
            public int probes, reports;
            public DlssRRServiceSnapshot state;

            public bool QuerySupport(out int code, out string reason)
            {
                ++probes;
                code = supported ? 0 : 71;
                reason = supported ? null : "device unavailable";
                return supported;
            }

            public bool TryGetCoverageProfile(int id, out DlssRRContentProfileSnapshot profile, out int code, out string reason)
            {
                Assert.AreEqual(17, id);
                profile = new DlssRRContentProfileSnapshot(9, 2, 1, classes,
                    DlssRRTransparencyPolicy.Unsupported, false, false, true);
                code = certified ? 0 : 72;
                reason = certified ? null : "not certified";
                return certified;
            }

            public DlssRRServiceSnapshot GetCameraSnapshot(int id) => state;
            public void ReportCameraState(int id, DlssRRActiveMode mode, DlssRRAvailability availability,
                DlssRRExecutionOutcome outcome, int code, string reason)
            {
                Assert.AreEqual(17, id);
                ++reports;
                state = new DlssRRServiceSnapshot(RequestedMode, mode, availability, outcome, 0, code, reason, 0, 0);
            }

            public bool TryGetOptimalSettings(uint w, uint h, DlssRRQualityMode mode, out uint rw, out uint rh, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryGetVram(int id, out ulong bytes, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint id, DlssRRViewportDesc viewport, out DlssRRRenderEventTicket ticket, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket, out int code, out string reason) => throw new InvalidOperationException();
            public bool TryGetSubmissionResult(int id, out DlssRRExecutionOutcome outcome, out int code, out string reason) => throw new InvalidOperationException();
            public void RequestResetHistory(int id) => throw new InvalidOperationException();
            public void RequestRetry(int id) => throw new InvalidOperationException();
        }

        Service service;
        Inputs input;

        [SetUp]
        public void Prepare()
        {
            service = new Service();
            var identity = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
            input = new Inputs
            {
                cameraId = 17, frameIndex = 8, postProcess = true,
                actual = new Vector2Int(1280, 720), target = new Vector2Int(1280, 720), output = new Vector2Int(1920, 1080),
                viewport = new DlssRRViewportDesc(17, 1280, 720, 1920, 1080, service.RequestedQuality,
                    service.RequestedPreset, true, true, false, identity, identity),
                descriptorsValid = true, preExposure = 0.5f, exposureScale = 1,
                queueFallbackValidated = true, nativeFallbackValidated = true
            };
        }

        static DlssRRGuideCoverageReport Report(ulong id = 9, uint version = 2, uint frame = 8, ulong visible = 1,
            ulong unsupported = 0, uint unknown = 0, uint materials = 0, uint required = 3, uint ready = 7, int code = 0)
            => new DlssRRGuideCoverageReport(id, version, frame, visible, unsupported, unknown, materials,
                required, ready, code, code == 0 ? null : "producer missing");

        void Check(DlssRRGuideCoverageReport? report, DlssRRAvailability availability = DlssRRAvailability.Unsupported)
        {
            var expected = availability == DlssRRAvailability.Ready ? DlssRRActiveMode.RayReconstruction : DlssRRActiveMode.Off;
            Assert.AreEqual(expected, RRPreflight.Evaluate(service, input, report));
            Assert.AreEqual(1, service.reports);
            Assert.AreEqual(expected, service.state.ActiveMode);
            Assert.AreEqual(availability, service.state.Availability);
            Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, service.state.LastExecutionOutcome);
            Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
            Assert.AreEqual(expected == DlssRRActiveMode.Off, service.state.FailureCode != 0);
            Assert.AreEqual(expected == DlssRRActiveMode.Off, !string.IsNullOrEmpty(service.state.FailureReason));
        }

        [Test]
        public void CertifiedRouteDoesNotAllocateOrSubmit() => Check(Report(), DlssRRAvailability.Ready);

        [Test]
        public void MissingLiveEvidenceCannotActivate() => Check(null, DlssRRAvailability.WaitingForResources);

        [Test]
        public void CallerSuppliedProducersMustBeComplete()
        {
            var incomplete = (RRProducer)uint.MaxValue & ~RRProducer.Deferred;
            var report = RRGuideCoverageBuilder.Build(service, input.cameraId, input.frameIndex, true, false, false, incomplete);
            Check(report);
            StringAssert.Contains("Missing RR producers: Deferred", service.state.FailureReason);
        }

        [Test]
        public void AlphaTestClassStaysUnavailableWithoutProductionProducers()
        {
            service.classes = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.AlphaTest;
            var incomplete = (RRProducer)uint.MaxValue & ~RRProducer.Deferred;
            var report = RRGuideCoverageBuilder.Build(service, input.cameraId, input.frameIndex, true, false, false, incomplete);
            Assert.AreEqual(0UL, report.UnsupportedClasses);
            Assert.AreNotEqual(0, report.FailureCode);
            StringAssert.Contains("Missing RR producers: Deferred", report.FailureReason);
            Check(report);
        }

        sealed class CoverageProbePass : CustomPass { }

        [Test]
        public void ExecutableCustomPassRejectsAnOtherwiseCertifiedProfile()
        {
            var cameraObject = new GameObject("RR custom pass camera", typeof(Camera));
            var otherObject = new GameObject("Other camera", typeof(Camera));
            var volumeObject = new GameObject("RR custom pass volume", typeof(CustomPassVolume));
            var camera = cameraObject.GetComponent<Camera>();
            var hd = new HDCamera(camera) { volumeAnchor = camera.transform, volumeLayerMask = 0 };
            var volume = volumeObject.GetComponent<CustomPassVolume>();
            var pass = new CoverageProbePass { enabled = false };
            volume.customPasses.Add(pass);
            DlssRRGuideCoverageReport Capture()
            {
                CustomPassVolume.Update(hd);
                return RRGuideCoverageBuilder.Build(service, input.cameraId, input.frameIndex, true, false, false,
                    (RRProducer)uint.MaxValue & ~RRProducer.Input, CustomPassVolume.HasExecutablePass(hd));
            }
            const ulong custom = (ulong)DlssRRRenderableClass.Custom;
            try
            {
                volume.targetCamera = camera;
                var disabled = Capture();
                Assert.AreEqual(0UL, disabled.UnsupportedClasses & custom);
                StringAssert.Contains("Missing RR producers", disabled.FailureReason);

                pass.enabled = true;
                volume.targetCamera = otherObject.GetComponent<Camera>();
                Assert.AreEqual(0UL, Capture().UnsupportedClasses & custom);

                volume.targetCamera = camera;
                var active = Capture();
                Assert.AreEqual(custom, active.VisibleClasses & custom);
                Assert.AreEqual(custom, active.UnsupportedClasses & custom);
                Assert.AreEqual(uint.MaxValue, active.UnknownRendererCount);
                Assert.AreEqual(uint.MaxValue, active.UnsupportedMaterialCount);
                Check(active);
                StringAssert.Contains("Unsupported RR renderable classes: Custom", service.state.FailureReason);
                pass.enabled = false;
                Assert.AreEqual(0UL, Capture().UnsupportedClasses & custom);
                TestContext.WriteLine("Targeted and enabled: Custom rejected; disabled and other-camera cases: no Custom rejection.");
            }
            finally
            {
                CoreUtils.Destroy(volumeObject);
                CustomPassVolume.Update(hd);
                typeof(HDCamera).GetMethod("Dispose", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(hd, null);
                CoreUtils.Destroy(otherObject);
                CoreUtils.Destroy(cameraObject);
            }
        }

        [Test]
        public void CurrentDecalProjectorCandidatesRejectAnOtherwiseCertifiedProfile()
        {
            using var current = new DecalSystem.CullResult { numResults = 1 };
            using var otherCamera = new DecalSystem.CullResult();
            DlssRRGuideCoverageReport Capture(bool decalsEnabled, DecalSystem.CullResult cameraResult)
                => RRGuideCoverageBuilder.Build(service, input.cameraId, input.frameIndex, true, false, false,
                    (RRProducer)uint.MaxValue & ~RRProducer.Input, decalProjector: RRGuideCoverageBuilder.HasDecalProjectorCandidate(decalsEnabled, cameraResult));

            Assert.AreEqual(0UL, Capture(true, otherCamera).UnsupportedClasses);
            Assert.AreEqual(0UL, Capture(false, current).UnsupportedClasses);
            var active = Capture(true, current);
            const ulong decal = (ulong)DlssRRRenderableClass.Decal;
            Assert.AreEqual(decal, active.VisibleClasses & decal);
            Assert.AreEqual(decal, active.UnsupportedClasses);
            Assert.AreEqual(uint.MaxValue, active.UnknownRendererCount);
            Assert.AreEqual(uint.MaxValue, active.UnsupportedMaterialCount);
            Check(active);
            StringAssert.Contains("Unsupported RR renderable classes: Decal", service.state.FailureReason);
            TestContext.WriteLine("Per-request projector candidate rejected before route selection; zero count and Decals disabled add no Decal rejection.");
        }

        [Test]
        public void NonCandidateAndSRDoNotOverwriteState()
        {
            Assert.AreEqual(DlssRRActiveMode.Off, RRPreflight.Evaluate(service, default, Report()));
            service.RequestedMode = DlssRRRequestedMode.SuperResolution;
            Assert.AreEqual(DlssRRActiveMode.Off, RRPreflight.Evaluate(service, input, Report()));
            Assert.AreEqual(0, service.reports);
            Assert.AreEqual(0, service.probes);
        }

        [Test]
        public void ExistingFaultRemainsLatched()
        {
            service.state = new DlssRRServiceSnapshot(service.RequestedMode, DlssRRActiveMode.RayReconstruction,
                DlssRRAvailability.Faulted, DlssRRExecutionOutcome.QueueFailed, 7, 42, "queue failed", 1, 0);
            Check(Report(), DlssRRAvailability.Faulted);
            Assert.AreEqual(42, service.state.FailureCode);
            Assert.AreEqual(0, service.probes);
        }

        [Test]
        public void CoverageMustBeCurrentCompleteAndCertified()
        {
            foreach (var report in new[] { Report(id: 10), Report(version: 1), Report(frame: 7), Report(visible: 2),
                Report(unsupported: 1), Report(unknown: 1), Report(materials: 1), Report(required: 0), Report(ready: 5), Report(code: 73) })
            {
                service = new Service();
                Check(report);
            }
            Assert.AreEqual(73, service.state.FailureCode);
            StringAssert.Contains("producer missing", service.state.FailureReason);
        }

        [Test]
        public void DeviceAndProfileFailuresKeepServiceDiagnostics()
        {
            service.supported = false;
            Check(Report());
            Assert.AreEqual(71, service.state.FailureCode);
            service = new Service { certified = false };
            Check(Report());
            Assert.AreEqual(72, service.state.FailureCode);
        }

        [TestCase(true, true, DlssRRActiveMode.RayReconstruction)]
        [TestCase(true, false, DlssRRActiveMode.Off)]
        [TestCase(false, true, DlssRRActiveMode.Off)]
        public void EditorExecutionNeedsExposureAndAStagedHandoff(bool validExposure, bool staged, DlssRRActiveMode expected)
        {
            input.queueFallbackValidated = input.nativeFallbackValidated = false;
            if (!validExposure) input.preExposure = 0f;
            int stages = 0;
            var selected = RRPreflight.Evaluate(service, input, Report(), keepFallbackCandidate: true,
                stageEditorExecution: () => { ++stages; return staged; });
            Assert.AreEqual(expected, selected);
            Assert.AreEqual(validExposure ? 1 : 0, stages);
            Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, service.state.LastExecutionOutcome);
        }

        [Test]
        public void EveryFramePrerequisiteIsMandatory()
        {
            Prepare(); input.actual.x--; Check(Report());
            Prepare(); input.output.y = 0; Check(Report());
            Prepare(); input.postProcess = false; Check(Report());
            Prepare(); input.pathTracing = true; Check(Report());
            Prepare(); input.xr = true; Check(Report());
            Prepare(); input.qualityRTR = true; Check(Report());
            Prepare(); input.viewport = default; Check(Report());
            Prepare(); service.RequestedPreset = DlssRRPreset.F; Check(Report());
            Prepare(); input.queueFallbackValidated = false; Check(Report());
            Prepare(); input.nativeFallbackValidated = false; Check(Report());
            Prepare(); input.descriptorsValid = false; Check(Report(), DlssRRAvailability.WaitingForResources);
            Prepare(); input.preExposure = float.NaN; Check(Report(), DlssRRAvailability.WaitingForResources);
            Prepare(); input.preExposure = float.PositiveInfinity; Check(Report(), DlssRRAvailability.WaitingForResources);
            Prepare(); input.exposureScale = 0; Check(Report(), DlssRRAvailability.WaitingForResources);
        }
    }
}
