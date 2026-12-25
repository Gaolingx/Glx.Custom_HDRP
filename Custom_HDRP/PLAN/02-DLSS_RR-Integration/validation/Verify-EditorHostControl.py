import argparse
import csv
import hashlib
import json
import struct
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path


def require(condition, message):
    if not condition:
        raise ValueError(message)


def lifecycle(root):
    require((root / "ExitCode.txt").read_text().strip() == "0", "Editor did not exit successfully")
    result = ET.parse(root / "Control.xml").getroot()
    require(result.tag == "editor-host-control" and result.get("result") == "Completed", "control incomplete")
    frames = int(result.get("cameraRenders", "0"))
    require(result.get("evaluate") == "0" and 1 <= frames <= 96, "control limits not met")
    with (root / "Lifecycle.csv").open(newline="") as stream:
        rows = [(n, op, i, g, target, completed, count) for n, op, i, g, target, completed, count in csv.reader(stream)]
    require([row[1] for row in rows] == ["candidate", "open", "resize-request", "stop-fence", "close", "restore"],
            "incomplete lifecycle sequence")
    timestamps = [int(row[0]) for row in rows]
    require(timestamps == sorted(set(timestamps)), "invalid lifecycle timestamp order")
    generations = {int(row[3]) for row in rows}
    require(len(generations) == 1 and next(iter(generations)) > 0, "changed device generation")
    start, fence, close, restore = rows[1], *rows[3:]
    values = [int(start[4]), int(fence[4])]
    require(0 < values[0] < values[1], "fence targets did not advance")
    for row in (start, fence, close):
        require(int(row[4]) <= int(row[5]) < (1 << 64) - 1, "missing real fence completion")
    require(start[2] != fence[2] and fence[2:5] == close[2:5] and close[2:] == restore[2:], "changed stop identity")
    require(int(close[5]) >= int(fence[5]) and int(fence[6]) == int(close[6]) == frames, "invalid post-fence polling")
    return frames, timestamps, values


def audit_trace(rows, timestamps):
    opened = [r for r in rows if r["phase"] == "sdk-open"]
    closed = [r for r in rows if r["phase"] == "sdk-close"]
    require(len(opened) == len(closed) == 1, "missing or repeated common attach or detach")
    opened, closed = opened[0], closed[0]
    time = lambda r: int(r["qpc"])
    successful = lambda r: int(r["callHr"], 16) == 0
    require(successful(opened) and successful(closed), "common attach or detach failed")
    require(timestamps[0] < time(opened) < timestamps[1] < timestamps[2] < time(closed) < timestamps[3], "native and managed lifetimes disagree")

    groups = defaultdict(list)
    for row in rows:
        if row["phase"].startswith("common-"):
            require(row["target"] == "1" and row["depth"] == "1" and time(opened) < time(row) < time(closed),
                    "common forwarding outside selected window or SDK lifetime")
        if row["target"] == "1" and row["depth"] == "1":
            groups[int(row["sequence"])].append(row)
    presents, resizes, identities, present_counts = [], [], set(), []
    for seq, group in sorted(groups.items()):
        if not (any(r["phase"].startswith("common-") for r in group) or
                any(r["phase"] == "begin" and time(opened) < time(r) < time(closed) for r in group)):
            continue
        begin, end = group[0], group[-1]
        api = begin["api"]
        for row in group:
            identities.add(tuple(row[k] for k in ("pid", "tid", "identity", "hwnd", "root")))
            require(row["api"] == api and row["self"] == begin["self"] and row["vtable"] == begin["vtable"],
                    f"operation {seq}: entrypoint or chain changed")
        phases = [r["phase"] for r in group]
        require(time(begin) < time(end) and all(successful(r) for r in group), f"operation {seq}: failed DXGI or common call")
        if api == "ResizeBuffers":
            require(phases == ["begin", "common-resize", "end"], f"operation {seq}: unmatched resize")
            if (begin["width"], begin["height"]) != (end["width"], end["height"]):
                resizes.append((time(begin), time(end)))
            continue
        require(api == "Present1", f"operation {seq}: unexpected target API {api}")
        test = bool(int(begin["flags"]) & 1)
        expected = ["begin", "end"] if test else ["begin", "common-before", "common-after", "end"]
        require(phases == expected, f"operation {seq}: missing or duplicate common Present")
        require(all(int(r["countHr"], 16) == 0 for r in group), f"operation {seq}: unavailable present counter")
        before, after = int(begin["presentCount"]), int(end["presentCount"])
        require(after == (before + (not test)) % (1 << 32), f"operation {seq}: unexpected Present count delta")
        if not test:
            presents.append((time(begin), time(end)))
            present_counts.append((before, after))
    require(len(identities) == 1 and all(int(field, 16) != 0 for field in next(iter(identities))[2:]), "changed or missing target identity")
    require(all(a[1] == b[0] for a, b in zip(present_counts, present_counts[1:])), "gap in original Present1 counter")
    require(len(resizes) >= 1 and len(presents) == int(closed["a"]), "missing changed resize or mismatched common frame count")
    for resize in resizes:
        require(any(end < resize[0] for _, end in presents) and any(start > resize[1] for start, _ in presents),
                "no successful Present/common before and after resize")
    return len(presents), len(resizes)


