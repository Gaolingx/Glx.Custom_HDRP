#!/usr/bin/env python3
"""Audit the failed active-RR resize attempt (640x360 live RR sample then target 768x432 rejected)."""
import argparse
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3ResizeLive-20261227-1"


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

    files = ["Control.xml", "B2Capture.xml", "RenderBudget.jsonl", "Editor.log", "Command.txt", "Env.txt",
             "Run-EditorHostControl.cs", "Evidence.sha256"]
    for name in files:
        check(f"exists:{name}", (root / name).is_file(), str(root / name))

    manifest = (root / "Evidence.sha256").read_text(encoding="utf-8").splitlines()
    manifest_ok = 0
    for line in manifest:
        if not line.strip():
            continue
        expected, name = line.split("  ", 1)
        actual = hashlib.sha256((root / name).read_bytes()).hexdigest()
        check(f"manifest:{name}", actual == expected, name)
        manifest_ok += 1
    metrics["manifestEntries"] = manifest_ok

    control = ET.parse(root / "Control.xml").getroot()
    error_text = control.findtext("error") or ""
    check("control.incomplete", control.get("result") == "Incomplete", str(control.attrib))
    check("control.rendersAndEvaluate", control.get("cameraRenders") == "51" and control.get("evaluate") == "1",
          str(control.attrib))
    check("control.threeLaneError", "B2 driver did not complete the required three-lane sequence." in error_text,
          error_text.splitlines()[0] if error_text else "")
    check("control.knownUnload", "nvngx_dlssd.dll" in error_text, "known unloadResult=1 deferred")
    metrics["control"] = control.attrib

    capture = ET.parse(root / "B2Capture.xml").getroot()
    check("capture.rejected", capture.get("stage") == "smoke" and capture.get("result") == "EvidenceRejected",
          str(capture.attrib))
    resize = capture.find("liveResize")
    check("resize.bounds", resize is not None and resize.get("fromWidth") == "640" and resize.get("fromHeight") == "360"
          and resize.get("toWidth") == "768" and resize.get("toHeight") == "432", str(resize.attrib if resize is not None else None))
    samples = [s for s in capture.findall("rrSample") if s.get("segment") == "static"]
    check("rr.sampleCount", len(samples) == 2 and samples[0].get("ordinal") == "0"
          and samples[0].get("sdkImageVerified") == "true" and samples[0].get("submittedReset") == "true"
          and samples[1].get("ordinal") == "1" and samples[1].get("sdkImageVerified") == "false"
          and samples[1].get("submittedReset") == "false", str([s.attrib for s in samples]))
    inputs = [i for i in capture.findall("rrInput") if i.get("segment") == "static"]
    registration_input = [i for i in capture.findall("rrInput") if i.get("segment") == "registration"]
    check("rr.registrationInputZeroCalls", len(registration_input) == 1
          and registration_input[0].get("guards") == "0" and registration_input[0].get("inputCalls") == "0",
          str(registration_input[0].attrib if registration_input else None))
    check("rr.inputBeforeResize", len(inputs) == 2 and inputs[0].get("ordinal") == "0" and inputs[0].get("guards") == "1"
          and inputs[0].get("inputCalls") == "1", str(inputs[0].attrib if inputs else None))
    check("rr.inputAfterResizeAbsent", inputs[1].get("ordinal") == "1" and inputs[1].get("guards") == "0"
          and inputs[1].get("inputCalls") == "0", str(inputs[1].attrib))
    lane_rr = next((e for e in capture.findall("laneComplete") if e.get("lane") == "RR"), None)
    check("rr.laneComplete", lane_rr is not None and lane_rr.get("evaluates") == "1", str(lane_rr.attrib if lane_rr is not None else None))
    release = capture.find("release")
    check("release.ackExact", release is not None and release.get("lastWork") == "182" and release.get("target") == "195"
          and release.get("completed") == "196", str(release.attrib if release is not None else None))
    metrics["resize"] = dict(resize.attrib) if resize is not None else None
    metrics["rrSamples"] = [dict(s.attrib) for s in samples]
    metrics["rrInputs"] = [dict(i.attrib) for i in inputs]
    metrics["registrationInput"] = dict(registration_input[0].attrib) if registration_input else None
    metrics["release"] = dict(release.attrib) if release is not None else None

    rows = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    events = Counter(row.get("event") for row in rows)
    evaluations = [row for row in rows if row.get("event") == "evaluateCall"]
    sessions = {row.get("session") for row in rows}
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.framesAndEvaluate", events["cameraFrame"] == 51 and events["evaluateCall"] == 1, str(dict(events)))
    check("budget.evaluateSuccessAt640", len(evaluations) == 1 and evaluations[0].get("sdkResult") == 0
          and evaluations[0]["receipt"]["outcome"] == "Success" and evaluations[0]["receipt"]["size"] == [640, 360],
          str(evaluations[0]["receipt"].get("size") if evaluations else None))
    metrics["session"] = next(iter(sessions))
    metrics["events"] = dict(events)

    log = (root / "Editor.log").read_text(encoding="utf-8", errors="replace")
    check("log.resizeRejected", "RR resource descriptors not validated." in log, "preflight rejection after target swap")
    check("log.noD3d12Error", "Error 527" not in log and "observedError=0" in log and "observed708=0" in log,
          "InfoQueue allocation/retirement windows zero errors")
    windows = re.findall(r"observedTotal=(\d+) observedCorruption=(\d+) observedError=(\d+) observed708=(\d+)", log)
    check("log.windowsZero", len(windows) >= 2 and all(all(v == "0" for v in w[1:]) for w in windows),
          f"{len(windows)} InfoQueue windows")
    metrics["resizeRejectionReason"] = "RR resource descriptors not validated."
    metrics["infoQueueWindows"] = len(windows)

    result = {
        "verdict": "ACTIVE_RESIZE_REJECTED_NO_AUTO_REBUILD",
        "scope": "Failed active-RR resize attempt: live RR at 640x360 succeeded once, then target swap to 768x432 caused preflight rejection (guardCalls=0, inputCalls=0) and session closure; evidence only, not active-resize PASS",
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
        f"resize: {metrics['resize']}",
        f"rrSamples: {metrics['rrSamples']}",
        f"rrInputs: {metrics['rrInputs']}",
        f"release: {metrics['release']}",
        f"rejection: {metrics['resizeRejectionReason']}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
