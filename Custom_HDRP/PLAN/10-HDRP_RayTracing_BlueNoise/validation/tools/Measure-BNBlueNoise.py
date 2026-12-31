"""BN-B3 offline sampler metrics in pure Python stdlib."""
import hashlib
import json
import math
import struct
import zlib
from pathlib import Path

SIZE = 256
NPIX = SIZE * SIZE
FRAMES = 33


def pearson(xs, ys):
    pairs = [(x, y) for x, y in zip(xs, ys) if x is not None and y is not None]
    n = len(pairs)
    if n < 16:
        return None
    mx = sum(p[0] for p in pairs) / n
    my = sum(p[1] for p in pairs) / n
    vx = sum((p[0] - mx) ** 2 for p in pairs)
    vy = sum((p[1] - my) ** 2 for p in pairs)
    if vx <= 1e-20 or vy <= 1e-20:
        return None
    cov = sum((p[0] - mx) * (p[1] - my) for p in pairs)
    return cov / math.sqrt(vx * vy)


def load_channel(raw_dir, tmpl, kind):
    raws, primary, secondary, masks, bpp = [], [], [], [], 1
    for s in range(FRAMES):
        b = (raw_dir / (tmpl % s)).read_bytes()
        assert len(b) % NPIX == 0, f"bad size {len(b)} for {tmpl % s}"
        raws.append(b)
        bpp = len(b) // NPIX
        if kind == "dir":
            p, q, m = [], [], []
            for x, y, z, w in struct.iter_unpack("<4e", b):
                unit = x * x + y * y + z * z - 1.0
                ok = w > 0 and abs(unit) < 0.01 and math.isfinite(w)
                p.append(x)
                q.append(1.0 / w if w > 0 else None)
                m.append(ok)
            primary.append(p)
            secondary.append(q)
            masks.append(m)
        elif kind == "u8":
            primary.append(list(b))
            secondary.append(None)
            masks.append([True] * NPIX)
        else:
            p, m = [], []
            for r, g, bl, w in struct.iter_unpack("<4e", b):
                lum = 0.2126 * r + 0.7152 * g + 0.0722 * bl
                p.append(lum)
                m.append(math.isfinite(lum))
            primary.append(p)
            secondary.append(None)
            masks.append(m)
    return raws, primary, secondary, masks, bpp


def pixel_equal_count(b1, b2, bpp, indices=None):
    if indices is None:
        indices = range(NPIX)
    cnt = 0
    for i in indices:
        o = i * bpp
        if b1[o:o + bpp] == b2[o:o + bpp]:
            cnt += 1
    return cnt


def fft1d(a):
    n = len(a)
    j = 0
    for i in range(1, n):
        bit = n >> 1
        while j & bit:
            j ^= bit
            bit >>= 1
        j ^= bit
        if i < j:
            a[i], a[j] = a[j], a[i]
    length = 2
    while length <= n:
        ang = -2.0 * math.pi / length
        wlen = complex(math.cos(ang), math.sin(ang))
        half = length // 2
        for i in range(0, n, length):
            w = 1.0 + 0j
            for k in range(half):
                u = a[i + k]
                v = a[i + k + half] * w
                a[i + k] = u + v
                a[i + k + half] = u - v
                w *= wlen
        length <<= 1


