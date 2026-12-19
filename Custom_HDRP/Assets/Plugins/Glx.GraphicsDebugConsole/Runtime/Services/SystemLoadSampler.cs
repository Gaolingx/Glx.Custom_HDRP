using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Glx.GraphicsDebug.Runtime
{
    public sealed class SystemLoadSampler : IDisposable
    {
        private const float SampleIntervalSeconds = 0.5f;

        private readonly Stopwatch _clock = new Stopwatch();
        private long _lastSampleTicks;
        private long _lastCpuTicks;
        private TimeSpan _lastCpuTime;
        private bool _cpuBaseline;
        private bool _cpuUnsupported;
        private float _cpuPercent = float.NaN;
        private float _gpuPercent = float.NaN;
        private bool _disposed;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        private WindowsGpuQuery _gpuQuery;
#endif

        public float CpuPercent
        {
            get { return _cpuPercent; }
        }

        public float GpuPercent
        {
            get { return _gpuPercent; }
        }

        public void Start()
        {
            if (_disposed)
                return;
            _clock.Restart();
            _lastSampleTicks = 0;
            _lastCpuTicks = 0;
            _lastCpuTime = TimeSpan.Zero;
            _cpuBaseline = false;
            _cpuUnsupported = false;
            _cpuPercent = float.NaN;
            _gpuPercent = float.NaN;
            ResetGpu();
            UpdateCpu(true);
            UpdateGpu(true);
            _lastSampleTicks = _clock.ElapsedTicks;
        }

        public void Stop()
        {
            if (_clock.IsRunning)
                _clock.Stop();
            _lastSampleTicks = 0;
            _cpuBaseline = false;
            _cpuPercent = float.NaN;
            _gpuPercent = float.NaN;
            ReleaseGpu();
        }

        public void Sample()
        {
            if (_disposed)
                return;
            if (!_clock.IsRunning)
                _clock.Start();
            long now = _clock.ElapsedTicks;
            if (_lastSampleTicks != 0)
            {
                double elapsedSeconds = (now - _lastSampleTicks) / (double)Stopwatch.Frequency;
                if (elapsedSeconds >= 0.001 && elapsedSeconds < SampleIntervalSeconds)
                    return;
            }
            UpdateCpu(false);
            UpdateGpu(false);
            _lastSampleTicks = now;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            Stop();
            _disposed = true;
        }

        private void UpdateCpu(bool baseline)
        {
            if (_cpuUnsupported)
                return;
            try
            {
                long now = _clock.ElapsedTicks;
                using (Process process = Process.GetCurrentProcess())
                {
                    TimeSpan cpuTime = process.TotalProcessorTime;
                    if (!baseline && _cpuBaseline)
                    {
                        double elapsedSeconds = (now - _lastCpuTicks) / (double)Stopwatch.Frequency;
                        double cpuSeconds = (cpuTime - _lastCpuTime).TotalSeconds;
                        int cores = Math.Max(1, UnityEngine.SystemInfo.processorCount);
                        if (elapsedSeconds > 0.001 && cpuSeconds >= 0d)
                        {
                            double percent = cpuSeconds / (elapsedSeconds * cores) * 100d;
                            _cpuPercent = Mathf.Clamp((float)percent, 0f, 100f);
                        }
                    }
                    _lastCpuTime = cpuTime;
                    _lastCpuTicks = now;
                    _cpuBaseline = true;
                    if (baseline)
                        _cpuPercent = float.NaN;
                }
            }
            catch
            {
                _cpuUnsupported = true;
                _cpuPercent = float.NaN;
            }
        }

        private void ResetGpu()
        {
            ReleaseGpu();
        }

        private void ReleaseGpu()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (_gpuQuery != null)
            {
                _gpuQuery.Dispose();
                _gpuQuery = null;
            }
#endif
        }

        private void UpdateGpu(bool baseline)
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (baseline)
            {
                try
                {
                    ReleaseGpu();
                    _gpuQuery = new WindowsGpuQuery();
                    if (!_gpuQuery.IsValid)
                    {
                        ReleaseGpu();
                        _gpuPercent = float.NaN;
                        return;
                    }
                    _gpuQuery.Collect();
                    _gpuPercent = float.NaN;
                }
                catch
                {
                    ReleaseGpu();
                    _gpuPercent = float.NaN;
                }
                return;
            }
            if (_gpuQuery == null || !_gpuQuery.IsValid)
                return;
            try
            {
                float percent;
                if (_gpuQuery.TrySample(out percent))
                    _gpuPercent = percent;
            }
            catch
            {
                ReleaseGpu();
                _gpuPercent = float.NaN;
            }
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (!baseline)
            {
                float percent = ReadAndroidGpuPercent();
                if (!float.IsNaN(percent))
                    _gpuPercent = percent;
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static float ReadAndroidGpuPercent()
        {
            try
            {
                const string adrenoPath = "/sys/class/kgsl/kgsl-3d0/gpubusy";
                if (System.IO.File.Exists(adrenoPath))
                {
                    string[] parts = System.IO.File.ReadAllText(adrenoPath).Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    long busy;
                    long total;
                    if (parts.Length >= 2 && long.TryParse(parts[0], out busy) && long.TryParse(parts[1], out total) && total > 0)
                        return Mathf.Clamp((float)(busy * 100d / total), 0f, 100f);
                }
                const string maliPath = "/sys/kernel/gpu/gpu_busy";
                if (System.IO.File.Exists(maliPath))
                {
                    int busy;
                    if (int.TryParse(System.IO.File.ReadAllText(maliPath).Trim(), out busy))
                        return Mathf.Clamp(busy, 0, 100);
                }
            }
            catch
            {
            }
            return float.NaN;
        }
#endif

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        private sealed class WindowsGpuQuery : IDisposable
        {
            private const uint PdhFmtDouble = 0x00000200;
            private const uint PdhMoreData = 0x800007D2;
            private const string GpuEngineCounterPath = @"\GPU Engine(*)\Utilization Percentage";

            [StructLayout(LayoutKind.Sequential)]
            private struct PdhFmtCounterValue
            {
                public uint CStatus;
                public double DoubleValue;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct PdhFmtCounterValueItem
            {
                public IntPtr Name;
                public PdhFmtCounterValue Value;
            }

            [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
            private static extern uint PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);

            [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
            private static extern uint PdhAddEnglishCounter(IntPtr query, string fullCounterPath, IntPtr userData, out IntPtr counter);

            [DllImport("pdh.dll")]
            private static extern uint PdhCollectQueryData(IntPtr query);

            [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
            private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr itemBuffer);

            [DllImport("pdh.dll")]
            private static extern uint PdhCloseQuery(IntPtr query);

            private IntPtr _query;
            private IntPtr _counter;

            public bool IsValid
            {
                get { return _query != IntPtr.Zero && _counter != IntPtr.Zero; }
            }

            public WindowsGpuQuery()
            {
                IntPtr query;
                if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0)
                    return;
                _query = query;
                IntPtr counter;
                if (PdhAddEnglishCounter(query, GpuEngineCounterPath, IntPtr.Zero, out counter) != 0)
                {
                    PdhCloseQuery(query);
                    _query = IntPtr.Zero;
                    return;
                }
                _counter = counter;
            }

            public bool Collect()
            {
                return IsValid && PdhCollectQueryData(_query) == 0;
            }

            public bool TrySample(out float percent)
            {
                percent = float.NaN;
                if (!IsValid || PdhCollectQueryData(_query) != 0)
                    return false;
                uint bufferSize = 0;
                uint itemCount = 0;
                uint status = PdhGetFormattedCounterArray(_counter, PdhFmtDouble, ref bufferSize, ref itemCount, IntPtr.Zero);
                if (status != PdhMoreData)
                    return false;
                if (bufferSize == 0 || itemCount == 0)
                    return false;
                IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);
                try
                {
                    status = PdhGetFormattedCounterArray(_counter, PdhFmtDouble, ref bufferSize, ref itemCount, buffer);
                    if (status != 0)
                        return false;
                    double total = 0d;
                    int stride = Marshal.SizeOf(typeof(PdhFmtCounterValueItem));
                    for (uint i = 0; i < itemCount; i++)
                    {
                        IntPtr itemPointer = IntPtr.Add(buffer, (int)(i * (uint)stride));
                        PdhFmtCounterValueItem item = (PdhFmtCounterValueItem)Marshal.PtrToStructure(itemPointer, typeof(PdhFmtCounterValueItem));
                        if (item.Value.CStatus != 0 || item.Name == IntPtr.Zero)
                            continue;
                        string name = Marshal.PtrToStringUni(item.Name);
                        if (string.IsNullOrEmpty(name) || name.IndexOf("engtype_3D", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (item.Value.DoubleValue > 0d)
                            total += item.Value.DoubleValue;
                    }
                    percent = Mathf.Clamp((float)total, 0f, 100f);
                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }

            public void Dispose()
            {
                if (_query != IntPtr.Zero)
                {
                    try
                    {
                        PdhCloseQuery(_query);
                    }
                    catch
                    {
                    }
                    _query = IntPtr.Zero;
                }
                _counter = IntPtr.Zero;
            }
        }
#endif
    }
}
