#!/usr/bin/env python3
"""Audit the controlled RR coverage-rejection -> Classic -> RR recovery probe."""
import argparse
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3CoverageRejectLive-20261227-4"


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
             "Command.txt", "Env.txt", "Run-EditorHostControl.cs", "Evidence.sha256",
             "DlssdModules.xml", "Lifecycle.csv", "Dxgi.csv", "sl.log", "FirstRR.png"]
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
    check("control.knownUnloadOnly", control.get("result") == "Incomplete"
          and control.get("cameraRenders") == "66" and control.get("evaluate") == "6", str(control.attrib))
    check("control.noProbeError", "Coverage rejection probe" not in error_text
          and "B2 driver did not complete" not in error_text
          and "nvngx_dlssd.dll" in error_text and "SDK module unload" in error_text,
          error_text.splitlines()[0] if error_text else "")
    metrics["control"] = control.attrib

    capture = ET.parse(root / "B2Capture.xml").getroot()
    check("capture.smokeComplete", capture.get("stage") == "smoke" and capture.get("result") == "CapturedNotMeasured"
          and capture.get("sdkCalls") == "6", str(capture.attrib))
    reg = capture.find("registration")
    check("registration.exact", reg is not None and reg.get("generation") == "1" and reg.get("ticket") == "1"
          and reg.get("target") == "124" and reg.get("completed") == "125",
          str(reg.attrib if reg is not None else None))

    reject = capture.find("coverageReject")
    reject_attrs = reject.attrib if reject is not None else {}
    check("reject.failClosedClassic",
          reject is not None and reject.get("activeMode") == "Off" and reject.get("availability") == "Unsupported"
          and reject.get("outcome") == "NotSubmitted"
          and "RR coverage rejected: Unsupported RR renderable classes: StackLit" in (reject.get("failureReason") or "")
          and reject.get("evaluateDelta") == "0" and reject.get("guardCalls") == "0"
          and reject.get("rejectNonZeroBytes") == "921600"
          and len(reject.get("rejectOutputSha256") or "") == 64, str(reject_attrs))
    reject_hash = reject.get("rejectOutputSha256") if reject is not None else ""
    reject_raw = root / "captures" / "coverage-reject" / "rr" / "000-LDR.raw"
    check("reject.classicRawMatches", reject_raw.is_file()
          and hashlib.sha256(reject_raw.read_bytes()).hexdigest() == reject_hash
          and reject_raw.stat().st_size == 640 * 360 * 4, str(reject_raw))

    recovery = capture.find("coverageRecovery")
    check("recovery.realRrAfterRestore",
          recovery is not None and recovery.get("admission") == "52" and recovery.get("unityFrame") == "53"
          and recovery.get("actualExposure") == "0.208333328" and recovery.get("sdkImageVerified") == "true"
          and recovery.get("submittedReset") == "false" and recovery.get("evaluateDelta") == "1",
          str(recovery.attrib if recovery is not None else None))

    inputs = capture.findall("rrInput")
    segments = Counter(i.get("segment") for i in inputs)
    check("inputs.segments", segments == Counter({"registration": 1, "static": 3, "coverage-reject": 1,
                                                  "coverage-recover": 1, "moving": 2}), str(dict(segments)))
    check("inputs.rejectNoGuard", all(i.get("guards") == "0" and i.get("inputCalls") == "0"
          for i in inputs if i.get("segment") in ("registration", "coverage-reject")),
          str([dict(i.attrib) for i in inputs if i.get("segment") in ("registration", "coverage-reject")]))
    check("inputs.submittedGuards", all(i.get("guards") == "1" and i.get("inputCalls") == "1"
          for i in inputs if i.get("segment") in ("static", "coverage-recover", "moving")),
          str([dict(i.attrib) for i in inputs if i.get("segment") in ("static", "coverage-recover", "moving")]))

    samples = capture.findall("rrSample")
    expected = [("static", "0", "true", "true"), ("static", "1", "true", "false"),
                ("static", "2", "true", "false"), ("moving", "0", "true", "true"),
                ("moving", "1", "true", "false")]
    actual = [(s.get("segment"), s.get("ordinal"), s.get("sdkImageVerified"), s.get("submittedReset")) for s in samples]
    check("samples.countAndSequence", len(samples) == 5 and actual == expected, str(actual))
    check("samples.exposure", all(s.get("actualExposure") == "0.208333328" for s in samples),
          str([s.get("actualExposure") for s in samples]))

    complete = [(e.get("segment"), e.get("lane"), e.get("evaluates")) for e in capture.findall("laneComplete")]
    expected_complete = [("static", "Noisy", "0"), ("static", "Classic", "0"), ("static", "RR", "3"),
                         ("moving", "Noisy", "4"), ("moving", "Classic", "4"), ("moving", "RR", "6")]
    check("lanes.completeThreeWay", complete == expected_complete, str(complete))
    release = capture.find("release")
    check("release.exactAck", release is not None and release.get("ticket") == "9" and release.get("lastWork") == "266"
          and release.get("target") == "273" and release.get("completed") == "274",
          str(release.attrib if release is not None else None))
    metrics["coverageReject"] = dict(reject_attrs)
    metrics["coverageRecovery"] = dict(recovery.attrib) if recovery is not None else None
    metrics["samples"] = [dict(s.attrib) for s in samples]
    metrics["lanes"] = [dict(e.attrib) for e in capture.findall("laneComplete")]
    metrics["release"] = dict(release.attrib) if release is not None else None

    rows = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    events = Counter(row.get("event") for row in rows)
    sessions = {row.get("session") for row in rows if row.get("session")}
    evals = [row for row in rows if row.get("event") == "evaluateCall"]
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.events", events == Counter({"cameraFrame": 66, "capture": 17, "evaluateCall": 6,
                                              "begin": 1, "end": 1}), str(dict(events)))
    check("budget.evaluateSequence", [(e.get("sdkResult"), e["receipt"].get("outcome"), e["receipt"].get("size"),
                                       e["receipt"].get("reset"), e["receipt"].get("readbacksComplete")) for e in evals] ==
          [(0, "Success", [640, 360], True, True), (0, "Success", [640, 360], False, True),
           (0, "Success", [640, 360], False, True), (0, "Success", [640, 360], False, True),
           (0, "Success", [640, 360], True, True), (0, "Success", [640, 360], False, True)],
          str([(e.get("sdkResult"), e["receipt"].get("outcome"), e["receipt"].get("reset")) for e in evals]))
    reject_captures = [r for r in rows if r.get("event") == "capture"
                       and r["capture"].get("segment") == "coverage-reject"]
    check("budget.rejectCapture", len(reject_captures) == 1
          and reject_captures[0]["capture"].get("sha256") == reject_hash
          and reject_captures[0]["capture"].get("size") == [640, 360], str(reject_captures))
    metrics["session"] = next(iter(sessions))
    metrics["events"] = dict(events)

    stop = ET.parse(root / "SdkStop.xml").getroot()
    check("shutdown.sdkAndPresent", stop.get("shutdownResult") == "0" and stop.get("presentRestoreResult") == "0",
          str(stop.attrib))
    check("shutdown.knownUnload", stop.get("unloadResult") == "1" and "nvngx_dlssd.dll" in (stop.get("unloadError") or ""),
          str(stop.attrib))
    first = ET.parse(root / "FirstRR.xml").getroot()
    check("firstRr.session", first.get("session") == metrics["session"] and first.get("admission") == "48"
          and first.get("unityFrame") == "49" and first.get("ticket") == "3" and first.get("boundary") == "174"
          and first.get("completed") == "180" and first.get("sdkResult") == "0" and first.get("reset") == "true",
          str(first.attrib))

    log = (root / "Editor.log").read_text(encoding="utf-8", errors="replace")
    windows = re.findall(r"observedTotal=(\d+) observedCorruption=(\d+) observedError=(\d+) observed708=(\d+)", log)
    check("log.windowsZero", len(windows) >= 6 and all(all(v == "0" for v in w[1:]) for w in windows),
          f"{len(windows)} windows")
    check("log.coverageRejected", "cameras=34070" not in log
          and "RR coverage rejected: Unsupported RR renderable classes: StackLit visible=B3 unsupported=2 unknown=0" in log,
          "exact rejection reason logged")
    check("log.noD3d12Error", "Error 527" not in log and "RR resource descriptors not validated." not in log,
          "no validation error/descriptor rejection")
    metrics["infoQueueWindows"] = len(windows)

    result = {
        "verdict": "COVERAGE_REJECT_CLASSIC_PASS",
        "scope": "Controlled unsupported-class coverage preflight probe: a mutated content profile declared StackLit on a Deferred camera; one RR-requested frame was rejected to Off/NotSubmitted with zero evaluate and non-empty Classic output, then restoring the profile recovered to a real RR evaluate. Gate-path evidence only, not actual Forward/StackLit material rendering coverage; T9 remains PARTIAL.",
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
        f"coverageReject: {metrics['coverageReject']}",
        f"coverageRecovery: {metrics['coverageRecovery']}",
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
