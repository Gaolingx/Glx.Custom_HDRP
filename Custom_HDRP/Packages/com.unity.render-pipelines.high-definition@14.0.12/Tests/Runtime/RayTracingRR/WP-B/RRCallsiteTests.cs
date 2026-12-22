#if UNITY_EDITOR
using System;
using System.IO;
using NUnit.Framework;

namespace UnityEngine.Rendering.HighDefinition.Tests.RayTracingRR.WPB
{
    // Structural checks only. GPU pass execution is verified separately at the integration gate.
    public class RRCallsiteTests
    {
        static string Source(string path)
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(HDCamera).Assembly);
            return File.ReadAllText(Path.Combine(package.resolvedPath, "Runtime", path + ".cs"));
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
        public void RawSignalsKeepCompositionAndQualityRTRKeepsClassicFilter()
        {
            const string rt = "RenderPipeline/Raytracing/HDRenderPipeline.Raytracing";
            Ordered(Source(rt + "AmbientOcclusion"), "= TraceAO(", "IsDLSSRREnabled() ? traceResult.signalBuffer", ": DenoiseAO(", "return ComposeAO(renderGraph, hdCamera, ao)");
            Ordered(Source(rt + "IndirectDiffuse"), "= hdCamera.IsDLSSRREnabled();", "fullResolution = rrActive ||", "= DirGenRTGI(",
                "lightingBuffer = DeferredLightingRT(", "if (rrActive)", "return lightingBuffer;", "= UpscaleRTGI(", "= DenoiseRTGI(",
                "= QualityRTGI(", "if (!hdCamera.IsDLSSRREnabled())", "= DenoiseRTGI(");
            Ordered(Source(rt + "Reflection"), "= hdCamera.IsDLSSRREnabled();", "fullResolution = rrActive ||", "= DirGenRTR(",
                "= AdjustWeightRTR(", "if (!rrActive && settings.denoise && !transparent)", "= DenoiseReflection(",
                "if (!fullResolution)", "= UpscaleRTR(", "TextureHandle RenderReflectionsQuality(", "if (settings.denoise && !transparent)", "= DenoiseReflection(");
            Ordered(Source(rt + "SubsurfaceScattering"), "= TraceRTSSS(", "if (!hdCamera.IsDLSSRREnabled())", "= DenoiseRTSSS(", "= CombineRTSSS(");
            foreach (var kind in new[] { "Directional", "Punctual" })
                Ordered(Source("Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadows" + kind), "filterTracedShadow &&", "&& !hdCamera.IsDLSSRREnabled()",
                    "= Denoise" + kind + "ScreenSpaceShadow(", "WriteScreenSpaceShadow(");
        }
    }
}
#endif
