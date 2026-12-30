using System;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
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
            internal bool exposureReset;
        }

        private DlssRRActiveMode FinalizeRRPreflight(HDCamera hdCamera, DecalSystem.CullResult decals)
        {
            var camera = hdCamera.camera;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            m_RREditorRegistrationViewport = default;
            m_RREditorStageRequest = default;
            m_RREditorExposureProof = null;
#endif
            if (m_RRGuideProductionCamera == camera.GetInstanceID())
                RetireRRGuideProductionLease();
            var service = DlssRRServiceRegistry.Service;
            if (!hdCamera.RRRequestedCandidate || service?.RequestedMode != DlssRRRequestedMode.RayReconstruction)
                return DlssRRActiveMode.Off;
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            var editor = (service as DLSSRRRuntimeService)?.EditorRegistration;
            uint viewportId = unchecked((uint)camera.GetInstanceID());
            uint frameIndex = unchecked((uint)Time.frameCount);
            if (editor != null && (editor.UsesPipelineScheduling
                    ? !editor.IsPipelineFrameAdmitted(viewportId, frameIndex)
                    : editor.OwnsAllocationLeaseWithoutCapture(viewportId, frameIndex)))
                return DlssRRActiveMode.Off;
#endif

            // A cold camera can report Off now and still select historical SSGI next frame.
            var indirectDiffuseWithHistory = GetIndirectDiffuseMode(hdCamera, allowSsgi: true);
#if UNITY_EDITOR
            RRPreflight.IndirectDiffuseObserved?.Invoke(hdCamera, GetIndirectDiffuseMode(hdCamera), indirectDiffuseWithHistory);
            if (RRBranchProbe.For(hdCamera, "SSGI") is { countersOnly: true } probe)
                probe.predictedIndirectDiffuseRoute = indirectDiffuseWithHistory.ToString();
#endif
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
            bool exposureResolved = TryResolveRRExposure(hdCamera, out var preExposure, out var exposureScale, out var exposureReset);
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            bool editorExposureControl = HDCamera.RRExposureFenceWitness.AppliesTo(editor, unchecked((uint)inputs.cameraId));
            HDCamera.RRExposureInputProof exposureProof = null;
            if (!exposureResolved && editorExposureControl)
            {
                var bound = hdCamera.currentExposureTextures.current;
                var writer = hdCamera.GetRRExposureWriteForCurrentInput(bound);
                bool userExecution = editor.BoundExecutionStage == DlssRREditorRegistrationBackend.ExecutionStage.User;
                exposureProof = writer?.FreezeFor(hdCamera, bound, waitForReadback: userExecution);
                if (exposureProof != null && exposureProof.deviceGeneration == editor.DeviceGeneration)
                    exposureResolved = DlssRRExposure.TryResolve(true, false, false, exposureProof.preExposure, null,
                        out preExposure, out exposureScale, out exposureReset);
                if (!userExecution)
                    Debug.Log($"[C5 Editor preflight] frame={inputs.frameIndex} camera={inputs.cameraId} cut={hdCamera.resetPostProcessingHistory} " +
                        $"writerFrame={writer?.frame} content={writer?.contentVersion} fence={exposureProof?.fenceTarget}/{exposureProof?.fenceCompleted} resolved={exposureResolved}");
            }
#endif
            if (exposureResolved)
            {
                inputs.preExposure = preExposure;
                inputs.exposureScale = exposureScale;
            }
            inputs.exposureReset = exposureReset;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            RRPreflight.ExposureObserved?.Invoke(inputs.cameraId, inputs.preExposure, inputs.exposureScale, exposureResolved, inputs.exposureReset);
#endif
            if (inputs.exposureReset && service is DLSSRRRuntimeService runtime)
                runtime.StageFrameReset(inputs.cameraId);
            // The route can change next frame without a settings revision; keep the early gate eligible.
            if (indirectDiffuseWithHistory == IndirectDiffuseMode.ScreenSpace)
                return new DLSSPass.RRPreflightAdapter(service, inputs.cameraId)
                    .Reject("RR does not support screen-space GI that uses previous-frame color.", availability: DlssRRAvailability.Ready);

            bool sss = hdCamera.frameSettings.IsEnabled(FrameSettingsField.SubsurfaceScattering);
            bool rtSss = sss && hdCamera.frameSettings.IsEnabled(FrameSettingsField.RayTracing) &&
                hdCamera.volumeStack.GetComponent<SubSurfaceScattering>().rayTracing.value && GetRayTracingState();
            bool customPass = hdCamera.frameSettings.IsEnabled(FrameSettingsField.CustomPass) &&
                CustomPassVolume.HasExecutablePass(hdCamera);
            bool decalProjector = RRGuideCoverageBuilder.HasDecalProjectorCandidate(
                hdCamera.frameSettings.IsEnabled(FrameSettingsField.Decals), decals);
            RRProducer ready = 0;
            bool rayTracedReflection = !inputs.qualityRTR &&
                hdCamera.frameSettings.IsEnabled(FrameSettingsField.RayTracing) &&
                (hdCamera.IsSSREnabled() || hdCamera.IsSSREnabled(true)) &&
                ScreenSpaceReflection.RayTracingActive(reflections) && GetRayTracingState();
            ready = RRProductionProducerMask(hdCamera, inputs.postProcess, rayTracedReflection, sss, rtSss);
            var coverage = RRGuideCoverageBuilder.Build(service, inputs.cameraId, inputs.frameIndex,
                hdCamera.frameSettings.IsEnabled(FrameSettingsField.MotionVectors), sss, rtSss, ready, customPass, decalProjector,
                hdCamera.frameSettings.litShaderMode);
#if UNITY_EDITOR
            RRPreflight.CoverageObserved?.Invoke(inputs.cameraId, coverage);
#endif
            if (coverage.FailureCode == 0)
            {
                inputs.viewport = CreateRRViewport(hdCamera, inputs, service);
                inputs.descriptorsValid = PrepareRRProductionCapture(hdCamera, GetColorBufferFormat(),
                    (coverage.VisibleClasses & (ulong)DlssRRRenderableClass.StackLit) != 0);
            }
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            if (editor != null)
            {
                if (editor.WantsRegistrationFor(inputs.viewport.ViewportId, inputs.frameIndex))
                {
                    var viewport = inputs.viewport;
                    return RRPreflight.Evaluate(service, inputs, coverage, () => m_RREditorRegistrationViewport = viewport,
                        keepFallbackCandidate: editor.HoldsExecutionLease, retryExposure: editorExposureControl);
                }
                if (editor.MatchesAllocation(inputs.viewport.ViewportId, m_RREditorAllocationGeneration, inputs.frameIndex))
                {
                    RREditorStageRequest stageRequest = default;
                    bool Stage() => StageRREditorBeforePost(hdCamera, inputs,
                        (RRProducer)coverage.RequiredProducerMask, editor, exposureProof, out stageRequest);
                    var mode = editor.BoundExecutionStage == DlssRREditorRegistrationBackend.ExecutionStage.User
                        ? RRPreflight.Evaluate(service, inputs, coverage, keepFallbackCandidate: true,
                            retryExposure: editorExposureControl, stageEditorExecution: Stage)
                        : RRPreflight.Evaluate(service, inputs, coverage, () => Stage(),
                            keepFallbackCandidate: true, retryExposure: editorExposureControl);
                    m_RREditorStageRequest = stageRequest;
                    m_RREditorExposureProof = stageRequest.exposureProof;
                    return mode;
                }
            }
#endif
#if UNITY_EDITOR
            var witness = RRGuideCapture.ProductionBatchWitness;
            if (witness != null && RRGuideCapture.ProductionBatchWitnessCamera == camera)
                return RRPreflight.Evaluate(service, inputs, coverage, () => ObserveRRBatchCandidate(hdCamera, inputs, witness));
#endif
            return RRPreflight.Evaluate(service, inputs, coverage);
        }

