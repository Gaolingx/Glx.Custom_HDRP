"""Offline A/B analysis for BN-B4 PCG baseline vs BND live captures (stdlib only)."""
import csv
import json
import math
import statistics
import struct
import zlib
from pathlib import Path

W, H = 2560, 1440
EV = Path("E:/") / ("DLSS" + "RR-Evidence")
PCG_DIR = EV / "BN-B4-PCG-Baseline-03" / "out"
BND_DIR = EV / "BN-B4-BND-01" / "out"


def write_png(path, w, h, rgb_bytes):
    raw = bytearray()
    stride = w * 3
    for y in range(h):
        raw.append(0)
        raw.extend(rgb_bytes[y * stride:(y + 1) * stride])
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)
    out = b"\x89PNG\r\n\x1a\n"
    out += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
    out += chunk(b"IDAT", zlib.compress(bytes(raw), 6))
    out += chunk(b"IEND", b"")
    Path(path).write_bytes(out)


def load_downsampled_luma_and_rgb(path, step=4):
    # Subsample at regular stride `step` pixels horizontally and vertically (2560/4=640, 1440/4=360).
    data = path.read_bytes()
    lums = []
    rgb_sub = []
    for y in range(0, H, step):
        row_base = y * W * 3
        for x in range(0, W, step):
            o = row_base + x * 3
            r, g, b = data[o], data[o + 1], data[o + 2]
            lums.append(0.2126 * r + 0.7152 * g + 0.0722 * b)
            rgb_sub.extend((r, g, b))
    return lums, bytes(rgb_sub)


def mse_psnr_luma(a, b):
    se = 0.0
    for x, y in zip(a, b):
        d = x - y
        se += d * d
    mse = se / len(a)
    psnr = 10.0 * math.log10(255.0 * 255.0 / mse) if mse > 1e-12 else 99.0
    return mse, psnr


def mae_luma(a, b):
    return sum(abs(x - y) for x, y in zip(a, b)) / len(a)


def block_ssim_luma(a, b, bw=10, bh=6):
    # 8x8 block SSIM on downsampled grid (640x360); sample blocks every 4 in x and y.
    w, h = W // 4, H // 4
    c1 = (0.01 * 255.0) ** 2
    c2 = (0.03 * 255.0) ** 2
    vals = []
    for by in range(0, h - 8, 4):
        for bx in range(0, w - 8, 4):
            xs, ys = [], []
            for dy in range(8):
                o = (by + dy) * w + bx
                for dx in range(8):
                    xs.append(a[o + dx])
                    ys.append(b[o + dx])
            n = len(xs)
            mx = sum(xs) / n
            my = sum(ys) / n
            vx = sum((v - mx) ** 2 for v in xs) / n
            vy = sum((v - my) ** 2 for v in ys) / n
            cxy = sum((x - mx) * (y - my) for x, y in zip(xs, ys)) / n
            s = ((2 * mx * my + c1) * (2 * cxy + c2)) / ((mx * mx + my * my + c1) * (vx + vy + c2))
            vals.append(s)
    return sum(vals) / len(vals), statistics.pstdev(vals)


def corr_lag_rows(grid, w, h, dx):
    xs, ys = [], []
    for y in range(h):
        r = y * w
        for x in range(w - dx):
            xs.append(grid[r + x])
            ys.append(grid[r + x + dx])
    mx = sum(xs) / len(xs)
    my = sum(ys) / len(ys)
    vx = sum((v - mx) ** 2 for v in xs)
    vy = sum((v - my) ** 2 for v in ys)
    if vx < 1e-9 or vy < 1e-9:
        return 0.0
    cov = sum((a - mx) * (b - my) for a, b in zip(xs, ys))
    return cov / math.sqrt(vx * vy)


