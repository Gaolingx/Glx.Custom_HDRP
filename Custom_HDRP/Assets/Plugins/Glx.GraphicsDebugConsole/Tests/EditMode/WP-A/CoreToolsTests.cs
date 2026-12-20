using System;
using System.Collections.Generic;
using NUnit.Framework;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_A
{
    public sealed class CoreToolsTests
    {
        [Test]
        public void FpsMathComputesAverageAndWorstWindow()
        {
            IReadOnlyList<float> frames = new[] { 0.01f, 0.02f, 0.04f };

            Assert.AreEqual(42.857f, FpsMath.AverageFps(frames), 0.01f);
            Assert.AreEqual(25f, FpsMath.WorstFps(frames), 0.001f);
            Assert.AreEqual(23.333f, FpsMath.AverageFrameMilliseconds(frames), 0.01f);
            Assert.AreEqual(40f, FpsMath.WorstFrameMilliseconds(frames), 0.001f);
        }

        [Test]
        public void RingBufferEvictsOldestAndReturnsChronologicalSnapshot()
        {
            LogRingBuffer buffer = new LogRingBuffer(2);
            buffer.Enqueue(new DateTime(2026, 1, 1, 0, 0, 1), "Log", "one");
            buffer.Enqueue(new DateTime(2026, 1, 1, 0, 0, 2), "Warning", "two");
            buffer.Enqueue(new DateTime(2026, 1, 1, 0, 0, 3), "Error", "three");

            IReadOnlyList<LogEntry> entries = buffer.Snapshot();

            Assert.AreEqual(2, entries.Count);
            Assert.AreEqual("two", entries[0].Message);
            Assert.AreEqual("three", entries[1].Message);
        }

        [Test]
        public void FormatterWritesRequiredHeaderAndStackTrace()
        {
            LogExportMetadata metadata = new LogExportMetadata
            {
                Time = new DateTime(2026, 1, 1, 12, 30, 0),
                App = "Custom_HDRP",
                Product = "Sponza_2",
                Unity = "2022.3.62f1",
                Platform = "WindowsPlayer",
                Pipeline = "HDRP Balanced",
                Quality = "Medium",
                QualityIndex = 2,
                Display = "1920x1080@60",
                TargetFps = -1,
                VSync = 1
            };
            string output = LogExportFormatter.Format(metadata, new[] { new LogEntry(metadata.Time, "Error", "broken", "stack") });

            StringAssert.Contains("=== GLX GraphicsDebugConsole log export ===", output);
            StringAssert.Contains("pipeline=HDRP Balanced quality=Medium(2)", output);
            StringAssert.Contains("[Error] broken", output);
            StringAssert.Contains("stack", output);
        }

        [Test]
        public void DebugStateSnapshotValueEqualsComparesAllSnapshotValues()
        {
            DebugStateSnapshot left = CreateSnapshot();
            DebugStateSnapshot right = CreateSnapshot();

            Assert.IsTrue(left.ValueEquals(right));
            Assert.IsTrue(DebugStateSnapshot.AreEqual(left, right));

            AssertSnapshotsDiffer(snapshot => snapshot.Busy = !snapshot.Busy);
            AssertSnapshotsDiffer(snapshot => snapshot.BusyReason = "different reason");
            AssertSnapshotsDiffer(snapshot => snapshot.State = SchedulerState.Verifying);
            AssertSnapshotsDiffer(snapshot => snapshot.ActiveQualityIndex = 3);
            AssertSnapshotsDiffer(snapshot => snapshot.Presets[0].Type = GraphicsType.High);
            AssertSnapshotsDiffer(snapshot => snapshot.Presets[0].QualityIndex = 4);
            AssertSnapshotsDiffer(snapshot => snapshot.Presets[0].QualityName = "Different");
            AssertSnapshotsDiffer(snapshot => snapshot.Presets[0].RpAssetName = "Different Asset");
            AssertSnapshotsDiffer(snapshot => snapshot.Presets[0].RpAssetInstanceId = 22);
            AssertSnapshotsDiffer(snapshot => snapshot.Presets[0].IsActive = !snapshot.Presets[0].IsActive);
            AssertSnapshotsDiffer(snapshot => snapshot.Presets[0].UsesDefaultAsset = !snapshot.Presets[0].UsesDefaultAsset);
            AssertSnapshotsDiffer(snapshot => snapshot.ExportStatus = "failed");
            AssertSnapshotsDiffer(snapshot => snapshot.Display.TargetFrameRate = 30);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.AssetName = "Different Asset");
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.AssetId = 8);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.IsHdrp = !snapshot.Pipeline.IsHdrp);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.AnyDirty = !snapshot.Pipeline.AnyDirty);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.AnyRebuildPending = !snapshot.Pipeline.AnyRebuildPending);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.Groups[0].Descriptor.EnumNames[0] = "Different");
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.Groups[0].Value = 9);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.Groups[0].PendingValue = 8);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.Groups[0].IsDirty = !snapshot.Pipeline.Groups[0].IsDirty);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.Groups[0].Availability = RpFieldAvailability.ReadOnly);
            AssertSnapshotsDiffer(snapshot => snapshot.Pipeline.Groups[0].AvailabilityReason = "Different");
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.FrameMs = 20f);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.RenderThreadMs = 4.5f);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.DrawCalls = 99);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.ShadowCasters = 12);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.SavedByBatching = 5);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.VisibleSkinnedMeshes = 3);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.AnimationsPlaying = 2);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.AnimatorsPlaying = 1);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.ParticleCount = 34);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.ParticleEmitterCount = 2);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.ScreenWidth = 2560);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.RenderHeight = 1080);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.UsedMemoryBytes = 1024L);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.ReservedMemoryBytes = 2048L);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.CpuLoadPercent = 12.5f);
            AssertSnapshotsDiffer(snapshot => snapshot.Perf.GpuLoadPercent = 48f);
            AssertSnapshotsDiffer(snapshot => snapshot.SysInfo.DeviceName = "Different Device");
            AssertSnapshotsDiffer(snapshot => snapshot.SysInfo.GraphicsMemoryMb = 4096);
            AssertSnapshotsDiffer(snapshot => snapshot.RenderOptions.LodCrossFade = !snapshot.RenderOptions.LodCrossFade);
            AssertSnapshotsDiffer(snapshot => snapshot.RenderOptions.GlobalMaterialMipBiasOverride = !snapshot.RenderOptions.GlobalMaterialMipBiasOverride);
            AssertSnapshotsDiffer(snapshot => snapshot.RenderOptions.TextureMipmapLimit = 3);
        }

        [Test]
        public void DisplaySnapshotComparesQuickResolutionsAndHashValues()
        {
            DisplaySnapshot left = new DisplaySnapshot
            {
                Width = 1920,
                Height = 1080,
                QuickResolutions = new[] { new ResolutionValue(1280, 720, 60), new ResolutionValue(1920, 1080, 60) }
            };
            DisplaySnapshot equal = new DisplaySnapshot
            {
                Width = 1920,
                Height = 1080,
                QuickResolutions = new[] { new ResolutionValue(1280, 720, 60), new ResolutionValue(1920, 1080, 60) }
            };
            DisplaySnapshot different = new DisplaySnapshot
            {
                Width = 1920,
                Height = 1080,
                QuickResolutions = new[] { new ResolutionValue(1280, 720, 60), new ResolutionValue(2560, 1440, 60) }
            };

            Assert.IsTrue(left.Equals(equal));
            Assert.AreEqual(left.GetHashCode(), equal.GetHashCode());
            Assert.IsFalse(left.Equals(different));
            Assert.AreNotEqual(left.GetHashCode(), different.GetHashCode());
            Assert.IsFalse(DisplaySnapshot.AreEqual(new DisplaySnapshot { QuickResolutions = null }, new DisplaySnapshot { QuickResolutions = new ResolutionValue[0] }));
        }

        [Test]
        public void DebugStateSnapshotValueEqualsHandlesNullNestedValues()
        {
            DebugStateSnapshot left = new DebugStateSnapshot();
            DebugStateSnapshot right = new DebugStateSnapshot();

            Assert.IsTrue(left.ValueEquals(right));
            right.Display = new DisplaySnapshot();
            Assert.IsFalse(left.ValueEquals(right));
            Assert.IsFalse(DebugStateSnapshot.AreEqual(left, null));
            Assert.IsTrue(DebugStateSnapshot.AreEqual(null, null));
            RenderOptionsSnapshot renderLeft = new RenderOptionsSnapshot { LodCrossFade = true, GlobalMaterialMipBiasOverride = false, TextureMipmapLimit = 1 };
            RenderOptionsSnapshot renderRight = new RenderOptionsSnapshot { LodCrossFade = true, GlobalMaterialMipBiasOverride = false, TextureMipmapLimit = 1 };
            Assert.IsTrue(RenderOptionsSnapshot.AreEqual(renderLeft, renderRight));
            renderRight.GlobalMaterialMipBiasOverride = true;
            Assert.IsFalse(RenderOptionsSnapshot.AreEqual(renderLeft, renderRight));
            renderRight.GlobalMaterialMipBiasOverride = false;
            renderRight.TextureMipmapLimit = 2;
            Assert.IsFalse(RenderOptionsSnapshot.AreEqual(renderLeft, renderRight));
            Assert.IsFalse(RenderOptionsSnapshot.AreEqual(renderLeft, null));
        }

        [Test]
        public void FeatureCoverageAllowsDisableButRejectsUncoveredEnable()
        {
            DebugFeatureCoverage coverage = new DebugFeatureCoverage { AnySupportedFeatures = new[] { "Decals" } };
            RpFieldDescriptor descriptor = new RpFieldDescriptor { Id = "supportSSR", FeatureGate = "SSR" };

            Assert.AreEqual(RpFieldAvailability.Available, coverage.GetAvailability(descriptor, true, false));
            Assert.AreEqual(RpFieldAvailability.DisabledByBuildCoverage, coverage.GetAvailability(descriptor, false, true));
        }

        private static void AssertSnapshotsDiffer(Action<DebugStateSnapshot> mutate)
        {
            DebugStateSnapshot left = CreateSnapshot();
            DebugStateSnapshot right = CreateSnapshot();
            mutate(right);

            Assert.IsFalse(left.ValueEquals(right));
            Assert.IsFalse(DebugStateSnapshot.AreEqual(left, right));
        }

        private static DebugStateSnapshot CreateSnapshot()
        {
            return new DebugStateSnapshot
            {
                Busy = true,
                BusyReason = "Applying pipeline",
                State = SchedulerState.Rebuilding,
                Presets = new[]
                {
                    new QualityPresetInfo
                    {
                        Type = GraphicsType.Medium,
                        QualityIndex = 2,
                        QualityName = "Medium",
                        RpAssetName = "Balanced",
                        RpAssetInstanceId = 12,
                        IsActive = true,
                        UsesDefaultAsset = false
                    }
                },
                ActiveQualityIndex = 2,
                Display = new DisplaySnapshot
                {
                    TargetFrameRate = 60,
                    VSyncCount = 1,
                    Width = 1920,
                    Height = 1080,
                    FullScreenMode = FullScreenModeValue.FullScreenWindow,
                    RefreshRate = 60,
                    QuickResolutions = new[] { new ResolutionValue(1280, 720, 60) }
                },
                Pipeline = new PipelineSnapshot
                {
                    AssetName = "Balanced",
                    AssetId = 7,
                    IsHdrp = true,
                    AnyDirty = true,
                    AnyRebuildPending = true,
                    Groups = new[]
                    {
                        new RpFieldViewState
                        {
                            Descriptor = new RpFieldDescriptor
                            {
                                Id = "lighting.quality",
                                GroupId = "Lighting",
                                Label = "Quality",
                                Tooltip = "Lighting quality",
                                Kind = RpValueKind.Int,
                                RebuildRequired = true,
                                FeatureGate = "Lighting",
                                Min = 0,
                                Max = 10,
                                Step = 1,
                                EnumNames = new[] { "Low", "High" }
                            },
                            Value = 1,
                            PendingValue = 2,
                            IsDirty = true,
                            Availability = RpFieldAvailability.Available,
                            AvailabilityReason = ""
                        }
                    }
                },
                Perf = new PerfSnapshot
                {
                    Fps = 60f,
                    FrameMs = 16.67f,
                    MainThreadMs = 8f,
                    DrawCalls = 42,
                    Batches = 30,
                    SetPassCalls = 12,
                    Triangles = 1000,
                    Vertices = 2000
                },
                RenderOptions = new RenderOptionsSnapshot
                {
                    LodCrossFade = false,
                    GlobalMaterialMipBiasOverride = true,
                    TextureMipmapLimit = 1
                },
                SysInfo = new SystemInfoSnapshot
                {
                    DeviceName = "Test Device",
                    OperatingSystem = "Test OS",
                    Processor = "Test CPU",
                    GraphicsDevice = "Test GPU",
                    GraphicsApi = "Test API",
                    Pipeline = "HDRP",
                    UnityVersion = "Test Unity",
                    SystemMemoryMb = 8192,
                    GraphicsMemoryMb = 2048
                },
                ExportStatus = "ready"
            };
        }
    }
}
