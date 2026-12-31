#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Debug = UnityEngine.Debug;

namespace Glx.DLSSRR.Editor
{
    internal static class DlssSREditorHost
    {
        const string Dll = "GlxDLSSRREditorHost";
        const string PluginTag = "SR-HOST-E";
        const string QuarantinedKey = "Glx.DLSSRR.SrRetirementUnverified";
        const int PendingStatus = 8;
        const int UnavailableStatus = 1;
        const double StartupDeadlineSeconds = 45;
        const double StopDeadlineSeconds = 20;
        static readonly string[] PluginFiles =
            { "GlxDLSSRREditorHost.dll", "sl.interposer.dll", "sl.common.dll", "sl.dlss.dll", "nvngx_dlss.dll", "NvLowLatencyVk.dll" };

        delegate bool WindowVisitor(IntPtr window, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit, IntPtr data);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll", EntryPoint = "GetWindow")] static extern IntPtr GetWindowOwner(IntPtr window, uint command);
        [DllImport(Dll)] static extern IntPtr glx_rr_editor_host_observation_event(out int id, out ulong generation);
        [DllImport(Dll)] static extern int glx_rr_get_host_device_generation(out ulong generation);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_observe(ulong generation, IntPtr window,
            [MarshalAs(UnmanagedType.LPWStr)] string path);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_candidate(ulong generation);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_stop();
        [DllImport(Dll)] static extern int glx_rr_editor_host_reset();
        [DllImport(Dll)] static extern int glx_rr_get_last_error([Out] byte[] buffer, uint size);

        static IEnumerator s_Run;
        static IEnumerator s_OrphanCleanup;
        static DlssSRHostBackend s_Backend;
        static DlssSRRuntimeService s_Service;
        static bool s_ReloadLocked, s_QuitRequested, s_StopRequested, s_Running, s_CleaningUp, s_RunIsCleanup;
        static string s_StopReason;
        static ulong s_Generation;
        static double s_RetryNotBefore;
        static readonly DlssLogGate s_StartBlockerLogs = new DlssLogGate();
        static readonly DlssLogGate s_FailureLogs = new DlssLogGate();

        public static bool Active => s_Running || s_Run != null || s_CleaningUp || s_OrphanCleanup != null;
        public static string State { get; private set; } = "Idle";
        public static string Error { get; private set; }

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += Tick;
            CompilationPipeline.compilationStarted += _ => RequestStop("script compilation");
            EditorApplication.wantsToQuit += OnWantsToQuit;
            if (SessionState.GetBool(QuarantinedKey, false))
                Debug.LogWarning("[Glx.DLSSRR][SR] SR Editor host is disabled until the Editor restarts: the previous Streamline SR session did not retire safely.");
            if (glx_sr_joint_active_session_v1(out ulong orphanSession, out ulong orphanDevice) == 0 && orphanSession != 0)
                s_OrphanCleanup = CleanupOrphanedNativeSession(orphanSession, orphanDevice);
        }

        [DllImport(Dll)] static extern int glx_sr_joint_active_session_v1(out ulong sessionGeneration, out ulong deviceGeneration);

        static HDRenderPipelineAsset ActivePipeline() =>
            (QualitySettings.renderPipeline ?? GraphicsSettings.currentRenderPipeline) as HDRenderPipelineAsset;

        internal static bool ActivePipelineAllowsSR()
        {
            var pipeline = ActivePipeline();
            if (!pipeline) return false;
            var settings = pipeline.currentPlatformRenderPipelineSettings;
            return settings.dynamicResolutionSettings.enableDLSS &&
                !(settings.allowDLSSRayReconstruction && settings.allowDLSSRRPresent);
        }

        internal static SrTransitionState RrHandoffState => Active ? SrTransitionState.DrainingSafe :
            SessionState.GetBool(QuarantinedKey, false) || NativeSR.HasStaleReservation ? SrTransitionState.UnknownOrFaulted :
            NativeSR.BlocksRrHost ? SrTransitionState.DrainingSafe : SrTransitionState.Ready;

        static string PluginDirectory => Path.Combine(Application.dataPath, "Plugins/Glx.DLSSRR/x86_64");

