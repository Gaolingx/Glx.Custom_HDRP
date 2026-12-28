using System;
using System.Runtime.CompilerServices;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.Rendering;

[assembly: InternalsVisibleTo("Unity.RenderPipelines.HighDefinition.Runtime")]
[assembly: InternalsVisibleTo("Assembly-CSharp-Editor-firstpass")]

namespace Glx.DLSSRR.Runtime
{
    public interface ISrBackend
    {
        SrCapabilitySnapshot Capability { get; }
        SrOptimalSize GetOptimalSettings(in SrSettings settings);
    }

    internal interface ISrViewportBackend
    {
        // A returned generation must be writable for this graph, including any earlier SDK or Present use.
        bool TryGetWritableViewport(int cameraId, uint viewId, ulong frameId, Vector2Int inputExtent,
            in SrSettings settings, out DlssSRHostSubmission host);
    }

    internal interface ISrGraphExecutionBackend
    {
        SrOutcomeSnapshot SubmitGraphFrame(in SrFrameSnapshot frame, CommandBuffer commandBuffer, out bool handed);
    }

    public sealed class DlssSRRuntimeService : ISrRuntimeService, IDisposable
    {
        static readonly ConditionalWeakTable<Camera, DualFeatureCoordinator> s_GraphRoutes =
            new ConditionalWeakTable<Camera, DualFeatureCoordinator>();

        readonly ISrBackend m_Backend;
        bool m_Disposed;

        internal DlssSRRuntimeService(ISrBackend backend) => m_Backend = backend;

        public SrCapabilitySnapshot Capability => m_Disposed
            ? new SrCapabilitySnapshot(false, SrAvailability.Unavailable, default, 0, 0, 0, 0, 0, SrApiResult.Unavailable)
            : m_Backend.Capability;

        public SrOptimalSize GetOptimalSettings(in SrRequestSnapshot request) => GetOptimalSettings(in request, false);

        public SrOptimalSize GetDiagnosticOptimalSettings(SrQuality quality, uint width, uint height, ulong revision)
        {
            var settings = new SrSettings(quality, DlssSRUserSettings.RequestedDiagnosticPreset, SrExposurePolicy.SdkAuto,
                true, true, false, width, height, revision);
            var request = new SrRequestSnapshot(true, true, true, revision, settings);
            return GetOptimalSettings(in request, true);
        }

        SrOptimalSize GetOptimalSettings(in SrRequestSnapshot request, bool diagnosticOnly)
        {
            var settings = request.Settings;
            if (!request.Enabled || !request.AssetAllowed || !request.CameraAllowed)
                return Rejected(settings.Revision, SrApiResult.Unavailable);
            if (settings.Width == 0 || settings.Height == 0 || settings.Revision == 0 || request.RequestRevision == 0 ||
                (uint)settings.Quality > (uint)SrQuality.DLAA || (uint)settings.Preset > (uint)SrPreset.M ||
                (uint)settings.ExposurePolicy > (uint)SrExposurePolicy.ExternalTexture)
                return Rejected(settings.Revision, SrApiResult.InvalidArgument);

            var capability = Capability;
            if (!capability.BackendRegistered || capability.Availability != SrAvailability.Available)
                return Rejected(settings.Revision, capability.Reason == SrApiResult.Ok ? SrApiResult.Unavailable : capability.Reason);
            if ((diagnosticOnly || settings.Preset != SrPreset.Default) &&
                capability.Scope != SrHostScope.Synthetic && capability.Scope != SrHostScope.IsolatedHDRP)
                return Rejected(settings.Revision, SrApiResult.Unsupported);

            var optimal = m_Backend.GetOptimalSettings(in settings);
            if (optimal.Reason != SrApiResult.Ok)
                return Rejected(settings.Revision, optimal.Reason);
            if (optimal.OptionsRevision != settings.Revision || optimal.MinWidth == 0 || optimal.MinHeight == 0 ||
                optimal.MinWidth > optimal.Width || optimal.Width > optimal.MaxWidth || optimal.MaxWidth > settings.Width ||
                optimal.MinHeight > optimal.Height || optimal.Height > optimal.MaxHeight || optimal.MaxHeight > settings.Height ||
                (settings.Quality == SrQuality.DLAA && (optimal.MinWidth != settings.Width || optimal.MinHeight != settings.Height)))
                return Rejected(settings.Revision, SrApiResult.InvalidState);
            return optimal;
        }

