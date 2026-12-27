using System;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using NumericsMatrix4x4 = System.Numerics.Matrix4x4;
using NumericsVector2 = System.Numerics.Vector2;
using NumericsVector3 = System.Numerics.Vector3;

namespace UnityEngine.Rendering.HighDefinition
{
    internal static partial class DLSSPass
    {
        static readonly Matrix4x4 s_StreamlineSRViewAxis = Matrix4x4.Scale(new Vector3(1, 1, -1));

        internal enum StreamlineSRInjectionPoint : uint { BeforePost = 0, AfterDepthOfField = 1, AfterPost = 2 }

        internal enum StreamlineSROutcomeAction { RejectClassic, ConsumeSrOutput, ConsumeSpatialFallback, SuppressConsumption }

        // DESIGN §11.2: serialized uint keeps the legacy ordering; 4 (DLAA) has no legacy Unity enum value.
        internal static bool TryMapStreamlineSRQuality(uint serialized, out SrQuality quality)
        {
            if (serialized <= (uint)SrQuality.DLAA)
            {
                quality = (SrQuality)serialized;
                return true;
            }
            quality = default;
            return false;
        }

        internal static bool TryCreateStreamlineSRSettings(uint serializedQuality, SrExposurePolicy exposurePolicy,
            bool colorHdr, bool alphaUpscaling, uint outputWidth, uint outputHeight, ulong revision, out SrSettings settings)
        {
            settings = default;
            if (!TryMapStreamlineSRQuality(serializedQuality, out var quality) || outputWidth == 0 || outputHeight == 0 ||
                revision == 0 || (uint)exposurePolicy > (uint)SrExposurePolicy.ExternalTexture)
                return false;
            settings = new SrSettings(quality, SrPreset.Default, exposurePolicy, true, colorHdr, alphaUpscaling,
                outputWidth, outputHeight, revision);
            return true;
        }

        internal static bool TryMapStreamlineSRInjectionPoint(DynamicResolutionHandler.UpsamplerScheduleType schedule,
            out StreamlineSRInjectionPoint point)
        {
            switch (schedule)
            {
                case DynamicResolutionHandler.UpsamplerScheduleType.BeforePost:
                    point = StreamlineSRInjectionPoint.BeforePost;
                    return true;
                case DynamicResolutionHandler.UpsamplerScheduleType.AfterDepthOfField:
                    point = StreamlineSRInjectionPoint.AfterDepthOfField;
                    return true;
                case DynamicResolutionHandler.UpsamplerScheduleType.AfterPost:
                    point = StreamlineSRInjectionPoint.AfterPost;
                    return true;
                default:
                    point = default;
                    return false;
            }
        }

        internal static uint ComposeStreamlineSRFlags(bool depthInverted, bool motionVectorsJittered, bool reset,
            bool cameraMotionIncluded, bool orthographicProjection)
        {
            uint flags = 0;
            if (depthInverted) flags |= 1u << 0;
            if (motionVectorsJittered) flags |= 1u << 1;
            if (reset) flags |= 1u << 2;
            if (cameraMotionIncluded) flags |= 1u << 3;
            if (orthographicProjection) flags |= 1u << 4;
            return flags;
        }

        internal static SrCameraConstants BuildStreamlineSRConstants(NumericsMatrix4x4 cameraViewToClip,
            NumericsMatrix4x4 clipToCameraView, NumericsMatrix4x4 clipToPrevClip, NumericsMatrix4x4 prevClipToClip,
            NumericsVector2 taaJitter, NumericsVector3 cameraPosition, NumericsVector3 cameraUp,
            NumericsVector3 cameraRight, NumericsVector3 cameraForward, float near, float far, float fov, float aspect,
            bool depthInverted, bool motionVectorsJittered, bool reset, bool cameraMotionIncluded, bool orthographicProjection)
        {
            // Jitter sign, MV scale and invalid value are SR baseline facts pending B3 verification.
            return new SrCameraConstants(cameraViewToClip, clipToCameraView, clipToPrevClip, prevClipToClip,
                new NumericsVector2(-taaJitter.X, -taaJitter.Y), NumericsVector2.One, NumericsVector2.Zero,
                cameraPosition, cameraUp, cameraRight, cameraForward, near, far, fov, aspect, 65000f,
                ComposeStreamlineSRFlags(depthInverted, motionVectorsJittered, reset, cameraMotionIncluded, orthographicProjection));
        }

