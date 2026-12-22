#if UNITY_EDITOR
using System;
using System.IO;
using NUnit.Framework;

namespace UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB
{
    // Structural checks only. GPU pass execution is verified separately at the integration gate.
    public class RRCallsiteTests
    {
        static string Source(string path) => RuntimeFile(path + ".cs");

        static string RuntimeFile(string path)
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(HDCamera).Assembly);
            return File.ReadAllText(Path.Combine(package.resolvedPath, "Runtime", path));
        }

        static void Ordered(string source, params string[] parts)
        {
            int start = 0;
            foreach (string part in parts)
            {
                int index = source.IndexOf(part, start, StringComparison.Ordinal);
                Assert.That(index, Is.GreaterThanOrEqualTo(0), part);
                start = index + part.Length;
            }
        }

        [Test]
        public void PreflightUsesCurrentCullAfterResizeBeforePost()
        {
            var pipeline = Source("RenderPipeline/HDRenderPipeline");
            Ordered(pipeline, "void ExecuteRenderRequest(", "var cullingResults = renderRequest.cullingResults.cullingResults;",
                "Resize(hdCamera);", "FinalizeRRPreflight(hdCamera, cullingResults);", "UsesQualityRTR(reflections)",
                "hdCamera.ApplyRRPreflight(rrMode);", "BeginPostProcessFrame(");
            Ordered(pipeline, "hdCamera.BeginRRFrame(rrTarget);", "FrameSettingsField.Antialiasing", "!hdCamera.RRRequestedCandidate", "hdCamera.Update(");
            Ordered(pipeline, "if (rrPinned)", "hdCam.cameraCanRenderDLSS = false;", "cameraRequestedDynamicRes = true;",
                "UpdateAndUseCamera(camera, drsSettings);", "else", "SetupDLSSForCameraDataAndDynamicResHandler(");
            Ordered(Source("RenderPipeline/Camera/HDCamera"), "RRRequestedCandidate ? 32 : 8", "++taaFrameIndex", "UpdateAllViewConstants();");
        }

        [Test]
        public void SSGIUsesOneResolutionForDispatchAndBothKernelsBeforeBypass()
        {
            var gi = Source("Lighting/ScreenSpaceLighting/HDRenderPipeline.ScreenSpaceGlobalIllumination");
            Ordered(gi, "TextureHandle TraceSSGI(", "bool fullResolution)", "if (fullResolution)",
                "passData.lowResPercentage = 1.0f;", "passData.texWidth = hdCamera.actualWidth;", "passData.texHeight = hdCamera.actualHeight;",
                "passData.traceKernel = fullResolution ? m_TraceGlobalIlluminationKernel : m_TraceGlobalIlluminationHalfKernel;",
                "passData.projectKernel = fullResolution ? m_ReprojectGlobalIlluminationKernel : m_ReprojectGlobalIlluminationHalfKernel;",
                "TextureHandle RenderSSGI(", "bool rrActive = hdCamera.IsDLSSRREnabled();", "bool fullResolution = rrActive || giSettings.fullResolutionSS.value;",
                "= TraceSSGI(", "lightList, fullResolution);", "if (rrActive)", "return colorBuffer;",
                "= DenoiseSSGI(", "historyValidationTexture, fullResolution);", "if (!fullResolution)", "= UpscaleSSGI(");
        }

        [Test]
        public void RasterSSRStopsBeforeTransparentResolveAndHistoryButKeepsRTR()
        {
            Ordered(Source("RenderPipeline/HDRenderPipeline.RenderGraph"), "= RenderSSR(", "transparent: false);", "= RenderSSR(", "transparent: true);");
            Ordered(Source("RenderPipeline/HDRenderPipeline.LightLoop"), "TextureHandle RenderSSR(", "if (usesRaytracedReflections)",
                "result = RenderRayTracedReflections(", "else", "if (hdCamera.IsDLSSRREnabled())", "return renderGraph.defaultResources.blackTextureXR;",
                "if (transparent)", "BuildCoarseStencilAndResolveIfNeeded(", "hdCamera.GetPreviousFrameRT(", "AddRenderPass<RenderSSRPassData>");
        }

        [Test]
        public void FullResolutionDirectionsUsePixelAndFrameNotHalfResolutionCoordinates()
        {
            const string rt = "RenderPipeline/Raytracing/";
            foreach (var effect in new[] { "IndirectDiffuse", "Reflection" })
                Ordered(Source(rt + "HDRenderPipeline.Raytracing" + effect), "deferredParameters.halfResolution = !fullResolution;",
                    "bool fullResolution = rrActive || settings.fullResolution || !RayTracingHalfResAllowed();");
            Ordered(RuntimeFile(rt + "Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute"),
                "if (_RRIndirectSampleFrame >= 0)", "RRDirectionSample(currentCoord, (uint)_RRIndirectSampleFrame, 0x47495252u, 0u)",
                "GetBNDSequenceSample(currentCoord, _RaytracingFrameIndex, 0)", "GetBNDSequenceSample(currentCoord, _RaytracingFrameIndex, 1)");
            Ordered(RuntimeFile(rt + "Shaders/Reflections/RaytracingReflections.compute"),
                "if (_RRReflectionSampleFrame >= 0)", "RRDirectionSample(pixel, (uint)_RRReflectionSampleFrame, 0xd2545252u, attempt)",
                "GetBNDSequenceSample(pixel, frameIndex, 0)", "GetBNDSequenceSample(pixel, frameIndex, 1)",
                "ReflectionSample(currentCoord, initialFrameIndex, 0u)", "ReflectionSample(currentCoord, initialFrameIndex + i, (uint)i)",
                "void RaytracingReflectionsFullRes(",
                "GenerateGGXSampleDirection(currentCoord, normalData.normalWS, viewWS, roughness, _RaytracingFrameIndex)");
            Ordered(RuntimeFile("Lighting/ScreenSpaceLighting/ScreenSpaceGlobalIllumination.compute"),
                "GetBNDSequenceSample(currentCoord.xy, _IndirectDiffuseFrameIndex, 0)", "GetBNDSequenceSample(currentCoord.xy, _IndirectDiffuseFrameIndex, 1)");
        }

        [Test]
        public void RawSignalsKeepCompositionAndQualityRTRKeepsClassicFilter()
        {
            const string rt = "RenderPipeline/Raytracing/HDRenderPipeline.Raytracing";
            Ordered(Source(rt + "AmbientOcclusion"), "= TraceAO(", "bool rrActive = hdCamera.IsDLSSRREnabled();", "rrActive ? traceResult.signalBuffer", ": DenoiseAO(", "return ComposeAO(renderGraph, hdCamera, ao)");
            Ordered(Source(rt + "IndirectDiffuse"), "= hdCamera.IsDLSSRREnabled();", "fullResolution = rrActive ||", "= DirGenRTGI(",
                "lightingBuffer = DeferredLightingRT(", "if (rrActive)", "return lightingBuffer;", "= UpscaleRTGI(", "= DenoiseRTGI(",
                "= QualityRTGI(", "if (!hdCamera.IsDLSSRREnabled())", "= DenoiseRTGI(");
            Ordered(Source(rt + "Reflection"), "= hdCamera.IsDLSSRREnabled();", "fullResolution = rrActive ||", "= DirGenRTR(",
                "= AdjustWeightRTR(", "if (!rrActive && settings.denoise && !transparent)", "= DenoiseReflection(",
                "if (!fullResolution)", "= UpscaleRTR(", "TextureHandle RenderReflectionsQuality(", "if (settings.denoise && !transparent)", "= DenoiseReflection(");
            Ordered(Source(rt + "SubsurfaceScattering"), "= TraceRTSSS(", "bool rrActive = hdCamera.IsDLSSRREnabled();", "if (!rrActive)", "= DenoiseRTSSS(", "= CombineRTSSS(");
            foreach (var kind in new[] { "Directional", "Punctual" })
                Ordered(Source("Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadows" + kind), "bool rrActive = hdCamera.IsDLSSRREnabled();", "filterTracedShadow &&", "&& !rrActive)",
                    "= Denoise" + kind + "ScreenSpaceShadow(", "WriteScreenSpaceShadow(");
        }
    }
}
#endif