        internal static SrOptimalSize Rejected(ulong revision, SrApiResult reason) => new SrOptimalSize(0, 0, 0, 0, 0, 0, revision, reason);

        internal bool HasGraphBackend => m_Backend is ISrViewportBackend && m_Backend is ISrResourceLeaseBackend &&
            m_Backend is ISrExecutionBackend;

        internal bool TryGetWritableViewport(int cameraId, uint viewId, ulong frameId, Vector2Int inputExtent,
            in SrSettings settings, out DlssSRHostSubmission host)
        {
            host = null;
            if (!(m_Backend is ISrViewportBackend viewport) || !HasGraphBackend || !TryGetGraphCapability(out var capability))
                return false;
            if (!viewport.TryGetWritableViewport(cameraId, viewId, frameId, inputExtent, in settings, out var candidate) ||
                candidate == null || !candidate.CanStage(cameraId, viewId, in capability))
                return false;
            host = candidate;
            return true;
        }

        internal static SrTransitionState PollGraphTransitionBeforeRrPin(Camera camera, bool rrRequested) =>
            s_GraphRoutes.TryGetValue(camera, out var coordinator)
                ? coordinator.PollBeforeRrPin(rrRequested, Time.frameCount) : SrTransitionState.Ready;

        internal bool TryGetGraphWritableViewport(Camera camera, uint viewId, ulong frameId, Vector2Int inputExtent,
            in SrSettings settings, out DlssSRHostSubmission host)
        {
            host = null;
            if (RrHostRetirementFence.State != SrTransitionState.Ready ||
                !s_GraphRoutes.TryGetValue(camera, out var coordinator) || !coordinator.CanBorrowSrHost(Time.frameCount) ||
                !TryGetWritableViewport(camera.GetInstanceID(), viewId, frameId, inputExtent, in settings, out host))
                return false;
            coordinator.TrackSrHost(host);
            return true;
        }

        internal static bool TryReserveGraphView(Camera camera, ulong frameId, uint viewId, in SrSettings settings)
        {
            int cameraId = camera.GetInstanceID();
            var coordinator = s_GraphRoutes.GetValue(camera, _ => new DualFeatureCoordinator());
            var request = new SrRequestSnapshot(true, true, true, settings.Revision, settings);
            return coordinator.TryDecide(cameraId, frameId, in request, true, SrRrCandidate.None, SrTransitionState.Ready,
                    out var route) && coordinator.TryReserveView(cameraId, frameId, viewId, route);
        }

        internal bool CanStageGraphView(DlssSRHostSubmission host, Camera camera, ulong frameId, uint viewId) =>
            camera != null && RrHostRetirementFence.State == SrTransitionState.Ready &&
            s_GraphRoutes.TryGetValue(camera, out var coordinator) && coordinator.CanBorrowSrHost(Time.frameCount) &&
            coordinator.HasReservedView(camera.GetInstanceID(), frameId, viewId, SrFrameRoute.SuperResolution) &&
            CanStage(host, camera.GetInstanceID(), viewId);

        internal bool CanStage(DlssSRHostSubmission host, int cameraId, uint viewId) =>
            TryGetGraphCapability(out var capability) && host.CanStage(cameraId, viewId, in capability);

        internal bool TryGetGraphCapability(out SrCapabilitySnapshot capability)
        {
            capability = default;
            if (m_Disposed || !ReferenceEquals(DlssSRServiceRegistry.Service, this))
                return false;
            var platform = Application.platform;
            if (platform != RuntimePlatform.WindowsEditor && platform != RuntimePlatform.WindowsPlayer)
                return false;
            capability = Capability;
            return capability.BackendRegistered && capability.Availability == SrAvailability.Available;
        }

        public SrOutcomeSnapshot LastOutcome { get; private set; }

