"""Run one Unity batch invocation with protected-asset backup/restore and fresh-XML verification."""
import argparse
import datetime as dt
import json
import os
import subprocess
import time
import xml.etree.ElementTree as ET
from pathlib import Path

from BNEvidence import (REPO_ROOT, PROTECTED, EXTRA_HASH, MASTER_BACKUP, sha256_file,
                        check_and_restore, protected_hashes, self_seal, untracked_test_residue,
                        write_manifest)

UNITY = r"D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe"
PROJECT = str(REPO_ROOT / "Custom_HDRP")
DEFAULT_ASM = "Unity.RenderPipelines.HighDefinition.Runtime.Tests"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--evidence", required=True, type=Path, help="External evidence dir (must not pre-exist with files)")
    ap.add_argument("--filter", default="", help="Exact test FullNames separated by ';' (empty for compile-only)")
    ap.add_argument("--asm", default=DEFAULT_ASM)
    ap.add_argument("--dump", default="", help="Value for GLX_RR_TEST_DUMP_DIR")
    ap.add_argument("--env", action="append", default=[], help="KEY=VALUE extra environment")
    ap.add_argument("--compile-only", action="store_true")
    ap.add_argument("--api", default="d3d12", choices=["d3d12", "d3d11"])
    ap.add_argument("--timeout", type=int, default=3600)
    ap.add_argument("--no-seal", action="store_true")
    args = ap.parse_args()

    ev = args.evidence
    if ev.exists() and any(ev.iterdir()):
        raise SystemExit(f"Evidence dir not empty: {ev}")
    ev.mkdir(parents=True, exist_ok=True)
    dump_dir = Path(args.dump) if args.dump else ev / "dump"
    if args.dump or args.filter:
        if dump_dir.exists() and any(dump_dir.iterdir()):
            raise SystemExit(f"Dump dir not empty: {dump_dir}")
        dump_dir.mkdir(parents=True, exist_ok=True)

    before = protected_hashes()
    write_manifest(ev / "Protected.before.sha256", before)
    proj_before = sha256_file(REPO_ROOT / EXTRA_HASH)
    control = {p: sha256_file(REPO_ROOT / p) for p in [
        r"Custom_HDRP/Packages/com.unity.render-pipelines.high-definition@14.0.12/Tests/Runtime/RayTracingRR/WP-B/RRBranchTests.cs",
        r"Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity",
        r"Custom_HDRP/Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset",
    ]}
    write_manifest(ev / "ControlInputs.sha256", control)

    xml_path = ev / "Results.xml"
    log_path = ev / "Unity.log"
    cmd = [UNITY, "-batchmode", "-projectPath", PROJECT, f"-force-{args.api}", "-logFile", str(log_path)]
    if args.compile_only:
        cmd += ["-quit"]
    else:
        cmd += ["-runTests", "-testPlatform", "PlayMode"]
        if args.asm:
            cmd += ["-assemblyNames", args.asm]
        if args.filter:
            cmd += ["-testFilter", args.filter]
        cmd += ["-testResults", str(xml_path)]

    env = os.environ.copy()
    env["GLX_RR_TEST_DUMP_DIR"] = str(dump_dir)
    for kv in args.env:
        k, v = kv.split("=", 1)
        env[k] = v

    meta = {
        "command": cmd,
        "unity": UNITY,
        "unityVersion": "2022.3.62f1",
        "graphicsApi": "Direct3D12 (-force-d3d12)",
        "filter": args.filter,
        "compileOnly": args.compile_only,
        "dumpDir": str(dump_dir),
        "envOverrides": dict(kv.split("=", 1) for kv in args.env),
        "invokedLocalIso": dt.datetime.now().astimezone().isoformat(),
    }
    (ev / "Command.txt").write_text(
        " ".join(f'"{c}"' if " " in c else c for c in cmd) + "\n" +
        "\n".join(f"ENV {k}={v}" for k, v in meta["envOverrides"].items()) +
        f"\nENV GLX_RR_TEST_DUMP_DIR={dump_dir}\n", encoding="utf-8")

    t0 = time.time()
    proc = subprocess.run(cmd, cwd=str(REPO_ROOT), env=env, timeout=args.timeout)
    elapsed = time.time() - t0

    ok_prot, changed, restored, after = check_and_restore(before)
    write_manifest(ev / "Protected.after.sha256", after)
    residue = untracked_test_residue()
    meta["exitCode"] = proc.returncode
    meta["elapsedSeconds"] = round(elapsed, 2)
    meta["protectedUnchangedOrRestored"] = ok_prot
    meta["protectedRawChanged"] = changed
    meta["protectedRestored"] = restored
    meta["projectSettingsAssetShaBefore"] = proj_before
    meta["projectSettingsAssetShaAfter"] = sha256_file(REPO_ROOT / EXTRA_HASH)
    meta["testResidueAssets"] = residue

    summary = {"run": str(ev), "exitCode": proc.returncode, "elapsedSeconds": round(elapsed, 1),
               "protectedOk": ok_prot, "protectedRestored": restored, "residue": residue}

    if not args.compile_only:
        if not xml_path.exists():
            meta["xmlError"] = "Results.xml missing"
            summary["xml"] = "MISSING"
        else:
            root = ET.parse(xml_path).getroot()
            total = int(root.get("total", root.get("testcasecount", "0")))
            passed = int(root.get("passed", "0"))
            failed = int(root.get("failed", "0"))
            skipped = int(root.get("skipped", "0"))
            start_time = root.get("start-time", "")
            cases = root.findall(".//test-case")
            non_passed = [(c.get("fullname"), c.get("result")) for c in cases if c.get("result") != "Passed"]
            mtime = xml_path.stat().st_mtime
            meta["xml"] = {"total": total, "testcasecount": int(root.get("testcasecount", "0")),
                           "passed": passed, "failed": failed, "skipped": skipped,
                           "startTime": start_time, "mtime": dt.datetime.fromtimestamp(mtime).isoformat(),
                           "mtimeFresh": mtime >= t0 - 2, "caseCount": len(cases), "nonPassed": non_passed}
            summary["xml"] = meta["xml"]

    (ev / "RunMeta.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")
    if not args.no_seal:
        self_seal(ev)
        summary["sealed"] = True
    print(json.dumps(summary, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