def temporal_mean_frames(dir_path, prefix, count=32):
    # Full-res running float32 sum for temporal mean reference (process row by row in chunks to bound memory)
    total = [0] * (W * H * 3)
    luma_frames = []
    for t in range(count):
        data = (dir_path / f"{prefix}_{t:02d}.raw").read_bytes()
        # Luma at stride 2 for correlation metrics (1280x720)
        lums = []
        for y in range(0, H, 2):
            rb = y * W * 3
            for x in range(0, W, 2):
                o = rb + x * 3
                lums.append(0.2126 * data[o] + 0.7152 * data[o + 1] + 0.0722 * data[o + 2])
        luma_frames.append(lums)
        # Accumulate full RGB sum
        for i, v in enumerate(data):
            total[i] += v
    mean_rgb = bytes(int(round(v / count)) for v in total)
    return luma_frames, mean_rgb


def analyze_continuous_csv(out_dir):
    rows = list(csv.DictReader(open(out_dir / "telemetry.csv", encoding="utf-8-sig")))
    seg = [r for r in rows if r["segment"] == "ContinuousRR"]
    wall = [float(r["wallMs"]) for r in seg if float(r["wallMs"]) > 0]
    wall_sorted = sorted(wall)
    def pct(p):
        if not wall_sorted:
            return None
        return wall_sorted[min(len(wall_sorted) - 1, int(p * len(wall_sorted)))]
    return {
        "continuousSamples": len(wall),
        "meanWallMs": sum(wall) / len(wall) if wall else None,
        "medianWallMs": statistics.median(wall) if wall else None,
        "p95WallMs": pct(0.95),
        "p99WallMs": pct(0.99),
        "minWallMs": min(wall) if wall else None,
        "maxWallMs": max(wall) if wall else None,
    }