        public SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame)
        {
            if (m_Disposed)
                return Publish(Reject(frame.FrameId, SrApiResult.Unavailable));
            var invalid = SrFrameRules.Validate(in frame);
            if (invalid != SrApiResult.Ok)
                return Publish(Reject(frame.FrameId, invalid));

            SrCapabilitySnapshot capability;
            try
            {
                capability = Capability;
            }
            catch (Exception)
            {
                return Publish(Fault(frame.FrameId, 0, SrApiResult.Internal, 0));
            }
            if (!capability.BackendRegistered)
                return Publish(Reject(frame.FrameId, SrApiResult.Unavailable));
            if (capability.Availability != SrAvailability.Available)
                return Publish(Reject(frame.FrameId, capability.Reason == SrApiResult.Ok ? SrApiResult.Unavailable : capability.Reason));
            if (capability.Scope < SrHostScope.Synthetic || capability.Scope > SrHostScope.AdmittedPlayer)
                return Publish(Reject(frame.FrameId, SrApiResult.InvalidState));
            if (frame.Settings.Preset != SrPreset.Default && capability.Scope != SrHostScope.Synthetic && capability.Scope != SrHostScope.IsolatedHDRP)
                return Publish(Reject(frame.FrameId, SrApiResult.Unsupported));
            if (!(m_Backend is ISrExecutionBackend execution))
                return Publish(Reject(frame.FrameId, SrApiResult.Unavailable));

            SrOutcomeSnapshot outcome;
            try
            {
                outcome = execution.SubmitFrame(in frame);
            }
            catch (Exception)
            {
                return Publish(Fault(frame.FrameId, 0, SrApiResult.Internal, 0));
            }
            if (outcome.FrameId != frame.FrameId || !SrFrameRules.Consistent(in outcome))
                return Publish(Fault(frame.FrameId, outcome.BatchId, SrApiResult.InvalidState, outcome.SdkResult));
            return Publish(new SrOutcomeSnapshot(true, frame.FrameId, outcome.BatchId, outcome.Handoff, outcome.Outcome,
                outcome.Disposition, outcome.Observation, outcome.Failure, outcome.SdkResult));
        }

        internal SrOutcomeSnapshot SubmitGraphFrame(in SrFrameSnapshot frame, CommandBuffer commandBuffer, out bool handed)
        {
            handed = false;
            if (m_Disposed)
                return Publish(Reject(frame.FrameId, SrApiResult.Unavailable));
            var invalid = SrFrameRules.Validate(in frame);
            if (invalid != SrApiResult.Ok)
                return Publish(Reject(frame.FrameId, invalid));
            if (commandBuffer == null)
                return Publish(Reject(frame.FrameId, SrApiResult.InvalidArgument));

            SrCapabilitySnapshot capability;
            try
            {
                capability = Capability;
            }
            catch (Exception)
            {
                return Publish(Fault(frame.FrameId, 0, SrApiResult.Internal, 0));
            }
            if (!capability.BackendRegistered)
                return Publish(Reject(frame.FrameId, SrApiResult.Unavailable));
            if (capability.Availability != SrAvailability.Available)
                return Publish(Reject(frame.FrameId, capability.Reason == SrApiResult.Ok ? SrApiResult.Unavailable : capability.Reason));
            if (capability.Scope < SrHostScope.Synthetic || capability.Scope > SrHostScope.AdmittedPlayer)
                return Publish(Reject(frame.FrameId, SrApiResult.InvalidState));
            if (frame.Settings.Preset != SrPreset.Default && capability.Scope != SrHostScope.Synthetic && capability.Scope != SrHostScope.IsolatedHDRP)
                return Publish(Reject(frame.FrameId, SrApiResult.Unsupported));
            if (!(m_Backend is ISrGraphExecutionBackend execution))
                return Publish(Reject(frame.FrameId, SrApiResult.Unavailable));

            SrOutcomeSnapshot outcome;
            try
            {
                outcome = execution.SubmitGraphFrame(in frame, commandBuffer, out handed);
            }
            catch (Exception)
            {
                handed = false;
                return Publish(Fault(frame.FrameId, 0, SrApiResult.Internal, 0));
            }
            if (outcome.FrameId != frame.FrameId || !SrFrameRules.Consistent(in outcome))
            {
                handed = false;
                return Publish(Fault(frame.FrameId, outcome.BatchId, SrApiResult.InvalidState, outcome.SdkResult));
            }
            bool pendingHanded = outcome.Handoff == SrHandoff.Handed && outcome.Outcome == SrOutcome.Pending &&
                outcome.Disposition == SrDisposition.None && outcome.Observation == SrSdkObservation.NoCall &&
                outcome.Failure == SrApiResult.Ok;
            if (handed != pendingHanded)
            {
                handed = false;
                return Publish(Fault(frame.FrameId, outcome.BatchId, SrApiResult.InvalidState, outcome.SdkResult));
            }
            return Publish(new SrOutcomeSnapshot(true, frame.FrameId, outcome.BatchId, outcome.Handoff, outcome.Outcome,
                outcome.Disposition, outcome.Observation, outcome.Failure, outcome.SdkResult));
        }

