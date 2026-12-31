"""BN-B0 static contract guard checks (run before and alongside Unity compile gate)."""
import json
import re
import subprocess
import sys
from pathlib import Path

REPO = Path(r"E:\GitHub\Glx.Custom_HDRP")
PKG = Path("Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12")
RT = REPO / PKG / "Runtime"

SHADERS = [
    "RenderPipeline/Raytracing/Shaders/RaytracingSampling.hlsl",
    "RenderPipeline/Raytracing/Shaders/Reflections/RaytracingReflections.compute",
    "RenderPipeline/Raytracing/Shaders/IndirectRayTracing.compute",
    "RenderPipeline/Raytracing/Shaders/Shadows/RaytracingShadow.compute",
    "RenderPipeline/Raytracing/Shaders/RaytracingAmbientOcclusion.raytrace",
    "RenderPipeline/Raytracing/Shaders/SubSurface.hlps".replace("hlps", "hlsl"),
    "RenderPipeline/Raytracing/Shaders/RayTracingSubSurface.raytrace",
    "RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl",
    "RenderPipeline/ShaderPass/ShaderPassRaytracingIndirect.hlsl",
]
SHADERS[2] = "RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute"
SHADERS[5] = "RenderPipeline/Raytracing/Shaders/SubSurface.hlsl"
SHADERS[7] = "RenderPipeline/Raytracing/ShadersDummy".replace("ShadersDummy", "Shaders/IndirectDiffuse") + "/RayTracingIndirectDiffuse.hlsl"
SHADERS[7] = "RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl"

CS_FILES = [
    "RenderPipeline/Raytracing/HDRenderPipeline.RaytracingReflection.cs",
    "RenderPipeline/Raytracing/HDRenderPipeline.RaytracingIndirectDiffuse.cs",
    "RenderPipeline/Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs",
    "RenderPipeline/Raytracing/HDRenderPipeline.RaytracingSubsurfaceScattering.cs",
]
CS_FILES[2] = "RenderPipeline/Raytracing/HDRenderPipeline.RaytracingAmbientOcclusion.cs"
CS_FILES[3] = "RenderPipeline/Raytracing/HDRenderPipeline.RaytracingSubsurfaceScattering.cs"
CS_FILES += [
    "Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsDirectional.cs",
    "Lighting/Shadow/HDRenderPipeline.ScreenSpaceShadowsPunctual.cs",
    "RenderPipeline/RR/RRBranchProbe.cs",
]

BANNED_SHADER = [
    "RRDirectionSample", "PackRRQualityGISample", "IndirectRayDirectionSample",
    "GetShadowDirectionSample", "ReflectionSample",
    "_RRReflectionSampleFrame", "_RRIndirectSampleFrame", "_RRShadowSampleFrame",
    "_RRAmbientOcclusionSampleFrame", "_RRSubSurfaceSampleFrame", "_RRQualitySampleFrame".replace("QualitySampleFrame", "QualityGISampleFrame"),
]
BANNED_CS = [
    "s_RRReflectionSampleFrame", "s_RRIndirectSampleFrame", "s_RRQualityGISampleFrame",
    "s_RRAmbientOcclusionSampleFrame", "s_RRSubSurfaceSampleFrame", "s_RRShadowSampleFrame".replace("s_RRShadow", "s_RRShadow"),
    "s_RRShadowSampleFrame", "rrSampleFramePlaceholder",
]
BANNED_CS = [x for x in BANNED_CS if x != "rrSampleFramePlaceholder"]
BANNED_CS += ["rrSampleFrame", "rrShadowSampleFrame", "rtgiQualitySampleFrame", "rtgiQualityDimBase"]

CORE_WHITELIST = {f"{PKG.as_posix()}/Runtime/{p}" for p in SHADERS + CS_FILES}
CORE_WHITELIST |= {f"{PKG.as_posix()}/Tests/Runtime/RayTracingRR/WP-B/RRCallsiteTests.cs",
                   f"{PKG.as_posix()}/Tests/Runtime/RayTracingRR/WP-B/RRBranchTests.cs".replace("RRBranchTests.cs", "RRBranchTests.cs")}