        internal static bool TryProvide(out ISrExecutionBackend backend, out DlssSRRuntimeService service, out string reason)
        {
            backend = null;
            service = null;
            if (Application.platform != RuntimePlatform.WindowsEditor ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                reason = $"{PluginTag}: Streamline SR Editor host requires a Windows D3D12 Editor.";
                return false;
            }
            if (!ActivePipelineAllowsSR())
            {
                reason = $"{PluginTag}: The active HDRP pipeline asset does not enable DLSS Super Resolution.";
                return false;
            }
            foreach (var name in PluginFiles)
            {
                if (File.Exists(Path.Combine(PluginDirectory, name))) continue;
                reason = $"{PluginTag}: Missing {name} in the Editor SR plugin directory.";
                return false;
            }
            if (s_Backend == null || s_Service == null)
            {
                reason = $"{PluginTag}: Streamline SR Editor host is not active (it starts automatically in Play Mode).";
                return false;
            }
            backend = s_Backend;
            service = s_Service;
            reason = string.Empty;
            return true;
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && ActivePipelineAllowsSR())
                StartIfAllowed();
            else if (state == PlayModeStateChange.ExitingPlayMode)
                RequestStop("leaving Play Mode");
        }

        static bool OnWantsToQuit()
        {
            if (!Active) return true;
            s_QuitRequested = true;
            RequestStop("Editor quit requested");
            return false;
        }

        static void ScheduleEditorExit()
        {
            EditorApplication.delayCall += QuitEditorAfterShutdown;
        }

        static void QuitEditorAfterShutdown()
        {
            if (!s_QuitRequested || Active) return;
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                s_QuitRequested = false;
                Debug.Log("[Glx.DLSSRR][SR] Editor quit cancelled; SR host remains stopped.");
                return;
            }
            EditorApplication.Exit(0);
        }

        static void RequestStop(string reason)
        {
            if (!Active) return;
            if (s_StopReason == null) s_StopReason = reason;
            s_StopRequested = true;
            s_Backend?.MarkClosing();
        }

        static void StartIfAllowed()
        {
            if (!Application.isPlaying || !EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (s_Run != null || s_OrphanCleanup != null || s_Running || s_CleaningUp || s_StopRequested || s_QuitRequested) return;
            if (EditorApplication.timeSinceStartup < s_RetryNotBefore) return;
            if (Application.isBatchMode) return;
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                s_StartBlockerLogs.WarnScoped(true, "start-blocker", "d3d12",
                    "Editor SR host requires D3D12; falling back to Classic.");
                return;
            }
            if (!ActivePipelineAllowsSR() || RrHostRetirementFence.State != SrTransitionState.Ready) return;
            if (SessionState.GetBool(QuarantinedKey, false))
            {
                s_StartBlockerLogs.WarnScoped(true, "start-blocker", "quarantined",
                    "SR Editor host is disabled until the Editor restarts: the previous Streamline SR session did not retire safely.");
                return;
            }
            if (NativeSR.BlocksRrHost) return;
            foreach (var name in PluginFiles)
            {
                if (File.Exists(Path.Combine(PluginDirectory, name))) continue;
                s_StartBlockerLogs.WarnScoped(true, "start-blocker", "missing:" + name,
                    $"Missing {name} in the local SR plugin directory; falling back to Classic.");
                return;
            }
            if (DlssSRServiceRegistry.Service != null)
            {
                s_StartBlockerLogs.WarnScoped(true, "start-blocker", "service-registered",
                    "Editor SR host not started: a Streamline SR runtime service is already registered.");
                return;
            }
            if (UnityEngine.FrameDebugger.enabled)
            {
                s_StartBlockerLogs.WarnScoped(true, "start-blocker", "frame-debugger",
                    "Frame Debugger is enabled; SR host cannot run and falls back to Classic until Frame Debugger is closed.");
                return;
            }
            s_StartBlockerLogs.Clear("start-blocker");
            Error = null;
            s_StopReason = null;
            s_StopRequested = false;
            s_Generation = 0;
            EditorApplication.LockReloadAssemblies();
            s_ReloadLocked = true;
            s_RunIsCleanup = false;
            s_Run = SetupCoroutine();
        }

        static void UnlockReload()
        {
            if (!s_ReloadLocked) return;
            s_ReloadLocked = false;
            EditorApplication.UnlockReloadAssemblies();
        }

        static void Tick()
        {
            if (s_OrphanCleanup != null)
            {
                bool moved;
                try { moved = s_OrphanCleanup.MoveNext(); }
                catch (Exception error)
                {
                    Debug.LogWarning("[Glx.DLSSRR][SR] Orphan SR session cleanup after domain reload failed: " + error.Message);
                    s_OrphanCleanup = null;
                    return;
                }
                if (moved) return;
                s_OrphanCleanup = null;
            }
            if (s_Run != null)
            {
                bool cleanupRun = s_RunIsCleanup;
                bool moved;
                try { moved = s_Run.MoveNext(); }
                catch (Exception error)
                {
                    Error = error.ToString();
                    if (s_FailureLogs.ShouldLog("failure", error.Message))
                        Debug.LogError("[Glx.DLSSRR][SR] Editor SR host coroutine failed: " + Error);
                    s_Run = null;
                    s_RunIsCleanup = false;
                    if (!cleanupRun)
                    {
                        s_StopRequested = true;
                        BeginCleanup();
                    }
                    else
                    {
                        SessionState.SetBool(QuarantinedKey, true);
                        s_CleaningUp = false;
                        s_Running = false;
                        s_StopRequested = false;
                        State = "Failed";
                        UnlockReload();
                        if (s_QuitRequested) ScheduleEditorExit();
                    }
                    return;
                }
                if (moved) return;
                s_Run = null;
                s_RunIsCleanup = false;
                if (!cleanupRun && (!s_Running || s_StopRequested))
                    BeginCleanup();
                return;
            }
            if (s_CleaningUp) return;
            if (s_Running)
            {
                if (!Application.isPlaying) RequestStop("Play Mode ended");
                else if (!ActivePipelineAllowsSR()) RequestStop("active HDRP pipeline asset disabled DLSS Super Resolution");
                else if (s_Service == null || !ReferenceEquals(DlssSRServiceRegistry.Service, s_Service)) RequestStop("SR runtime service changed");
                else if (UnityEngine.FrameDebugger.enabled) RequestStop("Frame Debugger was enabled");
                s_Backend?.Pump();
                if (s_StopRequested) BeginCleanup();
                return;
            }
            if (s_StopRequested || s_QuitRequested) return;
            if (Application.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode && ActivePipelineAllowsSR() &&
                DlssSRServiceRegistry.Service == null)
                StartIfAllowed();
        }

        static void BeginCleanup()
        {
            if (s_CleaningUp) return;
            s_CleaningUp = true;
            s_Running = false;
            State = "Stopping";
            s_RunIsCleanup = true;
            s_Run = CleanupCoroutine();
        }

        static IEnumerator SetupCoroutine()
        {
            var work = Run();
            Exception failure = null;
            while (true)
            {
                bool moved;
                try { moved = work.MoveNext(); }
                catch (Exception error) { failure = error; break; }
                if (!moved) break;
                yield return work.Current;
            }
            if (failure != null)
            {
                Error = failure.ToString();
                if (s_FailureLogs.ShouldLog("failure", failure.Message))
                    Debug.LogError("[Glx.DLSSRR][SR] Editor SR host failed: " + Error);
                s_StopRequested = true;
            }
        }

        static void CheckNative(int status, string stage)
        {
            if (status != 0)
                throw new InvalidOperationException($"{stage}: {status} {LastNativeErrorText()}");
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static string LastNativeErrorText()
        {
            try
            {
                var buffer = new byte[512];
                glx_rr_get_last_error(buffer, (uint)buffer.Length);
                return Encoding.UTF8.GetString(buffer).TrimEnd('\0');
            }
            catch (Exception error) { return error.Message; }
        }

        static IntPtr FindUnityMainWindow()
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var main = process.MainWindowHandle;
            if (main != IntPtr.Zero && IsWindow(main)) return main;
            var hwnd = IntPtr.Zero;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var owner);
                if (owner != (uint)process.Id || !IsWindowVisible(window)) return true;
                var className = new StringBuilder(64);
                GetClassName(window, className, className.Capacity);
                if (className.ToString() != "UnityWndClass" || GetWindowOwner(window, 4) != IntPtr.Zero) return true;
                hwnd = window;
                return false;
            }, IntPtr.Zero);
            return hwnd;
        }

        static void Issue(IntPtr function, int id, ulong generation)
        {
            Require(function != IntPtr.Zero && id >= 0, "Invalid Editor SR host render event.");
            using var commands = new CommandBuffer { name = "GLX Editor SR host lifecycle" };
            commands.IssuePluginEventAndData(function, id, new IntPtr(checked((long)generation)));
            Graphics.ExecuteCommandBuffer(commands);
        }

        static IEnumerator CleanupOrphanedNativeSession(ulong sessionGeneration, ulong deviceGeneration)
        {
            var support = new SrSupportV1 { header = NativeSR.Header<SrSupportV1>(), featureKind = 1 };
            NativeSR.glx_sr_query_support_v1(sessionGeneration, 1, ref support);
            var backend = new DlssSRHostBackend(sessionGeneration, deviceGeneration, SrHostScope.AdmittedEditor,
                (SrAvailability)support.availability, (SrApiResult)support.reasonCode, support.sdkMajor, support.sdkMinor, support.sdkPatch,
                message => Debug.LogWarning("[Glx.DLSSRR][SR] " + message));
            var shutdown = backend.Shutdown((float)StopDeadlineSeconds);
            while (true)
            {
                bool moved = shutdown.MoveNext();
                if (!moved) break;
                EditorApplication.QueuePlayerLoopUpdate();
                yield return shutdown.Current;
            }
            if (!backend.SessionClosed) throw new InvalidOperationException("Orphan SR logical session did not close cleanly.");
            backend.Dispose();
            SessionState.EraseBool("Glx.DLSSSR.UnitySessionReserved");
            Debug.Log("[Glx.DLSSRR][SR] Closed the interrupted SR logical session after domain reload; joint Streamline session retained.");
        }

        static IEnumerator Run()
        {
            State = "EnsuringJointSdk";
            string plugins = PluginDirectory;
            var joint = EditorStreamlineJointSession.EnsureStarted(plugins);
            try
            {
                double deadline = EditorApplication.timeSinceStartup + StartupDeadlineSeconds;
                while (joint.MoveNext())
                {
                    if (EditorApplication.timeSinceStartup >= deadline)
                        throw new TimeoutException("Joint Streamline session startup timed out.");
                    if (s_StopRequested) yield break;
                    yield return null;
                }
            }
            finally { (joint as IDisposable)?.Dispose(); }
            s_Generation = EditorStreamlineJointSession.DeviceGeneration;
            Debug.Log($"[Glx.DLSSRR][SR] Editor SR opening logical session on joint Streamline session (device={s_Generation}).");

            State = "OpeningSession";
            string engineVersion = Application.unityVersion;
            IntPtr root = Marshal.StringToCoTaskMemUTF8(plugins);
            IntPtr engine = Marshal.StringToCoTaskMemUTF8(engineVersion);
            SrSessionStateV1 session = new SrSessionStateV1 { header = NativeSR.Header<SrSessionStateV1>() };
            SrApiResult opened;
            try
            {
                var open = new SrSessionOpenV1
                {
                    header = NativeSR.Header<SrSessionOpenV1>(), profileMask = 1, hostScope = (uint)SrHostScope.AdmittedEditor,
                    adapterLuid = 0, deviceGeneration = s_Generation, runtimeRoot = root,
                    runtimeRootBytes = (uint)Encoding.UTF8.GetByteCount(plugins),
                    authorizationRef = engine, authorizationRefBytes = (uint)Encoding.UTF8.GetByteCount(engineVersion),
                    appId = 0, reserved = 0
                };
                opened = NativeSR.glx_sr_session_open_v1(in open, ref session);
            }
            finally
            {
                Marshal.FreeCoTaskMem(root);
                Marshal.FreeCoTaskMem(engine);
            }
            Require(opened == SrApiResult.Ok && session.sessionGeneration != 0,
                $"SR session could not be opened: {opened}; HDRP falls back to Classic.");
            var support = new SrSupportV1 { header = NativeSR.Header<SrSupportV1>(), featureKind = 1 };
            var queried = NativeSR.glx_sr_query_support_v1(session.sessionGeneration, 1, ref support);
            var availability = queried == SrApiResult.Ok && support.featureKind == 1
                ? (SrAvailability)support.availability : SrAvailability.Unavailable;
            var reason = queried == SrApiResult.Ok ? (SrApiResult)support.reasonCode : queried;
            Debug.Log($"[Glx.DLSSRR][SR] Editor SR session opened: session={session.sessionGeneration} device={session.deviceGeneration} " +
                $"availability={availability} sdk={support.sdkMajor}.{support.sdkMinor}.{support.sdkPatch}");

            State = "Registering";
            var backend = new DlssSRHostBackend(session.sessionGeneration, session.deviceGeneration,
                SrHostScope.AdmittedEditor, availability, reason, support.sdkMajor, support.sdkMinor, support.sdkPatch,
                message => Debug.LogWarning("[Glx.DLSSRR][SR] " + message));
            Require(DlssSRBackendRegistry.TryRegister(backend, out var service), "Streamline SR runtime service is already registered.");
            s_Backend = backend;
            s_Service = service;
            s_Running = true;
            s_FailureLogs.Clear("failure");
            State = "Running";
            Debug.Log("[Glx.DLSSRR][SR] Editor SR host registered; SR follows the active HDRP pipeline asset enableDLSS.");
        }

        static IEnumerator CleanupCoroutine()
        {
            string stopReason = string.IsNullOrEmpty(s_StopReason) ? "stopped" : s_StopReason;
            int successfulFrames = s_Backend?.SuccessfulFrames ?? 0;
            bool shutdownFailed = false;
            bool hadBackend = s_Backend != null;
            if (s_Backend != null)
            {
                s_Backend.MarkClosing();
                var shutdown = s_Backend.Shutdown((float)StopDeadlineSeconds);
                while (true)
                {
                    bool moved;
                    try { moved = shutdown.MoveNext(); }
                    catch (Exception error)
                    {
                        shutdownFailed = true;
                        Error = (Error ?? string.Empty) + " SR shutdown: " + error.Message;
                        Debug.LogError("[Glx.DLSSRR][SR] Editor SR host shutdown failed: " + error.Message);
                        break;
                    }
                    if (!moved) break;
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return shutdown.Current;
                }
                shutdownFailed |= !s_Backend.SessionClosed;
            }
            if (s_Backend != null)
            {
                try { s_Backend.Dispose(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR][SR] Editor SR backend dispose: " + error.Message); }
            }
            shutdownFailed |= !hadBackend && NativeSR.HasStaleReservation;
            if (shutdownFailed)
            {
                SessionState.SetBool(QuarantinedKey, true);
                Error ??= "SR retirement could not be verified; the native session is quarantined until Editor restart.";
                Debug.LogWarning("[Glx.DLSSRR][SR] " + Error);
            }
            if (s_Service != null)
            {
                try { s_Service.Dispose(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR][SR] Editor SR service dispose: " + error.Message); }
                s_Service = null;
            }
            s_Backend = null;
            State = string.IsNullOrEmpty(Error) ? "Stopped" : "Failed";
            if (string.IsNullOrEmpty(Error))
                Debug.Log($"[Glx.DLSSRR][SR] Editor SR host stopped after {successfulFrames} successful SR frame(s): {stopReason}.");
            else
                s_RetryNotBefore = EditorApplication.timeSinceStartup + 2.0;
            s_StopRequested = false;
            s_StopReason = null;
            s_Generation = 0;
            s_CleaningUp = false;
            if (s_QuitRequested)
            {
                Debug.Log("[Glx.DLSSRR][SR] Editor SR shutdown finished; closing the Editor.");
                ScheduleEditorExit();
            }
            UnlockReload();
        }
    }
}
#endif
