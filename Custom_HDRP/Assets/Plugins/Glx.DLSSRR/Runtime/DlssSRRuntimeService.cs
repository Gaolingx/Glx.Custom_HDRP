using System;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    public interface ISrBackend
    {
        SrCapabilitySnapshot Capability { get; }
        SrOptimalSize GetOptimalSettings(in SrSettings settings);
    }

    public sealed class DlssSRRuntimeService : ISrRuntimeService, IDisposable
    {
        readonly ISrBackend m_Backend;
        bool m_Disposed;

        internal DlssSRRuntimeService(ISrBackend backend) => m_Backend = backend;

        public SrCapabilitySnapshot Capability => m_Disposed
            ? new SrCapabilitySnapshot(false, SrAvailability.Unavailable, default, 0, 0, 0, 0, 0, SrApiResult.Unavailable)
            : m_Backend.Capability;

        public SrOptimalSize GetOptimalSettings(in SrRequestSnapshot request)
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
            if (settings.Preset != SrPreset.Default && capability.Scope != SrHostScope.Synthetic && capability.Scope != SrHostScope.IsolatedHDRP)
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
    }
}
