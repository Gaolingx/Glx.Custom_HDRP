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
                "float2 newSample = SampleRayDirectionBND(halfResCoord, (uint)_RayDirectionSampleIndexBase, (uint)_RayDirectionSampleDimBase);",
                "float2 theSample = SampleRayDirectionBND(currentCoord, (uint)_RayDirectionSampleIndexBase, (uint)_RayDirectionSampleDimBase);");
            Ordered(RuntimeFile(rt + "Shaders/Reflections/RaytracingReflections.compute"),
                "GGXSample GenerateGGXSampleDirection(uint2 currentCoord, float3 normalWS, float3 viewWS, float roughness)",
                "uint sampleIndex = (uint)_RayDirectionSampleIndexBase;",
                "SampleRayDirectionBND(currentCoord, sampleIndex, (uint)_RayDirectionSampleDimBase)",
                "sampleIndex += 8;",
                "SampleRayDirectionBND(currentCoord, sampleIndex + (uint)i, (uint)_RayDirectionSampleDimBase)",
                "GenerateGGXSampleDirection(halfResCoord, normalData.normalWS, viewWS, roughness)",
                "void RaytracingReflectionsFullRes(",
                "GenerateGGXSampleDirection(currentCoord, normalData.normalWS, viewWS, roughness)");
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
            var ao = Source(rt + "AmbientOcclusion");
            StringAssert.Contains("= TraceAO(", ao);
            StringAssert.Contains("rayCountTexture, shaderVariablesRaytracing);", ao);
            StringAssert.Contains("rrActive ? traceResult.signalBuffer", ao);
            StringAssert.Contains(": DenoiseAO(", ao);
            StringAssert.Contains("return ComposeAO(renderGraph, hdCamera, ao)", ao);
            StringAssert.Contains("passData.directionSampleIndexBase = (int)(hdCamera.GetCameraFrameCount() & 0x7fffffff);", ao);
            StringAssert.Contains("passData.directionSampleDimBase = 70;", ao);
            StringAssert.DoesNotContain("directionRR", ao);
            StringAssert.Contains("SetRayTracingIntParam(data.aoShaderRT, s_DirectionSampleIndexBase, data.directionSampleIndexBase);", ao);
            StringAssert.Contains("SetRayTracingIntParam(data.aoShaderRT, s_DirectionSampleDimBase, data.directionSampleDimBase);", ao);

            var gi = Source(rt + "IndirectDiffuse");
            StringAssert.Contains("lightingBuffer = DeferredLightingRT(", gi);
            StringAssert.Contains("return lightingBuffer;", gi);
            StringAssert.Contains("= UpscaleRTGI(", gi);
            StringAssert.Contains("= DenoiseRTGI(", gi);
            StringAssert.Contains("TextureHandle RenderIndirectDiffuseQuality(", gi);
            StringAssert.Contains("= QualityRTGI(renderGraph, hdCamera, depthStencilBuffer, normalBuffer, rayCountTexture);", gi);
            StringAssert.Contains("passData.directionSampleIndexBase = (int)(hdCamera.GetCameraFrameCount() & 0x7fffffff);", gi);
            StringAssert.Contains("passData.directionSampleDimBase = 66;", gi);
            StringAssert.Contains("passData.directionSampleDimBase = 72;", gi);
            StringAssert.DoesNotContain("directionRR", gi);
            StringAssert.Contains("SetRayTracingIntParam(data.indirectDiffuseRT, s_DirectionSampleIndexBase, data.directionSampleIndexBase);", gi);
            StringAssert.Contains("SetRayTracingIntParam(data.indirectDiffuseRT, s_DirectionSampleDimBase, data.directionSampleDimBase);", gi);
            StringAssert.Contains("probe.qualityDirectionSampleIndexBase = data.directionSampleIndexBase;", gi);
            StringAssert.Contains("data.probe.qualityDirectionSampleDimBase = data.directionSampleDimBase;", gi);

            var qgi = RuntimeFile("RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl");
            StringAssert.Contains("uint sampleIdx = (uint)_RayDirectionSampleIndexBase + (uint)sampleIndex;", qgi);
            StringAssert.Contains("rayIntersection.sampleIndex = sampleIdx & 255u;", qgi);
            StringAssert.Contains("SampleRayDirectionBND(currentCoord, sampleIdx, (uint)_RayDirectionSampleDimBase)", qgi);
            var indPass = RuntimeFile("RenderPipeline/ShaderPass/ShaderPassRaytracingIndirect.hlsl");
            StringAssert.Contains("SampleRayDirectionBND(rayIntersection.pixelCoord, rayIntersection.sampleIndex, (uint)_RayDirectionSampleDimBase + (uint)(rayIntersection.remainingDepth * 2))", indPass);
            StringAssert.Contains("reflectedIntersection.sampleIndex = rayIntersection.sampleIndex;", indPass);

            var rtr = Source(rt + "Reflection");
            StringAssert.Contains("= AdjustWeightRTR(", rtr);
            StringAssert.Contains("if (!rrActive && settings.denoise && !transparent)", rtr);
            StringAssert.Contains("= UpscaleRTR(", rtr);
            StringAssert.Contains("passData.directionSampleIndexBase = (int)(hdCamera.GetCameraFrameCount() & 0x7fffffff);", rtr);
            StringAssert.Contains("passData.directionSampleDimBase = 64;", rtr);
            StringAssert.DoesNotContain("directionRR", rtr);
            StringAssert.Contains("ctx.cmd.SetComputeIntParam(data.directionGenCS, s_DirectionSampleIndexBase, data.directionSampleIndexBase);", rtr);
            StringAssert.Contains("ctx.cmd.SetComputeIntParam(data.directionGenCS, s_DirectionSampleDimBase, data.directionSampleDimBase);", rtr);
            StringAssert.Contains("SetComputeIntParam(data.directionGenCS, s_DirectionSampleIndexBase, data.directionSampleIndexBase);", gi.Replace("\r\n", "\n"));

            var sss = Source(rt + "SubsurfaceScattering");
            StringAssert.Contains("sssColor, ssgiBuffer, colorBuffer);", sss);
            StringAssert.Contains("if (!rrActive)", sss);
            StringAssert.Contains("= DenoiseRTSSS(", sss);
            StringAssert.Contains("= CombineRTSSS(", sss);
            StringAssert.Contains("passData.directionSampleIndexBase = (int)(hdCamera.GetCameraFrameCount() & 0x7fffffff);", sss);
            StringAssert.Contains("passData.directionSampleDimBase = 128;", sss);
            StringAssert.DoesNotContain("directionRR", sss);
            StringAssert.Contains("ctx.cmd.SetRayTracingIntParam(data.rayTracingSubSurfaceRT, s_DirectionSampleIndexBase, data.directionSampleIndexBase);", sss);
            StringAssert.Contains("ctx.cmd.SetRayTracingIntParam(data.rayTracingSubSurfaceRT, s_DirectionSampleDimBase, data.directionSampleDimBase);", sss);

            foreach (var kind in new[] { "Directional", "Punctual" })
            {
                var sh = Source("Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadows" + kind);
                StringAssert.Contains("filterTracedShadow &&", sh);
                StringAssert.Contains("= Denoise" + kind + "ScreenSpaceShadow(", sh);
                StringAssert.Contains("WriteScreenSpaceShadow(", sh);
                StringAssert.Contains("passData.directionSampleIndexBase = (int)(hdCamera.GetCameraFrameCount() & 0x7fffffff);", sh);
                StringAssert.Contains("int dimBase = 68;", sh);
                StringAssert.DoesNotContain("directionRR", sh);
                StringAssert.Contains("ctx.cmd.SetComputeIntParam(data.screenSpaceShadowCS, s_DirectionSampleIndexBase, indexBase);", sh);
                StringAssert.Contains("ctx.cmd.SetComputeIntParam(data.screenSpaceShadowCS, s_DirectionSampleDimBase, dimBase);", sh);
                StringAssert.Contains("probe.directionSampleIndexBase = indexBase;", sh);
            }
        }

        [Test]
        public void ConsumerAgnosticBNDSamplerContract()
        {
            const string rt = "RenderPipeline/Raytracing/";
            var sampling = RuntimeFile(rt + "Shaders/RaytracingSampling.hlsl");
            StringAssert.Contains("int _RayDirectionSampleIndexBase;", sampling);
            StringAssert.Contains("int _RayDirectionSampleDimBase;", sampling);

            int fnStart = sampling.IndexOf("float2 SampleRayDirectionBND(uint2 pixel, uint sampleIndex, uint dimension)", StringComparison.Ordinal);
            Assert.GreaterOrEqual(fnStart, 0);
            int fnEnd = sampling.IndexOf('}', fnStart);
            Assert.Greater(fnEnd, fnStart);
            string body = sampling.Substring(fnStart, fnEnd - fnStart + 1);
            StringAssert.Contains("return float2(GetBNDSequenceSample(pixel, sampleIndex, dimension), GetBNDSequenceSample(pixel, sampleIndex, dimension + 1u));", body);
            foreach (string banned in new[] { "if", "branch", "RR", "DLSS", "Denoise", "PCG" })
                StringAssert.DoesNotContain(banned, body);

            string[] shaders =
            {
                rt + "Shaders/RaytracingSampling.hlsl",
                rt + "Shaders/Reflections/RaytracingReflections.compute",
                rt + "Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute",
                rt + "Shaders/Shadows/RaytracingShadow.compute",
                rt + "Shaders/RaytracingAmbientOcclusion.raytrace",
                rt + "Shaders/SubSurface.hlsl",
                rt + "Shaders/RayTracingSubSurface.raytrace",
                rt + "Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl",
                "RenderPipeline/ShaderPass/ShaderPassRaytracingIndirect.hlsl"
            };
            string[] bannedSymbols =
            {
                "RRDirectionSample", "PackRRQualityGISample", "IndirectRayDirectionSample", "GetShadowDirectionSample",
                "ReflectionSample", "RR_QUALITY_GI_", "RR_SAMPLE_STREAM_",
                "_RRReflectionSampleFrame", "_RRIndirectSampleFrame", "_RRShadowSampleFrame",
                "_RRAmbientOcclusionSampleFrame", "_RRSubSurfaceSampleFrame", "_RRQualityGISampleFrame"
            };
            foreach (string shader in shaders)
            {
                string text = RuntimeFile(shader);
                if (shader.EndsWith("RayTracingSubSurface.raytrace", StringComparison.Ordinal))
                    StringAssert.Contains("ScatteringWalk(", text, shader);
                else
                    StringAssert.Contains("SampleRayDirectionBND(", text, shader);
                foreach (string symbol in bannedSymbols)
                    StringAssert.DoesNotContain(symbol, text, shader + ": " + symbol);
            }
        }
    }
}
#endif
