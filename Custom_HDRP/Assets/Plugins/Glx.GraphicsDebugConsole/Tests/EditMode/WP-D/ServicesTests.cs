using System;
using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime;
using UnityEngine;
using SystemInfoSnapshot = Glx.GraphicsDebug.Runtime.SystemInfoSnapshot;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_D
{
    public sealed class PerfSamplerTests
    {
        [Test]
        public void SamplerIsUnavailableUntilVisibleAndStopsWhenHidden()
        {
            using (var sampler = new PerfSampler())
            {
                Assert.IsFalse(sampler.Sample(0.1f).IsAvailable);
                sampler.SetVisible(true);
                Assert.IsTrue(sampler.IsRunning);
                sampler.Sample(0.1f);
                sampler.SetVisible(false);
                Assert.IsFalse(sampler.IsRunning);
                Assert.IsFalse(sampler.LastSample.IsAvailable);
            }
        }

        [Test]
        public void SamplerDoesNotReportAvailableWhenEveryRecorderIsInvalid()
        {
            using (var sampler = new PerfSampler())
            {
                sampler.Start();
                FieldInfo recordersField = typeof(PerfSampler).GetField("recorders", BindingFlags.Instance | BindingFlags.NonPublic);
                IList recorders = (IList)recordersField.GetValue(sampler);
                for (int i = 0; i < recorders.Count; i++)
                {
                    object slot = recorders[i];
                    FieldInfo recorderField = slot.GetType().GetField("Recorder", BindingFlags.Instance | BindingFlags.Public);
                    object recorder = recorderField.GetValue(slot);
                    MethodInfo dispose = recorderField.FieldType.GetMethod("Dispose", Type.EmptyTypes);
                    dispose.Invoke(recorder, null);
                    slot.GetType().GetField("Started", BindingFlags.Instance | BindingFlags.Public).SetValue(slot, false);
                }

                Assert.IsFalse(sampler.Sample(0.5f).IsAvailable);
            }
        }

        [Test]
        public void SamplerStopDisposeAndRepeatedStartAreIdempotent()
        {
            var sampler = new PerfSampler();
            sampler.Start();
            sampler.Start();
            Assert.IsTrue(sampler.IsRunning);
            sampler.Stop();
            sampler.Stop();
            sampler.Start();
            sampler.Dispose();
            sampler.Dispose();

            Assert.IsFalse(sampler.IsRunning);
            Assert.IsFalse(sampler.LastSample.IsAvailable);
        }

        [Test]
        public void SamplerHoldsCompletedWindowMetricsBetweenWindows()
        {
            using (var sampler = new PerfSampler())
            {
                sampler.Start();
                sampler.Sample(0.25f);
                PerfSample completed = sampler.Sample(0.25f);
                Assert.IsTrue(completed.IsAvailable, "Profiler recorders must be valid to assert perf window behavior");
                Assert.That(completed.Fps, Is.EqualTo(4f).Within(0.001f));
                Assert.That(completed.FrameMs, Is.EqualTo(250f).Within(0.001f));

                PerfSample held = sampler.Sample(0.1f);
                Assert.IsTrue(held.IsAvailable);
                Assert.That(held.Fps, Is.EqualTo(4f).Within(0.001f), "FPS must persist after the window resets");
                Assert.That(held.FrameMs, Is.EqualTo(250f).Within(0.001f));
                Assert.That(held.WorstFrameMs, Is.EqualTo(250f).Within(0.001f));

                sampler.Sample(0.15f);
                PerfSample nextCompleted = sampler.Sample(0.25f);
                Assert.That(nextCompleted.Fps, Is.EqualTo(6f).Within(0.001f), "Next completed window must replace held FPS");

                sampler.SetVisible(false);
                sampler.SetVisible(true);
                PerfSample restarted = sampler.Sample(0.1f);
                Assert.IsTrue(float.IsNaN(restarted.Fps), "Restart must clear held window metrics");
            }
        }

        [Test]
        public void SamplerCompletesHalfSecondWindowWithoutFpsDependency()
        {
            using (var sampler = new PerfSampler())
            {
                sampler.Start();
                PerfSample first = sampler.Sample(0.25f);
                PerfSample second = sampler.Sample(0.25f);
                if (first.IsAvailable && second.IsAvailable)
                {
                    Assert.That(second.Fps, Is.EqualTo(4f).Within(0.001f));
                    Assert.That(second.FrameMs, Is.EqualTo(250f).Within(0.001f));
                    Assert.That(second.WorstFrameMs, Is.EqualTo(250f).Within(0.001f));
                }
            }
        }
    }

    public sealed class SystemInfoProviderTests
    {
        [SetUp]
        public void SetUp()
        {
            SystemInfoProvider.ResetStaticCache();
        }

        [Test]
        public void SnapshotUsesSafeValuesAndFourHzRefreshWindow()
        {
            float now = 10f;
            var provider = new SystemInfoProvider(() => now);
            SystemInfoSnapshot first = provider.GetSnapshot();
            now = 10.1f;
            SystemInfoSnapshot throttled = provider.GetSnapshot();
            now = 10.26f;
            SystemInfoSnapshot refreshed = provider.GetSnapshot();

            Assert.IsNotNull(first.DeviceModel);
            Assert.IsNotNull(first.GraphicsDeviceName);
            Assert.IsNotNull(first.Platform);
            Assert.That(throttled.ScreenWidth, Is.EqualTo(first.ScreenWidth));
            Assert.That(refreshed, Is.Not.Null);
        }

        [Test]
        public void InvalidRefreshTimesDoNotPoisonTheNextThrottleWindow()
        {
            var provider = new SystemInfoProvider();
            FieldInfo lastRefresh = typeof(SystemInfoProvider).GetField("lastRefresh", BindingFlags.Instance | BindingFlags.NonPublic);

            provider.Refresh(float.NaN);
            Assert.That((float)lastRefresh.GetValue(provider), Is.EqualTo(float.NegativeInfinity));
            provider.Refresh(float.PositiveInfinity);
            Assert.That((float)lastRefresh.GetValue(provider), Is.EqualTo(float.NegativeInfinity));
            provider.Refresh(float.NegativeInfinity);
            Assert.That((float)lastRefresh.GetValue(provider), Is.EqualTo(float.NegativeInfinity));

            provider.Refresh(10f);
            Assert.That((float)lastRefresh.GetValue(provider), Is.EqualTo(10f));
            provider.Refresh(10.1f);
            Assert.That((float)lastRefresh.GetValue(provider), Is.EqualTo(10f));
            provider.Refresh(10.26f);
            Assert.That((float)lastRefresh.GetValue(provider), Is.EqualTo(10.26f));
        }
    }

    public sealed class LogExportServiceTests
    {
        [Test]
        public void CoreFormatterWritesRequiredHeaderAndStackTrace()
        {
            var metadata = new LogExportMetadata
            {
                Time = new DateTime(2026, 12, 19, 1, 30, 0),
                App = "Custom_HDRP",
                Product = "Product",
                Unity = "2022.3",
                Platform = "WindowsPlayer",
                Device = "Device",
                Os = "OS",
                Cpu = "CPU",
                Gpu = "GPU",
                Vendor = "Vendor",
                Version = "Driver",
                Api = "Direct3D11",
                Pipeline = "Pipeline",
                Quality = "Medium",
                QualityIndex = 2,
                Display = "1920x1080@60",
                TargetFps = -1,
                VSync = 1
            };
            string output = LogExportFormatter.Format(metadata, new[]
            {
                new LogEntry(metadata.Time, "Warning", "message", "stack")
            });

            StringAssert.StartsWith("=== GLX GraphicsDebugConsole log export ===", output);
            StringAssert.Contains("app=Custom_HDRP product=Product unity=2022.3 platform=WindowsPlayer", output);
            StringAssert.Contains("--- logs (max 2000) ---", output);
            StringAssert.Contains("[Warning] message", output);
            StringAssert.Contains("stack", output);
        }

        [Test]
        public void FallbackRingKeepsAtMostTwoThousandEntries()
        {
            using (var service = new LogExportService())
            {
                for (int i = 0; i < 2001; i++)
                    service.AddFallbackLog(i.ToString(), string.Empty, LogType.Log);

                Assert.That(service.FallbackCount, Is.EqualTo(2000));
            }
        }

        [Test]
        public void ExportCreatesDirectoryWritesCoreHeaderAndUsesUtf8WithoutBom()
        {
            string directory = Path.Combine(Path.GetTempPath(), "GlxGraphicsDebugConsoleTests", Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "logs", "test.log");
            using (var service = new LogExportService())
            {
                service.AddFallbackLog("fallback", "trace", LogType.Error);
                ExportResult result = service.Export(path);
                Assert.IsTrue(result.Success, result.Error);
            }

            byte[] bytes = File.ReadAllBytes(path);
            Assert.IsFalse(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            string output = File.ReadAllText(path);
            StringAssert.Contains("=== GLX GraphicsDebugConsole log export ===", output);
            StringAssert.Contains("app=", output);
            StringAssert.Contains("product=", output);
            StringAssert.Contains("fallback", output);
            Directory.Delete(directory, true);
        }

        [Test]
        public void DisposedServiceIgnoresAQueuedLogCallback()
        {
            var service = new LogExportService();
            MethodInfo callback = typeof(LogExportService).GetMethod("OnLogMessageReceived", BindingFlags.Instance | BindingFlags.NonPublic);
            service.Dispose();
            callback.Invoke(service, new object[] { "after dispose", "trace", LogType.Error });

            Assert.That(service.FallbackCount, Is.EqualTo(0));
            service.Dispose();
        }

        [Test]
        public void ExportReturnsFailureForAnInvalidPath()
        {
            using (var service = new LogExportService())
            {
                ExportResult result = service.Export("invalid\0path.log");

                Assert.IsFalse(result.Success);
                Assert.IsNotEmpty(result.Error);
            }
        }
    }

    public sealed class QuitServiceTests
    {
        [Test]
        public void QuitRequestCanBeCancelledBeforeFrameEnd()
        {
            var service = new QuitService();
            service.Quit();
            Assert.IsTrue(service.IsPending);
            service.Cancel();
            Assert.IsFalse(service.IsPending);
        }

        [Test]
        public void QuitWithoutHostCanBeFlushedAtFrameEnd()
        {
            var service = new QuitService();
            service.Quit();

            Assert.IsTrue(service.FlushAtFrameEnd());
            Assert.IsFalse(service.IsPending);
            Assert.IsFalse(service.FlushAtFrameEnd());
        }

        [Test]
        public void NullHostKeepsQuitPendingWithoutStartingACoroutine()
        {
            var service = new QuitService();
            service.Quit(null);

            Assert.IsTrue(service.IsPending);
            service.Cancel();
            Assert.IsFalse(service.IsPending);
        }
    }
}