        static NumericsMatrix4x4 ToNumericsMatrix(Matrix4x4 matrix) => new NumericsMatrix4x4(
            matrix[0, 0], matrix[0, 1], matrix[0, 2], matrix[0, 3],
            matrix[1, 0], matrix[1, 1], matrix[1, 2], matrix[1, 3],
            matrix[2, 0], matrix[2, 1], matrix[2, 2], matrix[2, 3],
            matrix[3, 0], matrix[3, 1], matrix[3, 2], matrix[3, 3]);

        static NumericsVector2 ToNumericsVector(Vector2 value) => new NumericsVector2(value.x, value.y);

        static NumericsVector2 ToNumericsVector(Vector4 value) => new NumericsVector2(value.x, value.y);

        static NumericsVector3 ToNumericsVector(Vector3 value) => new NumericsVector3(value.x, value.y, value.z);

        internal static bool TryMapStreamlineSRDxgi(GraphicsFormat format, out uint dxgi)
        {
            switch (format)
            {
                case GraphicsFormat.B10G11R11_UFloatPack32: dxgi = 26; return true;
                case GraphicsFormat.R16G16B16A16_SFloat: dxgi = 10; return true;
                case GraphicsFormat.D32_SFloat: dxgi = 40; return true;
                case GraphicsFormat.R16G16_SFloat: dxgi = 34; return true;
                case GraphicsFormat.R16_SFloat: dxgi = 54; return true;
                case GraphicsFormat.R8G8B8A8_UNorm: dxgi = 28; return true;
                default: dxgi = 0; return false;
            }
        }

        internal static uint GetStreamlineSRInjectionState(SrResourceSlot slot) =>
            slot == SrResourceSlot.OutputColor ? 0x8u : 0x40u;

        internal static StreamlineSROutcomeAction ClassifyStreamlineSROutcome(in SrOutcomeSnapshot outcome)
        {
            if (!outcome.Requested || outcome.Disposition == SrDisposition.SuppressConsumption || outcome.Handoff == SrHandoff.Unknown)
                return StreamlineSROutcomeAction.SuppressConsumption;
            if (outcome.Handoff == SrHandoff.NotHanded && outcome.Outcome == SrOutcome.Rejected &&
                outcome.Disposition == SrDisposition.None && outcome.Observation == SrSdkObservation.NoCall &&
                outcome.Failure != SrApiResult.Ok)
                return StreamlineSROutcomeAction.RejectClassic;
            if (outcome.Active && outcome.BatchId != 0)
                return StreamlineSROutcomeAction.ConsumeSrOutput;
            if (outcome.Handoff == SrHandoff.Handed && outcome.BatchId != 0 &&
                outcome.Outcome == SrOutcome.SpatialFallback && outcome.Disposition == SrDisposition.SpatialOutput &&
                outcome.Observation == SrSdkObservation.CorrelatedFailure && outcome.Failure != SrApiResult.Ok)
                return StreamlineSROutcomeAction.ConsumeSpatialFallback;
            return StreamlineSROutcomeAction.SuppressConsumption;
        }

        internal readonly struct StreamlineSRDeclaration
        {
            internal readonly int cameraId;
            internal readonly uint viewId, sdkFrameIndex;
            internal readonly ulong frameId, resourceGeneration, requestRevision;
            internal readonly SrSettings settings;
            internal readonly SrCameraConstants constants;
            internal readonly float preExposure, exposureScale;
            internal readonly StreamlineSRInjectionPoint injectionPoint;
            internal readonly uint inputWidth, inputHeight, outputWidth, outputHeight;
            internal readonly bool hasExposure, hasBiasHint;

            internal StreamlineSRDeclaration(int cameraId, uint viewId, uint sdkFrameIndex, ulong frameId,
                ulong resourceGeneration, ulong requestRevision, SrSettings settings, SrCameraConstants constants,
                float preExposure, float exposureScale, StreamlineSRInjectionPoint injectionPoint,
                uint inputWidth, uint inputHeight, uint outputWidth, uint outputHeight, bool hasExposure, bool hasBiasHint)
            {
                this.cameraId = cameraId;
                this.viewId = viewId;
                this.sdkFrameIndex = sdkFrameIndex;
                this.frameId = frameId;
                this.resourceGeneration = resourceGeneration;
                this.requestRevision = requestRevision;
                this.settings = settings;
                this.constants = constants;
                this.preExposure = preExposure;
                this.exposureScale = exposureScale;
                this.injectionPoint = injectionPoint;
                this.inputWidth = inputWidth;
                this.inputHeight = inputHeight;
                this.outputWidth = outputWidth;
                this.outputHeight = outputHeight;
                this.hasExposure = hasExposure;
                this.hasBiasHint = hasBiasHint;
            }
        }

