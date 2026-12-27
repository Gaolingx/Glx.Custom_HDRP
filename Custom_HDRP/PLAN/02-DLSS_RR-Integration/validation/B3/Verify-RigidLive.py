#!/usr/bin/env python3
"""Offline audit for the B3 live rigid RR session (single RR lane, 640x360)."""
import argparse
import hashlib
import json
import struct
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3RigidLive-20261227-3"


def parse_pair(value):
    return tuple(float(part) for part in value.split(","))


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
        "RigidLive.xml", "RigidReplay.xml", "RenderBudget.jsonl", "Editor.log",
        "SdkStop.xml", "Control.xml", "FirstRR.xml", "FirstRR.png",
        "Protected.before.sha256", "Protected.after.sha256",
    ]
    for name in required:
        check(f"exists:{name}", (root_dir / name).is_file(), str(root_dir / name))

    receipt = ET.parse(root_dir / "RigidLive.xml").getroot()
    check("receipt.stage", receipt.tag == "b2-capture" and receipt.get("stage") == "rigid",
          f"tag={receipt.tag} stage={receipt.get('stage')}")
    check("receipt.result", receipt.get("result") == "CapturedNotMeasured", str(receipt.attrib))
    check("receipt.sdkCalls", receipt.get("sdkCalls") == "60", receipt.get("sdkCalls"))
    registration = receipt.find("registration")
    check("registration", registration is not None and registration.get("generation") == "1" and
          int(registration.get("completed")) >= int(registration.get("target")), str(registration.attrib if registration is not None else None))
    samples = receipt.findall("rrSample")
    check("rrSample.count", len(samples) == 60, str(len(samples)))
    check("rrSample.allVerified", all(sample.get("sdkImageVerified") == "true" for sample in samples),
          str(sum(sample.get("sdkImageVerified") == "true" for sample in samples)))
    check("rrSample.resetOnlyFirst",
          samples[0].get("submittedReset") == "true" and
          all(sample.get("submittedReset") == "false" for sample in samples[1:]),
          f"resetTrue={sum(sample.get('submittedReset') == 'true' for sample in samples)}")
    check("rrSample.exposure", all(float(sample.get("actualExposure")) == 0.208333328 for sample in samples),
          samples[0].get("actualExposure"))

    runtime = receipt.findall("rigidRuntime")
    check("rigidRuntime.count", len(runtime) == 60, str(len(runtime)))
    check("rigidRuntime.constants",
          all(row.get("mvecScale") == "1,1" and row.get("motionVectorsJittered") == "false" and
              row.get("depthInverted") == "true" and row.get("depthJittered") == "true" for row in runtime),
          str(runtime[0].attrib))
    phases = set()
    max_offset_error = 0.0
    for row in runtime:
        jitter = parse_pair(row.get("jitter"))
        offset = parse_pair(row.get("jitterOffset"))
        raster = parse_pair(row.get("rasterOffset"))
        phases.add((round(jitter[0], 6), round(jitter[1], 6)))
        check("rigidRuntime.jitterNegation", offset == (-jitter[0], -jitter[1]),
              f"ordinal={row.get('ordinal')} jitter={jitter} offset={offset}")
        error = max(abs(-jitter[0] - raster[0]), abs(jitter[1] - raster[1]))
        max_offset_error = max(max_offset_error, error)
    check("rigidRuntime.jitterPhases", len(phases) == 32, str(len(phases)))
    check("rigidRuntime.rasterOffsetAgreement", max_offset_error < 1e-4, f"maxErrorPixels={max_offset_error}")
    check("rigidRuntime.cameraMoved",
          parse_pair(runtime[0].get("cameraPosition")) != parse_pair(runtime[-1].get("cameraPosition")),
          f"{runtime[0].get('cameraPosition')} -> {runtime[-1].get('cameraPosition')}")
    metrics.update({
        "jitterPhases": len(phases),
        "maxJitterRasterErrorPixels": max_offset_error,
        "firstJitter": parse_pair(runtime[0].get("jitter")),
        "lastJitter": parse_pair(runtime[-1].get("jitter")),
        "firstCameraPosition": parse_pair(runtime[0].get("cameraPosition")),
        "lastCameraPosition": parse_pair(runtime[-1].get("cameraPosition")),
        "mvecScale": runtime[0].get("mvecScale"),
        "motionVectorsJittered": runtime[0].get("motionVectorsJittered") == "true",
        "depthInverted": runtime[0].get("depthInverted") == "true",
        "depthJittered": runtime[0].get("depthJittered") == "true",
    })

    replay = ET.parse(root_dir / "RigidReplay.xml").getroot()
    check("replay.profile", replay.get("profile") == "295", str(replay.attrib))
    replayed = replay.findall("sample")
    check("replay.count", len(replayed) == 60, str(len(replayed)))
    first_probes = {p.get("name"): p for p in replayed[0].findall("probe")}
    last_probes = {p.get("name"): p for p in replayed[-1].findall("probe")}
    stationary_name, moving_name = "CVAL stationary probe", "CVAL moving probe"
    check("replay.probes", set(first_probes) == {stationary_name, moving_name}, str(sorted(first_probes)))
    stationary_first, stationary_last = parse_pair(first_probes[stationary_name].get("world")), parse_pair(last_probes[stationary_name].get("world"))
    moving_first, moving_last = parse_pair(first_probes[moving_name].get("world")), parse_pair(last_probes[moving_name].get("world"))
    stationary_delta = max(abs(a - b) for a, b in zip(stationary_first, stationary_last))
    moving_delta = max(abs(a - b) for a, b in zip(moving_first, moving_last))
    check("replay.stationaryFixed", stationary_delta == 0.0, f"delta={stationary_delta}")
    check("replay.movingProbeMoved", moving_delta > 0.4, f"delta={moving_delta}")
    check("replay.movingProbeCenterMoved",
          parse_pair(first_probes[moving_name].get("center")) != parse_pair(last_probes[moving_name].get("center")),
          f"{first_probes[moving_name].get('center')} -> {last_probes[moving_name].get('center')}")

    raw_dir = root_dir / "captures" / "rigid" / "rr"
    mv_hashes, depth_hashes = set(), set()
    mv_nonzero_min = None
    for ordinal, row in enumerate(replayed):
        depth_file = raw_dir / f"{ordinal:03d}-Depth.raw"
        mv_file = raw_dir / f"{ordinal:03d}-MV.raw"
        check(f"raw.exists:{ordinal}", depth_file.is_file() and mv_file.is_file(), str(raw_dir))
        depth, motion = depth_file.read_bytes(), mv_file.read_bytes()
        check(f"raw.size:{ordinal}", len(depth) == 640 * 360 * 4 and len(motion) == 640 * 360 * 4,
              f"depth={len(depth)} mv={len(motion)}")
        depth_hash = hashlib.sha256(depth).hexdigest()
        mv_hash = hashlib.sha256(motion).hexdigest()
        check(f"raw.hash:{ordinal}", depth_hash == row.get("DepthHash") and mv_hash == row.get("MVHash"),
              f"depthMatch={depth_hash == row.get('DepthHash')} mvMatch={mv_hash == row.get('MVHash')}")
        depth_hashes.add(depth_hash)
        mv_hashes.add(mv_hash)
        vals = struct.unpack("<" + "e" * (len(motion) // 2), motion)
        nonzero = sum(1 for i in range(len(vals) // 2) if vals[2 * i] != 0 or vals[2 * i + 1] != 0)
        mv_nonzero_min = nonzero if mv_nonzero_min is None else min(mv_nonzero_min, nonzero)
    check("raw.uniqueHashes", len(depth_hashes) == 60 and len(mv_hashes) == 60,
          f"depth={len(depth_hashes)} mv={len(mv_hashes)}")
    check("raw.mvNonzero", mv_nonzero_min > 0, f"minNonzeroPixels={mv_nonzero_min}")
    metrics.update({
        "stationaryProbeWorldDelta": stationary_delta,
        "movingProbeWorldDelta": moving_delta,
        "movingProbeWorldFirst": moving_first,
        "movingProbeWorldLast": moving_last,
        "mvUniqueHashes": len(mv_hashes),
        "depthUniqueHashes": len(depth_hashes),
        "mvMinNonzeroPixels": mv_nonzero_min,
        "rawFiles": sum(1 for p in raw_dir.iterdir() if p.is_file()),
    })

    budget = [json.loads(line) for line in (root_dir / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    sessions = {row.get("session") for row in budget}
    events = Counter(row.get("event") for row in budget)
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.cameraFrames", events["cameraFrame"] == 108, str(events))
    check("budget.evaluates", events["evaluateCall"] == 60, str(events))
    captures = [row for row in budget if row.get("event") == "capture"]
    check("budget.captures", len(captures) == 60 and all(row["lane"] == "RR" and
          row["capture"]["segment"] == "rigid" for row in captures), str(len(captures)))
    check("budget.captureGeometry", all(row["capture"]["inputSize"] == [640, 360] and
          row["capture"]["size"] == [640, 360] and row["capture"]["roi"] == [0, 0, 640, 360] for row in captures),
          "all 640x360 full-frame")
    evaluations = [row for row in budget if row.get("event") == "evaluateCall"]
    check("budget.allSdkSuccess", all(row.get("sdkResult") == 0 and row["receipt"]["outcome"] == "Success" and
          row["receipt"]["format"] == "R16G16B16A16_SFloat" for row in evaluations), "60 Success / sdkResult 0")
    end = [row for row in budget if row.get("event") == "end"]
    check("budget.end", len(end) == 1 and end[0].get("cameraFrames") == 108 and end[0].get("nativeEvaluateCalls") == 60,
          str(end))
    check("budget.limits", events["cameraFrame"] <= 2100 and events["evaluateCall"] <= 700,
          f"frames={events['cameraFrame']} evaluates={events['evaluateCall']}")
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
        "lastEvaluateReceipt": {k: last_receipt.get(k) for k in ("target", "boundary", "completed", "outcome", "reset")},
        "budgetLimits": {"cameraFrames": 2100, "nativeEvaluateCalls": 700},
    })

    log_text = (root_dir / "Editor.log").read_text(encoding="utf-8", errors="replace")
    info_queue = [line for line in log_text.splitlines() if "GlxRR allocation InfoQueue" in line]
    check("d3d12.infoQueueWindows", len(info_queue) == 60, str(len(info_queue)))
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
    check("control.cameraRenders", control.get("cameraRenders") == "108" and control.get("evaluate") == "60", str(control.attrib))
    error_text = control.findtext("error") or ""
    check("control.onlyKnownUnloadError", control.get("result") == "Incomplete" and "nvngx_dlssd.dll" in error_text and
          "Exception" in error_text, error_text.splitlines()[0] if error_text else "")
    first = ET.parse(root_dir / "FirstRR.xml").getroot()
    check("firstRr", first.get("sdkResult") == "0" and first.get("reset") == "true" and
          first.get("admission") == samples[0].get("admission"), str(first.attrib))
    execution_dir = root_dir / "execution" / first.get("admission")
    for name in ("BeforeNative.rgba16f", "BeforePost.rgba16f", "NativeOutput.rgba16f", "Fallback.rgba16f", "PostChainInput.rgba16f", "Final.png"):
        check(f"firstRr.readback:{name}", (execution_dir / name).is_file(), str(execution_dir))
    metrics["sdkStop"] = stop.attrib
    metrics["firstRr"] = first.attrib

    before = (root_dir / "Protected.before.sha256").read_text(encoding="utf-8").splitlines()
    after = (root_dir / "Protected.after.sha256").read_text(encoding="utf-8").splitlines()
    check("protected.unchanged", before == after and len(before) == 6, f"lines={len(before)}/{len(after)}")

    result = {
        "evidence": str(root_dir),
        "verdict": "PASS" if all(item["pass"] for item in checks) else "FAIL",
        "scope": "live rigid probe RR lane (single-lane), 640x360, fixed exposure; not a three-lane B2 session",
        "checks": checks,
        "metrics": metrics,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"evidence: {root_dir}",
        f"checks: {sum(1 for item in checks if item['pass'])}/{len(checks)} passed",
        f"session: {metrics['session']}",
        f"frames/evaluates: {metrics['cameraFrames']}/{metrics['evaluateCalls']} (success={metrics['success']})",
        f"rigid moving probe delta: {moving_delta:.6f}; stationary delta: {stationary_delta:.6f}",
        f"jitter phases: {len(phases)}; max jitter/raster offset error: {max_offset_error:.9g} px",
        f"first/last jitter: {metrics['firstJitter']} -> {metrics['lastJitter']}",
        f"raw depth/MV files: {metrics['rawFiles']} (hashes {len(depth_hashes)}/{len(mv_hashes)} unique); MV min nonzero pixels: {mv_nonzero_min}",
        f"InfoQueue windows: {len(info_queue)}; release: {release.attrib if release is not None else None}",
        f"sdk stop: {stop.attrib}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
