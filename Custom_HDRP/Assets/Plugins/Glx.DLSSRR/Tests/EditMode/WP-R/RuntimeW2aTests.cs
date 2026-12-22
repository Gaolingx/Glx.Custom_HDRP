using System;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace Glx.DLSSRR.Tests.EditMode.WPR
{
    public sealed class RuntimeW2aTests
    {
        sealed class FakeN1 : IN1Api
        {
            public RRResult InitResult, BindResult, QueryResult, ShutdownResult;
            public Exception InitError, QueryError;
            public string Calls = "", Detail = "", AppId, Version;
            public bool Malformed;
            public uint LuidSize;

            public RRResult Init(in NativeRRInitDesc d)
            {
                Calls += "I";
                if (InitError != null) throw InitError;
                AppId = Marshal.PtrToStringAnsi(d.appId);
                Version = Marshal.PtrToStringAnsi(d.engineVersion);
                return InitResult;
            }

            public RRResult Bind(IntPtr device) { Calls += "B"; return BindResult; }
            public RRResult Shutdown() { Calls += "S"; return ShutdownResult; }
            public RRResult Query(in NativeRRAdapterInfo adapter, ref NativeRRSupport support)
            {
                Calls += "Q";
                if (QueryError != null) throw QueryError;
                LuidSize = adapter.luidSize;
                support.result = (int)QueryResult;
                support.supported = QueryResult == RRResult.Ok && !Malformed ? 1 : 0;
                support.maxViewports = 2;
                var bytes = Encoding.UTF8.GetBytes(Detail);
                var buffer = new[] { support };
                var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try
                {
                    int offset = Marshal.OffsetOf<NativeRRSupport>("reason").ToInt32();
                    Marshal.Copy(bytes, 0, pin.AddrOfPinnedObject() + offset, Math.Min(256, bytes.Length));
                    support = buffer[0];
                }
                finally { pin.Free(); }
                return QueryResult;
            }
        }

        static DlssRRDevelopmentConfig Config() => new DlssRRDevelopmentConfig
        {
            OwnerApprovedLocalDevelopment = true, AppId = "0", EngineVersion = "2022.3.62f1",
            PluginDirectory = Environment.SystemDirectory, AdapterLuid = new byte[8], D3D12Device = new IntPtr(1)
        };

        [Test]
        public void NoImplicitCallAndRejectsUnapprovedProductionOrInvalidInput()
        {
            var fake = new FakeN1();
            var probe = new DlssRRDevelopmentProbe(fake);
            var c = Config();
            c.OwnerApprovedLocalDevelopment = false;
            Assert.AreNotEqual(0, probe.Probe(c).Code);
            c = Config(); c.AppId = "123";
            Assert.AreNotEqual(0, probe.Probe(c).Code);
            c = Config(); c.PluginDirectory = "relative";
            Assert.AreNotEqual(0, probe.Probe(c).Code);
            c = Config(); c.D3D12Device = IntPtr.Zero;
            Assert.AreNotEqual(0, probe.Probe(c).Code);
            c = Config(); c.AdapterLuid = new byte[7];
            Assert.AreNotEqual(0, probe.Probe(c).Code);
            Assert.IsFalse(probe.TryRetryShutdown(out _, out _));
            Assert.IsEmpty(fake.Calls);
        }

        [Test]
        public void CapabilityOnlyAndMalformedResponseFailsClosed()
        {
            var fake = new FakeN1();
            var probe = new DlssRRDevelopmentProbe(fake);
            var result = probe.Probe(Config());
            Assert.AreEqual(0, result.Code, result.Reason);
            Assert.AreEqual("IBQS", fake.Calls);
            Assert.AreEqual("0", fake.AppId);
            Assert.AreEqual("2022.3.62f1", fake.Version);
            Assert.AreEqual(8, fake.LuidSize);
            Assert.AreEqual(2, probe.MaxViewports);
            Assert.AreEqual(0, result.Requirements.ModeMask);
            fake.Malformed = true;
            Assert.AreEqual(DlssRRAvailability.Faulted, probe.Probe(Config()).Availability);
            Assert.AreEqual(0, probe.MaxViewports);
        }

        [Test]
        public void NativeDiagnosticsPreserveStageReasonAndOwnership()
        {
            foreach (var reason in new[] { "GPU: unsupported", "driver: below RR2 minimum", "OS: unsupported" })
            {
                var fake = new FakeN1 { QueryResult = RRResult.Unsupported, Detail = reason };
                var result = new DlssRRDevelopmentProbe(fake).Probe(Config());
                Assert.AreEqual(DlssRRAvailability.Unsupported, result.Availability);
                StringAssert.Contains(reason, result.Reason);
                Assert.AreEqual("IBQS", fake.Calls);
            }
            var missing = new FakeN1 { InitResult = RRResult.Unavailable, QueryResult = RRResult.Unavailable, Detail = "plugin: missing" };
            StringAssert.Contains("plugin: missing", new DlssRRDevelopmentProbe(missing).Probe(Config()).Reason);
            Assert.AreEqual("IQ", missing.Calls);
            var busy = new FakeN1 { InitResult = RRResult.InvalidArg };
            Assert.AreNotEqual(0, new DlssRRDevelopmentProbe(busy).Probe(Config()).Code);
            Assert.AreEqual("I", busy.Calls);
            var device = new FakeN1 { BindResult = RRResult.Device };
            Assert.AreEqual((int)RRResult.Device, new DlssRRDevelopmentProbe(device).Probe(Config()).Code);
            Assert.AreEqual("IBQS", device.Calls);
        }

        [Test]
        public void LoaderExceptionsAndShutdownRetryNeverReportSupport()
        {
            foreach (var error in new Exception[] { new DllNotFoundException(), new EntryPointNotFoundException(), new BadImageFormatException() })
            {
                var loader = new FakeN1 { InitError = error };
                Assert.AreEqual((int)RRResult.Unavailable, new DlssRRDevelopmentProbe(loader).Probe(Config()).Code);
                Assert.AreEqual("I", loader.Calls);
            }
            var fake = new FakeN1 { ShutdownResult = RRResult.Streamline };
            var probe = new DlssRRDevelopmentProbe(fake);
            Assert.AreEqual((int)RRResult.Streamline, probe.Probe(Config()).Code);
            Assert.AreNotEqual(0, probe.Probe(Config()).Code);
            Assert.AreEqual("IBQS", fake.Calls);
            fake.ShutdownResult = RRResult.Ok;
            Assert.IsTrue(probe.TryRetryShutdown(out _, out _));
            fake.QueryError = new InvalidOperationException();
            Assert.AreEqual((int)RRResult.Internal, probe.Probe(Config()).Code);
            Assert.AreEqual("IBQSSIBQS", fake.Calls);
        }

        [Test]
        public void ResetChangesFireOnceAndStayCameraLocal()
        {
            var state = new DlssRRResetInputs { Mode = DlssRRActiveMode.RayReconstruction };
            var reset = new DlssRRResetCoordinator();
            var other = new DlssRRResetCoordinator();
            uint frame = 0;
            void Once(DlssRRResetReason expected)
            {
                reset.Observe(state);
                Assert.AreEqual(expected, reset.Consume(frame));
                Assert.AreEqual(DlssRRResetReason.None, reset.Consume(frame++));
                reset.Observe(state);
                Assert.AreEqual(DlssRRResetReason.None, reset.Consume(frame++));
            }
            Once(DlssRRResetReason.FirstFrame);
            state.InputWidth++; Once(DlssRRResetReason.Resize);
            state.OutputHeight++; Once(DlssRRResetReason.Resize);
            state.DisplayMode++; Once(DlssRRResetReason.Display);
            state.FieldOfView++; Once(DlssRRResetReason.FieldOfView);
            state.Preset = DlssRRPreset.D; Once(DlssRRResetReason.Preset);
            state.Quality = DlssRRQualityMode.Balanced; Once(DlssRRResetReason.Quality);
            state.PackedNormalRoughness = true; Once(DlssRRResetReason.GuideFormat);
            state.GuideFormatRevision++; Once(DlssRRResetReason.GuideFormat);
            state.DeviceSessionGeneration++; Once(DlssRRResetReason.DeviceOrSession);
            state.ResourceGeneration++; Once(DlssRRResetReason.Resources);
            state.Mode = DlssRRActiveMode.SuperResolution; Once(DlssRRResetReason.Mode);
            state.Mode = DlssRRActiveMode.RayReconstruction; Once(DlssRRResetReason.Mode);
            state.Mode = DlssRRActiveMode.Off; Once(DlssRRResetReason.Mode);
            state.Mode = DlssRRActiveMode.RayReconstruction; Once(DlssRRResetReason.Mode);
            reset.Request(); reset.Request(); Once(DlssRRResetReason.Explicit);
            reset.Request(DlssRRResetReason.CameraCut); Once(DlssRRResetReason.CameraCut);
            reset.Request(DlssRRResetReason.HistoryInvalid); reset.Request(); state.InputHeight++;
            Once(DlssRRResetReason.HistoryInvalid | DlssRRResetReason.Explicit | DlssRRResetReason.Resize);
            Assert.AreEqual(DlssRRResetReason.None, other.Consume(frame));
        }

        [Test]
        public void OnlyEligibleMainGameCanOwnViewportAndStaleCleanupCannotStealIt()
        {
            var policy = new DlssRRViewPolicy();
            foreach (var type in new[] { CameraType.SceneView, CameraType.Reflection, CameraType.Preview })
                Assert.IsFalse(policy.TryMap(-1, -1, type, true, false, false, 11));
            Assert.IsFalse(policy.TryMap(-1, -1, CameraType.Game, false, false, false, 11));
            Assert.IsFalse(policy.TryMap(-1, -1, CameraType.Game, true, true, false, 11));
            Assert.IsFalse(policy.TryMap(-1, -1, CameraType.Game, true, false, true, 11));
            Assert.IsFalse(policy.TryMap(2, -1, CameraType.Game, true, false, false, 22));
            Assert.IsTrue(policy.TryMap(-1, -1, CameraType.Game, true, false, false, 11));
            Assert.IsFalse(policy.TryMap(2, 2, CameraType.Game, true, false, false, 22));
            Assert.IsFalse(policy.TryGetHandle(2, out _));
            Assert.IsFalse(policy.Unmap(2, 11));
            Assert.IsFalse(policy.Unmap(-1, 22));
            Assert.IsTrue(policy.TryGetHandle(-1, out var handle));
            Assert.AreEqual(11, handle);
            Assert.IsTrue(policy.Unmap(-1, 11));
            Assert.IsTrue(policy.TryMap(2, 2, CameraType.Game, true, false, false, 22));
        }
    }
}
