#!/usr/bin/env python3
"""Offline audit for the B3 DoF + independent UI ordering session."""
import argparse
import hashlib
import json
import struct
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

DEFAULT_EVIDENCE = r"E:/DLSSRR-Evidence/RR-B3DofUi-20261227-5"
LANES = ("Noisy", "Classic", "RR")
READBACKS = ("BeforeNative", "Fallback", "NativeOutput", "BeforePost", "PostChainInput")


def sha256_bytes(data):
    return hashlib.sha256(data).hexdigest()


def luminance8(raw, x, y, width):
    off = (y * width + x) * 4
    return (0.2126 * raw[off] + 0.7152 * raw[off + 1] + 0.0722 * raw[off + 2]) / 255.0


def luminance_half(values, x, y, width):
    off = (y * width + x) * 4
    lum = 0.2126 * values[off] + 0.7152 * values[off + 1] + 0.0722 * values[off + 2]
    lum = lum / (1.0 + lum)
    return lum ** (1.0 / 2.2)


def gradient_profile(at, rect, width, height):
    x0, y0, x1, y1 = rect
    total = 0.0
    count = 0
    low = 1e9
    high = -1e9
    for y in range(max(1, y0 + 1), min(height - 1, y1 - 1)):
        for x in range(max(1, x0 + 1), min(width - 1, x1 - 1)):
            center = at(x, y)
            low = min(low, center)
            high = max(high, center)
            total += abs(at(x + 1, y) - center) + abs(at(x, y + 1) - center)
            count += 1
    contrast = max(1e-6, high - low)
    return {"normalizedGradient": (total / count) / contrast, "meanGradient": total / count,
            "contrast": contrast, "min": low, "max": high}


def is_magenta8(raw, x, y, width):
    off = (y * width + x) * 4
    return raw[off] > 200 and raw[off + 2] > 200 and raw[off + 1] < 60


