#!/usr/bin/env python3
"""Offline audit for the B3 RR/SR mutual-exclusion gating probe."""
import argparse
import hashlib
import json
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3SrMutual-20261227-2"
RR_PHASES = ("rr-registration", "rr-warmup", "rr-static", "rr-srreturn")
SR_PHASES = ("sr-1", "sr-2", "sr-after-return")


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

    required = [
        "SrMutual.xml", "Control.xml", "SdkStop.xml", "FirstRR.xml", "FirstRR.png",
        "RenderBudget.jsonl", "Editor.log", "Command.txt", "Env.txt", "DlssdModules.xml",
        "Dxgi.csv", "Lifecycle.csv", "sl.log", "Protected.before.sha256", "Protected.after.sha256",
        "Run-EditorHostControl.cs", "Measure-CVal01.py", "Evidence.sha256",
    ]
    for name in required:
        check(f"exists:{name}", (root / name).is_file(), str(root / name))

    manifest = (root / "Evidence.sha256").read_text(encoding="utf-8").splitlines()
    manifest_bad = []
    for line in manifest:
        if not line.strip():
            continue
        digest, rel = line.split("  ", 1)
        path = root / rel
        if not path.is_file() or hashlib.sha256(path.read_bytes()).hexdigest() != digest:
            manifest_bad.append(rel)
    check("manifest.all", not manifest_bad and len(manifest) >= 35,
          f"entries={len(manifest)} bad={manifest_bad[:3]}")
    check("protected.unchanged",
          (root / "Protected.before.sha256").read_bytes() == (root / "Protected.after.sha256").read_bytes(),
          "Protected.before == Protected.after")

    receipt = ET.parse(root / "SrMutual.xml").getroot()
    check("receipt.root", receipt.tag == "b2-capture" and receipt.get("stage") == "srmutual" and
          receipt.get("result") == "CapturedNotMeasured" and receipt.get("sdkCalls") == "3",
          str(receipt.attrib))

    config = receipt.find("srConfig")
    cfg = config.attrib if config is not None else {}
    check("srConfig.flags",
          cfg.get("allowDynamicResolution") == "true" and cfg.get("allowDeepLearningSuperSampling") == "true" and
          cfg.get("enableDLSS") == "true" and cfg.get("drsEnabled") == "true" and
          cfg.get("injectionPoint") == "BeforePost" and cfg.get("forcedPercentage") == "50" and
          cfg.get("dynResType") == "Software" and cfg.get("outputWidth") == "640" and cfg.get("outputHeight") == "360",
          str(cfg))
    check("srConfig.forcedCapability",
          cfg.get("dlssDetectedBefore") == "false" and cfg.get("dlssDetectedForced") == "true" and
          cfg.get("capabilityProbe") == "forced_for_gating_probe",
          "project DLSSDetected was false; harness forced capability only to exercise the SR/RR injection gates")

    states = receipt.findall("srMutualState")
    phases = Counter(s.get("phase") for s in states)
    check("states.counts",
          phases == Counter({"rr-registration": 1, "rr-warmup": 2, "rr-static": 2,
                             "sr-1": 1, "sr-2": 1, "rr-srreturn": 1, "sr-after-return": 1}),
          str(dict(phases)))
    rr_states = [s for s in states if s.get("phase") in RR_PHASES]
    sr_states = [s for s in states if s.get("phase") in SR_PHASES]
    check("rrStates.mutual",
          all(s.get("requestedMode") == "RayReconstruction" and s.get("rrRequestedCandidate") == "true" and
              s.get("isDlssEnabled") == "false" and s.get("dlssPassEnabled") == "false" for s in rr_states),
          str([(s.get("phase"), s.get("rrRequestedCandidate"), s.get("isDlssEnabled"), s.get("dlssPassEnabled")) for s in rr_states]))
    check("rrStates.srCapabilityVisible",
          all(s.get("cameraCanRenderDLSS") == "true" for s in rr_states[-2:]),
          "post-SR RR frames keep cameraCanRenderDLSS=true while IsDLSSEnabled and m_DLSSPassEnabled remain false")
    check("srStates.gateEnabled",
          all(s.get("requestedMode") == "Off" and s.get("rrRequestedCandidate") == "false" and
              s.get("cameraCanRenderDLSS") == "true" and s.get("isDlssEnabled") == "true" and
              s.get("isDlssRrEnabled") == "false" and s.get("dlssPassEnabled") == "true" and
              s.get("dlssPassDevicePresent") == "false" for s in sr_states),
          str([(s.get("phase"), s.get("cameraCanRenderDLSS"), s.get("isDlssEnabled"), s.get("dlssPassEnabled"), s.get("dlssPassDevicePresent")) for s in sr_states]))
    check("srStates.noRrEvaluate",
          [s.get("evaluateCalls") for s in states if s.get("phase") == "sr-1"] == ["2"] and
          [s.get("evaluateCalls") for s in states if s.get("phase") == "sr-2"] == ["2"] and
          [s.get("evaluateCalls") for s in states if s.get("phase") == "sr-after-return"] == ["3"],
          str([(s.get("phase"), s.get("evaluateCalls")) for s in sr_states]))

    rr_samples = receipt.findall("rrSample")
    check("rrSample.count", len(rr_samples) == 3, str(len(rr_samples)))
    check("rrSample.verified",
          all(s.get("sdkImageVerified") == "true" and s.get("actualExposure") == "0.208333328" for s in rr_samples),
          str([s.attrib for s in rr_samples]))
    check("rrSample.resetPattern",
          [(s.get("segment"), s.get("ordinal"), s.get("submittedReset")) for s in rr_samples] ==
          [("static", "0", "true"), ("static", "1", "false"), ("srreturn", "0", "true")],
          str([(s.get("segment"), s.get("ordinal"), s.get("submittedReset")) for s in rr_samples]))
    registration = receipt.find("registration")
    check("registration", registration is not None and registration.get("generation") == "1" and
          int(registration.get("completed")) >= int(registration.get("target")),
          str(registration.attrib if registration is not None else None))
    release = receipt.find("release")
    check("release.exactAck", release is not None and int(release.get("target")) > int(release.get("lastWork")) and
          int(release.get("completed")) >= int(release.get("target")),
          str(release.attrib if release is not None else None))

    budget = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    sessions = {row.get("session") for row in budget if row.get("session")}
    events = Counter(row.get("event") for row in budget)
    evaluations = [row for row in budget if row.get("event") == "evaluateCall"]
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.counts", events.get("cameraFrame") == 45 and events.get("evaluateCall") == 3 and events.get("capture") == 3,
          str(events))
    check("budget.success",
          len(evaluations) == 3 and all(row.get("sdkResult") == 0 and row.get("receipt", {}).get("outcome") == "Success" for row in evaluations),
          str([(row.get("sdkResult"), row.get("receipt", {}).get("outcome")) for row in evaluations]))
    last_receipt = evaluations[-1]["receipt"]
    check("release.coversLastWork", release is not None and int(release.get("lastWork")) == int(last_receipt["target"]),
          f"release={release.attrib if release is not None else None} lastTarget={last_receipt['target']}")
    metrics.update({"session": next(iter(sessions)), "cameraFrames": events.get("cameraFrame"),
                    "evaluateCalls": events.get("evaluateCall"), "release": release.attrib if release is not None else None})

    log_text = (root / "Editor.log").read_text(encoding="utf-8", errors="replace")
    info_queue = [line for line in log_text.splitlines() if "GlxRR allocation InfoQueue" in line or "GlxRR retirement InfoQueue" in line]
    check("d3d12.infoQueueWindows", len(info_queue) >= 4, str(len(info_queue)))
    check("d3d12.infoQueueZero", all("observedCorruption=0 observedError=0 observed708=0" in line for line in info_queue),
          "all windows observedError/Corruption/708 == 0")
    forbidden = [line for line in log_text.splitlines() if any(token in line for token in
                 ("Error 527", "severity=Error", "D3D12 Error", "observedError=1", "observedCorruption=1", "observed708=1"))]
    check("d3d12.noErrors", not forbidden, forbidden[:2])
    metrics["infoQueueWindows"] = len(info_queue)

    stop = ET.parse(root / "SdkStop.xml").getroot()
    check("sdkStop.shutdown", stop.get("shutdownResult") == "0" and stop.get("presentRestoreResult") == "0", str(stop.attrib))
    check("sdkStop.knownUnloadResidency",
          stop.get("unloadResult") == "1" and "nvngx_dlssd.dll" in (stop.get("unloadError") or ""),
          str(stop.attrib))
    control = ET.parse(root / "Control.xml").getroot()
    error_text = control.findtext("error") or ""
    check("control.onlyKnownUnloadError",
          control.get("result") == "Incomplete" and control.get("evaluate") == "3" and
          "nvngx_dlssd.dll" in error_text and "Exception" in error_text,
          error_text.splitlines()[0] if error_text else "")
    first = ET.parse(root / "FirstRR.xml").getroot()
    check("firstRr.sdk", first.get("sdkResult") == "0" and first.get("admission") == "37" and first.get("reset") == "true",
          str(first.attrib))

    metrics.update({
        "sdkStop": stop.attrib, "srConfig": cfg, "phases": dict(phases),
        "actualSrDeviceAvailable": False,
        "limitation": "Project manifest lacks the NVIDIA Unity module; DLSSPass SR device is absent. Capability was forced in the validation harness to exercise RR/SR injection gates only; no actual SR frame rendered in this session.",
    })
    result = {
        "evidence": str(root),
        "verdict": "PASS" if all(c["pass"] for c in checks) else "FAIL",
        "scope": "Active RR/SR injection gating roundtrip (RR -> SR-gate -> RR -> SR-gate) with forced platform capability; actual SR pass device unavailable in current project; partial evidence for Hard Gate 6 only",
        "checks": checks, "metrics": metrics,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"evidence: {root}",
        f"checks: {sum(1 for c in checks if c['pass'])}/{len(checks)} passed",
        f"session: {metrics['session']}",
        f"frames/evaluates: {metrics['cameraFrames']}/{metrics['evaluateCalls']}",
        f"srConfig: {json.dumps(metrics['srConfig'], ensure_ascii=False)}",
        f"phases: {json.dumps(metrics['phases'], ensure_ascii=False)}",
        f"release: {metrics['release']}",
        f"sdk stop: {metrics['sdkStop']}",
        f"scope: {result['scope']}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