def main():
    out_dir = BND_DIR / "analysis"
    out_dir.mkdir(parents=True, exist_ok=True)
    result = {}

    for name, p in (("PCG", PCG_DIR), ("BND", BND_DIR)):
        csv_stats = analyze_continuous_csv(p)
        # Static & dynamic adjacent luma MAE on stride-2 grid
        stat_l, stat_mean = temporal_mean_frames(p, "static")
        dyn_l, dyn_mean = temporal_mean_frames(p, "dynamic")
        stat_diff = [mae_luma(stat_l[t], stat_l[t - 1]) for t in range(1, len(stat_l))]
        dyn_diff = [mae_luma(dyn_l[t], dyn_l[t - 1]) for t in range(1, len(dyn_l))]
        write_png(p / "StaticMean_full.png", W, H, stat_mean)
        write_png(p / "DynamicMean_full.png", W, H, dyn_mean)

        # High-pass 128 periodic correlation on mean luma (difference from horizontal neighbor mean removes smooth shading)
        hm, wm = (W // 2), (H // 2)
        hp = [0.0] * (hm * wm)
        ml = [sum(stat_l[0][i]) * 0 for i in range(0)]  # unused
        # Build mean luma on 1280x720 grid from stat_l average
        mean_l = [sum(f[i] for f in stat_l) / len(stat_l) for i in range(hm * wm)]
        for y in range(wm):
            for x in range(hm):
                # high-pass residual: pixel minus average of left and right neighbor (removes low-freq shading)
                xl = mean_l[y * hm + max(0, x - 1)]
                xr = mean_l[y * hm + min(wm - 1, x + 1)]
                hp[y * hm + x] = mean_l[y * hm + x] - 0.5 * (xl + xr)

        result_entry = {
            "continuousTiming": csv_stats,
            "staticAdjacentLumaMAD_mean": sum(stat_diff) / len(stat_diff),
            "staticAdjacentLumaMAD_median": statistics.median(stat_diff),
            "dynamicAdjacentLumaMAD_mean": sum(dyn_diff) / len(dyn_diff),
            "dynamicAdjacentLumaMAD_median": statistics.median(dyn_diff),
            "meanHighPassCorrLag": {str(k): corr_lag_rows(hp, hm, wm, k) for k in (1, 2, 64, 127, 128, 129)},
        }
        result[name] = result_entry
        result[name]["_stat_l"] = stat_l
        result[name]["_dyn_l"] = dyn_l
        result[name]["_stat_mean"] = stat_mean
        result[name]["_hp"] = hp

    # Cross-arm paired metrics
    bnd_l = result["BND"]["_stat_l"]
    pcg_l = result["PCG"]["_stat_l"]
    cross_psnr = []
    cross_ssim = []
    for t in range(32):
        mse, ps = mse_psnr_luma(bnd_l[t], pcg_l[t])
        cross_psnr.append(ps)
        s, _ = block_ssim_luma(bnd_l[t], pcg_l[t])
        cross_ssim.append(s)

    # Converged mean comparison (BND temporal mean vs PCG temporal mean)
    b_mean_l = [sum(f[i] for f in bnd_l) / len(bnd_l) for i in range(len(bnd_l[0]))]
    p_mean_l = [sum(f[i] for f in pcg_l) / len(pcg_l) for i in range(len(pcg_l[0]))]
    mean_mse, mean_psnr = mse_psnr_luma(b_mean_l, p_mean_l)
    mean_ssim, _ = block_ssim_luma(b_mean_l, p_mean_l)

    # Each frame to own temporal mean PSNR (residual temporal noise level proxy)
    def self_temporal_psnr(frames):
        ml = [sum(f[i] for f in frames) / len(frames) for i in range(len(frames[0]))]
        return [mse_psnr_luma(f, ml)[1] for f in frames]

    b_self = self_temporal_psnr(bnd_l)
    p_self = self_temporal_psnr(pcg_l)

    # Save mean diff image (amplified x4) into BND analysis dir
    mb = result["BND"]["_stat_mean"]
    mp = result["PCG"]["_stat_mean"]
    diff_amp = bytearray(len(mb))
    for i in range(len(mb)):
        v = 128 + int((mb[i] - mp[i]) * 4)
        diff_amp[i] = max(0, min(255, v))
    write_png(out_dir / "StaticMeanDiff_BNDminusPCG_x4.png", W, H, bytes(diff_amp))

    clean = {}
    for arm in ("PCG", "BND"):
        clean[arm] = {k: v for k, v in result[arm].items() if not k.startswith("_")}
    summary = {
        "arms": clean,
        "pairedAB": {
            "staticPairedLumaPSNR_mean": sum(cross_psnr) / len(cross_psnr),
            "staticPairedLumaPSNR_min": min(cross_psnr),
            "staticPairedLumaPSNR_max": max(cross_psnr),
            "staticPairedBlockSSIM_mean": sum(cross_ssim) / len(cross_ssim),
            "convergedMeanLumaPSNR_BNDvsPCG": mean_psnr,
            "convergedMeanBlockSSIM_BNDvsPCG": mean_ssim,
            "selfTemporalResidualPSNR_mean_PCG": sum(p_self) / len(p_self),
            "selfTemporalResidualPSNR_mean_BND": sum(b_self) / len(b_self),
            "flickerRatio_BND_over_PCG_static": clean["BND"]["staticAdjacentLumaMAD_mean"] / clean["PCG"]["staticAdjacentLumaMAD_mean"],
            "dynamicLumaDiffRatio_BND_over_PCG": clean["BND"]["dynamicAdjacentLumaMAD_mean"] / clean["PCG"]["dynamicAdjacentLumaMAD_mean"],
            "endToEndWallMeanRatio_BND_over_PCG": clean["BND"]["continuousTiming"]["meanWallMs"] / clean["PCG"]["continuousTiming"]["meanWallMs"],
        },
        "verdictStatus": "observation_only_pending_owner_thresholds",
        "notes": [
            "Quality thresholds were not frozen before B4 execution per DESIGN 5.2.5 item 4; all quality comparisons are observation/pending-check.",
            "Luma grids subsampled at stride 2 (1280x720) for temporal metrics and stride 4 (640x360) for block SSIM/PSNR cross-checks.",
            "No Nsight pass-level GPU timings captured; performance observation uses host wallMs from telemetry CSV.",
            "128-lag high-pass correlation checks BND spatial tile periodicity visibility after RR.",
        ],
    }
    (out_dir / "BNB4ABAnalysis.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    print(json.dumps(summary, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
