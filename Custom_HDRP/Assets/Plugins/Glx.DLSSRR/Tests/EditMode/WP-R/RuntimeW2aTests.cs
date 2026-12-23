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
            public uint OptimalWidth = 1280, OptimalHeight = 720;
            public RRResult OptimalResult;
            public NativeRRViewportDesc OptimalViewport;

            public RRResult Optimal(in NativeRRViewportDesc viewport, out uint width, out uint height, out string detail)
            {
                Calls += "O";
                OptimalViewport = viewport;
                width = OptimalWidth;
                height = OptimalHeight;
                detail = Detail;
                return OptimalResult;
            }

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
        public void OptimalSettingsForwardsExactOptionsAndRejectsInvalidSizesOrShutdown()
        {
            var fake = new FakeN1();
            var probe = new DlssRRDevelopmentProbe(fake);
            var config = Config();
            DlssRRSupport Read(uint w, DlssRRQualityMode mode, out uint width, out uint height) =>
                probe.ProbeOptimalSettings(config, w, 1080, mode, DlssRRPreset.F, out width, out height);
            Assert.AreEqual((int)RRResult.InvalidArg, Read(0, DlssRRQualityMode.Quality, out _, out _).Code);
            config.OwnerApprovedLocalDevelopment = false;
            Assert.AreEqual((int)RRResult.InvalidArg, Read(1920, DlssRRQualityMode.Quality, out _, out _).Code);
            Assert.IsEmpty(fake.Calls);
            config = Config();
            Assert.AreEqual(0, Read(1920, DlssRRQualityMode.Quality, out var width, out var height).Code);
            Assert.AreEqual("IBQOS", fake.Calls);
            Assert.AreEqual(1280, width);
            Assert.AreEqual(720, height);
            Assert.AreEqual(1920, fake.OptimalViewport.outputWidth);
            Assert.AreEqual(1080, fake.OptimalViewport.outputHeight);
            Assert.AreEqual(0, fake.OptimalViewport.inputWidth);
            Assert.AreEqual((int)DlssRRPreset.F, fake.OptimalViewport.preset);
            Assert.AreEqual((int)DlssRRQualityMode.Quality, fake.OptimalViewport.dlssMode);
            Assert.AreEqual((int)RRResult.Internal, Read(1920, DlssRRQualityMode.DLAA, out width, out height).Code);
            Assert.AreEqual(0, width | height);
            fake.OptimalResult = RRResult.Streamline;
            fake.Detail = "SDK rejected optimal settings";
            var rejected = Read(1920, DlssRRQualityMode.Quality, out width, out height);
            Assert.AreEqual((int)RRResult.Streamline, rejected.Code);
            StringAssert.Contains(fake.Detail, rejected.Reason);
            Assert.AreEqual(0, width | height);
            fake.OptimalResult = RRResult.Ok;
            fake.ShutdownResult = RRResult.Streamline;
            var failedShutdown = Read(1920, DlssRRQualityMode.Quality, out width, out height);
            Assert.AreEqual((int)RRResult.Streamline, failedShutdown.Code);
            StringAssert.Contains("shutdown", failedShutdown.Reason);
            Assert.AreEqual(0, width | height);
            Assert.AreEqual("IBQOSIBQOSIBQOSIBQOS", fake.Calls);
        }

#if UNITY_EDITOR_WIN
        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall, ExactSpelling = true)]
        static extern IntPtr glx_n3_optimal_test_device(out ulong luid);

        [Test, Explicit("Requires the owner-authorized local isolated RTX D3D12 Editor and locked development DLLs")]
        [Category("W2bNativeOptimal")]
        public void ReadsFixedSizeThroughActualBridgeWithoutProductionHandoff()
        {
            Assert.AreEqual("2022.3.62f1", Application.unityVersion);
            Assert.AreEqual(UnityEngine.Rendering.GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            Assert.IsNull(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline);
            var args = Environment.GetCommandLineArgs();
            var plugins = Array.IndexOf(args, "-glxN3Runtime");
            var logs = Array.IndexOf(args, "-glxN3SdkLogs");
            Assert.That(plugins >= 0 && plugins + 1 < args.Length && logs >= 0 && logs + 1 < args.Length, Is.True);
            Assert.AreNotEqual(args[plugins + 1], args[logs + 1]);
            var device = glx_n3_optimal_test_device(out var luid);
            Assert.AreNotEqual(IntPtr.Zero, device);
            var config = new DlssRRDevelopmentConfig
            {
                OwnerApprovedLocalDevelopment = true, AppId = "0", EngineVersion = Application.unityVersion,
                PluginDirectory = args[plugins + 1], LogDirectory = args[logs + 1],
                D3D12Device = device, AdapterLuid = BitConverter.GetBytes(luid)
            };
            var result = new DlssRRDevelopmentProbe().ProbeOptimalSettings(config, 1920, 1080, DlssRRQualityMode.Quality,
                DlssRRPreset.F, out var width, out var height);
            Assert.AreEqual(0, result.Code, result.Reason);
            Assert.AreEqual(1280, width);
            Assert.AreEqual(720, height);
            Assert.IsNull(NativeRR.glx_rr_get_render_event_func());
            Assert.IsTrue(NativeRRConvert.OptimalSettings(1920, 1080, DlssRRQualityMode.Quality, DlssRRPreset.F, out var viewport));
            Assert.AreEqual(RRResult.NotInitialized, NativeRR.glx_rr_get_optimal_settings(viewport, out _, out _));
            Debug.Log($"[W2b R1b probe] Quality/Preset F: {width}x{height} -> 1920x1080; shutdown verified; callback null");
        }

        [Test, Explicit("Run with only the local GlxDLSSRR bridge in an isolated SDK-free EditMode project")]
        [Category("W2bNativeColdAbi")]
        public void ColdNativeAbiIssuesNoViewportTicketOrCallback()
        {
            Assert.That(IntPtr.Size, Is.EqualTo(8));
            Assert.That(NativeRR.glx_rr_get_render_event_func(), Is.Null);
            var matrix = new float[16];
            for (int i = 0; i < matrix.Length; i += 5) matrix[i] = 1;
            var desc = new DlssRRViewportDesc(42, 1280, 720, 1920, 1080, DlssRRQualityMode.Quality,
                DlssRRPreset.Default, true, true, false, matrix, matrix);
            Assert.That(NativeRRConvert.Viewport(desc, out var viewport), Is.True);
            Assert.That(NativeRR.glx_rr_create_viewport(viewport, out var handle, out var ticket), Is.EqualTo(RRResult.NotInitialized));
            Assert.That(handle, Is.Zero);
            Assert.That(ticket, Is.Zero);
            Assert.That(NativeRR.glx_rr_get_optimal_settings(viewport, out _, out _), Is.EqualTo(RRResult.NotInitialized));
            Assert.That(NativeRR.glx_rr_get_submission_result(1, out var outcome, out _), Is.EqualTo(RRResult.Unavailable));
            Assert.That(outcome, Is.EqualTo(DlssRRExecutionOutcome.NotSubmitted));
            Assert.That(NativeRR.glx_rr_get_render_event_func(), Is.Null);
        }
#endif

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