        internal readonly struct StreamlineSRPassResources
        {
            internal readonly SrResolvedResource inputColor, outputColor, depth, motionVectors, exposure, biasHint;
            internal readonly bool hasExposure, hasBiasHint;

            internal StreamlineSRPassResources(in SrResolvedResource inputColor, in SrResolvedResource outputColor,
                in SrResolvedResource depth, in SrResolvedResource motionVectors, bool hasExposure,
                in SrResolvedResource exposure, bool hasBiasHint, in SrResolvedResource biasHint)
            {
                this.inputColor = inputColor;
                this.outputColor = outputColor;
                this.depth = depth;
                this.motionVectors = motionVectors;
                this.hasExposure = hasExposure;
                this.exposure = exposure;
                this.hasBiasHint = hasBiasHint;
                this.biasHint = biasHint;
            }
        }

        internal sealed class StreamlineSRPassData
        {
            internal StreamlineSRDeclaration declaration;
            internal TextureHandle source, output, depth, motionVectors, exposure, biasHint;
            internal Rect outputViewport;
        }

        internal readonly struct StreamlineSRSubmitInput
        {
            internal readonly int cameraId;
            internal readonly uint viewId;
            internal readonly ulong frameId, resourceGeneration, requestRevision;
            internal readonly uint sdkFrameIndex;
            internal readonly SrSettings settings;
            internal readonly SrCameraConstants constants;
            internal readonly float preExposure, exposureScale;
            internal readonly SrResourceBinding inputColor, outputColor, depth, motionVectors, exposure, biasHint;

            internal StreamlineSRSubmitInput(int cameraId, uint viewId, ulong frameId, uint sdkFrameIndex,
                ulong resourceGeneration, ulong requestRevision, SrSettings settings, SrCameraConstants constants,
                float preExposure, float exposureScale, SrResourceBinding inputColor, SrResourceBinding outputColor,
                SrResourceBinding depth, SrResourceBinding motionVectors, SrResourceBinding exposure, SrResourceBinding biasHint)
            {
                this.cameraId = cameraId;
                this.viewId = viewId;
                this.frameId = frameId;
                this.sdkFrameIndex = sdkFrameIndex;
                this.resourceGeneration = resourceGeneration;
                this.requestRevision = requestRevision;
                this.settings = settings;
                this.constants = constants;
                this.preExposure = preExposure;
                this.exposureScale = exposureScale;
                this.inputColor = inputColor;
                this.outputColor = outputColor;
                this.depth = depth;
                this.motionVectors = motionVectors;
                this.exposure = exposure;
                this.biasHint = biasHint;
            }
        }

        internal static SrOutcomeSnapshot RejectedStreamlineSRFrame(ulong frameId, SrApiResult failure) =>
            new SrOutcomeSnapshot(true, frameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected, SrDisposition.None,
                SrSdkObservation.NoCall, failure, 0);

        // HDRP execution-callback entry point: only the frozen snapshot and lease bindings cross the
        // facade; the registered service and host own validation, handoff and tickets.
        internal static SrOutcomeSnapshot SubmitStreamlineSRFrame(in StreamlineSRSubmitInput input)
        {
            var frame = new SrFrameSnapshot(input.cameraId, input.viewId, input.frameId, input.sdkFrameIndex,
                input.resourceGeneration, input.requestRevision, input.settings, input.constants, input.preExposure,
                input.exposureScale, input.inputColor, input.outputColor, input.depth, input.motionVectors,
                input.exposure, input.biasHint);
            return SubmitStreamlineSRFrame(in frame);
        }

