using System;

namespace Glx.DLSSRR.Contracts
{
    // Canonical resolution preset shared by DLSS-SR and DLSS-RR. Values match SrQuality's serialized order.
    public enum DlssResolutionPreset : byte
    {
        Performance = 0,
        Balanced = 1,
        Quality = 2,
        UltraPerformance = 3,
        DLAA = 4
    }

    public enum DlssResolutionMode : byte
    {
        Preset = 0,
        CustomScale = 1
    }

    public enum DlssResolutionRejectionCode
    {
        None,
        UnsupportedPreset,
        InvalidScale,
        InputOutOfRange,
        NotPinnable,
        OptimalRejected,
        SizeNotRepresentable
    }

    public readonly struct DlssResolutionRejection
    {
        public readonly DlssResolutionRejectionCode Code;
        public readonly string Detail;

        public DlssResolutionRejection(DlssResolutionRejectionCode code, string detail)
        {
            Code = code;
            Detail = detail ?? string.Empty;
        }

        public bool IsValid => Code == DlssResolutionRejectionCode.None;

        public static DlssResolutionRejection None => new DlssResolutionRejection(DlssResolutionRejectionCode.None, string.Empty);
    }

    public readonly struct DlssResolutionRange
    {
        public readonly uint OptimalWidth, OptimalHeight, MinWidth, MinHeight, MaxWidth, MaxHeight;

        public DlssResolutionRange(uint optimalWidth, uint optimalHeight, uint minWidth, uint minHeight,
            uint maxWidth, uint maxHeight)
        {
            OptimalWidth = optimalWidth;
            OptimalHeight = optimalHeight;
            MinWidth = minWidth;
            MinHeight = minHeight;
            MaxWidth = maxWidth;
            MaxHeight = maxHeight;
        }

        public bool IsValid => OptimalWidth > 0 && OptimalHeight > 0 && MinWidth > 0 && MinHeight > 0 &&
            MinWidth <= OptimalWidth && OptimalWidth <= MaxWidth && MinHeight <= OptimalHeight && OptimalHeight <= MaxHeight;
    }

    public readonly struct DlssResolutionSelection
    {
        public readonly DlssResolutionMode Source;
        public readonly DlssResolutionPreset Preset;
        public readonly float Scale;

        public DlssResolutionSelection(DlssResolutionMode source, DlssResolutionPreset preset, float scale)
        {
            Source = source;
            Preset = preset;
            Scale = scale;
        }
    }

    public readonly struct DlssResolutionPreview
    {
        public readonly uint OutputWidth, OutputHeight;
        public readonly uint InputWidth, InputHeight;
        public readonly DlssResolutionRange Range;
        public readonly float Multiplier;
        public readonly bool Estimated;

        public DlssResolutionPreview(uint outputWidth, uint outputHeight, uint inputWidth, uint inputHeight,
            in DlssResolutionRange range, bool estimated)
        {
            OutputWidth = outputWidth;
            OutputHeight = outputHeight;
            InputWidth = inputWidth;
            InputHeight = inputHeight;
            Range = range;
            Estimated = estimated;
            Multiplier = inputWidth == 0 ? 0f : outputWidth / (float)inputWidth;
        }
    }

    // Single source of truth for resolution mapping, rounding, validation and software-DRS pin math.
    public static class DlssResolutionRules
    {
        public const uint MaxOutputExtent = 16384;

        public static bool TryMapRrMode(DlssResolutionPreset preset, out DlssRRQualityMode mode)
        {
            switch (preset)
            {
                case DlssResolutionPreset.Performance: mode = DlssRRQualityMode.Performance; return true;
                case DlssResolutionPreset.Balanced: mode = DlssRRQualityMode.Balanced; return true;
                case DlssResolutionPreset.Quality: mode = DlssRRQualityMode.Quality; return true;
                case DlssResolutionPreset.UltraPerformance: mode = DlssRRQualityMode.UltraPerformance; return true;
                case DlssResolutionPreset.DLAA: mode = DlssRRQualityMode.DLAA; return true;
                default: mode = default; return false;
            }
        }

        public static DlssRRQualityMode ToRrMode(DlssResolutionPreset preset) =>
            TryMapRrMode(preset, out var mode) ? mode : DlssRRQualityMode.Quality;