def registration(root, frames, targets):
    result = ET.parse(root / "Registration.xml").getroot()
    require(result.tag == "editor-resource-registration" and result.get("active") == "Off" and
            result.get("outcome") == "NotSubmitted" and result.get("evaluate") == "0", "registration changed the RR route")
    with (root / "Lifecycle.csv").open(newline="") as stream:
        rows = list(csv.reader(stream))
    require(int(result.get("deviceGeneration", "0")) == int(rows[1][3]) and
            int(result.get("resourceGeneration", "0")) > 0 and int(result.get("ticket", "0")) > 0,
            "registration is missing device, resource or ticket identity")
    target, completed = (int(result.get(field, "0")) for field in ("target", "completed"))
    require(targets[0] < target <= completed < targets[1] and int(rows[2][6]) < int(result.get("cameraRenders", "0")) <= frames,
            "registration lacks its own completed fence within the SDK lifetime")
    return target


ALLOCATION_BUFFERS = ("BeforeNative", "Fallback", "NativeOutput", "BeforePost")
NOISY_BRANCHES = ("RTR", "RTAO", "SSGI", "RTGI", "RTSSS", "Shadow", "PunctualShadow", "AreaShadow")


def audit_noisy_input(root, receipt, uber, verified):
    def field(node, name):
        return int(node.attrib[name])

    require(all(receipt.get(key) == uber.get(key) for key in ("viewportId", "resourceGeneration", "allocationTicket", "cameraRender", "width", "height")) and
            field(receipt, "unityFrame") == field(uber, "beforePostFrame") and field(receipt, "calls") == 1,
            "composite source does not match the exact same-frame allocation")
    ids = [field(receipt, "sourceId"), field(receipt, "inputId"), field(uber, "nativeTextureId"), field(uber, "postTextureId")]
    require(0 not in ids and len(set(ids)) == len(ids), "composite source aliases another allocation operand")
    require(receipt.get("sourceFormat") == receipt.get("inputFormat") == "R16G16B16A16_SFloat", "not native FP16 source/input")
    files = ("HdrCompositeSource.rgba16f", "InputColor.rgba16f")
    require(set(files) <= verified, "missing manifest-backed independent composite or real InputColor")
    source, actual = [(root / name).read_bytes() for name in files]
    pixels = field(receipt, "width") * field(receipt, "height")
    require(len(source) == len(actual) == pixels * 8 and source == actual,
            "real InputColor differs from independently read HDR composite")
    require(all(bits & 0x7c00 != 0x7c00 for (bits,) in struct.iter_unpack("<H", source)) and
            any(source[i:i + 6] != source[:6] for i in range(8, len(source), 8)), "nonfinite or constant composite")
    require([node.tag for node in receipt] == ["branches", "branches"], "expected exactly two branch receipts")
    noisy, classic = receipt
    require(noisy.get("mode") == "NoisyCaptureOverride" and classic.get("mode") == "Classic" and
            field(noisy, "cameraRender") == field(receipt, "cameraRender") < field(classic, "cameraRender") and
            field(noisy, "unityFrame") == field(receipt, "unityFrame") < field(classic, "unityFrame"),
            "missing exact same-frame override or separate Classic comparison")
    for group in (noisy, classic):
        require(tuple(node.tag for node in group) == NOISY_BRANCHES, "incomplete, duplicate or unexpected branch receipts")
        for node in group:
            expected = group is noisy and node.tag not in ("SSGI", "AreaShadow")
            require(node.get("noisy") == str(expected).lower(), f"unexpected {node.tag} override")
            counters = [int(value) for key, value in node.attrib.items()
                        if key not in ("noisy", "indirectDiffuseRoute", "predictedIndirectDiffuseRoute", "antialiasing")]
            require(all(count >= 0 for count in counters), f"invalid {node.tag} count")
            if group is noisy:
                require(all(field(node, key) == 0 for key in ("denoiseCalls", "temporalDispatches", "historyCopyDispatches", "diffuseDispatches", "upscaleCalls")),
                        f"{node.tag} filtered, accumulated history or upscaled the noisy frame")
        ssgi = group.find("SSGI")
        require(field(ssgi, "indirectDiffuseSelections") == 1 and ssgi.get("indirectDiffuseRoute") == "Off" and
                ssgi.get("antialiasing") == "None" and field(ssgi, "dispatches") == 0, "historical GI, AA or missing route observation")
    require(noisy.find("SSGI").get("predictedIndirectDiffuseRoute") == "Off", "preflight did not exclude historical SSGI")
    for group in (noisy, classic):
        rtr, rtao = group.find("RTR"), group.find("RTAO")
        require(all(field(node, "dispatches") == 1 for node in (rtr, rtao)) and
                field(rtr, "rtrAdjustWeightDispatches") == field(rtao, "rtaoComposeDispatches") == 1,
                "missing actual RTR direction/weight or RTAO trace/compose commands")
        for node in list(group)[3:]:
            require(all(int(value) == 0 for key, value in node.attrib.items() if key != "noisy"),
                    f"{node.tag} unexpectedly participated in this fixture")
    for group, expected in ((noisy, 0), (classic, 1)):
        rtr, rtao = group.find("RTR"), group.find("RTAO")
        require(all(field(rtr, key) == expected for key in ("denoiseCalls", "rtrTemporalDispatches", "rtrHistoryCopyDispatches")) and
                field(rtr, "rtrUpscaleDispatches") == 0 and field(rtao, "denoiseCalls") == expected and
                field(rtao, "temporalDispatches") == field(rtao, "historyCopyDispatches") == expected,
                "no observed Classic history contrast or unresolved noisy history")
    return {"scope": "NoisyCaptureOverride on the dedicated allocation camera; not active RR",
            "identicalRgba16fPixels": pixels, "cameraRender": field(receipt, "cameraRender"),
            "unityFrame": field(receipt, "unityFrame"), "allocationTicket": field(receipt, "allocationTicket"),
            "classicControlRender": field(classic, "cameraRender"), "participatingRayEffects": ["RTR", "RTAO"],
            "indirectDiffuseRoute": "Off", "aa": "None"}


