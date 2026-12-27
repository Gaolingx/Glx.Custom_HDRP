#!/usr/bin/env python3
"""Offline audit for the Item5 particle contribution-mask session."""
import argparse
import hashlib
import json
import xml.etree.ElementTree as ET
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3Item5Particles-20261227-4"
DEFAULT_BASELINE = r"E:/DLSSRR-Evidence/RR-B3Item5Capture-20261227-2"
LANES = ("Noisy", "Classic", "RR")


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as stream:
        for block in iter(lambda: stream.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--evidence", default=DEFAULT_EVIDENCE)
    parser.add_argument("--baseline", default=DEFAULT_BASELINE)
    parser.add_argument("--json")
    parser.add_argument("--txt")
    args = parser.parse_args()
    root = Path(args.evidence)
    baseline = Path(args.baseline)
    checks, metrics = [], {}

    def check(name, condition, detail=""):
        checks.append({"name": name, "pass": bool(condition), "detail": detail})
        if not condition:
            raise AssertionError(f"{name}: {detail}")

    required = [
        "Item5Capture.xml", "B2Capture.xml", "FirstRR.xml", "Control.xml", "SdkStop.xml",
        "RenderBudget.jsonl", "Editor.log", "Command.txt", "Env.txt",
        "Protected.before.sha256", "Protected.after.sha256", "Measure-CVal01.py", "sl.log",
    ]
    for name in required:
        check(f"exists:{name}", (root / name).is_file(), str(root / name))

    receipt = ET.parse(root / "Item5Capture.xml").getroot()
    check("receipt.stage", receipt.tag == "b2-capture" and receipt.get("stage") == "item5",
          f"tag={receipt.tag} stage={receipt.get('stage')}")
    check("receipt.result", receipt.get("result") == "CapturedNotMeasured", str(receipt.attrib))
    check("receipt.sdkCalls", receipt.get("sdkCalls") == "4", receipt.get("sdkCalls"))
    fixture = receipt.find("particleFixture")
    check("fixture.exists", fixture is not None, "particleFixture receipt")
    check("fixture.fixed", fixture is not None and fixture.get("particles") == "12" and fixture.get("emitted") == "12",
          str(fixture.attrib if fixture is not None else None))
    check("fixture.transparent", fixture is not None and int(fixture.get("renderQueue", "0")) >= 3000,
          str(fixture.attrib if fixture is not None else None))
    registration = receipt.find("registration")
    check("registration", registration is not None and registration.get("generation") == "1" and
          int(registration.get("completed")) >= int(registration.get("target")),
          str(registration.attrib if registration is not None else None))

    masks = receipt.findall("item5Mask")
    check("masks.count", len(masks) == 12, str(len(masks)))
    by_lane = {}
    mask_lookup = {(m.get("lane"), int(m.get("ordinal"))): m for m in masks}
    check("masks.balance", all(sum(1 for m in masks if m.get("lane") == lane and m.get("segment") == "static") == 4 for lane in LANES),
          str({lane: sum(1 for m in masks if m.get("lane") == lane) for lane in LANES}))
    width = height = None
    for m in masks:
        lane, ordinal = m.get("lane"), int(m.get("ordinal"))
        w, h = int(m.get("width")), int(m.get("height"))
        width, height = (width or w), (height or h)
        prefix = root / "masks" / "static" / lane / f"{ordinal:03d}"
        before = (prefix.parent / f"{ordinal:03d}-Before.raw").read_bytes()
        after = (prefix.parent / f"{ordinal:03d}-After.raw").read_bytes()
        mask = (prefix.parent / f"{ordinal:03d}-Contribution.mask").read_bytes()
        check(f"mask.size:{lane}:{ordinal}", w == 640 and h == 360 and m.get("bytesPerPixel") == "8" and
              len(before) == w * h * 8 and len(after) == w * h * 8 and len(mask) == w * h,
              f"{w}x{h} stride={m.get('bytesPerPixel')} lens={len(before)}/{len(after)}/{len(mask)}")
        recomputed = bytearray(w * h)
        changed = first = last = 0
        for i in range(w * h):
            off = i * 8
            if before[off:off + 6] != after[off:off + 6]:
                recomputed[i] = 1
                if changed == 0:
                    first = i
                last = i
                changed += 1
        check(f"mask.recompute:{lane}:{ordinal}", bytes(recomputed) == mask and changed == int(m.get("changed")) and
              changed == sum(mask) and first == int(m.get("firstPixel")) and last == int(m.get("lastPixel")),
              f"changed={changed} receipt={m.get('changed')} first={first} last={last}")
        by_lane.setdefault(lane, {})[ordinal] = mask
    for ordinal in range(4):
        same = by_lane["Noisy"][ordinal] == by_lane["Classic"][ordinal] == by_lane["RR"][ordinal]
        check(f"masks.sameFrameLanes:{ordinal}", same, f"Noisy/Classic/RR byte-equal={same}")
        # Proves the fixed particle probe is inside the same-frame contribution mask beyond
        # the prior Sponza-only transparent baseline; the coverage verdict itself uses only
        # this session's masks.
        prior = baseline / "masks" / "static" / "Classic" / f"{ordinal:03d}-Contribution.mask"
        if prior.is_file():
            old = prior.read_bytes()
            new = by_lane["Classic"][ordinal]
            if len(old) == len(new):
                extra = sum(1 for a, b in zip(new, old) if a and not b)
                missing = sum(1 for a, b in zip(new, old) if b and not a)
                check(f"particles.extraCoverage:{ordinal}", extra >= 500 and missing == 0,
                      f"extraPixels={extra} missingBaseline={missing}")
                metrics.setdefault("extraParticlePixels", {})[ordinal] = extra

    coverages = []
    for ordinal in range(4):
        cpath = root / f"Coverage-{ordinal:03d}.json"
        check(f"coverage.exists:{ordinal}", cpath.is_file(), str(cpath))
        data = json.loads(cpath.read_text(encoding="utf-8"))
        coverages.append(data)
        check(f"coverage.pass:{ordinal}", data.get("verdict") == "PASS",
              str(data))
        check(f"coverage.thresholds:{ordinal}", data.get("areaDeltaPoints", 99) <= 2.0 and
              data.get("retainRatio", 0) >= 0.98 and data.get("survived") is True and
              data.get("roi", {}).get("fullFrame") is True and
              data.get("roi", {}).get("width") == 640 and data.get("roi", {}).get("height") == 360,
              json.dumps(data.get("roi", {})))
    check("coverage.sameArea", all(d.get("coverageClassic") == d.get("coverageRR") and
          d.get("coverageClassic", 0) >= 0.02 for d in coverages),
          str([(d.get("coverageClassic"), d.get("coverageRR")) for d in coverages]))
    metrics["coverage"] = [{"ordinal": i, "coverageClassic": d.get("coverageClassic"),
                            "coverageRR": d.get("coverageRR"), "areaDeltaPoints": d.get("areaDeltaPoints"),
                            "retainRatio": d.get("retainRatio"), "verdict": d.get("verdict")}
                           for i, d in enumerate(coverages)]

    budget = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    sessions = {row.get("session") for row in budget}
    events = {}
    for row in budget:
        events[row.get("event")] = events.get(row.get("event"), 0) + 1
    evaluations = [row for row in budget if row.get("event") == "evaluateCall"]
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.limits", events.get("cameraFrame", 0) <= 2100 and events.get("evaluateCall", 0) == 4 and
          events.get("evaluateCall", 0) <= 700, str(events))
    check("budget.success", len(evaluations) == 4 and all(row.get("sdkResult") == 0 and
          row.get("receipt", {}).get("outcome") == "Success" for row in evaluations), "4 Success / sdkResult 0")
    release = receipt.find("release")
    last_receipt = evaluations[-1]["receipt"]
    check("release.exactAck", release is not None and int(release.get("lastWork")) == int(last_receipt["target"]) and
          int(release.get("target")) > int(release.get("lastWork")) and int(release.get("completed")) >= int(release.get("target")),
          f"release={release.attrib if release is not None else None} lastTarget={last_receipt['target']}")
    metrics.update({"session": next(iter(sessions)), "cameraFrames": events.get("cameraFrame"),
                    "evaluateCalls": events.get("evaluateCall"), "release": release.attrib if release is not None else None})

    log_text = (root / "Editor.log").read_text(encoding="utf-8", errors="replace")
    info_queue = [line for line in log_text.splitlines() if "GlxRR allocation InfoQueue" in line]
    check("d3d12.infoQueueWindows", len(info_queue) >= 4, str(len(info_queue)))
    check("d3d12.infoQueueZero", all("observedCorruption=0 observedError=0 observed708=0" in line for line in info_queue),
          "all windows observedError/Corruption/708 == 0")
    forbidden = [line for line in log_text.splitlines() if any(token in line for token in
                 ("Error 527", "severity=Error", "D3D12 Error", "observedError=1", "observedCorruption=1", "observed708=1"))]
    check("d3d12.noErrors", not forbidden, forbidden[:2])
    metrics["infoQueueWindows"] = len(info_queue)

    stop = ET.parse(root / "SdkStop.xml").getroot()
    check("sdkStop.shutdown", stop.get("shutdownResult") == "0" and stop.get("presentRestoreResult") == "0", str(stop.attrib))
    check("sdkStop.knownUnloadResidency", stop.get("unloadResult") == "1" and "nvngx_dlssd.dll" in (stop.get("unloadError") or ""),
          str(stop.attrib))
    control = ET.parse(root / "Control.xml").getroot()
    error_text = control.findtext("error") or ""
    check("control.onlyKnownUnloadError", control.get("result") == "Incomplete" and control.get("evaluate") == "4" and
          "nvngx_dlssd.dll" in error_text and "Exception" in error_text, error_text.splitlines()[0] if error_text else "")
    before = (root / "Protected.before.sha256").read_text(encoding="utf-8").splitlines()
    after = (root / "Protected.after.sha256").read_text(encoding="utf-8").splitlines()
    check("protected.unchanged", before == after and len(before) == 6, f"lines={len(before)}/{len(after)}")
    metrics["sdkStop"] = stop.attrib

    result = {
        "evidence": str(root), "verdict": "PASS" if all(c["pass"] for c in checks) else "FAIL",
        "scope": "Item5 fixed transparent HDRP particle probe + same-frame transparency masks; frozen coverage only; development SDK watermark unchanged",
        "checks": checks, "metrics": metrics,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"evidence: {root}",
        f"checks: {sum(1 for c in checks if c['pass'])}/{len(checks)} passed",
        f"session: {metrics['session']}",
        f"frames/evaluates: {metrics['cameraFrames']}/{metrics['evaluateCalls']}",
        f"particles: {fixture.get('particles') if fixture is not None else None} shader={fixture.get('shader') if fixture is not None else None}",
        f"coverage: {metrics['coverage']}",
        f"extraParticlePixels: {metrics.get('extraParticlePixels')}",
        f"InfoQueue windows: {metrics['infoQueueWindows']}; release: {metrics['release']}",
        f"sdk stop: {metrics['sdkStop']}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