        SrOutcomeSnapshot Publish(SrOutcomeSnapshot outcome)
        {
            LastOutcome = outcome;
            return outcome;
        }

        public bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource, out SrResourceBinding binding)
        {
            binding = default;
            if (m_Disposed || request.FrameId == 0 || request.ResourceGeneration == 0 ||
                (uint)request.Slot < (uint)SrResourceSlot.InputColor || (uint)request.Slot > (uint)SrResourceSlot.BiasHint)
                return false;
            SrCapabilitySnapshot capability;
            try
            {
                capability = Capability;
            }
            catch (Exception)
            {
                return false;
            }
            if (!capability.BackendRegistered || capability.Availability != SrAvailability.Available ||
                capability.Scope < SrHostScope.Synthetic || capability.Scope > SrHostScope.AdmittedPlayer)
                return false;
            if (!(m_Backend is ISrResourceLeaseBackend leases))
                return false;
            try
            {
                return leases.TryBindResourceLease(in request, in resource, out binding) && binding.LeaseId != 0;
            }
            catch (Exception)
            {
                binding = default;
                return false;
            }
        }

        public bool TryRetireResourceLease(ulong leaseId)
        {
            if (m_Disposed || leaseId == 0 || !(m_Backend is ISrResourceLeaseBackend leases))
                return false;
            try
            {
                return leases.TryRetireResourceLease(leaseId);
            }
            catch (Exception)
            {
                return false;
            }
        }

        static SrOutcomeSnapshot Reject(ulong frameId, SrApiResult failure) =>
            new SrOutcomeSnapshot(true, frameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected, SrDisposition.None,
                SrSdkObservation.NoCall, failure, 0);

        static SrOutcomeSnapshot Fault(ulong frameId, ulong batchId, SrApiResult failure, int sdkResult) =>
            new SrOutcomeSnapshot(true, frameId, batchId, SrHandoff.Unknown, SrOutcome.Faulted, SrDisposition.SuppressConsumption,
                SrSdkObservation.NoCall, failure, sdkResult);

        public void Dispose()
        {
            m_Disposed = true;
            DlssSRServiceRegistry.Unregister(this);
        }
    }

    public static class DlssSRBackendRegistry
    {
        public static bool TryRegister(ISrBackend backend, out DlssSRRuntimeService service)
        {
            service = null;
            if (backend == null || DlssSRServiceRegistry.Service != null)
                return false;
            var candidate = new DlssSRRuntimeService(backend);
            if (!DlssSRServiceRegistry.Register(candidate))
                return false;
            service = candidate;
            return true;
        }

        public static SrOptimalSize GetOptimalSettings(in SrRequestSnapshot request) =>
            DlssSRServiceRegistry.Service?.GetOptimalSettings(in request)
                ?? DlssSRRuntimeService.Rejected(request.Settings.Revision, SrApiResult.Unavailable);

        public static SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame) =>
            DlssSRServiceRegistry.Service?.SubmitFrame(in frame)
                ?? new SrOutcomeSnapshot(true, frame.FrameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Unavailable, 0);
    }
}
