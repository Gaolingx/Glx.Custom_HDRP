using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace Glx.GraphicsDebug.Runtime
{
    public sealed class SystemInfoSnapshot
    {
        public string DeviceModel = "N/A";
        public string DeviceName = "N/A";
        public string OperatingSystem = "N/A";
        public string OperatingSystemFamily = "N/A";
        public string ProcessorType = "N/A";
        public int ProcessorCount = -1;
        public int ProcessorFrequencyMHz = -1;
        public int SystemMemoryMB = -1;
        public string GraphicsDeviceName = "N/A";
        public string GraphicsDeviceVendor = "N/A";
        public string GraphicsDeviceVersion = "N/A";
        public string GraphicsApi = "N/A";
        public int GraphicsMemoryMB = -1;
        public int GraphicsShaderLevel = -1;
        public int MaxTextureSize = -1;
        public bool? SupportsComputeShaders;
        public bool? SupportsRayTracing;
        public string ApplicationVersion = "N/A";
        public string ProductName = "N/A";
        public string UnityVersion = "N/A";
        public string Platform = "N/A";
        public int ScreenWidth = -1;
        public int ScreenHeight = -1;
        public float RefreshRateHz = float.NaN;
        public string FullScreenMode = "N/A";
        public int TargetFrameRate = -1;
        public int VSyncCount = -1;
        public int QualityIndex = -1;
        public string QualityName = "N/A";
        public string PipelineName = "N/A";
        public int PipelineInstanceId;
        public bool UsesDefaultPipeline;
        public bool IsHdrp;

        public SystemInfoSnapshot Copy()
        {
            return (SystemInfoSnapshot)MemberwiseClone();
        }
    }

    public sealed class SystemInfoProvider
    {
        private static readonly object CacheLock = new object();
        private static SystemInfoSnapshot staticSnapshot;

        private readonly Func<float> clock;
        private SystemInfoSnapshot snapshot;
        private float lastRefresh = float.NegativeInfinity;

        public SystemInfoProvider()
            : this(null)
        {
        }

        public SystemInfoProvider(Func<float> clock)
        {
            this.clock = clock ?? (() => Time.realtimeSinceStartup);
            snapshot = GetStaticSnapshot().Copy();
        }

        public SystemInfoSnapshot GetSnapshot()
        {
            return Refresh(clock());
        }

        public SystemInfoSnapshot Refresh(float now)
        {
            if (float.IsNaN(now) || float.IsInfinity(now))
            {
                RefreshDynamicFields(snapshot);
                return snapshot.Copy();
            }

            if (float.IsNegativeInfinity(lastRefresh) || now - lastRefresh >= 0.25f || now < lastRefresh)
            {
                RefreshDynamicFields(snapshot);
                lastRefresh = now;
            }

            return snapshot.Copy();
        }

        public static void ResetStaticCache()
        {
            lock (CacheLock)
                staticSnapshot = null;
        }

        private static SystemInfoSnapshot GetStaticSnapshot()
        {
            lock (CacheLock)
            {
                if (staticSnapshot == null)
                    staticSnapshot = CaptureStaticFields();
                return staticSnapshot;
            }
        }

        private static SystemInfoSnapshot CaptureStaticFields()
        {
            var result = new SystemInfoSnapshot();
            result.DeviceModel = ReadString(() => SystemInfo.deviceModel);
            result.DeviceName = ReadString(() => SystemInfo.deviceName);
            result.OperatingSystem = ReadString(() => SystemInfo.operatingSystem);
            result.OperatingSystemFamily = ReadString(() => SystemInfo.operatingSystemFamily.ToString());
            result.ProcessorType = ReadString(() => SystemInfo.processorType);
            result.ProcessorCount = ReadInt(() => SystemInfo.processorCount);
            result.ProcessorFrequencyMHz = ReadInt(() => SystemInfo.processorFrequency);
            result.SystemMemoryMB = ReadInt(() => SystemInfo.systemMemorySize);
            result.GraphicsDeviceName = ReadString(() => SystemInfo.graphicsDeviceName);
            result.GraphicsDeviceVendor = ReadString(() => SystemInfo.graphicsDeviceVendor);
            result.GraphicsDeviceVersion = ReadString(() => SystemInfo.graphicsDeviceVersion);
            result.GraphicsApi = ReadString(() => SystemInfo.graphicsDeviceType.ToString());
            result.GraphicsMemoryMB = ReadInt(() => SystemInfo.graphicsMemorySize);
            result.GraphicsShaderLevel = ReadInt(() => SystemInfo.graphicsShaderLevel);
            result.MaxTextureSize = ReadInt(() => SystemInfo.maxTextureSize);
            result.SupportsComputeShaders = ReadBool(() => SystemInfo.supportsComputeShaders);
            result.SupportsRayTracing = ReadBool(() => SystemInfo.supportsRayTracing);
            result.ApplicationVersion = ReadString(() => Application.version);
            result.ProductName = ReadString(() => Application.productName);
            result.UnityVersion = ReadString(() => Application.unityVersion);
            result.Platform = ReadString(() => Application.platform.ToString());
            return result;
        }

        private static void RefreshDynamicFields(SystemInfoSnapshot result)
        {
            result.ScreenWidth = ReadInt(() => Screen.width);
            result.ScreenHeight = ReadInt(() => Screen.height);
            result.RefreshRateHz = ReadFloat(() => (float)Screen.currentResolution.refreshRateRatio.value);
            result.FullScreenMode = ReadString(() => Screen.fullScreenMode.ToString());
            result.TargetFrameRate = ReadInt(() => Application.targetFrameRate);
            result.VSyncCount = ReadInt(() => QualitySettings.vSyncCount);
            result.QualityIndex = ReadInt(() => QualitySettings.GetQualityLevel());
            result.QualityName = ReadQualityName(result.QualityIndex);

            try
            {
                RenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline;
                result.PipelineName = asset == null ? "N/A" : SafeString(asset.name);
                result.PipelineInstanceId = asset == null ? 0 : asset.GetInstanceID();
                result.UsesDefaultPipeline = asset == null;
                result.IsHdrp = asset != null && asset.GetType().FullName != null && asset.GetType().FullName.IndexOf("HighDefinition", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                result.PipelineName = "N/A";
                result.PipelineInstanceId = 0;
                result.UsesDefaultPipeline = true;
                result.IsHdrp = false;
            }
        }

        private static string ReadQualityName(int index)
        {
            try
            {
                string[] names = QualitySettings.names;
                return names != null && index >= 0 && index < names.Length ? SafeString(names[index]) : "N/A";
            }
            catch
            {
                return "N/A";
            }
        }

        private static string ReadString(Func<string> reader)
        {
            try
            {
                return SafeString(reader());
            }
            catch
            {
                return "N/A";
            }
        }

        private static int ReadInt(Func<int> reader)
        {
            try
            {
                return reader();
            }
            catch
            {
                return -1;
            }
        }

        private static float ReadFloat(Func<float> reader)
        {
            try
            {
                float value = reader();
                return float.IsNaN(value) || float.IsInfinity(value) ? float.NaN : value;
            }
            catch
            {
                return float.NaN;
            }
        }

        private static bool? ReadBool(Func<bool> reader)
        {
            try
            {
                return reader();
            }
            catch
            {
                return null;
            }
        }

        private static string SafeString(string value)
        {
            return string.IsNullOrEmpty(value) ? "N/A" : value;
        }
    }
}
