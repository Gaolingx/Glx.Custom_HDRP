#!/usr/bin/env python3
"""Audit the active-RR cut/reset probe (HDRP resetPostProcessingHistory mid-RR lane)."""
import argparse
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3CutLive-20261227-1"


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
             "Command.txt", "Env.txt", "Run-EditorHostControl.cs", "Evidence.sha256"]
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
    check("manifest.count", manifest_ok == 14, f"{manifest_ok} entries")
    metrics["manifestEntries"] = manifest_ok

    control = ET.parse(root / "Control.xml").getroot()
    error_text = control.findtext("error") or ""
    check("control.incompleteOnlyUnload", control.get("result") == "Incomplete"
          and control.get("cameraRenders") == "63" and control.get("evaluate") == "5", str(control.attrib))
    check("control.onlyUnloadError", "B2 driver did not complete" not in error_text
          and "nvngx_dlssd.dll" in error_text and "SDK module unload" in error_text,
          error_text.splitlines()[0] if error_text else "")
    metrics["control"] = control.attrib

    capture = ET.parse(root / "B2Capture.xml").getroot()
    check("capture.smokeComplete", capture.get("stage") == "smoke" and capture.get("result") == "CapturedNotMeasured"
          and capture.get("sdkCalls") == "5", str(capture.attrib))
    reg = capture.find("registration")
    check("registration.exact", reg is not None and reg.get("generation") == "1" and reg.get("ticket") == "1"
          and reg.get("target") == "133" and reg.get("completed") == "134",
          str(reg.attrib if reg is not None else None))
    cut = capture.find("liveCut")
    check("cut.staticOrdinal1", cut is not None and cut.get("segment") == "static" and cut.get("ordinal") == "1"
          and cut.get("kind") == "camera-cut-simulated-reset" and cut.get("resetRequested") == "true",
          str(cut.attrib if cut is not None else None))

    inputs = capture.findall("rrInput")
    static_inputs = [i for i in inputs if i.get("segment") == "static"]
    moving_inputs = [i for i in inputs if i.get("segment") == "moving"]
    check("inputs.registrationZero", len(inputs) == 6 and inputs[0].get("segment") == "registration"
          and inputs[0].get("guards") == "0" and inputs[0].get("inputCalls") == "0", str(inputs[0].attrib))
    check("inputs.staticThreeSubmitted", len(static_inputs) == 3
          and all(i.get("guards") == "1" and i.get("inputCalls") == "1" for i in static_inputs),
          str([dict(i.attrib) for i in static_inputs]))
    check("inputs.movingTwoSubmitted", len(moving_inputs) == 2
          and all(i.get("guards") == "1" and i.get("inputCalls") == "1" for i in moving_inputs),
          str([dict(i.attrib) for i in moving_inputs]))

    samples = capture.findall("rrSample")
    expected = [("static", "0", "true", "true"), ("static", "1", "true", "true"),
                ("static", "2", "true", "false"), ("moving", "0", "true", "true"),
                ("moving", "1", "true", "false")]
    actual = [(s.get("segment"), s.get("ordinal"), s.get("sdkImageVerified"), s.get("submittedReset")) for s in samples]
    check("samples.cutResetSequence", actual == expected, str(actual))
    check("samples.exposure", all(s.get("actualExposure") == "0.208333328" for s in samples), str(actual))

    complete = {(e.get("segment"), e.get("lane")): e.get("evaluates") for e in capture.findall("laneComplete")}
    expected_complete = {("static", "Noisy"): "0", ("static", "Classic"): "0", ("static", "RR"): "3",
                         ("moving", "Noisy"): "3", ("moving", "Classic"): "3", ("moving", "RR"): "5"}
    check("lanes.completeThreeWay", complete == expected_complete, str(complete))
    release = capture.find("release")
    check("release.ackExact", release is not None and release.get("ticket") == "8" and release.get("lastWork") == "259"
          and release.get("target") == "266" and release.get("completed") == "267",
          str(release.attrib if release is not None else None))
    metrics["liveCut"] = dict(cut.attrib) if cut is not None else None
    metrics["samples"] = [dict(s.attrib) for s in samples]
    metrics["lanes"] = {f"{s}/{l}": v for (s, l), v in complete.items()}
    metrics["release"] = dict(release.attrib) if release is not None else None

    rows = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    events = Counter(row.get("event") for row in rows)
    sessions = {row.get("session") for row in rows}
    evals = [row for row in rows if row.get("event") == "evaluateCall"]
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.events", events["cameraFrame"] == 63 and events["evaluateCall"] == 5, str(dict(events)))
    check("budget.evaluateSequence", [(e.get("sdkResult"), e["receipt"].get("outcome"), e["receipt"].get("size"),
                                       e["receipt"].get("reset")) for e in evals] ==
          [(0, "Success", [640, 360], True), (0, "Success", [640, 360], True), (0, "Success", [640, 360], False),
           (0, "Success", [640, 360], True), (0, "Success", [640, 360], False)],
          str([(e.get("sdkResult"), e["receipt"].get("outcome"), e["receipt"].get("reset")) for e in evals]))
    metrics["session"] = next(iter(sessions))
    metrics["events"] = dict(events)

    stop = ET.parse(root / "SdkStop.xml").getroot()
    check("shutdown.sdkAndPresent", stop.get("shutdownResult") == "0" and stop.get("presentRestoreResult") == "0"
          and stop.get("target") == "272" and stop.get("completed") == "273", str(stop.attrib))
    check("shutdown.knownUnload", stop.get("unloadResult") == "1" and "nvngx_dlssd.dll" in (stop.get("unloadError") or ""),
          str(stop.attrib))
    first = ET.parse(root / "FirstRR.xml").getroot()
    check("firstRr.session", first.get("session") == metrics["session"] and first.get("admission") == "48"
          and first.get("unityFrame") == "49" and first.get("ticket") == "3" and first.get("boundary") == "183"
          and first.get("completed") == "189" and first.get("sdkResult") == "0" and first.get("reset") == "true",
          str(first.attrib))

    log = (root / "Editor.log").read_text(encoding="utf-8", errors="replace")
    windows = re.findall(r"observedTotal=(\d+) observedCorruption=(\d+) observedError=(\d+) observed708=(\d+)", log)
    check("log.windowsZero", len(windows) >= 6 and all(all(v == "0" for v in w[1:]) for w in windows),
          f"{len(windows)} windows")
    check("log.noD3d12Error", "Error 527" not in log and "RR resource descriptors not validated." not in log,
          "no validation error/descriptor rejection")
    check("log.resetSequence", len(re.findall(r"sdkReset=1", log)) >= 3 and len(re.findall(r"sdkReset=0", log)) >= 2,
          f"reset1={len(re.findall(r'sdkReset=1', log))} reset0={len(re.findall(r'sdkReset=0', log))}")
    metrics["infoQueueWindows"] = len(windows)

    result = {
        "verdict": "CUT_RESET_ACTIVE_RR_PASS",
        "scope": "Controlled active-RR mid-run cut/reset probe (HDRP resetPostProcessingHistory set on static RR ordinal 1): 63 frames, 5 real RR evaluates, reset sequence true,true,false,true,false; supplementary smoke slice, not full scene camera cut or active resize recovery",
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
        f"liveCut: {metrics['liveCut']}",
        f"samples: {metrics['samples']}",
        f"lanes: {metrics['lanes']}",
        f"release: {metrics['release']}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
