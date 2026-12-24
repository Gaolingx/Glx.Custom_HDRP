using Glx.DLSSRR.Contracts;
using UnityEngine.Rendering;

namespace UnityEngine.Rendering.HighDefinition
{
    public partial class HDRenderPipeline
    {
        // CPU evidence only. The target is B1's pinned optimal size. Descriptor validation
        // covers candidate formats, extents, states and lifetime, not GPU allocation.
        internal struct RRPreflightInputs
        {
            internal int cameraId;
            internal uint frameIndex;
            internal Vector2Int target, actual, output;
            internal bool postProcess, pathTracing, xr, qualityRTR;
            internal DlssRRViewportDesc viewport;
            internal bool descriptorsValid, queueFallbackValidated, nativeFallbackValidated;
            internal float preExposure, exposureScale;
        }

        private DlssRRActiveMode FinalizeRRPreflight(HDCamera hdCamera, DecalSystem.CullResult decals)
        {
            if (!hdCamera.RRRequestedCandidate)
                return DlssRRActiveMode.Off;

            var camera = hdCamera.camera;
            var reflections = hdCamera.volumeStack.GetComponent<ScreenSpaceReflection>();
            var inputs = new RRPreflightInputs
            {
                cameraId = camera.GetInstanceID(),
                frameIndex = unchecked((uint)Time.frameCount),
                target = hdCamera.RRTargetSize,
                actual = new Vector2Int(hdCamera.actualWidth, hdCamera.actualHeight),
                output = new Vector2Int(camera.pixelWidth, camera.pixelHeight),
                postProcess = hdCamera.frameSettings.IsEnabled(FrameSettingsField.Postprocess) && CoreUtils.ArePostProcessesEnabled(camera),
                pathTracing = hdCamera.IsPathTracingEnabled(),
                xr = hdCamera.xr.enabled,
                qualityRTR = hdCamera.frameSettings.IsEnabled(FrameSettingsField.RayTracing) &&
                    (hdCamera.IsSSREnabled() || hdCamera.IsSSREnabled(true)) &&
                    ScreenSpaceReflection.RayTracingActive(reflections) && UsesQualityRTR(reflections)
            };
            if (TryGetRRFixedExposure(hdCamera, out var preExposure, out _))
            {
                inputs.preExposure = preExposure;
                inputs.exposureScale = 1f;
            }
            var service = DlssRRServiceRegistry.Service;
            bool sss = hdCamera.frameSettings.IsEnabled(FrameSettingsField.SubsurfaceScattering);
            bool rtSss = sss && hdCamera.frameSettings.IsEnabled(FrameSettingsField.RayTracing) &&
                hdCamera.volumeStack.GetComponent<SubSurfaceScattering>().rayTracing.value && GetRayTracingState() && GetRayTracingClusterState();
            bool customPass = hdCamera.frameSettings.IsEnabled(FrameSettingsField.CustomPass) &&
                CustomPassVolume.HasExecutablePass(hdCamera);
            bool decalProjector = RRGuideCoverageBuilder.HasDecalProjectorCandidate(
                hdCamera.frameSettings.IsEnabled(FrameSettingsField.Decals), decals);
            // Diagnostic captures cannot certify production producers at preflight.
            var coverage = RRGuideCoverageBuilder.Build(service, inputs.cameraId, inputs.frameIndex,
                hdCamera.frameSettings.IsEnabled(FrameSettingsField.MotionVectors), sss, rtSss, 0, customPass, decalProjector);
            return RRPreflight.Evaluate(service, inputs, coverage);
        }
    }

