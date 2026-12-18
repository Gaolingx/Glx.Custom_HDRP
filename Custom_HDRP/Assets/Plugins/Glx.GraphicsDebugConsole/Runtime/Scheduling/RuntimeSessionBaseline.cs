using System;

namespace Glx.GraphicsDebug.Runtime.Scheduling
{
    public readonly struct RuntimeSessionBaseline
    {
        public readonly int QualityIndex;
        public readonly int TargetFrameRate;
        public readonly int VSyncCount;
        public readonly bool IsValid;

        public RuntimeSessionBaseline(int qualityIndex, int targetFrameRate, int vsyncCount)
        {
            QualityIndex = qualityIndex;
            TargetFrameRate = targetFrameRate;
            VSyncCount = vsyncCount;
            IsValid = true;
        }

        public void Restore(Action<int> setQualityIndex, Action<int> setTargetFrameRate, Action<int> setVSyncCount)
        {
            if (!IsValid)
                return;
            setQualityIndex?.Invoke(QualityIndex);
            setTargetFrameRate?.Invoke(TargetFrameRate);
            setVSyncCount?.Invoke(VSyncCount);
        }
    }
}