        internal static SrOutcomeSnapshot SubmitStreamlineSRFrame(in SrFrameSnapshot frame)
        {
            var service = DlssSRServiceRegistry.Service;
            return service != null
                ? service.SubmitFrame(in frame)
                : RejectedStreamlineSRFrame(frame.FrameId, SrApiResult.Unavailable);
        }

        internal static float GetSRScale(float width, float height, Rect viewport)
            => Mathf.Min(width / viewport.width, height / viewport.height) * 100f;

        internal static void ApplySRLimits(ref GlobalDynamicResolutionSettings settings, Rect viewport,
            float minWidth, float minHeight, float maxWidth, float maxHeight)
        {
            settings.maxPercentage = GetSRScale(maxWidth, maxHeight, viewport);
            settings.minPercentage = Mathf.Max(minWidth / viewport.width, minHeight / viewport.height) * 100f;
        }

        // DESIGN §4.3: SR DRS consumes service optimal settings; invalid ranges keep the Classic scale.
        internal static float GetStreamlineSRScale(in SrOptimalSize optimal, Rect viewport)
        {
            if (optimal.Reason != SrApiResult.Ok || optimal.Width == 0 || optimal.Height == 0 ||
                viewport.width <= 0f || viewport.height <= 0f ||
                optimal.Width > viewport.width || optimal.Height > viewport.height)
                return 100.0f;
            return GetSRScale(optimal.Width, optimal.Height, viewport);
        }

        internal static bool TryApplyStreamlineSRLimits(in SrOptimalSize optimal, Rect viewport,
            ref GlobalDynamicResolutionSettings dynamicResolutionSettings)
        {
            if (optimal.Reason != SrApiResult.Ok || viewport.width <= 0f || viewport.height <= 0f ||
                optimal.MinWidth == 0 || optimal.MinHeight == 0 ||
                optimal.MinWidth > optimal.Width || optimal.Width > optimal.MaxWidth ||
                optimal.MinHeight > optimal.Height || optimal.Height > optimal.MaxHeight ||
                optimal.MaxWidth > viewport.width || optimal.MaxHeight > viewport.height)
                return false;
            ApplySRLimits(ref dynamicResolutionSettings, viewport, optimal.MinWidth, optimal.MinHeight,
                optimal.MaxWidth, optimal.MaxHeight);
            return true;
        }

        // Graph declaration gate: route, admission and host-independent shape checks only. No RTHandle is
        // resolved, no snapshot is frozen and no host or native call is made here.
        internal static bool ShouldDeclareStreamlineSRPass(HDCamera hdCamera,
            DynamicResolutionHandler.UpsamplerScheduleType schedule)
        {
            if (!HDRenderPipeline.StreamlineSRGraphAdmitted || hdCamera == null || hdCamera.camera == null ||
                !hdCamera.StreamlineSRActiveRoute || !TryMapStreamlineSRInjectionPoint(schedule, out _))
                return false;
            var asset = HDRenderPipeline.currentAsset;
            if (asset == null)
                return false;
            var drs = asset.currentPlatformRenderPipelineSettings.dynamicResolutionSettings;
            if (!drs.enableDLSS || !drs.allowDLSSSRPresent || drs.DLSSInjectionPoint != schedule ||
                hdCamera.camera.cameraType != CameraType.Game || hdCamera.camera.orthographic ||
                !hdCamera.frameSettings.IsEnabled(FrameSettingsField.MotionVectors) ||
                hdCamera.additionalCameraData == null || !hdCamera.additionalCameraData.allowDeepLearningSuperSampling)
                return false;
            int inputWidth = hdCamera.actualWidth, inputHeight = hdCamera.actualHeight;
            int outputWidth = hdCamera.camera.pixelWidth, outputHeight = hdCamera.camera.pixelHeight;
            return hdCamera.cameraFrameCount != 0 && inputWidth > 0 && inputHeight > 0 && outputWidth > 0 &&
                outputHeight > 0 && inputWidth <= outputWidth && inputHeight <= outputHeight;
        }