def audit_allocation(root, verified, require_uber=False, require_noisy=False, require_unknown=False, prefix="", frame_control=False):
    required = {prefix + "Allocation.xml", *(prefix + name + ".rgba16f" for name in ALLOCATION_BUFFERS)}
    require(required <= verified, f"missing {prefix}allocation evidence")
    result = ET.parse(root / (prefix + "Allocation.xml")).getroot()
    control = ET.parse(root / "Control.xml").getroot()
    require(result.tag == "editor-resource-allocation" and control.tag == "editor-host-control" and
            result.get("evaluate") == control.get("evaluate") == "0" and result.get("active") == "Off" and
            result.get("outcome") == "NotSubmitted" and result.get("colorBufferFormat") == "R16G16B16A16",
            "not an inactive FP16 allocation control")
    with (root / "Lifecycle.csv").open(newline="") as stream:
        rows = list(csv.reader(stream))
    require([row[1] for row in rows[:3]] == ["candidate", "open", "resize-request"], "missing SDK open or resize")
    require(int(rows[2][6]) < int(result.attrib["cameraRenders"]) <= int(control.attrib["cameraRenders"]) <= 96,
            "allocation outside the camera-render budget")
    tags = ["registration", "allocation", "release", "copyReadback"]
    has_uber = result.find("uberInput") is not None
    require(not require_uber or has_uber, "missing actual Uber input receipt")
    if has_uber:
        tags.append("uberInput")
        require(prefix + "UberInput.rgba16f" in verified, "actual Uber input not in evidence manifest")
    noisy = result.find("noisyInput")
    require(not require_noisy or noisy is not None, "missing assembled noisy InputColor receipt")
    if noisy is not None:
        require(has_uber, "no exact allocation frame to check noisy InputColor against")
        tags.append("noisyInput")
    unknown = result.find("unknownHandoff")
    require(not require_unknown or unknown is not None, "missing suppressed-acknowledgment handoff receipt")
    if unknown is not None:
        require(has_uber and noisy is None and "ManagedOutput.rgba16f" not in verified,
                "unknown handoff cannot use managed fallback or another allocation control")
        tags.append("unknownHandoff")
    if frame_control:
        tags.append("frameControl")
        require(result.get("control") == "ThreeTicketDryRun" and has_uber and noisy is None and unknown is None and
                "ManagedOutput.rgba16f" not in verified, "not an isolated three-ticket Native fallback")
    require([node.tag for node in result] == tags, "missing or duplicate allocation evidence receipt")
    reg, alloc, release, shape = result[:4]
    def field(node, name):
        return int(node.attrib[name])

    require(0 < field(reg, "deviceGeneration") == int(rows[1][3]) and field(reg, "viewportId") > 0 and
            field(reg, "resourceGeneration") > 0 and field(reg, "ticket") > 0 and
            0 < field(alloc, "handle") == field(release, "handle"), "invalid generation or handle")
    create, allocate, retire = field(alloc, "createTicket"), field(alloc, "ticket"), field(release, "ticket")
    require(0 < create < allocate < retire, "invalid batch or release ticket order")
    reg_target, reg_done = field(reg, "target"), field(reg, "completed")
    target, boundary, done = (field(alloc, name) for name in ("target", "boundary", "completed"))
    release_target, release_done = field(release, "target"), field(release, "completed")
    require(0 < int(rows[1][4]) <= int(rows[1][5]) < reg_target <= reg_done < target <= boundary <= done <
            release_target <= release_done < (1 << 64) - 1 and field(release, "lastWork") == target,
            "missing or inconsistent real GPU fence completion")
    for row in rows[3:]:
        if row[1] == "stop-fence":
            require(release_done < int(row[4]), "retirement not fenced before SDK stop")
    sdk = (field(alloc, "sdkResult"), field(alloc, "sdkCode"))
    if frame_control:
        require(result.get("result") == "Completed" and sdk == (1, -1), "dry-run work was not explicitly skipped by the SDK gate")
    else:
        require(result.get("result") == ("Completed" if sdk == (0, 0) else "SdkFailed"), "SDK result disagrees with receipt")
    width, height = field(shape, "width"), field(shape, "height")
    require(width > 0 and height > 0, "invalid FP16 ROI")
    pixels = width * height
    before, fallback, native, post = [(root / f"{prefix}{name}.rgba16f").read_bytes() for name in ALLOCATION_BUFFERS]
    require(all(len(raw) == pixels * 8 for raw in (before, fallback, native, post)), "incorrect FP16 ROI byte length")
    require(not any(before), "pre-Native output sentinel is not zero")
    require(all(bits & 0x7c00 != 0x7c00 for (bits,) in struct.iter_unpack("<H", fallback)), "nonfinite fallback")
    require(any(fallback[i:i + 6] != fallback[:6] for i in range(8, len(fallback), 8)) and native == fallback,
            "Native output does not match a spatially varying fallback bit-for-bit")
    require(post == native, "HDRP BeforePost input does not match Native output bit-for-bit")
    report = {"scope": "dedicated Editor allocation/retirement and BeforePost pixels only",
              "sdkAllocateResult": sdk, "sdkEvaluate": 0, "fenceTargets": [reg_target, target, boundary, release_target],
              "identicalRgba16fPixels": pixels, "sdkShutdownOrD3d12CleanlinessVerified": False}
    if has_uber:
        uber = result[4]
        require(field(uber, "viewportId") == field(reg, "viewportId") and
                field(uber, "resourceGeneration") == field(reg, "resourceGeneration") and
                field(uber, "allocationTicket") == allocate, "Uber does not match the registered allocation ticket")
        render = field(uber, "cameraRender")
        require(int(rows[2][6]) < render <= field(result, "cameraRenders") and
                0 <= field(uber, "beforePostFrame") == field(uber, "uberFrame") and
                field(uber, "beforePostCalls") == field(uber, "uberCalls") == 1, "Uber witness is not a unique same-frame dispatch")
        native_id, source_id, uber_id = (field(uber, name) for name in ("nativeTextureId", "postTextureId", "uberTextureId"))
        require(native_id != 0 and source_id != 0 and native_id != source_id == uber_id,
                "Uber did not bind the distinct HDRP post source")
        require(uber.get("format") == "R16G16B16A16_SFloat" and
                (field(uber, "width"), field(uber, "height")) == (width, height), "invalid Uber input ROI or format")
        require((root / (prefix + "UberInput.rgba16f")).read_bytes() == post, "actual Uber input pixels differ from HDRP post source")
        report["scope"] = "dedicated Editor allocation/retirement and actual Uber input pixels only"
        report["allocationUberInput"] = {"cameraRender": render, "unityFrame": field(uber, "uberFrame"),
                                        "allocationTicket": allocate, "identicalRgba16fPixels": pixels}
        if unknown is not None:
            require(sdk == (0, 0) and unknown.get("control") == "SuppressManagedAcknowledgment" and
                    unknown.get("preFence") == "UnknownPinnedReleaseRejected" and
                    unknown.get("postFence") == "FencedPinned" and
                    unknown.get("retirement") == "ReleaseAcknowledgedUnpinned" and field(unknown, "entries") == 1,
                    "unknown handoff did not resolve and retire exactly once")
            require(field(unknown, "handle") == field(alloc, "handle") and
                    (field(unknown, "createTicket"), field(unknown, "allocationTicket"), field(unknown, "releaseTicket")) ==
                    (create, allocate, retire) and field(unknown, "viewportId") == field(reg, "viewportId") and
                    field(unknown, "resourceGeneration") == field(reg, "resourceGeneration") and
                    (field(unknown, "cameraRender"), field(unknown, "unityFrame")) == (render, field(uber, "uberFrame")),
                    "unknown handoff identity does not match original work, actual Uber frame and retirement")
            report["unknownHandoff"] = {"control": "suppressed managed acknowledgment, not a Unity exception",
                                        "unitySubmissionEntries": 1, "tickets": [create, allocate, retire],
                                        "cameraRender": render, "unityFrame": field(uber, "uberFrame")}
        if noisy is not None:
            report["noisyInput"] = audit_noisy_input(root, noisy, uber, verified)
            require(field(noisy[1], "cameraRender") <= field(result, "cameraRenders"), "Classic control exceeded allocation render count")
    if frame_control:
        dry = result[-1]
        evaluate = field(dry, "evaluateTicket")
        require(allocate + 1 == evaluate and evaluate < retire and field(dry, "frameIndex") > 0 and
                field(dry, "unityFrame") == field(result.find("uberInput"), "uberFrame") and
                field(dry, "entries") == 1 and field(dry, "sdkCalled") == 0 and
                dry.get("nativeOutcome") == "SpatialFallback", "three-ticket receipt is not the same Uber frame or was replayed")
        report["scope"] = "dedicated Editor three-ticket zero-evaluate Native fallback and actual Uber input"
        report["dryRunTickets"] = [create, allocate, evaluate, retire]
        report["frameIndex"] = field(dry, "frameIndex")
        del report["sdkAllocateResult"]
        report["sdkAllocateCalled"] = 0
    return report


