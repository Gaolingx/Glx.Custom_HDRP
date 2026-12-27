#!/usr/bin/env python3
"""Offline steady-state memory/GC tail analysis for the existing B3 PerfCapture CSV."""
import argparse
import csv
import json
import statistics
from pathlib import Path

DEFAULT_CSV = r"E:/DLSSRR-Evidence/RR-B3PerfCapture-20261227/Perf.csv"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--csv-file", default=DEFAULT_CSV)
    parser.add_argument("--json")
    parser.add_argument("--txt")
    args = parser.parse_args()
    path = Path(args.csv_file)
    with path.open(newline="", encoding="utf-8") as stream:
        rows = list(csv.DictReader(stream))

    def window_stats(lane_rows):
        n = len(lane_rows)
        result = {}
        for name, frac in (("secondHalf", 0.5), ("lastQuarter", 0.25)):
            tail = lane_rows[n - int(n * frac):]
            first, last = tail[0], tail[-1]
            frames = len(tail) - 1
            def delta(column):
                return int(last[column]) - int(first[column])
            alloc = [int(r["totalAllocatedBytes"]) for r in tail]
            mono = [int(r["monoUsedBytes"]) for r in tail]
            gfx = [int(r["graphicsDriverBytes"]) for r in tail]
            result[name] = {
                "frames": frames,
                "totalAllocatedDelta": delta("totalAllocatedBytes"),
                "totalAllocatedBytesPerFrame": delta("totalAllocatedBytes") / frames,
                "totalAllocatedSpan": max(alloc) - min(alloc),
                "monoUsedDelta": delta("monoUsedBytes"),
                "monoUsedBytesPerFrame": delta("monoUsedBytes") / frames,
                "monoUsedSpan": max(mono) - min(mono),
                "graphicsDriverDelta": delta("graphicsDriverBytes"),
                "graphicsDriverSpan": max(gfx) - min(gfx),
                "gen0Delta": int(last["gen0"]) - int(first["gen0"]),
                "gcAllocBytesPerFrameMean": statistics.fmean(int(r["gcAllocBytes"]) for r in tail),
                "gcAllocBytesPerFrameMax": max(int(r["gcAllocBytes"]) for r in tail),
            }
        return result

    metrics = {}
    for lane in ("Classic", "RR"):
        lane_rows = [r for r in rows if r["lane"] == lane]
        metrics[lane] = window_stats(lane_rows)

    classic_q = metrics["Classic"]["lastQuarter"]
    rr_q = metrics["RR"]["lastQuarter"]
    findings = {
        "gcAllocObservedZero": classic_q["gcAllocBytesPerFrameMean"] == 0 and rr_q["gcAllocBytesPerFrameMean"] == 0,
        "graphicsDriverStableInTail": classic_q["graphicsDriverSpan"] <= 64 * 1024 and rr_q["graphicsDriverSpan"] <= 64 * 1024,
        "monoUsedStillGrowingInBothLanes": classic_q["monoUsedDelta"] > 0 and rr_q["monoUsedDelta"] > 0,
        "classicMonoGrowthHigherThanRr": classic_q["monoUsedBytesPerFrame"] > rr_q["monoUsedBytesPerFrame"],
        "rrSpecificMonoLeakNotIndicated": rr_q["monoUsedBytesPerFrame"] <= classic_q["monoUsedBytesPerFrame"],
    }
    result = {
        "verdict": "PARTIAL",
        "scope": "Offline second-half/last-quarter memory tail analysis of existing Editor PerfCapture CSV; negative/limiting evidence only, not a GC leak-free certification",
        "sourceCsv": str(path),
        "metrics": metrics,
        "findings": findings,
    }
    lines = [
        "verdict: PARTIAL (analysis complete; T12 GC/leak criterion still not certified)",
        f"source: {path}",
    ]
    for lane in ("Classic", "RR"):
        q = metrics[lane]["lastQuarter"]
        h = metrics[lane]["secondHalf"]
        lines.append(
            f"{lane} lastQuarter({q['frames']} frames): gcAlloc mean/max={q['gcAllocBytesPerFrameMean']:.2f}/{q['gcAllocBytesPerFrameMax']} B, "
            f"totalAllocatedDelta={q['totalAllocatedDelta']} ({q['totalAllocatedBytesPerFrame']:.1f} B/f, span={q['totalAllocatedSpan']}), "
            f"monoUsedDelta={q['monoUsedDelta']} ({q['monoUsedBytesPerFrame']:.1f} B/f, span={q['monoUsedSpan']}), "
            f"graphicsDriverDelta={q['graphicsDriverDelta']} (span={q['graphicsDriverSpan']}), gen0Delta={q['gen0Delta']}")
        lines.append(
            f"{lane} secondHalf({h['frames']} frames): totalAllocatedDelta={h['totalAllocatedDelta']}, "
            f"monoUsedDelta={h['monoUsedDelta']}, graphicsDriverDelta={h['graphicsDriverDelta']}, gen0Delta={h['gen0Delta']}")
    lines.append(f"findings: {findings}")
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