        internal static bool TryDeclareStreamlineSRPass(RenderGraph renderGraph, HDCamera hdCamera,
            DynamicResolutionHandler.UpsamplerScheduleType schedule, TextureHandle source, TextureHandle output,
            TextureHandle depthBuffer, TextureHandle motionVectors, TextureHandle exposureTexture,
            TextureHandle biasHintTexture, float preExposure, bool colorHdr, out TextureHandle result)
        {
            result = source;
            if (!ShouldDeclareStreamlineSRPass(hdCamera, schedule) || !source.IsValid() || !output.IsValid() ||
                !depthBuffer.IsValid() || !motionVectors.IsValid())
                return false;
            TryMapStreamlineSRInjectionPoint(schedule, out var injectionPoint);
            var drs = HDRenderPipeline.currentAsset.currentPlatformRenderPipelineSettings.dynamicResolutionSettings;
            var hdCam = hdCamera.additionalCameraData;
            uint inputWidth = (uint)hdCamera.actualWidth, inputHeight = (uint)hdCamera.actualHeight;
            uint outputWidth = (uint)hdCamera.camera.pixelWidth, outputHeight = (uint)hdCamera.camera.pixelHeight;
            if (!TryCreateStreamlineSRConstants(hdCamera, hdCamera.resetPostProcessingHistory, out var constants))
                return false;
            uint quality = hdCam.deepLearningSuperSamplingUseCustomQualitySettings
                ? hdCam.deepLearningSuperSamplingQuality : drs.DLSSPerfQualitySetting;
            int signature = ComputeStreamlineSRResourceSignature(hdCamera.camera.GetInstanceID(), inputWidth, inputHeight,
                outputWidth, outputHeight, quality, (int)injectionPoint);
            ulong revision = AdvanceStreamlineSRResourceGeneration(hdCam, signature);
            if (!TryCreateStreamlineSRSettings(quality, SrExposurePolicy.SdkAuto, colorHdr, false, outputWidth,
                    outputHeight, revision, out var settings))
                return false;

            var declaration = new StreamlineSRDeclaration(hdCamera.camera.GetInstanceID(), 0u,
                unchecked((uint)Time.frameCount), hdCamera.cameraFrameCount, revision, revision, settings, constants,
                preExposure, 1f, injectionPoint, inputWidth, inputHeight, outputWidth, outputHeight,
                exposureTexture.IsValid(), biasHintTexture.IsValid());
            using (var builder = renderGraph.AddRenderPass<StreamlineSRPassData>("Streamline SR", out var passData,
                ProfilingSampler.Get(HDProfileId.DeepLearningSuperSampling)))
            {
                passData.declaration = declaration;
                passData.source = builder.ReadTexture(source);
                passData.output = builder.WriteTexture(output);
                passData.depth = builder.ReadTexture(depthBuffer);
                passData.motionVectors = builder.ReadTexture(motionVectors);
                if (exposureTexture.IsValid())
                    passData.exposure = builder.ReadTexture(exposureTexture);
                if (biasHintTexture.IsValid())
                    passData.biasHint = builder.ReadTexture(biasHintTexture);
                passData.outputViewport = new Rect(0f, 0f, outputWidth, outputHeight);
                builder.SetRenderFunc((StreamlineSRPassData data, RenderGraphContext ctx) => ExecuteStreamlineSRPass(data, ctx));
                result = passData.output;
            }
            return true;
        }

        static void ExecuteStreamlineSRPass(StreamlineSRPassData data, in RenderGraphContext ctx)
        {
            if (!TryResolveStreamlineSRPassResources(data, out var resources) ||
                !TryExecuteStreamlineSRPassCore(in data.declaration, in resources, out _, out var outcome, out var action))
            {
                WriteClassicStreamlineSROutput(ctx.cmd, data);
                return;
            }
            if (action == StreamlineSROutcomeAction.RejectClassic)
                WriteClassicStreamlineSROutput(ctx.cmd, data);
            // ConsumeSrOutput/ConsumeSpatialFallback: the Native SR writer (or its single full-size
            // fallback branch) owns the output; HDRP does not write again. SuppressConsumption writes
            // nothing, so admission requires an executable downstream suppression gate.
        }