#if UNITY_EDITOR
        internal static Action<HDCamera, int?, float?> rrAutomaticExposureObserved;
#endif

        bool TryResolveRRExposure(HDCamera hdCamera, out float preExposure, out float exposureScale, out bool reset)
        {
            preExposure = exposureScale = 0f;
            reset = hdCamera.resetPostProcessingHistory;
            if (!hdCamera.exposureControlFS)
                return DlssRRExposure.TryResolve(false, true, hdCamera.resetPostProcessingHistory, 1f, 1f,
                    out preExposure, out exposureScale, out reset);
            if (!TryGetRRFixedExposure(hdCamera, out var fixedMultiplier, out _))
            {
#if UNITY_EDITOR
                if (rrAutomaticExposureObserved != null)
                {
                    var mode = hdCamera.volumeStack.GetComponent<Exposure>().mode.value;
                    if (!hdCamera.currentExposureTextures.useCurrentCamera || (mode != ExposureMode.Fixed && mode != ExposureMode.UsePhysicalCamera))
                    {
                        var write = reset ? null : hdCamera.GetRRExposureWriteForCurrentInput(GetExposureTexture(hdCamera));
                        rrAutomaticExposureObserved(hdCamera, write?.frame, write?.completedMultiplier);
                    }
                }
#endif
                reset = true;
                return false;
            }
            // Fixed/physical exposure is deterministic for this frame; automatic frames may depend
            // on GPU values (including ApplyExposure's next multiplier) and stay fail-closed.
            return DlssRRExposure.TryResolve(true, true, hdCamera.resetPostProcessingHistory, fixedMultiplier, null,
                out preExposure, out exposureScale, out reset);
        }

        static readonly Matrix4x4 s_RRViewAxis = Matrix4x4.Scale(new Vector3(1, 1, -1));

        static float[] RRRowMajorMatrix(Matrix4x4 matrix)
        {
            var values = new float[16];
            // Unity transforms column vectors; Streamline composes row-vector transforms.
            for (int row = 0; row < 4; ++row)
                for (int column = 0; column < 4; ++column)
                    values[row * 4 + column] = matrix[column, row];
            return values;
        }

        static DlssRRViewportDesc CreateRRViewport(HDCamera hdCamera, in RRPreflightInputs inputs, IDlssRRRuntimeService service)
        {
            var camera = hdCamera.camera;
            return new DlssRRViewportDesc(unchecked((uint)inputs.cameraId),
                (uint)inputs.target.x, (uint)inputs.target.y, (uint)inputs.output.x, (uint)inputs.output.y,
                service.RequestedQuality, service.RequestedPreset, true, true, false,
                RRRowMajorMatrix(s_RRViewAxis * camera.worldToCameraMatrix), RRRowMajorMatrix(camera.cameraToWorldMatrix * s_RRViewAxis));
        }