    // Keep policy independent of HDRenderPipeline's native profiler/static initialization.
    internal static class RRPreflight
    {
        internal static DlssRRActiveMode Evaluate(IDlssRRRuntimeService service,
            in HDRenderPipeline.RRPreflightInputs input, DlssRRGuideCoverageReport? coverage)
        {
            // Leave early rejections and Classic/SR snapshots untouched.
            if (input.target == Vector2Int.zero || service?.RequestedMode != DlssRRRequestedMode.RayReconstruction)
                return DlssRRActiveMode.Off;

            var adapter = new DLSSPass.RRPreflightAdapter(service, input.cameraId);
            var snapshot = service.GetCameraSnapshot(input.cameraId);
            if (snapshot.Availability != DlssRRAvailability.Ready)
                return adapter.Reject(snapshot.FailureReason, snapshot.FailureCode, snapshot.Availability);
            if (!input.postProcess)
                return adapter.Reject("RR requires post-processing.");
            if (input.pathTracing || input.xr)
                return adapter.Reject(input.xr ? "RR does not support XR." : "RR does not support path tracing.");
            if (input.qualityRTR)
                return adapter.Reject("Quality RTR has no RR hit-distance producer.");
            if (input.actual != input.target || input.target.x <= 0 || input.target.y <= 0 ||
                input.target.x > input.output.x || input.target.y > input.output.y)
                return adapter.Reject($"RR size mismatch: actual={input.actual}, optimal={input.target}, output={input.output}.");
            if (!coverage.HasValue)
                return adapter.Reject("RR current-frame coverage report unavailable.", availability: DlssRRAvailability.WaitingForResources);
            if (!adapter.TryGetProfile(out var profile, out var code, out var reason))
                return adapter.Reject(reason, code);

            var report = coverage.Value;
            if (profile.ProfileId == 0 || profile.Version == 0 || profile.ProducerVersion == 0 ||
                report.ProfileId != profile.ProfileId || report.ProfileVersion != profile.Version || report.FrameIndex != input.frameIndex)
                return adapter.Reject("RR coverage profile or frame is stale or uncertified.");
            if (report.FailureCode != 0 || !string.IsNullOrEmpty(report.FailureReason) ||
                report.UnsupportedClasses != 0 || (report.VisibleClasses & ~(ulong)profile.SupportedClasses) != 0 ||
                report.UnknownRendererCount != 0 || report.UnsupportedMaterialCount != 0 || report.RequiredProducerMask == 0 ||
                (report.ReadyProducerMask & report.RequiredProducerMask) != report.RequiredProducerMask)
                return adapter.Reject($"RR coverage rejected: {report.FailureReason} visible={report.VisibleClasses:X} " +
                    $"unsupported={report.UnsupportedClasses:X} unknown={report.UnknownRendererCount} materials={report.UnsupportedMaterialCount} " +
                    $"required={report.RequiredProducerMask:X} ready={report.ReadyProducerMask:X}", report.FailureCode);

            var view = input.viewport;
            if (view.ViewportId == 0 || view.ViewportId != unchecked((uint)input.cameraId) ||
                view.InputWidth != input.actual.x || view.InputHeight != input.actual.y ||
                view.OutputWidth != input.output.x || view.OutputHeight != input.output.y ||
                view.QualityMode != service.RequestedQuality || view.Preset != service.RequestedPreset ||
                !view.PackedNormalRoughness || !view.ColorBuffersHdr || view.AlphaUpscaling ||
                !ValidRRViewMatrix(view.WorldToCameraView) || !ValidRRViewMatrix(view.CameraViewToWorld))
                return adapter.Reject("RR logical viewport does not match the camera configuration.");
            if (!input.descriptorsValid)
                return adapter.Reject("RR resource descriptors not validated.", availability: DlssRRAvailability.WaitingForResources);
            if (!(input.preExposure > 0) || float.IsInfinity(input.preExposure) || input.exposureScale != 1)
                return adapter.Reject("RR current-frame exposure unavailable or invalid.", availability: DlssRRAvailability.WaitingForResources);
            if (!input.queueFallbackValidated || !input.nativeFallbackValidated)
                return adapter.Reject("RR fallback copy/state restore not validated.");
            return adapter.SelectRR();
        }

        static bool ValidRRViewMatrix(float[] matrix)
        {
            if (matrix == null || matrix.Length != 16 || matrix[15] != 1f)
                return false;
            foreach (float value in matrix)
                if (float.IsNaN(value) || float.IsInfinity(value))
                    return false;
            return true;
        }
    }
}
