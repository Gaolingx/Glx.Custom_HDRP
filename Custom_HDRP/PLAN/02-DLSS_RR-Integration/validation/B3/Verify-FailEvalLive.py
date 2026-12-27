#!/usr/bin/env python3
"""Audit the real slEvaluateFeature failure -> native fallback -> service latch probe."""
import argparse
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3FailEvalLive-20261227-1"
PRODUCTION_HOST_DLL = Path(r"E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/x86_64/GlxDLSSRREditorHost.dll")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--evidence", default=DEFAULT_EVIDENCE)
    parser.add_argument("--json")
    parser.add_argument("--txt")
    args = parser.parse_args()
    root = Path(args.evidence)
    checks, metrics = [], {}

    def check(name, condition, detail=""):
        checks.append({"name": name, "pass": bool(condition), "detail": detail})
        if not condition:
            raise AssertionError(f"{name}: {detail}")

    files = ["Control.xml", "B2Capture.xml", "RenderBudget.jsonl", "Editor.log", "SdkStop.xml", "FirstRR.xml",
             "Command.txt", "Env.txt", "Run-EditorHostControl.cs", "NativeProbe.diff", "ProbeBuild.txt",
             "FirstRR.png", "DlssdModules.xml", "Dxgi.csv", "Lifecycle.csv", "sl.log", "Evidence.sha256"]
    for name in files:
        check(f"exists:{name}", (root / name).is_file(), str(root / name))

    manifest = (root / "Evidence.sha256").read_text(encoding="utf-8").splitlines()
    manifest_ok = 0
    for line in manifest:
        if not line.strip():
            continue
        match = re.match(r"^([0-9a-f]{64})\s+\*?(.+)$", line.strip())
        check("manifest.format", match is not None, line)
        expected, name = match.group(1), match.group(2)
        actual = hashlib.sha256((root / name).read_bytes()).hexdigest()
        check(f"manifest:{name}", actual == expected, name)
        manifest_ok += 1
    check("manifest.count", manifest_ok == 16, f"{manifest_ok} entries")
    metrics["manifestEntries"] = manifest_ok

    control = ET.parse(root / "Control.xml").getroot()
    error_text = control.findtext("error") or ""
    check("control.incompleteOnlyUnload", control.get("result") == "Incomplete"
          and control.get("cameraRenders") == "41" and control.get("evaluate") == "2", str(control.attrib))
    check("control.onlyUnloadError", "B2 driver did not complete" not in error_text
          and "nvngx_dlssd.dll" in error_text and "SDK module unload" in error_text,
          error_text.splitlines()[0] if error_text else "")
    metrics["control"] = control.attrib

    capture = ET.parse(root / "B2Capture.xml").getroot()
    check("capture.failEval", capture.get("stage") == "fail-eval" and capture.get("result") == "CapturedNotMeasured"
          and capture.get("sdkCalls") == "2", str(capture.attrib))
    reg = capture.find("registration")
    check("registration.exact", reg is not None and reg.get("generation") == "1" and reg.get("ticket") == "1"
          and reg.get("target") == "131" and reg.get("completed") == "132",
          str(reg.attrib if reg is not None else None))

    inputs = capture.findall("rrInput")
    check("inputs.sequence", [(i.get("segment"), i.get("ordinal"), i.get("guards"), i.get("inputCalls")) for i in inputs]
          == [("registration", "0", "0", "0"), ("static", "0", "1", "1"), ("static", "1", "1", "1")],
          str([dict(i.attrib) for i in inputs]))

    samples = capture.findall("rrSample")
    check("samples.count", len(samples) == 2, str(len(samples)))
    first, failed = samples
    check("samples.firstSuccess", first.get("ordinal") == "0" and first.get("sdkImageVerified") == "true"
          and first.get("outcome") == "Success" and first.get("sdkResult") == "0" and first.get("failure") == "0"
          and first.get("submittedReset") == "true" and first.get("fallbackProven") == "false", str(first.attrib))
    check("samples.secondRealFailure", failed.get("ordinal") == "1" and failed.get("sdkImageVerified") == "false"
          and failed.get("outcome") == "SpatialFallback" and failed.get("sdkResult") == "26"
          and failed.get("failure") == "6" and failed.get("fallbackProven") == "true"
          and failed.get("submittedReset") == "false", str(failed.attrib))
    check("samples.exposure", all(s.get("actualExposure") == "0.208333328" for s in samples), str(samples))
    latch = capture.find("failEvalLatch")
    check("latch.nextFrameNoReplay", latch is not None and latch.get("guardCalls") == "0"
          and latch.get("evaluateCallsBefore") == "2" and latch.get("evaluateCallsAfter") == "2"
          and latch.get("activeMode") == "Off" and latch.get("availability") == "Faulted"
          and latch.get("outcome") == "SpatialFallback" and latch.get("failureCode") == "6"
          and latch.get("failureReason") == "Execution failure" and latch.get("latched") == "true",
          str(latch.attrib if latch is not None else None))
    lane = capture.find("laneComplete")
    check("lane.complete", lane is not None and lane.get("segment") == "static" and lane.get("lane") == "RR"
          and lane.get("evaluates") == "2", str(lane.attrib if lane is not None else None))
    release = capture.find("release")
    check("release.ackExact", release is not None and release.get("ticket") == "5" and release.get("lastWork") == "156"
          and release.get("target") == "167" and release.get("completed") == "168",
          str(release.attrib if release is not None else None))
    metrics["firstSuccess"] = dict(first.attrib)
    metrics["realFailure"] = dict(failed.attrib)
    metrics["latch"] = dict(latch.attrib) if latch is not None else None
    metrics["release"] = dict(release.attrib) if release is not None else None

    rows = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    events = Counter(row.get("event") for row in rows)
    sessions = {row.get("session") for row in rows}
    evals = [row for row in rows if row.get("event") == "evaluateCall"]
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.events", events["cameraFrame"] == 41 and events["evaluateCall"] == 2 and events["capture"] == 3,
          str(dict(events)))
    check("budget.evaluateSequence", [(e.get("sdkResult"), e["receipt"].get("outcome"), e["receipt"].get("reset"),
                                       e["receipt"].get("handoffAccepted"), e["receipt"].get("handoffEntries"),
                                       e["receipt"].get("target"), e["receipt"].get("boundary"),
                                       e["receipt"].get("completed")) for e in evals] ==
          [(0, "Success", True, True, 1, 145, 145, 151),
           (26, "SpatialFallback", False, True, 1, 156, 156, 162)],
          str([(e.get("sdkResult"), e["receipt"].get("outcome"), e["receipt"].get("target")) for e in evals]))
    check("budget.latchFrameClassic", [r.get("lane") for r in rows if r.get("event") == "cameraFrame"
                                       and r.get("unityFrame") == 41] == ["Classic"],
          str([r for r in rows if r.get("event") == "cameraFrame" and r.get("unityFrame") == 41]))
    metrics["session"] = next(iter(sessions))
    metrics["events"] = dict(events)

    exec_dir = root / "execution" / "39"
    names = ["BeforeNative", "Fallback", "NativeOutput", "BeforePost", "PostChainInput"]
    blobs = {n: (exec_dir / f"{n}.rgba16f").read_bytes() for n in names}
    hashes = {n: hashlib.sha256(b).hexdigest() for n, b in blobs.items()}
    check("fallback.size", all(len(b) == 640 * 360 * 8 for b in blobs.values()),
          str({n: len(b) for n, b in blobs.items()}))
    check("fallback.nativeEqualsFallback", hashes["NativeOutput"] == hashes["Fallback"], str(hashes))
    check("fallback.fallbackToUber", hashes["Fallback"] == hashes["NativeOutput"]
          and hashes["NativeOutput"] == hashes["BeforePost"] == hashes["PostChainInput"], str(hashes))
    check("fallback.beforeNativeZero", not any(blobs["BeforeNative"]), "BeforeNative all zero")
    samples_f = [blobs["Fallback"][i:i + 8] for i in range(0, len(blobs["Fallback"]), 4096)]
    check("fallback.varying", len(set(samples_f)) > 1 and any(blobs["Fallback"]), f"{len(set(samples_f))} distinct samples")
    metrics["fallbackSha256"] = hashes

    first_xml = ET.parse(root / "FirstRR.xml").getroot()
    check("firstRr.session", first_xml.get("session") == metrics["session"] and first_xml.get("admission") == "38"
          and first_xml.get("unityFrame") == "39" and first_xml.get("ticket") == "3"
          and first_xml.get("boundary") == "145" and first_xml.get("completed") == "151"
          and first_xml.get("sdkResult") == "0" and first_xml.get("reset") == "true", str(first_xml.attrib))
    stop = ET.parse(root / "SdkStop.xml").getroot()
    check("shutdown.sdkAndPresent", stop.get("shutdownResult") == "0" and stop.get("presentRestoreResult") == "0"
          and stop.get("target") == "173" and stop.get("completed") == "174", str(stop.attrib))
    check("shutdown.knownUnload", stop.get("unloadResult") == "1" and "nvngx_dlssd.dll" in (stop.get("unloadError") or ""),
          str(stop.attrib))

    log = (root / "Editor.log").read_text(encoding="utf-8", errors="replace")
    windows = re.findall(r"observedTotal=(\d+) observedCorruption=(\d+) observedError=(\d+) observed708=(\d+)", log)
    check("log.windowsZero", len(windows) >= 3 and all(all(v == "0" for v in w[1:]) for w in windows),
          f"{len(windows)} windows")
    check("log.noD3d12Error", "Error 527" not in log and "RR resource descriptors not validated." not in log,
          "no validation error/descriptor rejection")
    check("log.resetSequence", "sdkReset=1" in log and "sdkReset=0" in log, "allocation resets observed")
    metrics["infoQueueWindows"] = len(windows)

    probe_build = (root / "ProbeBuild.txt").read_text(encoding="utf-8")
    restored = re.search(r"restoredProductionHostDllSha256=([0-9a-f]{64})", probe_build).group(1)
    check("production.hostRestored", PRODUCTION_HOST_DLL.is_file()
          and hashlib.sha256(PRODUCTION_HOST_DLL.read_bytes()).hexdigest() == restored,
          str(PRODUCTION_HOST_DLL))
    probe_dll = root.joinpath("..", "Build", "EditorReleaseInfoQueueProbe-20261226-024403", "Release", "GlxDLSSRREditorHost.dll")
    probe_hash = re.search(r"probeHostDllSha256=([0-9a-f]{64})", probe_build).group(1)
    if probe_dll.is_file():
        check("probe.hostHash", hashlib.sha256(probe_dll.read_bytes()).hexdigest() == probe_hash, str(probe_dll))
        metrics["probeDllVerified"] = True
    else:
        metrics["probeDllVerified"] = False

    result = {
        "verdict": "REAL_EVALUATE_FALLBACK_LATCH_LIVE_PASS",
        "scope": "Controlled real slEvaluateFeature failure (sdkResult=26) on second active RR evaluate: same-frame full-image fallback copied to output and Uber, service latch Off/Faulted/SpatialFallback, next frame guardCalls=0 with zero replay; supplementary slice, production hosts still throw on failed receipt",
        "evidence": str(root),
        "checks": checks,
        "metrics": metrics,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"evidence: {root}",
        f"checks: {sum(1 for c in checks if c['pass'])}/{len(checks)} passed",
        f"session: {metrics['session']}",
        f"events: {metrics['events']}",
        f"firstSuccess: {metrics['firstSuccess']}",
        f"realFailure: {metrics['realFailure']}",
        f"latch: {metrics['latch']}",
        f"release: {metrics['release']}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
