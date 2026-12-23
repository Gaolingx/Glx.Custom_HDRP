using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    // Supplied by the authorized host for one synchronous call. Never serialized or auto-discovered.
    public struct DlssRRDevelopmentConfig
    {
        public bool OwnerApprovedLocalDevelopment;
        public string PluginDirectory, LogDirectory, AppId, EngineVersion;
        public IntPtr D3D12Device; // borrowed, must remain live through shutdown
        public byte[] AdapterLuid;
    }

    internal interface IN1Api
    {
        RRResult Init(in NativeRRInitDesc desc);
        RRResult Bind(IntPtr device);
        RRResult Query(in NativeRRAdapterInfo adapter, ref NativeRRSupport support);
        RRResult Optimal(in NativeRRViewportDesc viewport, out uint width, out uint height, out string detail);
        RRResult Shutdown();
    }

    // Capability diagnostic only. Never registers a backend or authorizes an RR submission.
    public sealed class DlssRRDevelopmentProbe
    {
        readonly IN1Api api;
        bool ownsSession;
        public uint MaxViewports { get; private set; }
        public ulong DriverVersion { get; private set; } // opaque; zero means not supplied

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && DEVELOPMENT_BUILD && !UNITY_EDITOR)
        sealed class WindowsApi : IN1Api
        {
            public RRResult Init(in NativeRRInitDesc d) => NativeRR.glx_rr_init(d);
            public RRResult Bind(IntPtr device) => NativeRR.glx_rr_set_d3d12_device(device);
            public RRResult Query(in NativeRRAdapterInfo a, ref NativeRRSupport s) => NativeRR.glx_rr_query_support(a, ref s);
            public unsafe RRResult Optimal(in NativeRRViewportDesc viewport, out uint width, out uint height, out string detail)
            {
                var code = NativeRR.glx_rr_get_optimal_settings(viewport, out width, out height);
                detail = code.ToString();
                if (code != RRResult.Ok)
                {
                    byte* buffer = stackalloc byte[320];
                    if (NativeRR.glx_rr_get_last_error((IntPtr)buffer, 320) == RRResult.Ok)
                        detail = Marshal.PtrToStringUTF8((IntPtr)buffer);
                }
                return code;
            }
            public RRResult Shutdown() => NativeRR.glx_rr_shutdown();
        }
        public DlssRRDevelopmentProbe() : this(IntPtr.Size == 8 ? new WindowsApi() : null) { }
#else
        public DlssRRDevelopmentProbe() { }