def spectrum_and_blue(vals, mask):
    valid_vals = [v for v, ok in zip(vals, mask) if ok]
    n_valid = len(valid_vals)
    if n_valid < 1024:
        return {"status": "insufficient_valid_pixels", "validPixels": n_valid}
    mean = sum(valid_vals) / n_valid
    var = sum((v - mean) ** 2 for v in valid_vals) / n_valid
    if var < 1e-12:
        return {"status": "zero_variance", "validPixels": n_valid, "variance": var, "mean": mean}

    # Centered field; invalid pixels replaced by mean (so centered value 0 for spectrum).
    e = [(v - mean) if ok else 0.0 for v, ok in zip(vals, mask)]
    cov_sum = 0.0
    cov_cnt = 0
    for y in range(SIZE):
        row = y * SIZE
        for x in range(SIZE - 1):
            i = row + x
            if mask[i] and mask[i + 1]:
                cov_sum += e[i] * e[i + 1]
                cov_cnt += 1
    cov_x = cov_sum / cov_cnt if cov_cnt else 0.0

    def block_ratio(k):
        means = []
        for by in range(0, SIZE, k):
            for bx in range(0, SIZE, k):
                s = 0.0
                ok_all = True
                for dy in range(k):
                    for dx in range(k):
                        idx = (by + dy) * SIZE + bx + dx
                        if not mask[idx]:
                            ok_all = False
                            break
                        s += e[idx]
                    if not ok_all:
                        break
                if ok_all:
                    means.append(s / (k * k))
        if len(means) < 64:
            return None
        mv = sum(means) / len(means)
        vmean = sum((m - mv) ** 2 for m in means) / len(means)
        return vmean / (var / (k * k))

    # 2D FFT on full 256x256 grid
    grid = [[complex(e[y * SIZE + x], 0.0) for x in range(SIZE)] for y in range(SIZE)]
    for y in range(SIZE):
        fft1d(grid[y])
    for x in range(SIZE):
        col = [grid[y][x] for y in range(SIZE)]
        fft1d(col)
        for y in range(SIZE):
            grid[y][x] = col[y]

    # Radial bins in cycles per pixel, bin width = 1/256 up to max sqrt(2)/2 (~0.707)
    nbins = 182
    sums = [0.0] * nbins
    counts = [0] * nbins
    total_non_dc = 0.0
    for v in range(-128, 128):
        for u in range(-128, 128):
            p = (grid[v % SIZE][u % SIZE].real ** 2 + grid[v % SIZE][u % SIZE].imag ** 2) / NPIX
            if u == 0 and v == 0:
                continue
            total_non_dc += p
            rf = math.sqrt(u * u + v * v) / SIZE
            bidx = int(rf * SIZE + 0.5)
            if bidx < nbins:
                sums[bidx] += p
                counts[bidx] += 1
    white_flat = total_non_dc / (NPIX - 1)
    radial = [sums[i] / counts[i] if counts[i] else 0.0 for i in range(nbins)]
    low_bins = [i for i in range(1, nbins) if i / SIZE <= 0.08]
    low_mean = sum(radial[i] for i in low_bins) / len(low_bins)
    return {
        "status": "ok",
        "mean": mean,
        "variance": var,
        "validPixels": n_valid,
        "covX": cov_x,
        "covX_normalized": cov_x / var,
        "covXPass": cov_x < 0.0,
        "rho2": block_ratio(2),
        "rho4": block_ratio(4),
        "rho2Pass": (block_ratio(2) is not None and block_ratio(2) < 0.95),
        "whiteNoiseFlatBaselinePower": white_flat,
        "lowFreqMeanPower_0_to_0p08": low_mean,
        "lowFreqToWhiteRatio": low_mean / white_flat,
        "lowFreqBelowWhitePass": low_mean < white_flat,
        "radialBinsCyclesPerPixel": [(i + 0.5) / SIZE for i in range(nbins)],
        "radialPower": radial,
    }


def write_spectrum_png(path, spec_map):
    # spec_map: label -> (radialPower list, whiteFlat float)
    W, H = 900, 480
    img = bytearray([255] * (W * H * 3))

    def px(x, y, color):
        if 0 <= x < W and 0 <= y < H:
            o = (y * W + x) * 3
            img[o:o + 3] = bytes(color)

    # axes
    for x in range(40, W - 20):
        px(x, H - 30, (0, 0, 0))
    for y in range(20, H - 30):
        px(40, y, (0, 0, 0))
    colors = [(220, 40, 40), (30, 140, 40), (40, 60, 220), (180, 60, 180), (220, 130, 20), (30, 170, 170)]
    ci = 0
    # common y scale: max of radial power up to bin 80 for visibility
    ymax = max(max(vals[:80]) for vals, _ in spec_map.values()) * 1.05
    for label, (rad, flat) in spec_map.items():
        col = colors[ci % len(colors)]
        ci += 1
        # white baseline dashed line for each series
        fy = int(H - 30 - (flat / ymax) * (H - 60))
        for x in range(40, W - 20, 6):
            for dx in range(4):
                px(x + dx, fy, (160, 160, 160))
        prev = None
        for b in range(min(100, len(rad))):
            x = 40 + int((b / 100.0) * (W - 60))
            y = int(H - 30 - (rad[b] / ymax) * (H - 60))
            y = max(20, min(H - 30, y))
            if prev is not None:
                x0, y0 = prev
                steps = max(abs(x - x0), abs(y - y0), 1)
                for t in range(steps + 1):
                    xi = x0 + (x - x0) * t // steps
                    yi = y0 + (y - y0) * t // steps
                    px(xi, yi, col)
            prev = (x, y)
    raw = b"".join(b"\x00" + bytes(img[y * W * 3:(y + 1) * W * 3]) for y in range(H))

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", W, H, 8, 2, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(raw, 6))
    png += chunk(b"IEND", b"")
    Path(path).write_bytes(png)