        public static bool TryMapPreset(DlssRRQualityMode mode, out DlssResolutionPreset preset)
        {
            switch (mode)
            {
                case DlssRRQualityMode.Performance: preset = DlssResolutionPreset.Performance; return true;
                case DlssRRQualityMode.Balanced: preset = DlssResolutionPreset.Balanced; return true;
                case DlssRRQualityMode.Quality: preset = DlssResolutionPreset.Quality; return true;
                case DlssRRQualityMode.UltraPerformance: preset = DlssResolutionPreset.UltraPerformance; return true;
                case DlssRRQualityMode.DLAA: preset = DlssResolutionPreset.DLAA; return true;
                default: preset = default; return false;
            }
        }

        public static bool TryMapSrQuality(DlssResolutionPreset preset, out SrQuality quality)
        {
            if ((byte)preset <= (byte)SrQuality.DLAA)
            {
                quality = (SrQuality)(byte)preset;
                return true;
            }
            quality = default;
            return false;
        }

        public static float NominalScale(DlssResolutionPreset preset)
        {
            switch (preset)
            {
                case DlssResolutionPreset.Performance: return 0.5f;
                case DlssResolutionPreset.Balanced: return 0.58f;
                case DlssResolutionPreset.Quality: return 2f / 3f;
                case DlssResolutionPreset.UltraPerformance: return 1f / 3f;
                case DlssResolutionPreset.DLAA: return 1f;
                default: return 0f;
            }
        }

        public static string DescribePreset(DlssResolutionPreset preset)
        {
            switch (preset)
            {
                case DlssResolutionPreset.Performance: return "Performance(2x)";
                case DlssResolutionPreset.Balanced: return "Balanced(~1.7x)";
                case DlssResolutionPreset.Quality: return "Quality(1.5x)";
                case DlssResolutionPreset.UltraPerformance: return "UltraPerformance(3x)";
                case DlssResolutionPreset.DLAA: return "DLAA(1x)";
                default: return "Unsupported(" + (int)preset + ")";
            }
        }

        public static bool IsValidScale(float scale) =>
            !float.IsNaN(scale) && !float.IsInfinity(scale) && scale > 0f && scale <= 1f;

        public static bool EvenRoundInput(uint output, float scale, out uint input)
        {
            input = 0;
            if (output == 0 || !IsValidScale(scale))
                return false;
            double rounded = Math.Round(output * (double)scale * 0.5, MidpointRounding.ToEven) * 2.0;
            if (rounded <= 0.0 || rounded > uint.MaxValue)
                return false;
            input = (uint)rounded;
            return input > 0;
        }

        public static bool TryNormalizeEven(uint value, uint min, uint max, out uint even)
        {
            even = value;
            if (min > max)
                return false;
            if ((value & 1u) == 0u)
                return value >= min && value <= max;
            if (value + 1u <= max)
            {
                even = value + 1u;
                return true;
            }
            if (value > 0u && value - 1u >= min)
            {
                even = value - 1u;
                return true;
            }
            return false;
        }

        // Idempotent even-optimal range for software DRS; single-point odd SDK optimal widens Max to optimal+1.
        public static bool TryNormalizeSoftwareDrsRange(in DlssResolutionRange raw, uint outputWidth, uint outputHeight,
            out DlssResolutionRange normalized)
        {
            normalized = default;
            if (!raw.IsValid || outputWidth == 0 || outputHeight == 0)
                return false;
            if (!TryResolveOptimalAxisEven(raw.OptimalWidth, raw.MinWidth, raw.MaxWidth, outputWidth, out uint evenW, out uint maxW) ||
                !TryResolveOptimalAxisEven(raw.OptimalHeight, raw.MinHeight, raw.MaxHeight, outputHeight, out uint evenH, out uint maxH))
                return false;
            normalized = new DlssResolutionRange(evenW, evenH, raw.MinWidth, raw.MinHeight, maxW, maxH);
            return normalized.IsValid;
        }

        static bool TryResolveOptimalAxisEven(uint value, uint min, uint max, uint hardMax,
            out uint even, out uint effectiveMax)
        {
            effectiveMax = max;
            if (TryNormalizeEven(value, min, max, out even))
                return true;
            if (min != max || value != min || (value & 1u) == 0u || value >= hardMax)
                return false;
            even = value + 1u;
            effectiveMax = even;
            return true;
        }

        public static string DescribeRange(in DlssResolutionRange range) =>
            $"optimal={range.OptimalWidth}x{range.OptimalHeight} " +
            $"allowed={range.MinWidth}x{range.MinHeight}..{range.MaxWidth}x{range.MaxHeight}";

