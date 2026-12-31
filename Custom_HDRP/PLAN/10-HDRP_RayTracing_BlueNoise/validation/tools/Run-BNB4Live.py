"""Run B4 live RR in graphical (non-batchmode) Unity Editor with staged driver and asset protection."""
import argparse
import datetime as dt
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

from BNEvidence import (REPO_ROOT, sha256_file, check_and_restore, protected_hashes,
                        self_seal, untracked_test_residue, write_manifest)

UNITY = r"D:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe"
PROJECT = str(REPO_ROOT / "Custom_HDRP")
TOOLS = Path(__file__).resolve().parent
STAGE_DIR = REPO_ROOT / "Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Editor"
DRIVER_SRC = TOOLS / "BNB4LiveDriver.cs"
DRIVER_DST = STAGE_DIR / "BNB4LiveDriver.cs"
DRIVER_META = STAGE_DIR / "BNB4LiveDriver.cs.meta"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--evidence", required=True, type=Path)
    ap.add_argument("--timeout", type=int, default=2400)
    args = ap.parse_args()

    ev = args.evidence
    if ev.exists() and any(ev.iterdir()):
        raise SystemExit(f"Evidence dir not empty: {ev}")
    ev.mkdir(parents=True, exist_ok=True)
    out_dir = ev / "out"
    out_dir.mkdir()

    before = protected_hashes()
    write_manifest(ev / "Protected.before.sha256", before)
    driver_hash = sha256_file(DRIVER_SRC)
    control = {
        "BNB4LiveDriver.cs": driver_hash,
        r"Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity": sha256_file(REPO_ROOT / r"Custom_HDRP/Assets/Art/ClassicSponza/Scenes/Sponza_2.unity"),
    }
    write_manifest(ev / "ControlInputs.sha256", control)

    shutil.copyfile(DRIVER_SRC, DRIVER_DST)
    env = os.environ.copy()
    env["GLX_BN_B4_OUT"] = str(out_dir)
    log_path = ev / "Unity.log"
    cmd = [UNITY, "-force-d3d12", "-projectPath", PROJECT,
           "-executeMethod", "BNB4LiveDriver.Start", "-accept-apiupdate", "-logFile", str(log_path)]
    (ev / "Command.txt").write_text(" ".join(f'"{c}"' if " " in c else c for c in cmd) + f"\nENV GLX_BN_B4_OUT={out_dir}\n", encoding="utf-8")

    t0 = time.time()
    exit_code = -999
    timed_out = False
    try:
        proc = subprocess.Popen(cmd, cwd=str(REPO_ROOT), env=env)
        try:
            exit_code = proc.wait(timeout=args.timeout)
        except subprocess.TimeoutExpired:
            timed_out = True
            proc.kill()
            exit_code = proc.wait(timeout=60)
    finally:
        if DRIVER_DST.exists():
            DRIVER_DST.unlink()
        if DRIVER_META.exists():
            DRIVER_META.unlink()
        # Also clean any stray Unity crash leftovers from staging only (none expected).
        ok_prot, changed, restored, after = check_and_restore(before)
        write_manifest(ev / "Protected.after.sha256", after)

    summary_path = out_dir / "b4-summary.txt"
    meta = {
        "mode": "graphical Editor (non-batchmode) with -executeMethod BNB4LiveDriver.Start",
        "command": cmd,
        "exitCode": exit_code,
        "timedOut": timed_out,
        "elapsedSeconds": round(time.time() - t0, 2),
        "driverSha256": driver_hash,
        "protectedOk": ok_prot,
        "protectedRestored": restored,
        "protectedRawChanged": changed,
        "b4SummaryExists": summary_path.exists(),
        "summaryText": summary_path.read_text(encoding="utf-8") if summary_path.exists() else None,
        "stagedDriverCleaned": not DRIVER_DST.exists() and not DRIVER_META.exists(),
    }
    (ev / "RunMeta.json").write_text(__import__("json").dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")
    self_seal(ev)
    print("exitCode=", exit_code, "protectedOk=", ok_prot, "summaryExists=", summary_path.exists())
    if summary_path.exists():
        sys.stdout.buffer.write((summary_path.read_text(encoding="utf-8-sig")).encode("utf-8", errors="replace"))
        sys.stdout.buffer.write(bytes([10]))


if __name__ == "__main__":
    main()