CORE_WHITELIST.add(f"{PKG.as_posix()}/Tests/Runtime/RayTracingRR/WP-B/RRBranchTests.cs")
EXTRA_TEST_WHITELIST = {"Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Tests/PlayMode/WP-G/ProductionGuideCaptureTests.cs"}
CORE_WHITELIST |= EXTRA_TEST_WHITELIST


def git(*args):
    return subprocess.run(["git", *args], cwd=REPO, capture_output=True, check=True, text=True).stdout


def main():
    results = {}
    shader_hits = {}
    for rel in SHADERS:
        text = (RT / rel).read_text(encoding="utf-8-sig")
        hits = [s for s in BANNED_SHADER if s in text]
        if rel.endswith("RaytracingSampling.hlsl"):
            i = text.index("float2 " + "SampleRayDirectionBND")
            body = text[i:text.index("}", i) + 1]
            results["samplerBody"] = body
            results["samplerBodyPure"] = ("return float2(GetBNDSequenceSample(pixel, sampleIndex, dimension),"
                                          in body and "if" not in body and "branch" not in body)
            results["samplingNoRRSymbol"] = not bool(re.search(r"\b\w*RR\w*\b", text))
            head = git("show", f"HEAD:{PKG.as_posix()}/Runtime/{rel}").replace("\r\n", "\n")
            hi = head.index("float GetBNDSequenceSample")
            cur_i = text.index("float GetBNDSequenceSample")
            results["bndBodyUnchanged"] = (head[hi:head.index("}", hi) + 1] == text[cur_i:text.index("}", cur_i) + 1])
        if hits:
            shader_hits[rel] = hits
    results["shaderBannedHits"] = shader_hits

    cs_hits = {}
    for rel in CS_FILES:
        text = (RT / rel).read_text(encoding="utf-8-sig")
        hits = [s for s in BANNED_CS if s in text]
        if hits:
            cs_hits[rel] = hits
    results["csLegacyHits"] = cs_hits

    changed = [x for x in git("diff", "--name-only").splitlines() if x]
    results["changedFiles"] = changed
    results["outsideWhitelist"] = [f for f in changed if f not in CORE_WHITELIST]
    results["planOrDocsProtectedDiff"] = git("diff", "--name-only", "--", "Custom_HDRP/PLAN/02", "Custom_HDRP/PLAN/03", "Custom_HDRP/docs/chat", "Custom_HDRP/Documentation").splitlines()
    results["hdrManagerDiff"] = git("diff", "--name-only", "--", f"{PKG.as_posix()}/Runtime/RenderPipeline/Raytracing/HDRaytracingManager.cs").strip()
    results["extraTestFiles"] = sorted(EXTRA_TEST_WHITELIST)

    ok = (not shader_hits and not cs_hits and not results["outsideWhitelist"]
          and not results["planOrDocsProtectedDiff"] and not results["hdrManagerDiff"]
          and results.get("samplerBodyPure") and results.get("samplingNoBNHashTag") if False else None)
    ok = (not shader_hits and not cs_hits and not results["outsideWhitelist"]
          and not results["planOrDocsProtectedDiff"] and not results["hdrManagerDiff"]
          and bool(results.get("samplerBodyPure")) and bool(results.get("samplingNoRRSymbol")) and bool(results.get("bndBodyUnchanged")))
    results["staticGuardPass"] = ok

    out_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(r"E:/DLSSRR-Evidence/BN-B0-Static")
    out_dir.mkdir(parents=True, exist_ok=True)
    (out_dir / "StaticChecks.json").write_text(json.dumps(results, indent=2, ensure_ascii=False), encoding="utf-8")
    print(json.dumps(results, indent=2, ensure_ascii=False))
    sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()