#if UNITY_EDITOR || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        static DlssRRConstants CreateRRFrameConstants(HDCamera hdCamera, bool reset)
        {
            var camera = hdCamera.camera;
            var view = hdCamera.mainViewConstants;
            var projection = view.nonJitteredViewProjMatrix * view.invViewMatrix;
            var viewToClip = projection * s_RRViewAxis;
            var clipToPrevClip = view.prevViewProjMatrix * view.nonJitteredViewProjMatrix.inverse;
            var cameraToWorld = camera.cameraToWorldMatrix * s_RRViewAxis;
            var jitter = hdCamera.taaJitter;
            // DLSS expects the jitter offset opposite to HDRP's projection jitter, matching DLSS SR.
            return new DlssRRConstants(RRRowMajorMatrix(viewToClip), RRRowMajorMatrix(viewToClip.inverse),
                RRRowMajorMatrix(clipToPrevClip.inverse), RRRowMajorMatrix(clipToPrevClip), new float[16],
                -jitter.x, -jitter.y, 1f, 1f, XYZ(cameraToWorld.GetColumn(3)), XYZ(cameraToWorld.GetColumn(1)),
                XYZ(cameraToWorld.GetColumn(0)), XYZ(cameraToWorld.GetColumn(2)), camera.nearClipPlane, camera.farClipPlane,
                2f * Mathf.Atan(1f / Mathf.Abs(projection.m11)), Mathf.Abs(projection.m11 / projection.m00),
                SystemInfo.usesReversedZBuffer, false, reset);
        }

        static float[] XYZ(Vector4 value) => new[] { value.x, value.y, value.z };
#endif
    }

    // Keep policy independent of HDRenderPipeline's native profiler/static initialization.
    internal static class RRPreflight
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal static Action<int, float, float, bool, bool> ExposureObserved;
#if UNITY_EDITOR
        internal static Action<HDCamera, IndirectDiffuseMode, IndirectDiffuseMode> IndirectDiffuseObserved;
        internal static Action<int, DlssRRGuideCoverageReport> CoverageObserved;
#endif
#endif

        internal static DlssRRActiveMode Evaluate(IDlssRRRuntimeService service,
            in HDRenderPipeline.RRPreflightInputs input, DlssRRGuideCoverageReport? coverage, Action fallbackWitness = null,
            bool keepFallbackCandidate = false, bool retryExposure = false, Func<bool> stageEditorExecution = null)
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
                return adapter.Reject("RR current-frame exposure unavailable or invalid.", availability:
                    retryExposure ? DlssRRAvailability.Ready : DlssRRAvailability.WaitingForResources);
            // The Editor user host stages its same-frame spatial fallback before selecting the noisy route.
            if (stageEditorExecution?.Invoke() == true)
                return adapter.SelectRR();
            if (!input.queueFallbackValidated || !input.nativeFallbackValidated)
            {
                var result = adapter.Reject("RR fallback copy/state restore not validated.", availability:
                    keepFallbackCandidate ? DlssRRAvailability.Ready : DlssRRAvailability.Unsupported);
#if UNITY_EDITOR || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
                fallbackWitness?.Invoke();
#endif
                return result;
            }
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
