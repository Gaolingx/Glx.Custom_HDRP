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
            Ordered(pipeline, "void ExecuteRenderRequest(", "var decalCullingResults = renderRequest.cullingResults.decalCullResults;",
                "DecalSystem.instance.LoadCullResults(decalCullingResults);", "Resize(hdCamera);",
                "FinalizeRRPreflight(hdCamera, decalCullingResults);", "UsesQualityRTR(reflections)",
                "hdCamera.ApplyRRPreflight(rrMode);", "BeginPostProcessFrame(");
            Ordered(Source("RenderPipeline/HDRenderPipeline.RRDispatch"), "DecalSystem.CullResult decals)",
                "RRGuideCoverageBuilder.HasDecalProjectorCandidate(", "FrameSettingsField.Decals), decals);",
                "RRProductionProducerMask(", "RRGuideCoverageBuilder.Build(",
                "ready, customPass, decalProjector,", "hdCamera.frameSettings.litShaderMode);",
                "CreateRRViewport(", "PrepareRRProductionCapture(",
                "RRPreflight.Evaluate(");
            Ordered(pipeline, "hdCamera.BeginRRFrame(rrTarget);", "additionalCameraData.streamlineSRRouteActive", "FrameSettingsField.Antialiasing", "hdCamera.Update(");
            Ordered(pipeline, "if (rrPinned)", "cameraRequestedDynamicRes = true;",
                "UpdateAndUseCamera(camera, drsSettings);", "else", "TrySelectClassicForStreamlineSR(");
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
        public void AreaHistoryRejectsSkippedFrameAndDifferentLight()
        {
            var cameraObject = new GameObject("Area history camera");
            var lightObject = new GameObject("Area history light", typeof(Light));
            var otherObject = new GameObject("Area history other light", typeof(Light));
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                var hd = HDCamera.GetOrCreate(camera);
                var light = lightObject.AddComponent<HDAdditionalLightData>();
                var other = otherObject.AddComponent<HDAdditionalLightData>();
                hd.shadowHistoryUsage = new HDCamera.ShadowHistoryUsage[4];
                const int slot = 1;
                hd.cameraFrameCount = 20;
                Assert.AreEqual(0f, HDRenderPipeline.EvaluateAreaShadowHistoryValidity(hd, light, slot));
                hd.PropagateShadowHistory(light, slot, GPULightType.Rectangle);
                hd.cameraFrameCount++;
                Assert.AreEqual(1f, HDRenderPipeline.EvaluateAreaShadowHistoryValidity(hd, light, slot));
                Assert.AreEqual(0f, HDRenderPipeline.EvaluateAreaShadowHistoryValidity(hd, other, slot));
                Assert.AreEqual(0f, HDRenderPipeline.EvaluateAreaShadowHistoryValidity(hd, light, slot + 1));
                hd.cameraFrameCount++;
                Assert.AreEqual(0f, HDRenderPipeline.EvaluateAreaShadowHistoryValidity(hd, light, slot));
                hd.PropagateShadowHistory(light, slot, GPULightType.Rectangle);
                hd.cameraFrameCount++;
                Assert.AreEqual(1f, HDRenderPipeline.EvaluateAreaShadowHistoryValidity(hd, light, slot));
                hd.PropagateShadowHistory(light, slot, GPULightType.Point);
                hd.cameraFrameCount++;
                Assert.AreEqual(0f, HDRenderPipeline.EvaluateAreaShadowHistoryValidity(hd, light, slot));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(lightObject);
                UnityEngine.Object.DestroyImmediate(otherObject);
                HDCamera.CleanUnused();
            }
        }

        [Test]
        public void AreaHistoryIsOnlyImportedForFiltering()
        {
            var area = Source("Lighting/Shadow/HDRenderPIpeline.ScreenSpaceShadowsArea");
            var begin = area.IndexOf("void RenderAreaScreenSpaceShadow(", StringComparison.Ordinal);
            Assert.GreaterOrEqual(begin, 0);
            var pass = area.Substring(begin);
            Ordered(pass, "if (filterTracedShadow)", "builder.ReadTexture(motionVectorsBuffer)",
                "renderGraph.ImportTexture(RequestShadowHistoryBuffer(hdCamera))",
                "renderGraph.ImportTexture(RequestShadowHistoryValidityBuffer(hdCamera))",
                "builder.SetRenderFunc(", "WriteScreenSpaceShadow(", "if (filterTracedShadow)", "hdCamera.PropagateShadowHistory(");
            StringAssert.DoesNotContain("IsDLSSRREnabled", pass);
            Assert.That(pass.IndexOf("RequestShadowHistoryBuffer(", StringComparison.Ordinal),
                Is.EqualTo(pass.LastIndexOf("RequestShadowHistoryBuffer(", StringComparison.Ordinal)));
            Assert.That(pass.IndexOf("RequestShadowHistoryValidityBuffer(", StringComparison.Ordinal),
                Is.EqualTo(pass.LastIndexOf("RequestShadowHistoryValidityBuffer(", StringComparison.Ordinal)));
        }

        [Test]
        public void RawSignalsKeepCompositionAndQualityRTRKeepsClassicFilter()
        {
            const string rt = "RenderPipeline/Raytracing/HDRenderPipeline.Raytracing";
            Ordered(Source(rt + "AmbientOcclusion"), "bool rrActive = hdCamera.IsDLSSRREnabled();",
                "int rrSampleFrame = rrActive ?", "= TraceAO(", "shaderVariablesRaytracing, rrSampleFrame);",
                "rrActive ? traceResult.signalBuffer", ": DenoiseAO(", "return ComposeAO(renderGraph, hdCamera, ao)");
            Ordered(Source(rt + "IndirectDiffuse"), "= hdCamera.IsDLSSRREnabled();", "fullResolution = rrActive ||", "= DirGenRTGI(",
                "lightingBuffer = DeferredLightingRT(", "if (rrActive)", "return lightingBuffer;", "= UpscaleRTGI(", "= DenoiseRTGI(",
                "TextureHandle RenderIndirectDiffuseQuality(", "bool rrActive = hdCamera.IsDLSSRREnabled();", "int rrSampleFrame = rrActive ?",
                "= QualityRTGI(", "if (!rrActive)", "= DenoiseRTGI(");
            Ordered(Source(rt + "IndirectDiffuse"), "class TraceQualityRTGIPassData", "passData.rrSampleFrame = rrSampleFrame;",
                "SetRayTracingIntParam(data.indirectDiffuseRT, s_RRQualityGISampleFrame, data.rrSampleFrame);", "DispatchRays(");
            Ordered(RuntimeFile("RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl"),
                "PackRRQualityGISample(", "IndirectRayDirectionSample(currentCoord, globalSampleIndex, 0u)", "rayIntersection.sampleIndex = globalSampleIndex;");
            Ordered(RuntimeFile("RenderPipeline/ShaderPass/ShaderPassRaytracingIndirect.hlsl"),
                "IndirectRayDirectionSample(rayIntersection.pixelCoord, rayIntersection.sampleIndex, rayIntersection.remainingDepth)",
                "reflectedIntersection.sampleIndex = rayIntersection.sampleIndex;", "TraceRay(");
            Ordered(Source(rt + "Reflection"), "= hdCamera.IsDLSSRREnabled();", "fullResolution = rrActive ||", "= DirGenRTR(",
                "= AdjustWeightRTR(", "if (!rrActive && settings.denoise && !transparent)", "= DenoiseReflection(",
                "if (!fullResolution)", "= UpscaleRTR(", "TextureHandle RenderReflectionsQuality(", "if (settings.denoise && !transparent)", "= DenoiseReflection(");
            Ordered(Source(rt + "SubsurfaceScattering"), "bool rrActive = hdCamera.IsDLSSRREnabled();",
                "int rrSampleFrame = rrActive ?", "= TraceRTSSS(", "colorBuffer, rrSampleFrame);", "if (!rrActive)", "= DenoiseRTSSS(", "= CombineRTSSS(");
            Ordered(Source(rt + "AmbientOcclusion"), "passData.rrSampleFrame = rrSampleFrame;",
                "SetRayTracingIntParam(data.aoShaderRT, s_RRAmbientOcclusionSampleFrame, data.rrSampleFrame);", "DispatchRays(");
            Ordered(Source(rt + "SubsurfaceScattering"), "passData.rrSampleFrame = rrSampleFrame;",
                "SetRayTracingIntParam(data.rayTracingSubSurfaceRT, s_RRSubSurfaceSampleFrame, data.rrSampleFrame);", "DispatchRays(");
            foreach (var kind in new[] { "Directional", "Punctual" })
                Ordered(Source("Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadows" + kind), "bool rrActive = hdCamera.IsDLSSRREnabled();", "filterTracedShadow &&", "&& !rrActive)",
                    "= Denoise" + kind + "ScreenSpaceShadow(", "WriteScreenSpaceShadow(");
        }
    }
}
#endif
