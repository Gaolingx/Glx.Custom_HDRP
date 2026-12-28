using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    public static class DlssRRScale
    {
        public static DlssRRQualityMode QualityForScale(float scale)
        {
            if (scale <= 0f) return DlssRRQualityMode.Quality;
            if (scale >= 0.99f) return DlssRRQualityMode.DLAA;
            if (scale >= 0.62f) return DlssRRQualityMode.Quality;
            if (scale >= 0.54f) return DlssRRQualityMode.Balanced;
            if (scale >= 0.42f) return DlssRRQualityMode.Performance;
            return DlssRRQualityMode.UltraPerformance;
        }

        public static bool TryGetInputSize(int outputWidth, int outputHeight, float scale,
            out uint inputWidth, out uint inputHeight)
        {
            inputWidth = inputHeight = 0;
            if (outputWidth <= 0 || outputHeight <= 0 || float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f)
                return false;
            int width = Mathf.RoundToInt(outputWidth * Mathf.Min(scale, 1f) * 0.5f) * 2;
            int height = Mathf.RoundToInt(outputHeight * Mathf.Min(scale, 1f) * 0.5f) * 2;
            width = Mathf.Clamp(width, 2, Mathf.Max(2, outputWidth & ~1));
            height = Mathf.Clamp(height, 2, Mathf.Max(2, outputHeight & ~1));
            if (scale >= 1f && (width != outputWidth || height != outputHeight))
                return false;
            inputWidth = (uint)width;
            inputHeight = (uint)height;
            return true;
        }
    }
}
