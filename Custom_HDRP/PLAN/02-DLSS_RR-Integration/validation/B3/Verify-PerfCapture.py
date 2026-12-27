#!/usr/bin/env python3
"""Offline audit for the B3 PerfCapture session (Classic 1000 / RR 700, Editor D3D12)."""
import argparse
import csv
import hashlib
import json
import math
import statistics
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227"


def percentile(values, p):
    ordered = sorted(values)
    index = round((len(ordered) - 1) * p)
    return ordered[index]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--evidence", default=DEFAULT_EVIDENCE)
    parser.add_argument("--json")
    parser.add_argument("--txt")
    args = parser.parse_args()
    root_dir = Path(args.evidence)
    checks = []
    metrics = {}

    def check(name, condition, detail=""):
        checks.append({"name": name, "pass": bool(condition), "detail": detail})
        if not condition:
            raise AssertionError(f"{name}: {detail}")

    required = [
        "PerfCapture.xml", "Perf.csv", "RenderBudget.jsonl", "Editor.log", "SdkStop.xml",
        "Control.xml", "Command.txt", "Env.txt", "Protected.before.sha256", "Protected.after.sha256",
    ]
    for name in required:
        check(f"exists:{name}", (root_dir / name).is_file(), str(root_dir / name))

    receipt = ET.parse(root_dir / "PerfCapture.xml").getroot()
    check("receipt.stage", receipt.tag == "b2-capture" and receipt.get("stage") == "perf",
          f"tag={receipt.tag} stage={receipt.get('stage')}")
    check("receipt.result", receipt.get("result") == "PerfCaptured", str(receipt.attrib))
    check("receipt.sdkCalls", receipt.get("sdkCalls") == "700", receipt.get("sdkCalls"))
    registration = receipt.find("registration")
    check("registration", registration is not None and registration.get("generation") == "1" and
          int(registration.get("completed")) >= int(registration.get("target")),
          str(registration.attrib if registration is not None else None))

    summaries = {row.get("lane"): row for row in receipt.findall("perfSummary")}
    check("summary.lanes", set(summaries) == {"Classic", "RR"}, str(sorted(summaries)))
    classic = summaries["Classic"]
    rr = summaries["RR"]
    check("summary.classicCounts", classic.get("samples") == "1000" and classic.get("evaluates") == "0",
          str(classic.attrib))
    check("summary.rrCounts", rr.get("samples") == "700" and rr.get("evaluates") == "700", str(rr.attrib))
    totals = receipt.find("perfTotals")
    check("totals", totals is not None and totals.get("classicFrames") == "1000" and
          totals.get("rrEvaluations") == "700" and totals.get("rrSuccess") == "700", str(totals.attrib if totals is not None else None))
    metrics.update({
        "perfSummary": {key: {k: row.get(k) for k in row.attrib} for key, row in summaries.items()},
        "perfTotals": dict(totals.attrib) if totals is not None else None,
    })

    with (root_dir / "Perf.csv").open(newline="", encoding="utf-8") as stream:
        rows = list(csv.DictReader(stream))
    check("csv.rows", len(rows) == 1700, str(len(rows)))
    lanes = Counter(row["lane"] for row in rows)
    check("csv.laneCounts", lanes["Classic"] == 1000 and lanes["RR"] == 700, str(lanes))
    required_columns = {
        "lane", "index", "unityFrame", "admission", "renderCallMs", "finishWaitMs", "frameIntervalMs",
        "gcAllocBytes", "gen0", "gen1", "gen2", "totalAllocatedBytes", "totalReservedBytes",
        "monoUsedBytes", "tempAllocatorBytes", "graphicsDriverBytes", "sdkSuccess",
    }
    check("csv.columns", required_columns.issubset(rows[0].keys()), str(sorted(rows[0].keys())))
    for lane in ("Classic", "RR"):
        lane_rows = [row for row in rows if row["lane"] == lane]
        indices = [int(row["index"]) for row in lane_rows]
        check(f"csv.order:{lane}", indices == list(range(len(lane_rows))), f"count={len(lane_rows)}")
        check(f"csv.sdkSuccess:{lane}", all(row["sdkSuccess"] == "True" for row in lane_rows),
              str(Counter(row["sdkSuccess"] for row in lane_rows)))
        intervals = [float(row["frameIntervalMs"]) for row in lane_rows]
        render_ms = [float(row["renderCallMs"]) for row in lane_rows]
        finish_ms = [float(row["finishWaitMs"]) for row in lane_rows]
        gc_alloc = [int(row["gcAllocBytes"]) for row in lane_rows]
        graphics = [int(row["graphicsDriverBytes"]) for row in lane_rows]
        allocated = [int(row["totalAllocatedBytes"]) for row in lane_rows]
        check(f"csv.finite:{lane}", all(math.isfinite(value) and value > 0 for value in intervals + render_ms) and
              all(math.isfinite(value) and value >= 0 for value in finish_ms), "non-finite timing")
        if lane == "RR":
            check("csv.rr.finishNonZero", all(value > 0 for value in finish_ms), "RR finish wait")
            check("csv.rr.evaluateEveryFrame", all(row["sdkSuccess"] == "True" for row in lane_rows), "700 successes")
        else:
            check("csv.classic.noFinishWait", all(value == 0 for value in finish_ms), "classic finish wait")
        summary = summaries[lane]
        tolerance = 1e-6
        check(f"summary.p50:{lane}", abs(float(summary.get("frameIntervalMsP50")) - percentile(intervals, 0.5)) <= tolerance,
              f"{summary.get('frameIntervalMsP50')} vs {percentile(intervals, 0.5)}")
        check(f"summary.p95:{lane}", abs(float(summary.get("frameIntervalMsP95")) - percentile(intervals, 0.95)) <= tolerance,
              f"{summary.get('frameIntervalMsP95')} vs {percentile(intervals, 0.95)}")
        check(f"summary.gcMean:{lane}", abs(float(summary.get("gcAllocBytesPerFrameMean")) - statistics.fmean(gc_alloc)) <= 1.0,
              f"{summary.get('gcAllocBytesPerFrameMean')} vs {statistics.fmean(gc_alloc)}")
        metrics[lane] = {
            "frameIntervalMs": {
                "mean": statistics.fmean(intervals), "p50": percentile(intervals, 0.5),
                "p95": percentile(intervals, 0.95), "max": max(intervals),
            },
            "renderCallMs": {
                "mean": statistics.fmean(render_ms), "p50": percentile(render_ms, 0.5),
                "p95": percentile(render_ms, 0.95), "max": max(render_ms),
            },
            "finishWaitMs": {
                "mean": statistics.fmean(finish_ms), "p50": percentile(finish_ms, 0.5),
                "p95": percentile(finish_ms, 0.95), "max": max(finish_ms),
            },
            "gcAllocBytesPerFrame": {
                "mean": statistics.fmean(gc_alloc), "p95": percentile(gc_alloc, 0.95), "max": max(gc_alloc),
            },
            "graphicsDriverBytes": {
                "first": graphics[0], "last": graphics[-1], "min": min(graphics), "max": max(graphics),
            },
            "totalAllocatedBytes": {
                "first": allocated[0], "last": allocated[-1], "min": min(allocated), "max": max(allocated),
            },
        }

    budget_rows = [json.loads(line) for line in (root_dir / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    sessions = {row.get("session") for row in budget_rows}
    events = Counter(row.get("event") for row in budget_rows)
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    evaluations = [row for row in budget_rows if row.get("event") == "evaluateCall"]
    check("budget.evaluateCount", events["evaluateCall"] == 700 and len(evaluations) == 700, str(events))
    check("budget.allSuccess", all(row.get("sdkResult") == 0 and row["receipt"]["outcome"] == "Success" and
          row["receipt"]["format"] == "R16G16B16A16_SFloat" for row in evaluations), "700 Success / sdkResult 0")
    check("budget.frameLimit", events["cameraFrame"] <= 2100 and events["evaluateCall"] <= 700,
          f"frames={events['cameraFrame']} evaluates={events['evaluateCall']}")
    end = [row for row in budget_rows if row.get("event") == "end"]
    check("budget.end", len(end) == 1 and end[0].get("nativeEvaluateCalls") == 700 and
          end[0].get("cameraFrames") == events["cameraFrame"], str(end))
    release = receipt.find("release")
    last_receipt = evaluations[-1]["receipt"]
    check("release.exactAck", release is not None and int(release.get("lastWork")) == int(last_receipt["target"]) and
          int(release.get("target")) > int(release.get("lastWork")) and int(release.get("completed")) >= int(release.get("target")),
          f"release={release.attrib if release is not None else None} lastTarget={last_receipt['target']}")
    metrics.update({
        "session": next(iter(sessions)),
        "cameraFrames": events["cameraFrame"],
        "evaluateCalls": events["evaluateCall"],
        "success": sum(row.get("sdkResult") == 0 for row in evaluations),
        "release": release.attrib if release is not None else None,
        "budgetLimits": {"cameraFrames": 2100, "nativeEvaluateCalls": 700},
    })

    log_text = (root_dir / "Editor.log").read_text(encoding="utf-8", errors="replace")
    info_queue = [line for line in log_text.splitlines() if "GlxRR allocation InfoQueue" in line]
    check("d3d12.infoQueueWindows", len(info_queue) == 700, str(len(info_queue)))
    check("d3d12.infoQueueZero", all("observedCorruption=0 observedError=0 observed708=0" in line for line in info_queue),
          "all windows observedError/Corruption/708 == 0")
    forbidden = [line for line in log_text.splitlines() if any(token in line for token in
                 ("Error 527", "severity=Error", "D3D12 Error", "observedError=1", "observedCorruption=1", "observed708=1"))]
    check("d3d12.noErrors", not forbidden, forbidden[:2])
    metrics["infoQueueWindows"] = len(info_queue)

    stop = ET.parse(root_dir / "SdkStop.xml").getroot()
    check("sdkStop.shutdown", stop.get("shutdownResult") == "0" and stop.get("presentRestoreResult") == "0", str(stop.attrib))
    check("sdkStop.knownUnloadResidency", stop.get("unloadResult") == "1" and "nvngx_dlssd.dll" in (stop.get("unloadError") or ""),
          str(stop.attrib))
    control = ET.parse(root_dir / "Control.xml").getroot()
    error_text = control.findtext("error") or ""
    check("control.onlyKnownUnloadError", control.get("result") == "Incomplete" and control.get("evaluate") == "700" and
          "nvngx_dlssd.dll" in error_text and "Exception" in error_text,
          error_text.splitlines()[0] if error_text else "")
    before = (root_dir / "Protected.before.sha256").read_text(encoding="utf-8").splitlines()
    after = (root_dir / "Protected.after.sha256").read_text(encoding="utf-8").splitlines()
    check("protected.unchanged", before == after and len(before) == 6, f"lines={len(before)}/{len(after)}")
    metrics["sdkStop"] = stop.attrib

    result = {
        "evidence": str(root_dir),
        "verdict": "PASS" if all(item["pass"] for item in checks) else "FAIL",
        "scope": "Editor D3D12 debug-layer supplemental perf session: Classic 1000 frames + RR 700 evaluated frames at 640x360 fixed exposure; not Player perf, not formal B2 three-lane, not a 1000-evaluated-RR-frame run",
        "checks": checks,
        "metrics": metrics,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"evidence: {root_dir}",
        f"checks: {sum(1 for item in checks if item['pass'])}/{len(checks)} passed",
        f"session: {metrics['session']}",
        f"frames/evaluates: {metrics['cameraFrames']}/{metrics['evaluateCalls']} (success={metrics['success']})",
        f"Classic frameIntervalMs mean/p50/p95/max: {metrics['Classic']['frameIntervalMs']['mean']:.4f}/"
        f"{metrics['Classic']['frameIntervalMs']['p50']:.4f}/{metrics['Classic']['frameIntervalMs']['p95']:.4f}/"
        f"{metrics['Classic']['frameIntervalMs']['max']:.4f}",
        f"RR frameIntervalMs mean/p50/p95/max: {metrics['RR']['frameIntervalMs']['mean']:.4f}/"
        f"{metrics['RR']['frameIntervalMs']['p50']:.4f}/{metrics['RR']['frameIntervalMs']['p95']:.4f}/"
        f"{metrics['RR']['frameIntervalMs']['max']:.4f}",
        f"GC alloc bytes/frame mean Classic/RR: {metrics['Classic']['gcAllocBytesPerFrame']['mean']:.2f}/"
        f"{metrics['RR']['gcAllocBytesPerFrame']['mean']:.2f}",
        f"graphics driver bytes Classic first->last: {metrics['Classic']['graphicsDriverBytes']['first']}->"
        f"{metrics['Classic']['graphicsDriverBytes']['last']}; RR first->last: "
        f"{metrics['RR']['graphicsDriverBytes']['first']}->{metrics['RR']['graphicsDriverBytes']['last']}",
        f"InfoQueue windows: {metrics['infoQueueWindows']}; release: {release.attrib if release is not None else None}",
        f"sdk stop: {stop.attrib}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
