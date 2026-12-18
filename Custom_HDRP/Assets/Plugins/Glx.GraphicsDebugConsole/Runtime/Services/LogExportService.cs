using System;
using System.Globalization;
using System.IO;
using System.Text;
using Glx.GraphicsDebug.Core;
using IngameDebugConsole;
using UnityEngine;

namespace Glx.GraphicsDebug.Runtime
{
    public sealed class ExportResult
    {
        public readonly bool Success;
        public readonly string Path;
        public readonly string Error;

        public ExportResult(bool success, string path, string error)
        {
            Success = success;
            Path = path ?? string.Empty;
            Error = error ?? string.Empty;
        }

        public static ExportResult Failed(string error)
        {
            return new ExportResult(false, string.Empty, error);
        }
    }

    // Kept as a source-compatible adapter for callers that already provide fallback entries.
    public readonly struct FallbackLogEntry
    {
        public readonly DateTime Time;
        public readonly LogType Type;
        public readonly string Message;
        public readonly string StackTrace;

        public FallbackLogEntry(DateTime time, LogType type, string message, string stackTrace)
        {
            Time = time;
            Type = type;
            Message = message ?? string.Empty;
            StackTrace = stackTrace ?? string.Empty;
        }
    }

    public sealed class LogExportService : IDisposable
    {
        private const int MaxFallbackEntries = 2000;
        private readonly object sync = new object();
        private readonly LogRingBuffer fallbackEntries = new LogRingBuffer(MaxFallbackEntries);
        private readonly SystemInfoProvider systemInfoProvider;
        private bool disposed;

        public LogExportService()
            : this(new SystemInfoProvider())
        {
        }

        public LogExportService(SystemInfoProvider systemInfoProvider)
        {
            this.systemInfoProvider = systemInfoProvider ?? new SystemInfoProvider();
            Application.logMessageReceivedThreaded += OnLogMessageReceived;
        }

        public int FallbackCount
        {
            get
            {
                lock (sync)
                    return fallbackEntries.Count;
            }
        }

        public ExportResult Export()
        {
            string path;
            try
            {
                path = System.IO.Path.Combine(
                    Application.persistentDataPath,
                    "GraphicsDebugConsole",
                    "logs",
                    "gdc_" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
            }
            catch (Exception exception)
            {
                return ExportResult.Failed(exception.Message);
            }

            return Export(path);
        }

        public ExportResult Export(string path)
        {
            lock (sync)
            {
                if (disposed)
                    return ExportResult.Failed("LogExportService has been disposed.");
            }

            if (string.IsNullOrEmpty(path))
                return ExportResult.Failed("Export path is empty.");

            try
            {
                string directory = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                SystemInfoSnapshot info = systemInfoProvider.GetSnapshot();
                PerfSample perf = PerfSample.NotAvailable;
                LogExportMetadata metadata = CreateMetadata(info, DateTime.Now, perf);
                string content;
                string debugManagerLogs;
                if (TryReadDebugManagerLogs(out debugManagerLogs))
                {
                    content = LogExportFormatter.Format(metadata, null) + debugManagerLogs;
                }
                else
                {
                    content = LogExportFormatter.Format(metadata, fallbackEntries.Snapshot());
                }

                File.WriteAllText(path, content, new UTF8Encoding(false));
                return new ExportResult(true, path, string.Empty);
            }
            catch (Exception exception)
            {
                return ExportResult.Failed(exception.Message);
            }
        }

        public void AddFallbackLog(string message, string stackTrace, LogType type)
        {
            AddFallbackLog(new FallbackLogEntry(DateTime.Now, type, message, stackTrace));
        }

        public void AddFallbackLog(FallbackLogEntry entry)
        {
            AddFallbackLog(new LogEntry(entry.Time, entry.Type.ToString(), entry.Message, entry.StackTrace));
        }

        public void AddFallbackLog(LogEntry entry)
        {
            if (entry == null)
                return;

            lock (sync)
            {
                if (disposed)
                    return;
                fallbackEntries.Add(entry);
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (disposed)
                    return;

                // Mark first so a callback already queued by Unity cannot append after cleanup.
                disposed = true;
                fallbackEntries.Clear();
            }

            Application.logMessageReceivedThreaded -= OnLogMessageReceived;
        }

        private bool TryReadDebugManagerLogs(out string logs)
        {
            logs = null;
            try
            {
                DebugLogManager manager = DebugLogManager.Instance;
                if (manager == null)
                    return false;

                string result = manager.GetAllLogs(MaxFallbackEntries, float.PositiveInfinity);
                if (!string.IsNullOrEmpty(result))
                {
                    logs = result;
                    return true;
                }
            }
            catch
            {
                // Fall back to the thread-safe ring when the optional console is unavailable.
            }

            return false;
        }

        private void OnLogMessageReceived(string condition, string stackTrace, LogType type)
        {
            lock (sync)
            {
                if (disposed)
                    return;
                fallbackEntries.Enqueue(DateTime.Now, type.ToString(), condition, stackTrace);
            }
        }

        private static LogExportMetadata CreateMetadata(SystemInfoSnapshot info, DateTime time, PerfSample perf)
        {
            info = info ?? new SystemInfoSnapshot();
            return new LogExportMetadata
            {
                Time = time,
                App = Value(info.ProductName),
                Product = Value(info.ProductName),
                Unity = Value(info.UnityVersion),
                Platform = Value(info.Platform),
                Device = Value(info.DeviceModel),
                Os = Value(info.OperatingSystem),
                Cpu = Value(info.ProcessorType),
                Memory = Memory(info.SystemMemoryMB),
                Gpu = Value(info.GraphicsDeviceName),
                Vendor = Value(info.GraphicsDeviceVendor),
                Version = Value(info.GraphicsDeviceVersion),
                Api = Value(info.GraphicsApi),
                GfxMem = Memory(info.GraphicsMemoryMB),
                ShaderLevel = Number(info.GraphicsShaderLevel),
                MaxTex = Number(info.MaxTextureSize),
                Pipeline = Value(info.PipelineName) + " (id=" + info.PipelineInstanceId.ToString(CultureInfo.InvariantCulture) + ")",
                QualityIndex = info.QualityIndex,
                Quality = Value(info.QualityName),
                FallbackDefault = info.UsesDefaultPipeline,
                Display = Number(info.ScreenWidth) + "x" + Number(info.ScreenHeight) + "@" + Number(info.RefreshRateHz),
                TargetFps = info.TargetFrameRate,
                VSync = info.VSyncCount,
                Mode = Value(info.FullScreenMode),
                Fps = perf.Fps,
                FrameMs = perf.FrameMs,
                MainThreadMs = perf.MainThreadMs,
                DrawCalls = ToInt(perf.DrawCalls),
                Batches = ToInt(perf.Batches),
                SetPass = ToInt(perf.SetPassCalls),
                Triangles = ToInt(perf.Triangles),
                Vertices = ToInt(perf.Vertices)
            };
        }

        private static string Value(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            return value.Replace("\r", " ").Replace("\n", " ");
        }

        private static string Number(int value)
        {
            return value < 0 ? "N/A" : value.ToString(CultureInfo.InvariantCulture);
        }

        private static string Number(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value)
                ? "N/A"
                : value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string Memory(int value)
        {
            return value < 0 ? "N/A" : value.ToString(CultureInfo.InvariantCulture) + "MB";
        }

        private static int ToInt(long value)
        {
            if (value < 0)
                return -1;
            return value > int.MaxValue ? int.MaxValue : (int)value;
        }
    }
}