def audit_allocation_infoqueue(lines, registration, allocation, sdk_viewport=None):
    prefix = "[GlxRR allocation InfoQueue] "
    reports = [line[len(prefix):].strip() for line in lines if line.startswith(prefix)]
    require(len(reports) == 1, "expected exactly one allocation InfoQueue report")
    tokens = reports[0].split()
    fields = dict(token.split("=", 1) for token in tokens)
    require(len(fields) == len(tokens), "duplicate InfoQueue fields")
    require(fields["generation"] == registration["deviceGeneration"], "InfoQueue device generation mismatch")
    for label in ("ticket", "target", "boundary", "completed"):
        require(fields[label] == allocation[label], f"InfoQueue report does not match allocation {label}")
    require(fields["status"] == "complete" and fields["reason"] == "none",
            f"allocation InfoQueue incomplete: {fields['reason']}")
    require(fields.get("source") == "callback_ignore_filters", "no unfiltered message callback evidence")
    total = int(fields["observedTotal"])
    require(total >= 0 and all(fields[name] == "0" for name in ("observedCorruption", "observedError", "observed708")) and
            not any(line.startswith("[GlxRR allocation InfoQueue message] ") for line in lines),
            "allocation window contains D3D12 corruption, errors or ID 708, or inconsistent message counts")
    result = {"scope": "device-wide from allocation callback registration through completed post-boundary fence",
              "observedMessages": total, "corruption": 0, "error": 0, "id708": 0}
    if sdk_viewport is not None:
        require(int(fields.get("sdkViewport", "0")) == sdk_viewport and fields.get("sdkReset") == "1",
                "SDK bootstrap did not accept reset for the matching generation viewport")
        result.update(sdkViewport=sdk_viewport, sdkReset=True)
    return result