def measure_arm(raw_dir, out_dir, label):
    channels = [
        ("RTR", "Pair_Noisy_%02d_RTR0.raw", "dir"),
        ("RTGI", "Pair_Noisy_%02d_RTGI0.raw", "dir"),
        ("DirectionalShadow", "DirectionalShadow_Noisy_%02d_cb0.raw", "dir"),
        ("PointShadow", "PointShadow_Noisy_%02d_cb0.raw", "dir"),
        ("SpotShadow", "SpotShadow_Noisy_%02d_cb0.raw", "dir"),
        ("RTAO", "RTAO_Noisy_%02d_cb0.raw", "u8"),
        ("RTSSS", "RTSSS_Noisy_%02d_cb0.raw", "f16"),
    ]
    results = {}
    pair_specs = {}
    loaded = {}
    for name, tmpl, kind in channels:
        raws, primary, secondary, masks, bpp = load_channel(raw_dir, tmpl, kind)
        loaded[name] = (raws, primary, masks, bpp)
        hashes = [hashlib.sha256(b).hexdigest() for b in raws]
        unique = len(set(hashes))
        lags = {str(k): sum(1 for i in range(FRAMES - k) if raws[i] == raws[i + k]) for k in (8, 16, 32)}
        # spatial shift x128 and y128 over non-overlapping pair offsets (DESIGN denominator 1,081,344)
        shift = {}
        for axis in ("x128", "y128"):
            eq = total = 0
            for b in raws:
                for y in range(SIZE - (128 if axis == "y128" else 0)):
                    xs_end = 128 if axis == "x128" else SIZE
                    yb = y * SIZE
                    dx = 128 if axis == "x128" else 128 * SIZE
                    for x in range(xs_end):
                        i = yb + x
                        j = i + dx
                        total += 1
                        o1, o2 = i * bpp, j * bpp
                        if b[o1:o1 + bpp] == b[o2:o2 + bpp]:
                            eq += 1
            shift[axis] = {"equalPairs": eq, "totalPairs": total, "ratio": eq / total, "passUnder0p01pct": (eq / total) < 0.0001}

        # Temporal Pearson frame0 vs step 1..32 (primary scalar and secondary 1/w if available)
        t_pears = []
        t_pears_invw = []
        for s in range(1, FRAMES):
            xs = [primary[0][i] for i in range(NPIX) if masks[0][i] and masks[s][i]]
            ys = [primary[s][i] for i in range(NPIX) if masks[0][i] and masks[s][i]]
            r = pearson(xs, ys)
            if r is not None:
                t_pears.append(abs(r))
            if secondary[0] is not None:
                xs2 = [secondary[0][i] for i in range(NPIX) if masks[0][i] and masks[s][i]]
                ys2 = [secondary[s][i] for i in range(NPIX) if masks[0][i] and masks[s][i]]
                r2 = pearson(xs2, ys2)
                if r2 is not None:
                    t_pears_invw.append(abs(r2))
        max_t = max(t_pears) if t_pears else None
        max_invw = max(t_pears_invw) if t_pears_invw else None

        # Blue spectrum on frame 0 (DESIGN: same-frame scalar)
        blue0 = spectrum_and_blue(primary[0], masks[0])
        if blue0.get("status") == "ok":
            pair_specs[name] = (blue0["radialPower"], blue0["whiteNoiseFlatBaselinePower"])

        results[name] = {
            "validPixelsFrame0": sum(masks[0]),
            "uniqueFrames": unique,
            "uniquePass33": unique == 33,
            "lagEqualWholeImages": lags,
            "lagPass": lags == {"8": 0, "16": 0, "32": 0},
            "spatialShiftRepeat": shift,
            "temporalPearsonFrame0_maxAbsPrimary": max_t,
            "temporalPearsonFrame0_maxAbsInvW": max_invw,
            "temporalPearsonPass": (max_t is not None and max_t < 0.05 and (max_invw is None or max_invw < 0.05)),
            "blueSpectrumFrame0": {k: v for k, v in blue0.items() if k not in ("radialPower", "radialBinsCyclesPerPixel")},
            "_radialFull": blue0 if blue0.get("status") == "ok" else None,
        }

    # Cross-effect Pearson on same frames
    cross = {}
    r_rtr, r_rtgi = loaded["RTR"], loaded["RTGI"]
    rtr_vs_gi = []
    for s in range(FRAMES):
        m = r_rtr[2][s]
        vals_a = [r_rtr[1][s][i] if m[i] else None for i in range(NPIX)]
        vals_b = [r_rtgi[1][s][i] if r_rtgi[2][s][i] else None for i in range(NPIX)]
        c = pearson(vals_a, vals_b)
        if c is not None:
            rtr_vs_gi.append(abs(c))
    cross["RTR_vs_RTGI_directionX_maxAbsPearson"] = max(rtr_vs_gi) if rtr_vs_gi else None

    r_ao, r_sss = loaded["RTAO"], loaded["RTSSS"]
    ao_sss = []
    for s in range(FRAMES):
        vals_a = [r_ao[1][s][i] for i in range(NPIX)]
        vals_b = [r_sss[1][s][i] for i in range(NPIX)]
        c = pearson(vals_a, vals_b)
        if c is not None:
            ao_sss.append(abs(c))
    cross["RTAO_vs_RTSSS_maxAbsPearson"] = max(ao_sss) if ao_sss else None
    cross["RTAO_vs_RTSSS_measurable"] = bool(ao_sss)
    cross["passUnder0p05"] = (
        cross["RTR_vs_RTGI_directionX_maxAbsPearson"] is not None
        and cross["RTR_vs_RTGI_directionX_maxAbsPearson"] < 0.05
        and cross["RTAO_vs_RTSSS_maxAbsPearson"] is not None
        and cross["RTAO_vs_RTSSS_maxAbsPearson"] < 0.05
    )

    # Save full radial JSON for curves
    curves = {k: {"radialBinsCyclesPerPixel": v["_radialFull"]["radialBinsCyclesPerPixel"],
                  "radialPower": v["_radialFull"]["radialPower"],
                  "whiteNoiseFlatBaselinePower": v["_radialFull"]["whiteNoiseFlatBaselinePower"]}
              for k, v in results.items() if v["_radialFull"] is not None}
    for v in results.values():
        v.pop("_radialFull", None)
    (out_dir / f"RadialSpectrum_{label}.json").write_text(json.dumps(curves, indent=2), encoding="utf-8")
    write_spectrum_png(out_dir / f"RadialSpectrum_{label}.png", pair_specs)

    hard_items = []
    for name in ["RTR", "RTGI", "DirectionalShadow", "PointShadow", "SpotShadow", "RTAO", "RTSSS"]:
        r = results[name]
        hard_items.append(r["uniquePass33"] and r["lagPass"])
        hard_items.append(r["spatialShiftRepeat"]["x128"]["passUnder0p01pct"] and r["spatialShiftRepeat"]["y128"]["passUnder0p01pct"])
    results_summary = {k: v for k, v in results.items()}
    hard_pass = (
        all(hard_items)
        and all(results[n]["temporalPearsonPass"] for n in results_summary)
        and cross["passUnder0p05"]
        and all(results[n]["blueSpectrumFrame0"].get("covXPass") and results[n]["blueSpectrumFrame0"].get("rho2Pass")
                and results[n]["blueSpectrumFrame0"].get("lowFreqBelowWhitePass")
                for n in results_summary if results[n]["blueSpectrumFrame0"].get("status") == "ok")
    )
    return {
        "armLabel": label,
        "rawDir": str(raw_dir),
        "channels": results_summary,
        "crossEffect": cross,
        "hardCriteriaAllPass": hard_pass,
        "notes": [
            "Direction channels use 256x256 RGBA16F direction buffers; scalar for Pearson is dir.x (also inverse hit distance 1/w).",
            "RTAO uses pre-denoise R8 outputTexture (cb0) because raw random variate readback would require non-whitelisted shader changes.",
            "RTSSS cb0 (deferred lighting output for sampleIndex=0) is all-zero in the Sponza 256x256 center crop (no SSS-stencil pixels); recorded as measured zero-variance.",
        ],
    }


