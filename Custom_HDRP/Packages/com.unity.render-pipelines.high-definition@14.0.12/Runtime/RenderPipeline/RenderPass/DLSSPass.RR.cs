using Glx.DLSSRR.Contracts;

namespace UnityEngine.Rendering.HighDefinition
{
    internal partial class DLSSPass
    {
        // W1 only probes capability. A positive result is not a per-camera route.
        private static bool SetupRayReconstruction()
            => SupportsRayReconstruction(DlssRRServiceRegistry.Service);

        internal static bool SupportsRayReconstruction(IDlssRRRuntimeService service)
            => service?.RequestedMode == DlssRRRequestedMode.RayReconstruction && service.QuerySupport(out _, out _);
    }
}