        static string DescribeInputs(uint outW, uint outH, uint inW, uint inH, in DlssResolutionRange range, float scale)
        {
            string detailText = $"output={outW}x{outH}";
            if (scale > 0f)
                detailText += $" scale={scale:0.####}";
            return detailText + $" input={inW}x{inH} {DescribeRange(in range)}";
        }

        public static bool TryValidateRange(uint outW, uint outH, uint inW, uint inH,
            in DlssResolutionRange range, DlssResolutionPreset preset, out DlssResolutionRejection rejection,
            float scale = 0f)
        {
            if (outW == 0 || outH == 0 || outW > MaxOutputExtent || outH > MaxOutputExtent)
            {
                rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.SizeNotRepresentable,
                    $"output={outW}x{outH} input={inW}x{inH} {DescribeRange(in range)}");
                return false;
            }
            if (!TryMapRrMode(preset, out _) || !TryMapSrQuality(preset, out _))
            {
                rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.UnsupportedPreset,
                    $"kind=Shared preset={(int)preset} supported=Performance,Balanced,Quality,UltraPerformance,DLAA");
                return false;
            }
            if (!range.IsValid)
            {
                rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.OptimalRejected,
                    $"SDK range invalid; output={outW}x{outH} {DescribeRange(in range)}");
                return false;
            }
            if (inW == 0 || inH == 0 || (inW & 1u) != 0u || (inH & 1u) != 0u ||
                inW > outW || inH > outH ||
                inW < range.MinWidth || inW > range.MaxWidth || inH < range.MinHeight || inH > range.MaxHeight ||
                (preset == DlssResolutionPreset.DLAA && (inW != outW || inH != outH)))
            {
                rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InputOutOfRange,
                    DescribeInputs(outW, outH, inW, inH, in range, scale));
                return false;
            }
            rejection = DlssResolutionRejection.None;
            return true;
        }

        public static bool TrySoftwareDrsPin(uint outW, uint outH, uint inW, uint inH, out float percentage)
        {
            percentage = 0f;
            if (outW == 0 || outH == 0 || inW == 0 || inH == 0 || inW > outW || inH > outH)
                return false;
            if (inW == outW && inH == outH)
            {
                percentage = 100f;
                return true;
            }
            if ((inW & 1u) != 0u || (inH & 1u) != 0u)
                return false;
            float lower = Math.Max((inW - 2f) / outW, (inH - 2f) / outH);
            float upper = Math.Min((float)inW / outW, (float)inH / outH);
            percentage = Math.Max(10f, (lower + upper) * 50f);
            float scale = percentage / 100f;
            if (Scaled(outW, scale) != inW || Scaled(outH, scale) != inH)
            {
                percentage = 0f;
                return false;
            }
            return true;
        }

        // Core software DRS rounds up to even, then clamps to the viewport.
        static uint Scaled(uint size, float scale)
        {
            int ceil = (int)Math.Ceiling(size * scale);
            int even = (ceil + 1) & ~1;
            return (uint)Math.Min((int)size, even);
        }

        public static bool TryStaticPreview(DlssResolutionPreset preset, uint outW, uint outH, float scale,
            out DlssResolutionPreview preview, out string warning)
        {
            preview = default;
            warning = string.Empty;
            if (outW == 0 || outH == 0 || outW > MaxOutputExtent || outH > MaxOutputExtent)
            {
                warning = $"output={outW}x{outH} is not representable.";
                return false;
            }
            if (!TryMapRrMode(preset, out _) || !TryMapSrQuality(preset, out _))
            {
                warning = $"preset={(int)preset} is unsupported.";
                return false;
            }
            float effective = scale > 0f ? scale : NominalScale(preset);
            if (!IsValidScale(effective))
            {
                warning = $"scale={scale} is invalid; expected (0, 1].";
                return false;
            }
            if (!EvenRoundInput(outW, effective, out uint inW) || !EvenRoundInput(outH, effective, out uint inH))
            {
                warning = $"output={outW}x{outH} scale={effective} has no representable input.";
                return false;
            }
            if (preset == DlssResolutionPreset.DLAA)
            {
                inW = outW & ~1u;
                inH = outH & ~1u;
            }
            var range = new DlssResolutionRange(inW, inH, inW, inH, inW, inH);
            preview = new DlssResolutionPreview(outW, outH, inW, inH, in range, true);
            warning = "Estimated in Edit Mode without an active SDK session; the runtime SDK query is authoritative.";
            if (inW > outW || inH > outH)
            {
                warning = $"output={outW}x{outH} scale={effective} yields input={inW}x{inH} larger than the output.";
                return false;
            }
            return true;
        }
    }
}
