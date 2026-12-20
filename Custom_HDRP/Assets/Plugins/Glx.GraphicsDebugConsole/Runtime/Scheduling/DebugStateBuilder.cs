using System;
using System.Collections.Generic;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;
using Glx.GraphicsDebug.Runtime.Catalog;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Glx.GraphicsDebug.Runtime.Scheduling
{
    using CorePerfSnapshot = Glx.GraphicsDebug.Core.PerfSnapshot;
    using CoreSystemInfoSnapshot = Glx.GraphicsDebug.Core.SystemInfoSnapshot;
    using RuntimeSystemInfoSnapshot = Glx.GraphicsDebug.Runtime.SystemInfoSnapshot;

    public sealed class DebugStateBuilder
    {
        private readonly QualitySettingsBackend _quality;
        private readonly DisplayBackend _display;
        private readonly HdrpPipelineBackend _pipeline;
        private readonly IFeatureCoverage _coverage;
        private readonly PerfSampler _perfSampler;
        private readonly SystemInfoProvider _systemInfoProvider;
        private readonly Func<string> _exportStatusProvider;
        private readonly VolumeBackend _volumes;
        private readonly RenderDebugBackend _renderDebug;

        public DebugStateBuilder(
            QualitySettingsBackend quality,
            DisplayBackend display,
            HdrpPipelineBackend pipeline,
            IFeatureCoverage coverage = null,
            PerfSampler perfSampler = null,
            SystemInfoProvider systemInfoProvider = null,
            Func<string> exportStatusProvider = null,
            VolumeBackend volumes = null,
            RenderDebugBackend renderDebug = null)
        {
            _quality = quality;
            _display = display;
            _pipeline = pipeline;
            _coverage = coverage;
            _perfSampler = perfSampler;
            _systemInfoProvider = systemInfoProvider;
            _exportStatusProvider = exportStatusProvider;
            _volumes = volumes;
            _renderDebug = renderDebug;
        }

        public DebugStateSnapshot Build(SchedulerState state, bool busy, string busyReason = null)
        {
            return new DebugStateSnapshot
            {
                Busy = busy,
                BusyReason = busy ? (busyReason ?? string.Empty) : string.Empty,
                State = state,
                Presets = _quality != null ? _quality.ReadPresets() : Array.Empty<QualityPresetInfo>(),
                ActiveQualityIndex = _quality != null ? _quality.GetCurrentIndex() : -1,
                Display = _display != null ? _display.ReadCurrent() : EmptyDisplay(),
                Pipeline = BuildPipeline(state),
                Volumes = _volumes != null ? _volumes.BuildSnapshot() : VolumeSnapshot.Empty,
                RenderOptions = _renderDebug != null ? _renderDebug.BuildSnapshot() : new RenderOptionsSnapshot(),
                Perf = BuildPerf(),
                SysInfo = BuildSystemInfo(),
                ExportStatus = _exportStatusProvider != null ? (_exportStatusProvider() ?? string.Empty) : string.Empty
            };
        }

        private PipelineSnapshot BuildPipeline(SchedulerState state)
        {
            PipelineReadResult current = _pipeline != null
                ? _pipeline.ReadCurrent()
                : new PipelineReadResult(false, null, null);
            var fields = new List<RpFieldViewState>(RpTunableCatalog.Bindings.Count);
            bool anyDirty = false;
            if (current.IsHdrp)
            {
                RenderPipelineSettings settings = current.Asset.currentPlatformRenderPipelineSettings;
                for (int i = 0; i < RpTunableCatalog.Bindings.Count; i++)
                {
                    RpBinding binding = RpTunableCatalog.Bindings[i];
                    object value = binding.Read(ref settings);
                    string reason;
                    RpFieldAvailability availability = ResolveAvailability(binding, value, out reason);
                    object draft = null;
                    bool hasDraft = false;
                    if (_pipeline != null)
                        hasDraft = _pipeline.TryGetDraft(binding.Descriptor.Id, out draft);
                    bool isDirty = hasDraft && !object.Equals(draft, value);
                    anyDirty |= isDirty;
                    fields.Add(new RpFieldViewState
                    {
                        Descriptor = binding.Descriptor,
                        Value = value,
                        PendingValue = hasDraft ? draft : null,
                        IsDirty = isDirty,
                        Availability = availability,
                        AvailabilityReason = reason
                    });
                }
            }
            else
            {
                for (int i = 0; i < RpTunableCatalog.Bindings.Count; i++)
                {
                    fields.Add(new RpFieldViewState
                    {
                        Descriptor = RpTunableCatalog.Bindings[i].Descriptor,
                        Value = null,
                        PendingValue = null,
                        IsDirty = false,
                        Availability = RpFieldAvailability.NotSupportedOnPipeline,
                        AvailabilityReason = "The active render pipeline is not HDRP."
                    });
                }
            }

            return new PipelineSnapshot
            {
                AssetName = current.AssetName,
                AssetId = current.AssetId,
                IsHdrp = current.IsHdrp,
                Groups = fields,
                AnyDirty = anyDirty,
                AnyRebuildPending = state == SchedulerState.Rebuilding || state == SchedulerState.Verifying
            };
        }

        private RpFieldAvailability ResolveAvailability(RpBinding binding, object value, out string reason)
        {
            if (binding == null || binding.Descriptor == null || !binding.Descriptor.Editable || binding.Set == null)
            {
                reason = "Read-only";
                return RpFieldAvailability.ReadOnly;
            }

            string gate = binding.Descriptor.FeatureGate;
            bool isFeature = string.Equals(binding.Descriptor.GroupId, "Features", StringComparison.Ordinal);
            if (value is bool && !(bool)value)
            {
                if (string.IsNullOrEmpty(gate))
                {
                    if (isFeature)
                    {
                        reason = "Feature is not covered by the build.";
                        return RpFieldAvailability.DisabledByBuildCoverage;
                    }
                }
                else if (_coverage == null || !_coverage.IsCovered(gate))
                {
                    reason = "Feature is not covered by the build.";
                    return RpFieldAvailability.DisabledByBuildCoverage;
                }
            }

            reason = null;
            return RpFieldAvailability.Available;
        }

        private CorePerfSnapshot BuildPerf()
        {
            PerfSample sample = _perfSampler != null ? _perfSampler.LastSample : PerfSample.NotAvailable;
            if (!sample.IsAvailable)
            {
                return new CorePerfSnapshot
                {
                    Fps = float.NaN,
                    FrameMs = float.NaN,
                    MainThreadMs = float.NaN,
                    RenderThreadMs = float.NaN,
                    DrawCalls = -1,
                    Batches = -1,
                    SavedByBatching = -1,
                    SetPassCalls = -1,
                    Triangles = -1,
                    Vertices = -1,
                    ShadowCasters = -1,
                    VisibleSkinnedMeshes = -1,
                    AnimationsPlaying = -1,
                    AnimatorsPlaying = -1,
                    ParticleCount = -1,
                    ParticleEmitterCount = -1,
                    ScreenWidth = -1,
                    ScreenHeight = -1,
                    RenderWidth = -1,
                    RenderHeight = -1,
                    UsedMemoryBytes = -1,
                    ReservedMemoryBytes = -1,
                    CpuLoadPercent = float.NaN,
                    GpuLoadPercent = float.NaN
                };
            }

            return new CorePerfSnapshot
            {
                Fps = sample.Fps,
                FrameMs = sample.FrameMs,
                MainThreadMs = sample.MainThreadMs,
                RenderThreadMs = sample.RenderThreadMs,
                DrawCalls = ToInt(sample.DrawCalls),
                Batches = ToInt(sample.Batches),
                SavedByBatching = ToInt(sample.SavedByBatching),
                SetPassCalls = ToInt(sample.SetPassCalls),
                Triangles = ToInt(sample.Triangles),
                Vertices = ToInt(sample.Vertices),
                ShadowCasters = ToInt(sample.ShadowCasters),
                VisibleSkinnedMeshes = ToInt(sample.VisibleSkinnedMeshes),
                AnimationsPlaying = sample.AnimationsPlaying,
                AnimatorsPlaying = sample.AnimatorsPlaying,
                ParticleCount = sample.ParticleCount,
                ParticleEmitterCount = sample.ParticleEmitterCount,
                ScreenWidth = sample.ScreenWidth,
                ScreenHeight = sample.ScreenHeight,
                RenderWidth = sample.RenderWidth,
                RenderHeight = sample.RenderHeight,
                UsedMemoryBytes = sample.SystemMemoryBytes,
                ReservedMemoryBytes = sample.ReservedMemoryBytes,
                CpuLoadPercent = sample.CpuLoadPercent,
                GpuLoadPercent = sample.GpuLoadPercent
            };
        }

        private CoreSystemInfoSnapshot BuildSystemInfo()
        {
            RuntimeSystemInfoSnapshot info = _systemInfoProvider != null ? _systemInfoProvider.GetSnapshot() : null;
            if (info == null)
            {
                return new CoreSystemInfoSnapshot
                {
                    DeviceName = "N/A",
                    OperatingSystem = "N/A",
                    Processor = "N/A",
                    GraphicsDevice = "N/A",
                    GraphicsApi = "N/A",
                    Pipeline = "N/A",
                    UnityVersion = "N/A",
                    SystemMemoryMb = -1,
                    GraphicsMemoryMb = -1
                };
            }

            return new CoreSystemInfoSnapshot
            {
                DeviceName = Safe(info.DeviceName),
                OperatingSystem = Safe(info.OperatingSystem),
                Processor = Safe(info.ProcessorType),
                GraphicsDevice = Safe(info.GraphicsDeviceName),
                GraphicsApi = Safe(info.GraphicsApi),
                Pipeline = Safe(info.PipelineName),
                UnityVersion = Safe(info.UnityVersion),
                SystemMemoryMb = info.SystemMemoryMB,
                GraphicsMemoryMb = info.GraphicsMemoryMB
            };
        }

        private static DisplaySnapshot EmptyDisplay()
        {
            return new DisplaySnapshot
            {
                TargetFrameRate = -1,
                VSyncCount = -1,
                Width = -1,
                Height = -1,
                FullScreenMode = FullScreenModeValue.Windowed,
                RefreshRate = 0,
                QuickResolutions = Array.Empty<ResolutionValue>()
            };
        }

        private static int ToInt(long value)
        {
            if (value < 0)
                return -1;
            if (value > int.MaxValue)
                return int.MaxValue;
            return (int)value;
        }

        private static string Safe(string value)
        {
            return string.IsNullOrEmpty(value) ? "N/A" : value;
        }
    }
}