def audit_allocation_resize(root, verified):
    require({"Editor.log", "sl.log"} <= verified, "missing resize Native or SDK log")
    prefixes = ("", "Rebuilt-")
    stages = [audit_allocation(root, verified, require_uber=True, prefix=prefix) for prefix in prefixes]
    receipts = [ET.parse(root / (prefix + "Allocation.xml")).getroot() for prefix in prefixes]
    first, second = receipts
    require(all(stage["sdkAllocateResult"] == (0, 0) for stage in stages), "SDK allocation failed before or after resize")
    require(second.get("samePipeline") == "true" and all(len(r) == 5 for r in receipts),
            "resize did not preserve the HDRP instance or used another control")
    def value(node, key):
        return int(node.attrib[key])

    require(value(first[0], "viewportId") == value(second[0], "viewportId") and
            value(first[0], "deviceGeneration") == value(second[0], "deviceGeneration") and
            value(first[0], "resourceGeneration") < value(second[0], "resourceGeneration") and
            value(first[0], "ticket") < value(second[0], "ticket"), "invalid resized registration identity")
    require(value(first[2], "completed") < value(second[0], "target") and
            value(first[2], "ticket") < value(second[1], "createTicket") and
            value(first[1], "handle") < value(second[1], "handle"), "reused Native identity or rebuilt before old release")
    require(value(first, "hostAckCameraRender") < value(second, "registrationCameraRender") and
            value(first, "outputTargetId") != value(second, "outputTargetId") and
            value(first[4], "nativeTextureId") != value(second[4], "nativeTextureId"),
            "new resources appeared before host ACK or reused old targets")
    log = (root / "Editor.log").read_text(encoding="utf-8", errors="replace").splitlines()
    sdk_log = (root / "sl.log").read_text(encoding="utf-8", errors="replace").splitlines()
    info_prefix = "[GlxRR allocation InfoQueue] "
    info_rows = [line for line in log if line.startswith(info_prefix)]
    require(len(info_rows) == 2, "expected exactly two allocation InfoQueue windows")
    other_rows = [line for line in log if not line.startswith(info_prefix)]
    sdk_releases = [i for i, line in enumerate(sdk_log) if "[slFreeResources] Releasing DLSSDContext instance id " in line]
    require(len(sdk_releases) == 2, "expected one SDK release per generation")
    prior_release = -1
    for receipt, stage, size, info, sdk_release in zip(receipts, stages, ((640, 360), (768, 432)), info_rows, sdk_releases):
        reg, alloc, release, shape, uber = receipt
        width, height = size
        require((value(shape, "width"), value(shape, "height")) == size and value(receipt, "outputTargetId") != 0 and
                0 < value(receipt, "registrationCameraRender") < value(uber, "cameraRender") <=
                value(receipt, "hostAckCameraRender") <= value(receipt, "cameraRenders"), "incorrect resize ROI or receipt order")
        viewport = value(alloc, "handle")
        stage["allocationInfoQueue"] = audit_allocation_infoqueue(other_rows + [info], reg.attrib, alloc.attrib, viewport)
        creation = f"Created DLSSDContext feature ({width},{height})(optimal) -> ({width},{height}) for viewport {viewport}"
        created_at = [i for i, line in enumerate(sdk_log) if line.split("] ")[-1] == creation]
        require(len(created_at) == 1 and prior_release < created_at[0] < sdk_release,
                "SDK did not log creation at the expected resize dimensions between releases")
        prior_release = sdk_release
        stage.update(resourceGeneration=value(reg, "resourceGeneration"), outputSize=size, hostAckCameraRender=value(receipt, "hostAckCameraRender"))
    return {"scope": "same HDRP camera, two allocation-only generations with retire-before-rebuild",
            "sdkEvaluate": 0, "generations": stages, "sdkShutdownOrD3d12CleanlinessVerified": False}


