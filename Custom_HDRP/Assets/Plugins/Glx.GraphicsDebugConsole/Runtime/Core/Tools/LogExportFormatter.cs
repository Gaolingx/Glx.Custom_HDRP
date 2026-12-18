using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Glx.GraphicsDebug.Core
{
    public sealed class LogExportMetadata
    {
        public DateTime Time;
        public string App;
        public string Product;
        public string Unity;
        public string Platform;
        public string Device;
        public string Os;
        public string Cpu;
        public string Memory;
        public string Gpu;
        public string Vendor;
        public string Version;
        public string Api;
        public string GfxMem;
        public string ShaderLevel;
        public string MaxTex;
        public string Pipeline;
        public int QualityIndex;
        public string Quality;
        public bool FallbackDefault;
        public string Display;
        public int TargetFps;
        public int VSync;
        public string Mode;
        public float Fps;
        public float FrameMs;
        public float MainThreadMs;
        public int DrawCalls;
        public int Batches;
        public int SetPass;
        public int Triangles;
        public int Vertices;
    }

    public static class LogExportFormatter
    {
        public static string Format(LogExportMetadata metadata, IReadOnlyList<LogEntry> entries)
        {
            LogExportMetadata data = metadata ?? new LogExportMetadata { Time = DateTime.Now };
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("=== GLX GraphicsDebugConsole log export ===");
            builder.Append("time=").AppendLine(data.Time.ToString("o", CultureInfo.InvariantCulture));
            builder.Append("app=").Append(data.App ?? string.Empty).Append(" product=").Append(data.Product ?? string.Empty).Append(" unity=").Append(data.Unity ?? string.Empty).Append(" platform=").AppendLine(data.Platform ?? string.Empty);
            builder.Append("device=").Append(data.Device ?? string.Empty).Append(" os=").Append(data.Os ?? string.Empty).Append(" cpu=").Append(data.Cpu ?? string.Empty).Append(" memory=").AppendLine(data.Memory ?? string.Empty);
            builder.Append("gpu=").Append(data.Gpu ?? string.Empty).Append(" vendor=").Append(data.Vendor ?? string.Empty).Append(" version=").Append(data.Version ?? string.Empty).Append(" api=").Append(data.Api ?? string.Empty).Append(" gfxMem=").Append(data.GfxMem ?? string.Empty).Append(" shaderLevel=").Append(data.ShaderLevel ?? string.Empty).Append(" maxTex=").AppendLine(data.MaxTex ?? string.Empty);
            builder.Append("pipeline=").Append(data.Pipeline ?? string.Empty).Append(" quality=").Append(data.Quality ?? string.Empty).Append('(').Append(data.QualityIndex.ToString(CultureInfo.InvariantCulture)).Append(") fallbackDefault=").AppendLine(data.FallbackDefault ? "true" : "false");
            builder.Append("display=").Append(data.Display ?? string.Empty).Append(" mode=").Append(data.Mode ?? string.Empty).Append(" targetFps=").Append(data.TargetFps.ToString(CultureInfo.InvariantCulture)).Append(" vsync=").AppendLine(data.VSync.ToString(CultureInfo.InvariantCulture));
            builder.Append("perf=fps=").Append(data.Fps.ToString("0.##", CultureInfo.InvariantCulture)).Append(" frameMs=").Append(data.FrameMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(" mainThreadMs=").Append(data.MainThreadMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(" drawCalls=").Append(data.DrawCalls.ToString(CultureInfo.InvariantCulture)).Append(" batches=").Append(data.Batches.ToString(CultureInfo.InvariantCulture)).Append(" setPass=").Append(data.SetPass.ToString(CultureInfo.InvariantCulture)).Append(" tris=").Append(data.Triangles.ToString(CultureInfo.InvariantCulture)).Append(" verts=").AppendLine(data.Vertices.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("--- logs (max 2000) ---");
            if (entries != null)
            {
                for (int i = 0; i < entries.Count && i < 2000; ++i)
                {
                    LogEntry entry = entries[i];
                    if (entry == null) continue;
                    builder.Append('[').Append(entry.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append("] [").Append(entry.Type ?? string.Empty).Append("] ").AppendLine(entry.Message ?? string.Empty);
                    if (!string.IsNullOrEmpty(entry.StackTrace))
                    {
                        builder.AppendLine(entry.StackTrace);
                    }
                }
            }
            return builder.ToString();
        }

        public static string Format(IReadOnlyList<LogEntry> entries)
        {
            return Format(new LogExportMetadata { Time = DateTime.Now }, entries);
        }
    }
}