def measure_classic_eight_phase(classic_dir):
    targets = [
        ("RTRFull_cb0", "RTRFull_Classic_%02d_cb0.raw"),
        ("RTGIHalf_cb0", "RTGIHalf_Classic_%02d_cb0.raw"),
        ("Directional_cb0", "DirectionalShadow_Classic_%02d_cb0.raw"),
        ("RTAO_cb0", "RTAO_Classic_%02d_cb0.raw"),
    ]
    out = {}
    for name, tmpl in targets:
        raws = [(classic_dir / (tmpl % s)).read_bytes() for s in range(FRAMES)]
        lag1 = sum(1 for i in range(FRAMES - 1) if raws[i] == raws[i + 1])
        lag8 = sum(1 for i in range(FRAMES - 8) if raws[i] == raws[i + 8])
        lag16 = sum(1 for i in range(FRAMES - 16) if raws[i] == raws[i + 16])
        out[name] = {"lag1IdenticalPairs": lag1, "lag8IdenticalPairs": lag8, "lag16IdenticalPairs": lag16,
                     "maxPossibleLag8": FRAMES - 8, "eightPhaseFeaturePreserved": lag8 == (FRAMES - 8)}
    return out


def main():
    ev_root = Path("E:/") / ("DLSS" + "RR-Evidence")
    out_dir = ev_root / "BN-B3-Measurements"
    out_dir.mkdir(parents=True, exist_ok=True)

    bnd_dir = ev_root / "BN-B3-After-NoisyBND" / "raw"
    pcg_dir = ev_root / "BN-B3-Baseline-NoisyPCG-02" / "raw"
    classic_dir = ev_root / "BN-B2-After-Classic" / "raw"

    bnd = measure_arm(bnd_dir, out_dir, "BND")
    pcg = measure_arm(pcg_dir, out_dir, "PCG")
    classic = measure_classic_eight_phase(classic_dir)

    summary = {
        "bnd": bnd,
        "pcgReference": pcg,
        "classicEightPhase": classic,
        "classicEightPhaseAllPreserved": all(v["eightPhaseFeaturePreserved"] for v in classic.values()),
    }
    (out_dir / "BNB3Measurements.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")

    for label, arm in (("BND", bnd), ("PCG", pcg)):
        print(f"=== {label} hardPass={arm['hardCriteriaAllPass']} cross={arm['crossEffect']}")
        for name, r in arm["channels"].items():
            b = r["blueSpectrumFrame0"]
            print(f"{name:18s} uniq={r['uniqueFrames']:2d} lag={r['lagEqualWholeImages']} "
                  f"x128={r['spatialShiftRepeat']['x128']['ratio']*100:.3f}% y128={r['spatialShiftRepeat']['y128']['ratio']*100:.3f}% "
                  f"tp={r['temporalPearsonFrame0_maxAbsPrimary']} tpInvW={r['temporalPearsonFrame0_maxAbsInvW']} "
                  f"cov={b.get('covX')} rho2={b.get('rho2')} lowRatio={b.get('lowFreqToWhiteRatio')}")
    print("Classic 8-phase:", classic)


if __name__ == "__main__":
    main()