def is_magenta_half(values, x, y, width):
    off = (y * width + x) * 4
    return values[off] > 0.1 and values[off + 2] > 0.1 and values[off + 1] < 0.02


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

    required = [
        "B2Capture.xml", "FirstRR.xml", "FirstRR.png", "Control.xml", "SdkStop.xml",
        "RenderBudget.jsonl", "Editor.log", "Command.txt", "Env.txt", "DlssdModules.xml",
        "Dxgi.csv", "Lifecycle.csv", "sl.log", "Protected.before.sha256", "Protected.after.sha256",
        "Run-EditorHostControl.cs",
    ]
    for name in required:
        check(f"exists:{name}", (root / name).is_file(), str(root / name))

    receipt = ET.parse(root / "B2Capture.xml").getroot()
    check("receipt.stage", receipt.tag == "b2-capture" and receipt.get("stage") == "dofui",
          f"tag={receipt.tag} stage={receipt.get('stage')}")
    check("receipt.result", receipt.get("result") == "CapturedNotMeasured", str(receipt.attrib))
    check("receipt.sdkCalls", receipt.get("sdkCalls") == "2", receipt.get("sdkCalls"))

    fixture = receipt.find("dofUiFixture")
    check("fixture.exists", fixture is not None, "dofUiFixture receipt")
    fx = fixture.attrib if fixture is not None else {}
    check("fixture.uiCamera",
          fx.get("uiCullingMask") == str(1 << 30) and fx.get("uiClearColorMode") == "Color" and
          fx.get("uiBackgroundColor") == "0,0,0,0" and fx.get("uiComposite") == "AlphaOverAfterDof" and
          fx.get("canvasLayer") == "30" and fx.get("uiTargetWidth") == "640" and fx.get("uiTargetHeight") == "360",
          str(fx))
    focus = float(fx.get("focusDistance", "0"))
    check("fixture.dof",
          fx.get("dofMode") == "Manual" and abs(focus - 0.45) < 1e-3 and
          abs(float(fx.get("nearProbeDepth", "0")) - focus) < 1e-3 and
          abs(float(fx.get("farProbeDepth", "0")) - (focus + 0.90)) < 1e-3 and
          fx.get("targetWidth") == "640" and fx.get("targetHeight") == "360" and
          fx.get("uiRect") == "24,24,96,64" and fx.get("uiColor") == "1,0,1,1",
          f"focus={focus} near={fx.get('nearProbeDepth')} far={fx.get('farProbeDepth')}")
    width = int(fx.get("targetWidth", "640"))
    height = int(fx.get("targetHeight", "360"))
    near = tuple(int(v) for v in fx.get("nearProbeRect", "352,36,498,136").split(","))
    far = tuple(int(v) for v in fx.get("farProbeRect", "352,209,498,309").split(","))
    check("fixture.probeLayers",
          fx.get("probeLayer") == "0" and fx.get("cubeLayer") == "0", str(fx))

    registration = receipt.find("registration")
    check("registration",
          registration is not None and registration.get("generation") == "1" and
          int(registration.get("completed")) >= int(registration.get("target")),
          str(registration.attrib if registration is not None else None))
    samples = receipt.findall("rrSample")
    check("rrSample.count", len(samples) == 2, str(len(samples)))
    check("rrSample.verified",
          all(s.get("sdkImageVerified") == "true" and float(s.get("actualExposure")) == 0.208333328 for s in samples),
          str([s.attrib for s in samples]))
    check("rrSample.resetOnlyFirst",
          samples[0].get("submittedReset") == "true" and samples[1].get("submittedReset") == "false",
          f"first={samples[0].get('submittedReset')} second={samples[1].get('submittedReset')}")
    check("rrInput.static",
          len([r for r in receipt.findall("rrInput") if r.get("segment") == "static"]) == 2 and
          all(r.get("guards") == "1" and r.get("inputCalls") == "1" for r in receipt.findall("rrInput") if r.get("segment") == "static"),
          str([r.attrib for r in receipt.findall("rrInput")]))
    lane_rr = [e for e in receipt.findall("laneComplete") if e.get("segment") == "static" and e.get("lane") == "RR"]
    check("laneComplete.static", len(lane_rr) == 1 and lane_rr[0].get("evaluates") == "2",
          str([e.attrib for e in receipt.findall("laneComplete")]))

    ui_samples = receipt.findall("dofUiSample")
    check("dofUiSample.count", len(ui_samples) == 6, str(len(ui_samples)))
    check("dofUiSample.perLane",
          all(sum(1 for s in ui_samples if s.get("lane") == lane) == 2 for lane in LANES),
          str(Counter(s.get("lane") for s in ui_samples)))
    admissions = sorted({int(s.get("admission")) for s in ui_samples if s.get("lane") == "RR"})
    check("dofUiSample.admissions", admissions == [52, 53], str(admissions))
    check("dofUiSample.allClean", all(
        s.get("dofActive") == "true" and s.get("width") == "640" and s.get("height") == "360" and
        s.get("uiChanged") == "6144" and s.get("uiInside") == "6144" and s.get("uiOutside") == "0" and
        s.get("uiMinX") == "24" and s.get("uiMinY") == "272" and s.get("uiMaxX") == "119" and s.get("uiMaxY") == "335" and
        s.get("uiDisabledSceneRenderers") == "249" and s.get("mainCameraEnabled") == "false" and
        s.get("uiOverlayWidth") == "640" and s.get("uiOverlayHeight") == "360" and
        s.get("uiComposite") == "AlphaOverAfterDof"
        for s in ui_samples), str([s.attrib for s in ui_samples]))

    ui_x0, ui_y0 = 24, height - 24 - 64
    ui_x1, ui_y1 = ui_x0 + 96, ui_y0 + 64
    magenta_total = 0
    dof_metrics = {}
    rr_ordinal = 0
    for lane in LANES:
        for ordinal in range(2):
            folder = root / "dofui" / "static" / lane
            pre = (folder / f"{ordinal:03d}-PreUi.raw").read_bytes()
            overlay = (folder / f"{ordinal:03d}-UiOverlay.raw").read_bytes()
            post = (folder / f"{ordinal:03d}-PostUi.raw").read_bytes()
            check(f"uiRaw.size:{lane}:{ordinal}",
                  len(pre) == width * height * 4 and len(overlay) == width * height * 4 and len(post) == width * height * 4,
                  f"lens={len(pre)}/{len(overlay)}/{len(post)}")
            changed = inside = outside = 0
            bad_outside = bad_alpha = 0
            alpha_nonzero = []
            for y in range(height):
                for x in range(width):
                    off = (y * width + x) * 4
                    in_rect = ui_x0 <= x < ui_x1 and ui_y0 <= y < ui_y1
                    if pre[off:off + 3] != post[off:off + 3]:
                        changed += 1
                        if in_rect:
                            inside += 1
                        else:
                            outside += 1
                            bad_outside += 1
                    if overlay[off + 3] != 0:
                        alpha_nonzero.append((x, y))
                        if overlay[off + 3] != 255:
                            bad_alpha += 1
            check(f"uiRaw.diff:{lane}:{ordinal}",
                  changed == 6144 and inside == 6144 and outside == 0 and bad_outside == 0,
                  f"changed={changed} inside={inside} outside={outside} badOutside={bad_outside}")
            check(f"uiRaw.overlayRect:{lane}:{ordinal}", len(alpha_nonzero) == 6144 and bad_alpha == 0 and
                  min(p[0] for p in alpha_nonzero) == ui_x0 and max(p[0] for p in alpha_nonzero) == ui_x1 - 1 and
                  min(p[1] for p in alpha_nonzero) == ui_y0 and max(p[1] for p in alpha_nonzero) == ui_y1 - 1,
                  f"count={len(alpha_nonzero)} badAlpha={bad_alpha}")
            pre_magenta = sum(is_magenta8(pre, x, y, width) for y in range(height) for x in range(width))
            post_magenta = sum(is_magenta8(post, x, y, width) for y in range(ui_y0, ui_y1) for x in range(ui_x0, ui_x1))
            check(f"uiRaw.magenta:{lane}:{ordinal}", pre_magenta == 0 and post_magenta == 6144,
                  f"pre={pre_magenta} postRect={post_magenta}")
            magenta_total += post_magenta

            near_pre = gradient_profile(lambda x, y, raw=pre: luminance8(raw, x, y, width), near, width, height)
            far_pre = gradient_profile(lambda x, y, raw=pre: luminance8(raw, x, y, width), far, width, height)
            check(f"dofPre.probes:{lane}:{ordinal}",
                  near_pre["normalizedGradient"] > far_pre["normalizedGradient"] * 2.0,
                  f"near={near_pre['normalizedGradient']:.6f} far={far_pre['normalizedGradient']:.6f}")
            if lane == "RR":
                admission = str(admissions[rr_ordinal])
                rr_ordinal += 1
                for readback in READBACKS:
                    path = root / "execution" / admission / f"{readback}.rgba16f"
                    check(f"readback.exists:{admission}:{readback}", path.is_file(), str(path))
                    data = path.read_bytes()
                    check(f"readback.size:{admission}:{readback}", len(data) == width * height * 8,
                          f"bytes={len(data)}")
                    values = struct.unpack("<" + str(width * height * 4) + "e", data)
                    mag_in_rect = sum(is_magenta_half(values, x, y, width)
                                      for y in range(ui_y0, ui_y1) for x in range(ui_x0, ui_x1))
                    mag_frame = sum(is_magenta_half(values, x, y, width) for y in range(height) for x in range(width))
                    check(f"readback.noUi:{admission}:{readback}", mag_in_rect == 0 and mag_frame == 0,
                          f"magInRect={mag_in_rect} magFrame={mag_frame}")
                    if readback == "PostChainInput":
                        near_chain = gradient_profile(lambda x, y, v=values: luminance_half(v, x, y, width), near, width, height)
                        far_chain = gradient_profile(lambda x, y, v=values: luminance_half(v, x, y, width), far, width, height)
                        near_keep = near_pre["normalizedGradient"] / near_chain["normalizedGradient"]
                        far_keep = far_pre["normalizedGradient"] / far_chain["normalizedGradient"]
                        check(f"dofOrder.chainProbes:{admission}",
                              far_chain["normalizedGradient"] >= near_chain["normalizedGradient"] * 0.8,
                              f"chain near={near_chain['normalizedGradient']:.6f} far={far_chain['normalizedGradient']:.6f}")
                        check(f"dofOrder.farBlurredAfterRR:{admission}",
                              far_keep <= 0.5 and near_keep >= 0.8,
                              f"nearKeep={near_keep:.4f} farKeep={far_keep:.4f}")
                        dof_metrics[admission] = {
                            "postChainInputNear": near_chain, "postChainInputFar": far_chain,
                            "preUiNear": near_pre, "preUiFar": far_pre,
                            "nearKeepRatio": near_keep, "farKeepRatio": far_keep,
                            "preUiFarToNear": far_pre["normalizedGradient"] / near_pre["normalizedGradient"],
                            "postChainFarToNear": far_chain["normalizedGradient"] / near_chain["normalizedGradient"],
                        }
            capture = (root / "captures" / "static" / lane.lower() / f"{ordinal:03d}-LDR.raw").read_bytes()
            check(f"capture.size:{lane}:{ordinal}", len(capture) == width * height * 4, str(len(capture)))
            check(f"capture.preUi:{lane}:{ordinal}", capture == pre,
                  f"captureHash={sha256_bytes(capture)} preHash={sha256_bytes(pre)}")
            if lane == "RR":
                check(f"capture.noUi:{ordinal}",
                      sum(is_magenta8(capture, x, y, width) for y in range(height) for x in range(width)) == 0,
                      "RR capture must remain pre-UI")
    metrics.update({"uiMarkerPixelsPerSample": 6144, "uiSamples": len(ui_samples),
                    "uiComposite": "AlphaOverAfterDof", "dofOrder": dof_metrics})

    budget = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
    sessions = {row.get("session") for row in budget}
    events = Counter(row.get("event") for row in budget)
    evaluations = [row for row in budget if row.get("event") == "evaluateCall"]
    captures = [row for row in budget if row.get("event") == "capture"]
    check("budget.singleSession", len(sessions) == 1, str(sessions))
    check("budget.limits", events.get("cameraFrame") == 67 and events.get("evaluateCall") == 2,
          str(events))
    check("budget.captures", len(captures) == 6, str(len(captures)))
    check("budget.success", len(evaluations) == 2 and all(row.get("sdkResult") == 0 and
          row.get("receipt", {}).get("outcome") == "Success" for row in evaluations),
          str([(row.get("sdkResult"), row.get("receipt", {}).get("outcome")) for row in evaluations]))
    release = receipt.find("release")
    last_receipt = evaluations[-1]["receipt"]
    check("release.exactAck", release is not None and int(release.get("lastWork")) == int(last_receipt["target"]) and
          int(release.get("target")) > int(release.get("lastWork")) and int(release.get("completed")) >= int(release.get("target")),
          f"release={release.attrib if release is not None else None} lastTarget={last_receipt['target']}")
    metrics.update({"session": next(iter(sessions)), "cameraFrames": events.get("cameraFrame"),
                    "evaluateCalls": events.get("evaluateCall"), "release": release.attrib if release is not None else None})

    log_text = (root / "Editor.log").read_text(encoding="utf-8", errors="replace")
    info_queue = [line for line in log_text.splitlines() if "GlxRR allocation InfoQueue" in line or "GlxRR retirement InfoQueue" in line]
    check("d3d12.infoQueueWindows", len(info_queue) >= 2, str(len(info_queue)))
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
    check("control.onlyKnownUnloadError", control.get("result") == "Incomplete" and control.get("evaluate") == "2" and
          "nvngx_dlssd.dll" in error_text and "Exception" in error_text,
          error_text.splitlines()[0] if error_text else "")
    first = ET.parse(root / "FirstRR.xml").getroot()
    check("firstRr.sdk", first.get("sdkResult") == "0" and first.get("admission") == "52", str(first.attrib))
    before = (root / "Protected.before.sha256").read_text(encoding="utf-8").splitlines()
    after = (root / "Protected.after.sha256").read_text(encoding="utf-8").splitlines()
    check("protected.unchanged", before == after and len(before) == 6, f"lines={len(before)}/{len(after)}")
    metrics["sdkStop"] = stop.attrib

    result = {
        "evidence": str(root), "verdict": "PASS" if all(c["pass"] for c in checks) else "FAIL",
        "scope": "B3 DoF after active RR + independent UI alpha-over final composite; UI excluded from RR input/DoF readbacks; fixed 640x360 output resolution; development SDK watermark unchanged",
        "checks": checks, "metrics": metrics,
    }
    lines = [
        f"verdict: {result['verdict']}",
        f"evidence: {root}",
        f"checks: {sum(1 for c in checks if c['pass'])}/{len(checks)} passed",
        f"session: {metrics['session']}",
        f"frames/evaluates: {metrics['cameraFrames']}/{metrics['evaluateCalls']}",
        f"ui: samples={metrics['uiSamples']} marker=96x64(x24..119,y272..335) composite={metrics['uiComposite']}",
        f"dofOrder: {json.dumps(metrics['dofOrder'], ensure_ascii=False)}",
        f"release: {metrics['release']}",
        f"sdk stop: {metrics['sdkStop']}",
    ]
    if args.json:
        Path(args.json).write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    if args.txt:
        Path(args.txt).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
