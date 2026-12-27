#!/usr/bin/env python3
"""Offline quantitative metrics for the existing Development Player RR opt-in run DXGI trace."""
import argparse
import csv
import json
import statistics
from collections import Counter
from pathlib import Path

DEFAULT_DXGI = r"E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05-PlayerHostLogs/Dxgi.csv"


def pct(values, p):
    ordered = sorted(values)
    return ordered[round((len(ordered) - 1) * p)]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--dxgi", default=DEFAULT_DXGI)
    parser.add_argument("--json")
    parser.add_argument("--txt")
    args = parser.parse_args()
    path = Path(args.dxgi)
    with path.open(newline="", encoding="utf-8") as stream:
        rows = list(csv.DictReader(stream))
    checks = []

    def check(name, condition, detail=""):
        checks.append({"name": name, "pass": bool(condition), "detail": detail})
        if not condition:
            raise AssertionError(f"{name}: {detail}")

    events = Counter((row["api"], row["phase"]) for row in rows)
    starts, ends = {}, {}
    present_dims = Counter()
    for row in rows:
        if row["api"] != "Present1":
            continue
        sequence = int(row["sequence"])
        if row["phase"] == "begin":
            starts[sequence] = int(row["qpc"])
            if int(row["width"]) > 0:
                present_dims[(row["width"], row["height"])] += 1
        elif row["phase"] == "end":
            ends[sequence] = int(row["qpc"])
    sequences = sorted(set(starts) & set(ends))
    check("present.count", len(sequences) == 1505 and events[("Present1", "begin")] == 1505 and
          events[("Present1", "end")] == 1505, str(events))
    check("present.singleProcess", len({row["pid"] for row in rows}) == 1, str({row["pid"] for row in rows}))
    check("present.dimension", list(present_dims) == [("1280", "720")], str(present_dims))
    check("streamline.presentCommon", events[("Present1", "common-before")] == 1381 and
          events[("Present1", "common-after")] == 1381, str(events))

    present_counts = {}
    for row in rows:
        if row["api"] == "Present1" and row["phase"] == "begin":
            present_counts[int(row["sequence"])] = int(row["presentCount"])
    intervals_ms = [(starts[b] - starts[a]) / 1e4 for a, b in zip(sequences, sequences[1:])]
    durations_ms = [(ends[s] - starts[s]) / 1e4 for s in sequences]
    wall_seconds = (max(ends.values()) - min(starts.values())) / 1e7
    check("timing.positive", all(value > 0 for value in intervals_ms + durations_ms), "positive qpc deltas")
    startup_outliers = [(value, present_counts[a], present_counts[b]) for value, a, b in
                        (((starts[b] - starts[a]) / 1e4, a, b) for a, b in zip(sequences, sequences[1:])) if value > 100.0]
    steady = [(starts[b] - starts[a]) / 1e4 for a, b in zip(sequences, sequences[1:]) if present_counts[a] >= 170]
    check("timing.startupOutliers", len(startup_outliers) == 2, str(startup_outliers))
    check("timing.steadyWindow", len(steady) == len(sequences) - 1 - sum(1 for a in sequences[:-1] if present_counts[a] < 170),
          f"steadyIntervals={len(steady)}")

    def stats(values):
        return {
            "count": len(values),
            "meanMs": statistics.fmean(values),
            "p50Ms": pct(values, 0.50),
            "p95Ms": pct(values, 0.95),
            "p99Ms": pct(values, 0.99),
            "maxMs": max(values),
        }

    metrics = {
        "dxgi": str(path),
        "presentSequences": len(sequences),
        "presentCountRange": [rows[0]["presentCount"], rows[-1]["presentCount"]],
        "resolution": list(present_dims)[0] if len(present_dims) == 1 else list(present_dims),
        "wallSeconds": wall_seconds,
        "averagePresentationFps": len(sequences) / wall_seconds,
        "presentToPresentMs": stats(intervals_ms),
        "presentToPresentSteadyMs": stats(steady),
        "presentToPresentSteadyStartPresentCount": 170,
        "startupOutliers": [{"intervalMs": value, "fromPresentCount": a, "toPresentCount": b} for value, a, b in startup_outliers],
        "presentToPresentOutlierCountGt100ms": len(startup_outliers),
        "presentToPresentMaxOutlierMs": max(value for value, _, _ in startup_outliers) if startup_outliers else 0.0,
        "present1CallMs": stats(durations_ms),
        "events": {f"{api}:{phase}": count for (api, phase), count in sorted(events.items())},
    }
    result = {
        "verdict": "PASS",
        "scope": "Offline quantitative timing of the existing Development Player RR opt-in DXGI trace (1280x720, D3D12 debug layer); present cadence and CPU Present1 call duration only, not GPU-isolated cost, not Classic comparison, not image/luminance quality",
        "checks": checks,
        "metrics": metrics,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"checks: {sum(1 for c in checks if c['pass'])}/{len(checks)} passed",
        f"dxgi: {path}",
        f"present sequences: {metrics['presentSequences']} over {metrics['wallSeconds']:.3f} s -> {metrics['averagePresentationFps']:.3f} presents/s",
        f"present->present all: mean={metrics['presentToPresentMs']['meanMs']:.4f} p50={metrics['presentToPresentMs']['p50Ms']:.4f} p95={metrics['presentToPresentMs']['p95Ms']:.4f} p99={metrics['presentToPresentMs']['p99Ms']:.4f} max={metrics['presentToPresentMs']['maxMs']:.4f} ms",
        f"present->present steady(presentCount>=170): mean={metrics['presentToPresentSteadyMs']['meanMs']:.4f} p50={metrics['presentToPresentSteadyMs']['p50Ms']:.4f} p95={metrics['presentToPresentSteadyMs']['p95Ms']:.4f} p99={metrics['presentToPresentSteadyMs']['p99Ms']:.4f} max={metrics['presentToPresentSteadyMs']['maxMs']:.4f} ms; startupOutliers={metrics['startupOutliers']}",
        f"Present1 call: mean={metrics['present1CallMs']['meanMs']:.4f} p50={metrics['present1CallMs']['p50Ms']:.4f} p95={metrics['present1CallMs']['p95Ms']:.4f} max={metrics['present1CallMs']['maxMs']:.4f} ms",
        f"events: {metrics['events']}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
