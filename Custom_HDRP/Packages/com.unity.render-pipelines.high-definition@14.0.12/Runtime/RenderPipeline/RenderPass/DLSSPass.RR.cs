using Glx.DLSSRR.Contracts;
using UnityEngine.Experimental.Rendering.RenderGraphModule;

namespace UnityEngine.Rendering.HighDefinition
{
    internal partial class DLSSPass
    {
        internal static bool SupportsRayReconstruction(IDlssRRRuntimeService service)
            => service?.RequestedMode == DlssRRRequestedMode.RayReconstruction && service.QuerySupport(out _, out _);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal TextureHandle RenderRRBeforePost(RenderGraph graph, HDCamera camera, RRGuideCapture capture,
            TextureHandle source, RTHandle exposure, Vector2Int outputSize)
        {
            if (!camera.RRRequestedCandidate || capture == null) return default;
#if UNITY_EDITOR
            var output = capture.RRBeforePostPass(graph, source, outputSize);
            capture.CaptureExposure(graph, graph.ImportTexture(exposure));
            if (output.IsValid()) return output;
#endif
            capture.CaptureInput(graph, source);
            return default;
        }
#endif

        // Main-thread C3 adapter. The injected service can be a fake; no viewport or frame
        // commands are issued by preflight, even when the selected route is RR.
        internal readonly struct RRPreflightAdapter
        {
            readonly IDlssRRRuntimeService service;
            readonly int cameraId;

            internal RRPreflightAdapter(IDlssRRRuntimeService service, int cameraId)
            {
                this.service = service;
                this.cameraId = cameraId;
            }

            internal DlssRRActiveMode Reject(string reason, int code = -1,
                DlssRRAvailability availability = DlssRRAvailability.Unsupported)
            {
                service.ReportCameraState(cameraId, DlssRRActiveMode.Off, availability,
                    DlssRRExecutionOutcome.NotSubmitted, code == 0 ? -1 : code,
                    string.IsNullOrEmpty(reason) ? "RR preflight unavailable." : reason);
                return DlssRRActiveMode.Off;
            }

            internal DlssRRActiveMode SelectRR()
            {
                service.ReportCameraState(cameraId, DlssRRActiveMode.RayReconstruction, DlssRRAvailability.Ready,
                    DlssRRExecutionOutcome.NotSubmitted, 0, string.Empty);
                return DlssRRActiveMode.RayReconstruction;
            }

            internal bool TryGetProfile(out DlssRRContentProfileSnapshot profile, out int code, out string reason)
            {
                profile = default;
                return service.QuerySupport(out code, out reason) &&
                    service.TryGetCoverageProfile(cameraId, out profile, out code, out reason);
            }
        }
    }
}