#endif
        internal DlssRRDevelopmentProbe(IN1Api api) => this.api = api;

        static DlssRRSupport Report(RRResult code, string reason) =>
            new DlssRRSupport(DLSSRRRuntimeService.SupportStatus((int)code), (int)code, reason, default);

        static DlssRRSupport Failure(Exception ex) =>
            Report((RRResult)DLSSRRRuntimeService.ExceptionCode(ex), ex.GetType().Name + ": " + ex.Message);

        static bool LocalDirectory(string path) => !string.IsNullOrWhiteSpace(path) && path.Length >= 3 &&
            path[1] == ':' && (path[2] == '/' || path[2] == '\\') && path.IndexOf('\0') < 0 && Directory.Exists(path);

        public DlssRRSupport Probe(in DlssRRDevelopmentConfig config) => Probe(config, null, out _, out _);

        internal DlssRRSupport ProbeOptimalSettings(in DlssRRDevelopmentConfig config, uint outputWidth, uint outputHeight,
            DlssRRQualityMode mode, DlssRRPreset preset, out uint width, out uint height)
        {
            width = height = 0;
            if (!NativeRRConvert.OptimalSettings(outputWidth, outputHeight, mode, preset, out var viewport))
                return Report(RRResult.InvalidArg, "Invalid optimal settings dimensions, mode or preset");
            return Probe(config, viewport, out width, out height);
        }

        DlssRRSupport Probe(in DlssRRDevelopmentConfig config, NativeRRViewportDesc? viewport, out uint width, out uint height)
        {
            width = height = 0;
            MaxViewports = 0;
            DriverVersion = 0;
            if (ownsSession) return Report(RRResult.Internal, "Shutdown retry required");
            if (api == null) return Report(RRResult.Unavailable, "Windows x64 development only");
            if (!config.OwnerApprovedLocalDevelopment || config.AppId != "0" || config.EngineVersion != "2022.3.62f1" ||
                config.D3D12Device == IntPtr.Zero || config.AdapterLuid?.Length != 8 ||
                !LocalDirectory(config.PluginDirectory) || (config.LogDirectory != null && !LocalDirectory(config.LogDirectory)))
                return Report(RRResult.InvalidArg, "Missing approval or invalid local development configuration");

            DlssRRSupport result;
            DlssRRSupport cleanup = default;
            uint measuredWidth = 0, measuredHeight = 0;
            try
            {
                result = Run(config);
                if (result.Code == 0 && viewport.HasValue)
                {
                    var desc = viewport.Value;
                    var code = api.Optimal(desc, out measuredWidth, out measuredHeight, out var detail);
                    if (code == RRResult.Ok && (measuredWidth == 0 || measuredHeight == 0 ||
                        measuredWidth > desc.outputWidth || measuredHeight > desc.outputHeight ||
                        (desc.dlssMode == (int)DlssRRQualityMode.DLAA &&
                            (measuredWidth != desc.outputWidth || measuredHeight != desc.outputHeight))))
                    {
                        code = RRResult.Internal;
                        detail = $"invalid size {measuredWidth}x{measuredHeight} for {desc.outputWidth}x{desc.outputHeight}";
                    }
                    result = Report(code, "optimal: " + detail);
                }
            }
            catch (Exception ex) { result = Failure(ex); }
            finally { if (ownsSession) cleanup = Close(); }
            if (cleanup.Code != 0)
            {
                MaxViewports = 0;
                DriverVersion = 0;
                return Report((RRResult)cleanup.Code, $"{result.Code}: {result.Reason}; shutdown: {cleanup.Reason}");
            }
            if (result.Code == 0)
            {
                width = measuredWidth;
                height = measuredHeight;
            }
            return result;
        }

        // N1 pins the session on shutdown failure. No new init until this succeeds.
        public bool TryRetryShutdown(out int failureCode, out string reason)
        {
            var result = Close();
            failureCode = result.Code;
            reason = result.Reason;
            return failureCode == 0;
        }

        DlssRRSupport Close()
        {
            if (!ownsSession) return Report(RRResult.NotInitialized, "No owned session");
            try
            {
                var code = api.Shutdown();
                ownsSession = code != RRResult.Ok;
                return Report(code, code.ToString());
            }
            catch (Exception ex) { return Failure(ex); }
        }

        static byte[] Utf8(string text) => text == null ? null : Encoding.UTF8.GetBytes(text + "\0");

        unsafe DlssRRSupport Run(in DlssRRDevelopmentConfig config)
        {
            var adapter = NativeRRConvert.Adapter();
            adapter.luidSize = 8;
            for (int i = 0; i < 8; ++i) adapter.deviceLuid[i] = config.AdapterLuid[i];
            RRResult code;
            fixed (byte* plugins = Utf8(config.PluginDirectory), logs = Utf8(config.LogDirectory),
                id = Utf8(config.AppId), version = Utf8(config.EngineVersion))
            {
                var init = NativeRRConvert.Init();
                init.pluginDir = (IntPtr)plugins;
                init.logDir = (IntPtr)logs;
                init.appId = (IntPtr)id;
                init.engineVersion = (IntPtr)version;
                code = api.Init(init);
            }
            ownsSession = code == RRResult.Ok;
            // InvalidArg can mean another session owns the bridge. Do not query or close it.
            if (code == RRResult.InvalidArg) return Report(code, "init: invalid configuration or session busy");
            string stage = "init";
            if (ownsSession)
            {
                stage = "device";
                code = api.Bind(config.D3D12Device);
            }
            // N1 exposes recorded init/bind diagnostics through query_support, not get_last_error.
            var support = NativeRRConvert.Support();
            var queried = api.Query(adapter, ref support);
            if (code != RRResult.Ok && queried != code) return Report(code, stage + ": " + code);
            if (code == RRResult.Ok) stage = "support";
            if (support.structSize != sizeof(NativeRRSupport) || support.result != (int)queried ||
                support.supported != (queried == RRResult.Ok ? 1 : 0))
                return Report(RRResult.Internal, "Inconsistent N1 support response");
            int length = 0;
            while (length < 256 && support.reason[length] != 0) ++length;
            string detail = length == 0 ? queried.ToString() : Encoding.UTF8.GetString(support.reason, length);
            if (queried == RRResult.Ok)
            {
                MaxViewports = support.maxViewports;
                DriverVersion = support.driverVersion;
            }
            return Report(queried, stage + ": " + detail);
        }
    }
}