        static void WriteClassicStreamlineSROutput(CommandBuffer cmd, StreamlineSRPassData data)
        {
            HDUtils.BlitCameraTexture(cmd, data.source, data.output, data.outputViewport);
        }

        static bool TryResolveStreamlineSRPassResources(StreamlineSRPassData data, out StreamlineSRPassResources resources)
        {
            resources = default;
            var d = data.declaration;
            bool hasExposure = d.hasExposure, hasBiasHint = d.hasBiasHint;
            if (!TryResolveStreamlineSRResource(data.source, SrResourceSlot.InputColor, d.inputWidth, d.inputHeight,
                    d.resourceGeneration, out var inputColor) ||
                !TryResolveStreamlineSRResource(data.output, SrResourceSlot.OutputColor, d.outputWidth, d.outputHeight,
                    d.resourceGeneration, out var outputColor) ||
                !TryResolveStreamlineSRResource(data.depth, SrResourceSlot.Depth, d.inputWidth, d.inputHeight,
                    d.resourceGeneration, out var depth) ||
                !TryResolveStreamlineSRResource(data.motionVectors, SrResourceSlot.MotionVectors, d.inputWidth,
                    d.inputHeight, d.resourceGeneration, out var motionVectors))
                return false;
            SrResolvedResource exposure = default, biasHint = default;
            if (hasExposure && !TryResolveStreamlineSRResource(data.exposure, SrResourceSlot.Exposure, 1, 1,
                    d.resourceGeneration, out exposure))
                return false;
            if (hasBiasHint && !TryResolveStreamlineSRResource(data.biasHint, SrResourceSlot.BiasHint, d.inputWidth,
                    d.inputHeight, d.resourceGeneration, out biasHint))
                return false;
            resources = new StreamlineSRPassResources(in inputColor, in outputColor, in depth, in motionVectors,
                hasExposure, in exposure, hasBiasHint, in biasHint);
            return true;
        }

        static bool TryResolveStreamlineSRResource(TextureHandle handle, SrResourceSlot slot, uint width, uint height,
            ulong generation, out SrResolvedResource resource)
        {
            resource = default;
            if (!handle.IsValid() || width == 0 || height == 0 || generation == 0)
                return false;
            var rthandle = (RTHandle)handle;
            var texture = rthandle?.rt;
            if (texture == null || texture.width < width || texture.height < height)
                return false;
            var native = texture.GetNativeTexturePtr();
            if (native == IntPtr.Zero)
                return false;
            var format = texture.graphicsFormat != GraphicsFormat.None ? texture.graphicsFormat : texture.depthStencilFormat;
            if (!TryMapStreamlineSRDxgi(format, out var dxgi))
                return false;
            var lifecycle = slot == SrResourceSlot.InputColor || slot == SrResourceSlot.OutputColor
                ? SrResourceLifecycle.UntilPresent : SrResourceLifecycle.UntilEvaluate;
            resource = new SrResolvedResource(native, generation, (uint)texture.width, (uint)texture.height,
                0, 0, width, height, dxgi, dxgi, 0, GetStreamlineSRInjectionState(slot), lifecycle);
            return true;
        }

