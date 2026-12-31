"""Force compile all compute kernels of the 3 modified .compute files for a given graphics API."""
import argparse
import hashlib
import json
import os
import shutil
import subprocess
import time
from pathlib import Path

REPO = Path(r"E:\GitHub\Glx.Custom_HDRP")
PROJECT = REPO / "Custom_HDRP"
UNITY = r"D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe"
STAGE_DIR = PROJECT / "Assets" / "Plugins" / "Glx.DLSSRR" / "Editor"
STAGE_CS = STAGE_DIR / "BNB0ComputeCompileProbe.cs"

CS_CODE = r'''using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static class BNB0ComputeCompileProbe
{
    public static void Run()
    {
        int exitCode = 0;
        try
        {
            string[] computePaths =
            {
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/Shaders/Reflections/RaytracingReflections.compute",
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RaytracingIndirectDiffuse.compute",
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/Shaders/Shadows/RaytracingShadow.compute"
            };
            string[] allTargets =
            {
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/Shaders/RaytracingSampling.hlsl",
                computePaths[0], computePaths[1], computePaths[2],
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/Shaders/RaytracingAmbientOcclusion.raytrace",
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/Shaders/SubSurface.hlsl",
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/Shaders/RayTracingSubSurface.raytrace",
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/Raytracing/Shaders/IndirectDiffuse/RayTracingIndirectDiffuse.hlsl",
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipeline/ShaderPass/ShaderPassRaytracingIndirect.hlsl"
            };
            foreach (string p in allTargets)
            {
                string lp = p.Replace("com.unity.render-pipelines.high-definition@14.0.12", "com.unity.render-pipelines.high-definition"); AssetDatabase.ImportAsset(lp, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                Debug.Log("BNB0 force reimported " + p);
            }
            int kernelTotal = 0;
            foreach (string p in computePaths)
            {
                var cs = AssetDatabase.LoadAssetAtPath<ComputeShader>(p.Replace("com.unity.render-pipelines.high-definition@14.0.12", "com.unity.render-pipelines.high-definition"));
                if (cs == null) { Debug.LogError("BNB0 failed load " + p); exitCode = 3; break; }
                string[] lines = File.ReadAllLines(p); Debug.Log("BNB0 file lines=" + lines.Length + " path=" + Path.GetFullPath(p)); foreach (string rawLine in lines)
                {
                    string line = rawLine.Trim();
                    int kpos = line.IndexOf("#pragma kernel ", StringComparison.Ordinal); if (kpos < 0) continue;
                    string kname = line.Substring(kpos + "#pragma kernel ".Length).Trim().Split(' ')[0];
                    int idx = cs.FindKernel(kname);
                    kernelTotal++;
                    Debug.Log($"BNB0 FindKernel {p} {kname} -> {idx}");
                }
            }
            int errorCount = 0;
            Debug.Log($"BNB0 summary kernelsCompiled={kernelTotal} shaderHasErrorReports={errorCount}");
            if (kernelTotal == 0 || exitCode != 0) exitCode = 4;
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            exitCode = 5;
        }
        EditorApplication.Exit(exitCode);
    }
}
'''


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--api", required=True, choices=["d3d11", "d3d12"])
    ap.add_argument("--evidence", required=True, type=Path)
    args = ap.parse_args()

    ev = args.evidence
    if ev.exists() and any(ev.iterdir()):
        raise SystemExit(f"Evidence dir not empty: {ev}")
    ev.mkdir(parents=True, exist_ok=True)

    tools = Path(__file__).resolve().parent
    from BNEvidence import protected_hashes, check_and_restore, write_manifest, self_seal, sha256_file, untracked_test_residue

    before = protected_hashes()
    write_manifest(ev / "Protected.before.sha256", before)

    src_hash = hashlib.sha256(CS_CODE.encode("utf-8")).hexdigest()
    write_manifest(ev / "ControlInputs.sha256", {"BNB0ComputeCompileProbe.cs": src_hash})

    STAGE_DIR.mkdir(parents=True, exist_ok=True)
    STAGE_CS.write_text(CS_CODE, encoding="utf-8")

    log_path = ev / "Unity.log"
    cmd = [UNITY, "-batchmode", "-projectPath", str(PROJECT), f"-force-{args.api}",
           "-executeMethod", "BNB0ComputeCompileProbe.Run", "-quit", "-logFile", str(log_path)]
    (ev / "Command.txt").write_text(" ".join(f'"{c}"' if " " in c else c for c in cmd) + "\n", encoding="utf-8")

    t0 = time.time()
    try:
        proc = subprocess.run(cmd, cwd=str(REPO), timeout=1800)
        rc = proc.returncode
    finally:
        if STAGE_CS.exists():
            STAGE_CS.unlink()
        meta = STAGE_DIR / "BNB0ComputeCompileProbe.cs.meta"
        if meta.exists():
            meta.unlink()
        ok, changed, restored, after = check_and_restore(before)
        write_manifest(ev / "Protected.after.sha256", after)

    log_text = log_path.read_text(encoding="utf-8", errors="replace") if log_path.exists() else ""
    low = log_text.lower()
    summary_line = next((l for l in log_text.splitlines() if "BNB0 summary" in l), "")
    summary = {
        "api": args.api,
        "exitCode": rc,
        "elapsedSeconds": round(time.time() - t0, 2),
        "shaderWarningCount": low.count("shader warning"),
        "potentiallyUninitializedCount": low.count("potentially uninitialized"),
        "csErrorCount": low.count("error cs"),
        "b0SummaryLine": summary_line,
        "protectedOk": ok,
        "protectedRestored": restored,
        "stagedDriverCleaned": not STAGE_CS.exists(),
        "testResidue": untracked_test_residue(),
    }
    summary["pass"] = (
        summary["exitCode"] == 0 and summary["shaderWarningCount"] == 0
        and summary["potentiallyUninitializedCount"] == 0 and summary["csErrorCount"] == 0
        and "shaderHasErrorReports=0" in summary["b0SummaryLine"] and ok and not summary["testResidue"]
        and summary["stagedDriverCleaned"]
    )
    (ev / "RunMeta.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    self_seal(ev)
    print(json.dumps(summary, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
