#!/usr/bin/env python3
"""Offline PlayerRun05 exit-memory snapshot analysis (Unity MemoryLeaks / allocator peaks)."""
import argparse
import json
import re
from pathlib import Path

DEFAULT_LOG = r"E:/DLSSRR-Evidence/B2-PlayerHost01/Logs/PlayerRun05.log"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--player-log", default=DEFAULT_LOG)
    parser.add_argument("--json")
    parser.add_argument("--txt")
    args = parser.parse_args()
    path = Path(args.player_log)
    text = path.read_text(encoding="utf-8", errors="replace")
    checks = []

    def check(name, condition, detail=""):
        checks.append({"name": name, "pass": bool(condition), "detail": detail})
        if not condition:
            raise AssertionError(f"{name}: {detail}")

    check("memory.statisticsPresent", "Memory Statistics:" in text, "Unity exit memory statistics block")
    check("shutdown.hostStopped", "Player RR host stopped (application quit) after 1370 successful RR frame(s)." in text)
    check("shutdown.hostCleanup", "deviceEvent=1 generation=1 stopped=1 SDK=0 generationExit=0" in text)

    vram = re.search(r"^\s*VRAM:\s*(\d+) MB", text, re.M)
    budget = re.search(r"^\s*App VRAM Budget:\s*(\d+) MB", text, re.M)
    renderer = re.search(r"^\s*Renderer:\s*(.+)$", text, re.M)
    driver = re.search(r"^\s*Driver:\s*(\S+)", text, re.M)
    check("memory.deviceFields", bool(vram and budget and renderer and driver), "VRAM/budget/renderer/driver")

    peaks = {}
    for section in ("ALLOC_DEFAULT_MAIN", "ALLOC_DEFAULT_THREAD", "ALLOC_GFX_MAIN", "ALLOC_CACHEOBJECTS_MAIN",
                    "ALLOC_CACHEOBJECTS_THREAD", "ALLOC_TYPETREE_MAIN", "ALLOC_PROFILER"):
        block = re.search(r"\[" + section + r"\](.*?)(?=\n\[|\n##utp:|\Z)", text, re.S)
        peak = re.search(r"Peak Allocated memory ([\d.]+ (?:KB|MB|GB))", block.group(1)) if block else None
        peaks[section] = peak.group(1) if peak else None
    check("memory.peaksParsed", all(peaks.values()), str(peaks))

    leaks_match = re.search(r"##utp:(\{.*\"type\":\"MemoryLeaks\".*\})", text)
    check("memory.memoryLeaksJson", bool(leaks_match), "Unity MemoryLeaks utp record")
    leaks = json.loads(leaks_match.group(1))
    labels = {}
    for item in leaks.get("memoryLabels", []):
        for key, value in item.items():
            labels[key] = value
    check("memory.memoryLeaksAllocated", leaks.get("allocatedMemory") == 111003 and sum(labels.values()) == 111003,
          f"allocatedMemory={leaks.get('allocatedMemory')} sumLabels={sum(labels.values())}")
    top = sorted(labels.items(), key=lambda pair: -pair[1])[:4]
    check("memory.topLabelJobScheduler", top[0][0] == "JobScheduler" and top[0][1] == 48576, str(top))

    result = {
        "verdict": "PARTIAL",
        "scope": "Offline exit-memory snapshot of the existing Development Player PlayerRun05.log (Unity MemoryLeaks / allocator peaks); not a per-frame leak series, not RR-specific attribution, not VRAM time series",
        "sourceLog": str(path),
        "checks": checks,
        "metrics": {
            "renderer": renderer.group(1).strip(),
            "driver": driver.group(1),
            "vramMb": int(vram.group(1)),
            "appVramBudgetMb": int(budget.group(1)),
            "allocatorPeakAllocated": peaks,
            "memoryLeaksAllocatedBytes": leaks["allocatedMemory"],
            "memoryLeaksLabels": labels,
            "memoryLeaksTopLabels": [{"label": key, "bytes": value} for key, value in top],
        },
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"checks: {sum(1 for c in checks if c['pass'])}/{len(checks)} passed",
        f"source: {path}",
        f"device: {result['metrics']['renderer']} driver={driver.group(1)} VRAM={vram.group(1)}MB budget={budget.group(1)}MB",
        f"allocator peaks: {peaks}",
        f"exit MemoryLeaks allocatedMemory={leaks['allocatedMemory']} B: {top}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