        internal static bool TryExecuteStreamlineSRPassCore(in StreamlineSRDeclaration declaration,
            in StreamlineSRPassResources resources, out SrFrameSnapshot frame, out SrOutcomeSnapshot outcome,
            out StreamlineSROutcomeAction action)
        {
            frame = default;
            action = StreamlineSROutcomeAction.RejectClassic;
            var service = DlssSRServiceRegistry.Service;
            if (service == null)
            {
                outcome = RejectedStreamlineSRFrame(declaration.frameId, SrApiResult.Unavailable);
                return false;
            }
            if (declaration.frameId == 0 || declaration.resourceGeneration == 0 || declaration.requestRevision == 0 ||
                declaration.inputWidth == 0 || declaration.inputHeight == 0 || declaration.outputWidth == 0 ||
                declaration.outputHeight == 0 || declaration.outputWidth != declaration.settings.Width ||
                declaration.outputHeight != declaration.settings.Height ||
                declaration.inputWidth > declaration.outputWidth || declaration.inputHeight > declaration.outputHeight ||
                resources.hasExposure != declaration.hasExposure || resources.hasBiasHint != declaration.hasBiasHint ||
                !ValidStreamlineSRResource(in declaration, in resources.inputColor, declaration.inputWidth, declaration.inputHeight) ||
                !ValidStreamlineSRResource(in declaration, in resources.outputColor, declaration.outputWidth, declaration.outputHeight) ||
                !ValidStreamlineSRResource(in declaration, in resources.depth, declaration.inputWidth, declaration.inputHeight) ||
                !ValidStreamlineSRResource(in declaration, in resources.motionVectors, declaration.inputWidth, declaration.inputHeight) ||
                (declaration.hasExposure && !ValidStreamlineSRResource(in declaration, in resources.exposure, 1, 1)) ||
                (declaration.hasBiasHint && !ValidStreamlineSRResource(in declaration, in resources.biasHint,
                    declaration.inputWidth, declaration.inputHeight)) ||
                SamePointer(in resources.outputColor, in resources.inputColor) ||
                SamePointer(in resources.outputColor, in resources.depth) ||
                SamePointer(in resources.outputColor, in resources.motionVectors))
            {
                outcome = RejectedStreamlineSRFrame(declaration.frameId, SrApiResult.InvalidArgument);
                return false;
            }

            var bound = new ulong[6];
            int boundCount = 0;
            SrResourceBinding inputColor, outputColor, depth, motionVectors;
            SrResourceBinding exposureBinding = default, biasBinding = default;
            if (!TryBindStreamlineSRResource(service, in declaration, SrResourceSlot.InputColor, in resources.inputColor,
                    out inputColor, bound, ref boundCount) ||
                !TryBindStreamlineSRResource(service, in declaration, SrResourceSlot.OutputColor, in resources.outputColor,
                    out outputColor, bound, ref boundCount) ||
                !TryBindStreamlineSRResource(service, in declaration, SrResourceSlot.Depth, in resources.depth,
                    out depth, bound, ref boundCount) ||
                !TryBindStreamlineSRResource(service, in declaration, SrResourceSlot.MotionVectors, in resources.motionVectors,
                    out motionVectors, bound, ref boundCount) ||
                (declaration.hasExposure && !TryBindStreamlineSRResource(service, in declaration, SrResourceSlot.Exposure,
                    in resources.exposure, out exposureBinding, bound, ref boundCount)) ||
                (declaration.hasBiasHint && !TryBindStreamlineSRResource(service, in declaration, SrResourceSlot.BiasHint,
                    in resources.biasHint, out biasBinding, bound, ref boundCount)))
            {
                RetireStreamlineSRLeeases(service, bound, boundCount);
                outcome = RejectedStreamlineSRFrame(declaration.frameId, SrApiResult.Unavailable);
                return false;
            }

            frame = new SrFrameSnapshot(declaration.cameraId, declaration.viewId, declaration.frameId,
                declaration.sdkFrameIndex, declaration.resourceGeneration, declaration.requestRevision,
                declaration.settings, declaration.constants, declaration.preExposure, declaration.exposureScale,
                inputColor, outputColor, depth, motionVectors, exposureBinding, biasBinding);
            outcome = service.SubmitFrame(in frame);
            action = outcome.FrameId == frame.FrameId
                ? ClassifyStreamlineSROutcome(in outcome)
                : StreamlineSROutcomeAction.SuppressConsumption;
            if (action == StreamlineSROutcomeAction.RejectClassic)
                RetireStreamlineSRLeeases(service, bound, boundCount);
            return true;
        }

        static bool TryBindStreamlineSRResource(ISrRuntimeService service, in StreamlineSRDeclaration declaration,
            SrResourceSlot slot, in SrResolvedResource resource, out SrResourceBinding binding, ulong[] bound,
            ref int boundCount)
        {
            binding = default;
            var request = new SrLeaseRequest(declaration.frameId, declaration.viewId, declaration.resourceGeneration, slot);
            if (!service.TryBindResourceLease(in request, in resource, out binding) || binding.LeaseId == 0)
                return false;
            if (boundCount < bound.Length)
                bound[boundCount++] = binding.LeaseId;
            return true;
        }