def audit_cancelled_allocation(root, verified):
    names = ("BeforeNative", "Fallback", "ManagedOutput", "BeforePost", "UberInput")
    require({"CancelledAllocation.xml", "Editor.log", *(name + ".rgba16f" for name in names)} <= verified,
            "missing cancellation evidence")
    require(not ({"Allocation.xml", "NativeOutput.rgba16f"} & verified), "cancellation published Native allocation evidence")
    receipt = ET.parse(root / "CancelledAllocation.xml").getroot()
    control = ET.parse(root / "Control.xml").getroot()
    require(receipt.tag == "editor-resource-allocation" and receipt.get("result") == "CancelledNeverHanded" and
            receipt.get("colorBufferFormat") == "R16G16B16A16" and receipt.get("active") == "Off" and
            receipt.get("outcome") == "NotSubmitted" and receipt.get("evaluate") == control.get("evaluate") == "0",
            "not an inactive, cancelled FP16 allocation")
    require([child.tag for child in receipt] == ["registration", "cancelled"], "unexpected or missing cancellation receipts")
    reg, cancel = receipt
    value = lambda node, key: int(node.attrib[key])
    with (root / "Lifecycle.csv").open(newline="") as stream:
        rows = list(csv.reader(stream))
    require([row[1] for row in rows[:3]] == ["candidate", "open", "resize-request"], "missing SDK open or resize")
    require(0 < value(reg, "deviceGeneration") == int(rows[1][3]) and value(reg, "viewportId") > 0 and
            value(reg, "resourceGeneration") > 0 and value(reg, "ticket") > 0 and value(cancel, "handle") > 0 and
            0 < value(cancel, "createTicket") < value(cancel, "allocationTicket"), "invalid cancelled batch identity")
    reg_target, reg_done = (value(reg, key) for key in ("target", "completed"))
    target, done = (value(cancel, key) for key in ("target", "completed"))
    require(0 < int(rows[1][4]) <= int(rows[1][5]) < reg_target <= reg_done < target <= done < (1 << 64) - 1,
            "no real post-fallback fence before lease return")
    for row in rows[3:]:
        if row[1] == "stop-fence":
            require(done < int(row[4]), "cancelled lease not drained before SDK stop")
    require(int(rows[2][6]) < value(cancel, "cameraRender") <= value(receipt, "cameraRenders") <= value(control, "cameraRenders") <= 96 and
            0 <= value(cancel, "beforePostFrame") == value(cancel, "uberFrame") and value(cancel, "beforePostCalls") == value(cancel, "uberCalls") == 1,
            "not a unique same-frame managed fallback")
    output, post, uber = (value(cancel, key) for key in ("outputId", "postId", "uberId"))
    width, height = value(cancel, "width"), value(cancel, "height")
    require(output != 0 and post != 0 and output != post == uber and width > 0 and height > 0 and
            cancel.get("format") == "R16G16B16A16_SFloat", "wrong Uber texture identity, format or ROI")
    before, fallback, output, post, uber = [(root / (name + ".rgba16f")).read_bytes() for name in names]
    pixels = width * height
    require(all(len(raw) == pixels * 8 for raw in (before, fallback, output, post, uber)) and not any(before) and
            fallback == output == post == uber, "managed fallback pixels did not replace the sentinel and reach actual Uber")
    require(all(bits & 0x7c00 != 0x7c00 for (bits,) in struct.iter_unpack("<H", fallback)) and
            any(fallback[i:i + 6] != fallback[:6] for i in range(8, len(fallback), 8)), "nonfinite or constant fallback")
    with (root / "Editor.log").open(encoding="utf-8", errors="replace") as stream:
        require(not any(line.startswith("[GlxRR allocation InfoQueue]") for line in stream), "unexpected Native allocation callback")
    return {"scope": "dedicated Editor never-handed cancellation and same-frame managed fallback only", "sdkEvaluate": 0,
            "allocationTicket": value(cancel, "allocationTicket"), "fallbackFence": [target, done],
            "identicalRgba16fPixels": pixels, "sdkShutdownOrD3d12CleanlinessVerified": False}


