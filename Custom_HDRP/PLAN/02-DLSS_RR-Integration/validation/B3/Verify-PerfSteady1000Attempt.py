#!/usr/bin/env python3
"""Audit the failed PerfSteady1000 attempt (1000 RR evaluates blocked by frozen B2 native evaluate limit 700)."""
import argparse
import json
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3PerfSteady1000-20261227-1"
NATIVE_SOURCE = r"E:/GitHub/Glx.Custom_HDRP/Custom_HDRP/Assets/Plugins/Glx.DLSSRR/Native/GlxDLSSRR.cpp"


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

    for name in ["Control.xml", "PerfCapture.xml", "RenderBudget.jsonl", "Editor.log", "Command.txt", "Env.txt", "Run-EditorHostControl.cs"]:
        check(f"exists:{name}", (root / name).is_file(), str(root / name))

    control = ET.parse(root / "Control.xml").getroot()
    error_text = control.findtext("error") or ""
    check("control.result", control.get("result") == "Incomplete", str(control.attrib))
    check("control.evaluateCap", control.get("evaluate") == "700", control.get("evaluate"))
    check("control.failureOrdinal", "Perf RR evaluate did not succeed at ordinal 700." in error_text, error_text.splitlines()[0] if error_text else "")
    check("control.stagingError", "stage SDK stop; native lease retained" in error_text, "SDK stop after failed evaluate")
    metrics["control"] = control.attrib

    receipt = ET.parse(root / "PerfCapture.xml").getroot()
    check("receipt.incomplete", receipt.get("stage") == "perf" and receipt.get("result") == "Incomplete", str(receipt.attrib))
    summaries = {row.get("lane"): row for row in receipt.findall("perfSummary")}
    check("receipt.classicCompleted", "Classic" in summaries and summaries["Classic"].get("samples") == "1000" and
          summaries["Classic"].get("evaluates") == "0", str(summaries.get("Classic").attrib if "Classic" in summaries else None))
    check("receipt.rrNotCompleted", "RR" not in summaries and receipt.find("release") is None, str(sorted(summaries)))
    metrics["classicSummary"] = dict(summaries["Classic"].attrib) if "Classic" in summaries else None

    rows = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    events = Counter(row.get("event") for row in rows)
    evaluations = [row for row in rows if row.get("event") == "evaluateCall"]
    sessions = {row.get("session") for row in rows}
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.evaluateCalls", events["evaluateCall"] == 700 and len(evaluations) == 700, str(dict(events)))
    check("budget.evaluationsSuccess", all(row.get("sdkResult") == 0 and row["receipt"]["outcome"] == "Success" for row in evaluations),
          "all 700 recorded evaluate calls succeeded")
    check("budget.frameBudgetAvailable", events["cameraFrame"] == 1776 and events["cameraFrame"] < 2100,
          f"frames={events['cameraFrame']}/2100")
    metrics.update({"session": next(iter(sessions)), "cameraFrames": events["cameraFrame"], "evaluateCalls": events["evaluateCall"]})

    native = Path(NATIVE_SOURCE).read_text(encoding="utf-8")
    limit_line = next((line.strip() for line in native.splitlines() if "case Stage::B2:" in line), "")
    check("native.frozenLimit", "evaluateLimit = 700" in limit_line and "frameLimit = 2100" in limit_line, limit_line)
    check("native.refusesOverLimit", "if (!beforeEvaluate && calls == evaluateLimit) { stop(); return false; }" in native,
          "native rejects evaluate past frozen limit")
    metrics["nativeFrozenB2"] = limit_line

    check("evidence.noPerfCsv", not (root / "Perf.csv").exists(), "Perf.csv is only written after both lanes complete")
    result = {
        "evidence": str(root),
        "verdict": "BLOCKED_BY_FROZEN_B2_EVALUATE_LIMIT",
        "scope": "Failed attempt to collect 1000 evaluated RR frames; native Stage::B2 evaluateLimit=700 (frozen B2 budget) rejected ordinal 700; T12 remains PARTIAL",
        "checks": checks,
        "metrics": metrics,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"evidence: {root}",
        f"checks: {sum(1 for c in checks if c['pass'])}/{len(checks)} passed",
        f"session: {metrics['session']}",
        f"frames/evaluates: {metrics['cameraFrames']}/{metrics['evaluateCalls']} (all 700 recorded evaluate calls Success)",
        f"classic summary: {metrics['classicSummary']}",
        f"native frozen limit: {metrics['nativeFrozenB2']}",
        f"control: {metrics['control']}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