        static void RetireStreamlineSRLeeases(ISrRuntimeService service, ulong[] bound, int count)
        {
            for (int i = 0; i < count; ++i)
                service.TryRetireResourceLease(bound[i]);
        }

        static bool ValidStreamlineSRResource(in StreamlineSRDeclaration declaration, in SrResolvedResource resource,
            uint width, uint height)
        {
            if (resource.NativeResource == IntPtr.Zero || resource.ResourceGeneration != declaration.resourceGeneration ||
                resource.Width != width || resource.Height != height ||
                resource.AllocationWidth < width || resource.AllocationHeight < height ||
                (ulong)resource.X + width > resource.AllocationWidth ||
                (ulong)resource.Y + height > resource.AllocationHeight ||
                resource.LogicalDxgi == 0 || resource.LogicalDxgi == uint.MaxValue ||
                resource.BackingDxgi == 0 || resource.BackingDxgi == uint.MaxValue ||
                resource.EntryState == uint.MaxValue || (uint)resource.Lifecycle > (uint)SrResourceLifecycle.UntilPresent)
                return false;
            return true;
        }

        static bool SamePointer(in SrResolvedResource a, in SrResolvedResource b) =>
            a.NativeResource != IntPtr.Zero && a.NativeResource == b.NativeResource;

        static ulong AdvanceStreamlineSRResourceGeneration(HDAdditionalCameraData hdCam, int signature)
        {
            if (hdCam.streamlineSRResourceGeneration == 0 || hdCam.streamlineSRResourceSignature != signature)
            {
                hdCam.streamlineSRResourceGeneration++;
                if (hdCam.streamlineSRResourceGeneration == 0)
                    hdCam.streamlineSRResourceGeneration = 1;
                hdCam.streamlineSRResourceSignature = signature;
            }
            return hdCam.streamlineSRResourceGeneration;
        }

        static int ComputeStreamlineSRResourceSignature(int cameraId, uint inputWidth, uint inputHeight,
            uint outputWidth, uint outputHeight, uint quality, int injectionPoint)
        {
            unchecked
            {
                int hash = cameraId;
                hash = hash * 397 ^ (int)inputWidth;
                hash = hash * 397 ^ (int)inputHeight;
                hash = hash * 397 ^ (int)outputWidth;
                hash = hash * 397 ^ (int)outputHeight;
                hash = hash * 397 ^ (int)quality;
                return hash * 397 ^ injectionPoint;
            }
        }

        static bool TryCreateStreamlineSRConstants(HDCamera hdCamera, bool reset, out SrCameraConstants constants)
        {
            constants = default;
            var camera = hdCamera.camera;
            if (camera == null || camera.orthographic)
                return false;
            var view = hdCamera.mainViewConstants;
            var projection = view.nonJitteredViewProjMatrix * view.invViewMatrix;
            var viewToClip = projection * s_StreamlineSRViewAxis;
            var clipToPrevClip = view.prevViewProjMatrix * view.nonJitteredViewProjMatrix.inverse;
            var cameraToWorld = camera.cameraToWorldMatrix * s_StreamlineSRViewAxis;
            var position = cameraToWorld.GetColumn(3);
            var up = cameraToWorld.GetColumn(1);
            var right = cameraToWorld.GetColumn(0);
            var forward = cameraToWorld.GetColumn(2);
            float fov = 2f * Mathf.Atan(1f / Mathf.Abs(projection.m11));
            float aspect = Mathf.Abs(projection.m11 / projection.m00);
            constants = BuildStreamlineSRConstants(ToNumericsMatrix(viewToClip), ToNumericsMatrix(viewToClip.inverse),
                ToNumericsMatrix(clipToPrevClip), ToNumericsMatrix(clipToPrevClip.inverse), ToNumericsVector(hdCamera.taaJitter),
                ToNumericsVector(new Vector3(position.x, position.y, position.z)),
                ToNumericsVector(new Vector3(up.x, up.y, up.z)), ToNumericsVector(new Vector3(right.x, right.y, right.z)),
                ToNumericsVector(new Vector3(forward.x, forward.y, forward.z)), camera.nearClipPlane, camera.farClipPlane,
                fov, aspect, SystemInfo.usesReversedZBuffer, false, reset, true, false);
            return true;
        }
    }
}