def verify(root, require_registration=False, allocation_only=False, allocation_infoqueue=False, allocation_uber=False,
           allocation_noisy=False, cancelled_allocation=False, allocation_unknown=False, allocation_resize=False, frame_control=False):
    allocation_uber = allocation_uber or allocation_noisy or allocation_unknown or frame_control
    allocation_infoqueue = allocation_infoqueue or allocation_uber
    verified = set()
    for line in (root / "Evidence.sha256").read_text().splitlines():
        digest, name = line.split(maxsplit=1)
        require(Path(name).name == name and name not in verified, "invalid or duplicate evidence manifest path")
        require(hashlib.sha256((root / name).read_bytes()).hexdigest() == digest, f"hash mismatch: {name}")
        verified.add(name)
    required = {"ExitCode.txt", "Control.xml", "Lifecycle.csv", "Dxgi.csv", "Protected.before.sha256",
                "Protected.after.sha256", "CloneProtected.before.sha256", "CloneProtected.after.sha256"}
    if require_registration or (root / "Registration.xml").exists():
        required.add("Registration.xml")
    has_allocation = allocation_only or allocation_infoqueue or (root / "Allocation.xml").exists()
    if has_allocation:
        required.update({"Allocation.xml", *(f"{name}.rgba16f" for name in ALLOCATION_BUFFERS)})
    if allocation_infoqueue:
        required.add("Editor.log")
    if frame_control:
        required.add("RenderBudget.jsonl")
    require(required <= verified, f"evidence manifest missing {sorted(required - verified)}")
    for prefix in ("Protected", "CloneProtected"):
        require((root / f"{prefix}.before.sha256").read_bytes() == (root / f"{prefix}.after.sha256").read_bytes(),
                f"protected file changed: {prefix}")
    require((root / "Protected.before.sha256").read_bytes() == (root / "CloneProtected.before.sha256").read_bytes(), "clone did not match source")
    if cancelled_allocation:
        return audit_cancelled_allocation(root, verified)
    if allocation_resize:
        return audit_allocation_resize(root, verified)
    if allocation_only or allocation_infoqueue:
        report = audit_allocation(root, verified, require_uber=allocation_uber, require_noisy=allocation_noisy,
                                  require_unknown=allocation_unknown, frame_control=frame_control)
        if allocation_infoqueue:
            if not frame_control:
                require(report["sdkAllocateResult"] == (0, 0), "SDK allocation failed")
            receipt = ET.parse(root / "Allocation.xml").getroot()
            with (root / "Editor.log").open(encoding="utf-8", errors="replace") as stream:
                report["allocationInfoQueue"] = audit_allocation_infoqueue(list(stream), receipt[0].attrib, receipt[1].attrib)
        if frame_control:
            from runpy import run_path
            audit = run_path(str(Path(__file__).with_name("Audit-RRRunBudget.py")))["audit"]
            rows = [json.loads(line) for line in (root / "RenderBudget.jsonl").read_text(encoding="utf-8").splitlines()]
            budget = audit(rows, "editor-control", True)
            control = ET.parse(root / "Control.xml").getroot()
            uber = report["allocationUberInput"]
            require(budget["cameraFrames"] == int(control.attrib["cameraRenders"]) and
                    any(row["event"] == "cameraFrame" and row["frame"] == uber["cameraRender"] and
                        row["unityFrame"] == uber["unityFrame"] for row in rows), "Uber frame is missing from the real render ledger")
            report["renderBudget"] = budget
        return report
    frames, timestamps, targets = lifecycle(root)
    with (root / "Dxgi.csv").open(newline="") as stream:
        presents, resizes = audit_trace(list(csv.DictReader(stream)), timestamps)
    report = {"scope": "dedicated Editor target window only", "hdrpCameraRenders": frames, "sdkEvaluate": 0,
              "targetPresent1WithCommon": presents, "changedResizeBuffersWithCommon": resizes, "sdkFenceTargets": targets}
    if "Registration.xml" in required:
        report["unpublishedRegistrationFence"] = registration(root, frames, targets)
    if has_allocation:
        report["allocation"] = audit_allocation(root, verified)
        require(report["allocation"]["sdkAllocateResult"] == (0, 0), "SDK allocation failed")
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("evidence", type=Path)
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--registration", action="store_true")
    modes.add_argument("--allocation-only", action="store_true")
    modes.add_argument("--allocation-infoqueue", action="store_true")
    modes.add_argument("--allocation-uber", action="store_true")
    modes.add_argument("--allocation-noisy", action="store_true")
    modes.add_argument("--cancelled-allocation", action="store_true")
    modes.add_argument("--allocation-unknown", action="store_true")
    modes.add_argument("--allocation-resize", action="store_true")
    modes.add_argument("--frame-control", action="store_true")
    args = parser.parse_args()
    try:
        print(json.dumps(verify(args.evidence, args.registration, args.allocation_only, args.allocation_infoqueue,
                                args.allocation_uber, args.allocation_noisy, args.cancelled_allocation,
                                args.allocation_unknown, args.allocation_resize, args.frame_control), indent=2))
    except (OSError, ValueError, KeyError, ET.ParseError) as error:
        parser.exit(1, f"Incomplete evidence: {error}\n")
