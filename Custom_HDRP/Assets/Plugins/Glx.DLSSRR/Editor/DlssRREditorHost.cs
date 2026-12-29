#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Debug = UnityEngine.Debug;

namespace Glx.DLSSRR.Editor
{
    internal enum DlssRRHostDisplayMode
    {
        GameView,
        OffscreenPreview
    }

    internal static class DlssRREditorHostSettings
    {
        internal const string Prefix = "Glx.DLSSRR.EditorHost.";
        public const int DefaultOutputWidth = 1920;
        public const int DefaultOutputHeight = 1080;
        public const int MinOutput = 64;
        public const int MaxOutput = 8192;

        public static DlssRRHostDisplayMode Display
        {
            get
            {
                var value = (DlssRRHostDisplayMode)EditorPrefs.GetInt(Prefix + "Display",
                    (int)DlssRRHostDisplayMode.GameView);
                return value == DlssRRHostDisplayMode.OffscreenPreview
                    ? DlssRRHostDisplayMode.OffscreenPreview
                    : DlssRRHostDisplayMode.GameView;
            }
            set => EditorPrefs.SetInt(Prefix + "Display", (int)value);
        }

        public static int OutputWidth
        {
            get => Mathf.Clamp(EditorPrefs.GetInt(Prefix + "OutputWidth", DefaultOutputWidth), MinOutput, MaxOutput);
            set => EditorPrefs.SetInt(Prefix + "OutputWidth", Mathf.Clamp(value, MinOutput, MaxOutput));
        }

        public static int OutputHeight
        {
            get => Mathf.Clamp(EditorPrefs.GetInt(Prefix + "OutputHeight", DefaultOutputHeight), MinOutput, MaxOutput);
            set => EditorPrefs.SetInt(Prefix + "OutputHeight", Mathf.Clamp(value, MinOutput, MaxOutput));
        }

        public static bool InfoQueueLogging
        {
            get => EditorPrefs.GetBool(Prefix + "InfoQueueLogging", false);
            set => EditorPrefs.SetBool(Prefix + "InfoQueueLogging", value);
        }
    }

    internal static class DlssRREditorHostRuntime
    {
        const string Dll = "GlxDLSSRREditorHost";
        const string FollowPipelinePath = "Tools/DLSS-RR/Ray Reconstruction/Follow Pipeline Asset";
        const string DebugWindowPath = "Tools/DLSS-RR/Ray Reconstruction/Debug Window";
        const string InfoQueueLoggingPath = "Tools/DLSS-RR/Ray Reconstruction/Log D3D12 InfoQueue";
        static readonly string[] InfoQueueLoggingForceFlags =
            { "-glxRRReleaseInfoQueueProbe", "-glxRRLocalEditorHost" };
        const int PendingStatus = 8;
        const int UnavailableStatus = 1;
        const double StartupDeadlineSeconds = 45;
        const double StopDeadlineSeconds = 20;
        const string ResumeAfterReloadKey = "Glx.DLSSRR.ResumeEditorHost";
        const string WarmSessionKey = "Glx.DLSSRR.WarmEditorHost";
        const string LeavingPlay = "leaving Play Mode";
        const string NativeSessionQuarantinedKey = "Glx.DLSSRR.NativeSessionQuarantined";
        const string RrRetirementUnverifiedKey = "Glx.DLSSRR.RrRetirementUnverified";
        const string NativeLeaseTexturesKey = "Glx.DLSSRR.NativeLeaseRenderTextures";
        const double RecoveryDeadlineSeconds = 30;
        static EditorRecoveryContext s_Recovery;
        static object s_SrRetirementFence;
        static bool s_SrFenceSdkIssued;

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        struct InitDesc
        {
            public uint size;
            public IntPtr plugins, logs, app, engine;
            public uint logLevel, flags;
        }

        delegate bool WindowVisitor(IntPtr window, IntPtr data);
        [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long value);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit, IntPtr data);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int capacity);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", EntryPoint = "GetWindow")] static extern IntPtr GetWindowOwner(IntPtr window, uint command);
        [DllImport(Dll)] static extern IntPtr glx_rr_editor_host_observation_event(out int id, out ulong generation);
        [DllImport(Dll)] static extern int glx_rr_get_host_device_generation(out ulong generation);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_observe(ulong generation, IntPtr window,
            [MarshalAs(UnmanagedType.LPWStr)] string path);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_candidate(ulong generation);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_stop();
        [DllImport(Dll)] static extern int glx_rr_editor_host_reset();
        [DllImport(Dll)] static extern int glx_rr_editor_host_set_info_queue_logging(uint enabled);
        [DllImport(Dll)] static extern int glx_rr_editor_host_end_user_execution(ulong generation);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_start_v2(ulong generation, in InitDesc config,
            out int eventId, out int startTicket, out IntPtr callback);
        [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_stop_v2(ulong generation, int startTicket,
            out int eventId, out int stopTicket, out IntPtr callback);
        [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_result_v2(ulong generation, int ticket,
            out ulong target, out ulong completed);
        [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_unload_result_v2(ulong generation, int stopTicket);
        [DllImport(Dll)] static extern uint glx_rr_editor_host_rr_restart_with_resident_ngx_v2(ulong generation, int stopTicket);
        [DllImport(Dll)] static extern int glx_rr_get_last_error([Out] byte[] buffer, uint size);

        sealed class DeferredBackend : IDlssRRBackend
        {
            static bool NotReady(out int failureCode, out string reason)
            {
                failureCode = PendingStatus;
                reason = "RR Editor host is initializing.";
                return false;
            }
            public bool TryInitialize(out int failureCode, out string reason) => NotReady(out failureCode, out reason);
            public bool QuerySupport(out int failureCode, out string reason) => NotReady(out failureCode, out reason);
            public bool TryGetOptimalSettings(uint outputWidth, uint outputHeight, DlssRRQualityMode mode,
                out uint renderWidth, out uint renderHeight, out int failureCode, out string reason)
            {
                renderWidth = renderHeight = 0;
                return NotReady(out failureCode, out reason);
            }
            public bool TryGetVram(int cameraId, out ulong estimatedVramBytes, out int failureCode, out string reason)
            {
                estimatedVramBytes = 0;
                return NotReady(out failureCode, out reason);
            }
            public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport,
                out DlssRRRenderEventTicket ticket, out int failureCode, out string reason)
            {
                ticket = default;
                return NotReady(out failureCode, out reason);
            }
            public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket,
                out int failureCode, out string reason)
            {
                ticket = default;
                return NotReady(out failureCode, out reason);
            }
            public bool TryGetSubmissionResult(int submissionId, out DlssRRExecutionOutcome outcome,
                out int failureCode, out string reason)
            {
                outcome = DlssRRExecutionOutcome.NotSubmitted;
                return NotReady(out failureCode, out reason);
            }
        }

        static IEnumerator s_Run;
        static DlssRRDebugWindow s_DebugWindow;
        static RenderTexture s_Target;
        static DlssRREditorRegistrationBackend s_Backend;
        static FieldInfo s_FreshInputField;
        static string s_StopReason;
        static bool s_ReloadLocked, s_QuitRequested, s_ExitPlayRequested, s_StartAfterStop;
        static bool s_ReloadRequested, s_CompilationFailed;
        static string s_HostLogDirectory;

        static uint s_ReadbackFrame;
        static bool s_ReadsInvalid;
        static readonly Dictionary<string, (int texture, Vector2Int size, byte[] bytes)> s_Reads =
            new Dictionary<string, (int, Vector2Int, byte[])>();

        public static bool Active => s_Run != null;
        internal static bool FrameInFlight => s_Backend?.ExecutionAwaitingReceipt == true;
        internal static bool HasWarmSession => false;
        internal static event Action SessionStopped;
        public static bool Completed { get; private set; }
        public static string State { get; private set; } = "Idle";
        public static string Error { get; private set; }
        public static string CleanupError { get; private set; }
        public static string HostLogDirectory => s_HostLogDirectory;
        public static RenderTexture PreviewTexture => s_Target;
        public static bool GameViewOutput { get; private set; }
        public static ulong DeviceGeneration { get; private set; }
        public static ulong SdkStartTarget { get; private set; }
        public static ulong SdkStartCompleted { get; private set; }
        public static int RegistrationTicket { get; private set; }
        internal static ulong ResourceGeneration { get; private set; }
        internal static bool SdkRetiredWithResidentNgx { get; private set; }
        public static ulong RegistrationTarget { get; private set; }
        public static ulong RegistrationCompletedFence { get; private set; }
        public static bool RegistrationCompleted { get; private set; }
        public static int SuccessfulFrames { get; private set; }
        public static int LastOrdinal { get; private set; }
        public static int LastUnityFrame { get; private set; }
        public static uint LastViewport { get; private set; }
        public static uint LastHandle { get; private set; }
        public static int LastCreate { get; private set; }
        public static int LastAllocate { get; private set; }
        public static int LastEvaluate { get; private set; }
        public static ulong LastTarget { get; private set; }
        public static ulong LastBoundary { get; private set; }
        public static ulong LastCompletedFence { get; private set; }
        public static DlssRRExecutionOutcome LastOutcome { get; private set; }
        public static int? LastSdkResult { get; private set; }
        public static int LastFailure { get; private set; }
        public static bool LastHandoffAccepted { get; private set; }
        public static bool LastReset { get; private set; }
        public static float LastPreExposure { get; private set; }
        public static float LastExposureScale { get; private set; }
        public static bool VisibleProofVerified { get; private set; }
        public static string VisibleProofDetail { get; private set; }
        public static byte[] FirstFrameRgba { get; private set; }
        public static Vector2Int FirstFrameSize { get; private set; }
        public static int TargetWidth { get; private set; }
        public static int TargetHeight { get; private set; }
        public static DlssRRQualityMode AppliedQuality { get; private set; } = DlssRRQualityMode.Quality;
        public static DlssRRPreset AppliedPreset { get; private set; } = DlssRRPreset.Default;
        public static int ActualInputWidth { get; private set; }
        public static int ActualInputHeight { get; private set; }
        public static int OptimalInputWidth { get; private set; }
        public static int OptimalInputHeight { get; private set; }
        public static int InputMinWidth { get; private set; }
        public static int InputMinHeight { get; private set; }
        public static int InputMaxWidth { get; private set; }
        public static int InputMaxHeight { get; private set; }
        public static bool ReleaseSubmitted { get; private set; }
        public static int ReleaseTicket { get; private set; }
        public static ulong ReleaseLastWork { get; private set; }
        public static ulong ReleaseTarget { get; private set; }
        public static ulong ReleaseCompletedFence { get; private set; }
        public static bool RegistrationDiscarded { get; private set; }
        public static ulong SdkStopTarget { get; private set; }
        public static ulong SdkStopCompleted { get; private set; }
        public static int SdkStopStatus { get; private set; } = -1;
        public static int SdkUnloadStatus { get; private set; } = -1;
        public static int PresentRestoreStatus { get; private set; } = -1;
        public static int HostResetStatus { get; private set; } = -1;
        public static ulong SdkStopFenceTarget { get; private set; }
        public static ulong SdkStopFenceCompleted { get; private set; }

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            bool retirementUnverified = SessionState.GetBool(NativeSessionQuarantinedKey, false) ||
                SessionState.GetBool(RrRetirementUnverifiedKey, false);
            if (retirementUnverified)
                RrHostRetirementFence.QuarantineEditorSession();
            else if (RrHostRetirementFence.HasOrphanedEditorReservation && RrHostRetirementFence.BeginEditorRecovery())
                StartEditorRecovery();
            else if (HasWarmSession)
            {
                s_SrRetirementFence = RrHostRetirementFence.ResumeEditorWarmSession();
                s_SrFenceSdkIssued = true;
            }
            DlssRRBackendRegistry.RegisterProvider(ProvideBackend);
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += WatchPipeline;
            CompilationPipeline.compilationStarted += _ =>
            {
                s_CompilationFailed = false;
                OnCompilationStarted();
            };
            CompilationPipeline.assemblyCompilationFinished += (_, messages) =>
                s_CompilationFailed |= messages.Any(message => message.type == CompilerMessageType.Error);
            CompilationPipeline.compilationFinished += _ =>
            {
                if (s_CompilationFailed) s_ReloadRequested = false;
            };
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.wantsToQuit += OnWantsToQuit;
            if (SessionState.GetBool(ResumeAfterReloadKey, false))
                EditorApplication.delayCall += ResumeAfterReload;
        }

        static HDRenderPipelineAsset ActivePipeline() =>
            (QualitySettings.renderPipeline ?? GraphicsSettings.currentRenderPipeline) as HDRenderPipelineAsset;

        internal static HDRenderPipelineAsset ActivePipelineAsset => ActivePipeline();

        static bool PipelineAllowsRR()
        {
            var pipeline = ActivePipeline();
            if (!pipeline) return false;
            var settings = pipeline.currentPlatformRenderPipelineSettings;
            return settings.allowDLSSRayReconstruction && settings.allowDLSSRRPresent;
        }

        static bool ProvideBackend(DlssRRConfiguration configuration, out IDlssRRBackend backend, out string reason)
        {
            backend = null;
            reason = string.Empty;
            if (Application.platform != RuntimePlatform.WindowsEditor || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                reason = "RR Editor host requires Windows D3D12.";
                return false;
            }
            // The service persists across asset switches; only the host start checks the current RR permission.
            backend = new DeferredBackend();
            return true;
        }

        static bool s_LastPipelineAllowsRR, s_WaitingForSrRetirement;

        static void WatchPipeline()
        {
            bool allows = Application.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode &&
                PipelineAllowsRR() && DlssRRUserSettings.FollowPipelineAsset;
            if (!allows)
            {
                s_WaitingForSrRetirement = false;
                if (s_LastPipelineAllowsRR)
                    RequestStop("RR is no longer requested");
            }
            else if (!s_LastPipelineAllowsRR ||
                (s_WaitingForSrRetirement && DlssSREditorHost.RrHandoffState != SrTransitionState.DrainingSafe))
                StartIfAllowed();
            s_LastPipelineAllowsRR = allows;
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                s_LastPipelineAllowsRR = s_WaitingForSrRetirement = false;
                s_StartAfterStop = false;
                RequestStop(LeavingPlay);
            }
        }

        static void OnCompilationStarted()
        {
            if (s_Run == null) return;
            s_ReloadRequested = true;
            RequestStop("script compilation");
        }

        static void OnBeforeAssemblyReload()
        {
            SessionState.SetBool(ResumeAfterReloadKey, s_ReloadRequested && !s_QuitRequested && !s_ExitPlayRequested &&
                !Active && HostResetStatus == 0 && PresentRestoreStatus == 0 && Application.isPlaying &&
                EditorApplication.isPlayingOrWillChangePlaymode && PipelineAllowsRR() &&
                DlssRRUserSettings.FollowPipelineAsset);
        }

        static void ResumeAfterReload()
        {
            SessionState.EraseBool(ResumeAfterReloadKey);
            if (!Application.isPlaying || !PipelineAllowsRR() || !DlssRRUserSettings.FollowPipelineAsset) return;
            StartIfAllowed();
        }

        static bool OnWantsToQuit()
        {
            if (!Active && !HasWarmSession) return true;
            s_QuitRequested = true;
            s_StartAfterStop = false;
            if (Active) RequestStop("Editor quit requested");
            else CloseWarmSession();
            return false;
        }

        [MenuItem(FollowPipelinePath, true)]
        static bool ValidateMenuFollowPipeline()
        {
            Menu.SetChecked(FollowPipelinePath, DlssRRUserSettings.FollowPipelineAsset);
            return true;
        }

        [MenuItem(FollowPipelinePath)]
        static void MenuToggleFollowPipeline()
        {
            var follow = !DlssRRUserSettings.FollowPipelineAsset;
            if (!DlssRRUserSettings.SetFollowPipelineAsset(follow))
                Debug.LogWarning("[Glx.DLSSRR] Follow Pipeline Asset saved, but the active runtime mode stayed unchanged (command-line configuration may lock it).");
            if (!follow)
            {
                if (Active) RequestStop();
                else CloseWarmSession();
                Debug.Log("[Glx.DLSSRR] RR is globally disabled in the Editor. Volume settings were not changed.");
                return;
            }
            if (EditorApplication.isPlaying) StartIfAllowed();
            else Debug.Log("[Glx.DLSSRR] RR follows the active HDRP pipeline asset.");
        }

        static bool InfoQueueLoggingForcedByCommandLine =>
            Environment.GetCommandLineArgs().Any(arg => InfoQueueLoggingForceFlags.Contains(arg, StringComparer.OrdinalIgnoreCase));

        [MenuItem(InfoQueueLoggingPath, true)]
        static bool ValidateMenuToggleInfoQueueLogging()
        {
            var forced = InfoQueueLoggingForcedByCommandLine;
            Menu.SetChecked(InfoQueueLoggingPath, forced || DlssRREditorHostSettings.InfoQueueLogging);
            return !forced;
        }

        [MenuItem(InfoQueueLoggingPath)]
        static void MenuToggleInfoQueueLogging()
        {
            if (InfoQueueLoggingForcedByCommandLine) return;
            DlssRREditorHostSettings.InfoQueueLogging = !DlssRREditorHostSettings.InfoQueueLogging;
            ApplyNativeInfoQueueLogging();
        }

        static void ApplyNativeInfoQueueLogging(bool force = false)
        {
            if (!force && !Active && !HasWarmSession) return;
            try
            {
                CheckNative(glx_rr_editor_host_set_info_queue_logging(
                    DlssRREditorHostSettings.InfoQueueLogging ? 1u : 0u), "configure InfoQueue logging");
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Glx.DLSSRR] Could not apply InfoQueue logging setting: " + error.Message);
            }
        }

        [MenuItem(DebugWindowPath)]
        static void MenuDebugWindow()
        {
            var window = EditorWindow.GetWindow<DlssRRDebugWindow>(false, "GLX DLSS-RR Debug", true);
            window.Show();
        }

        internal static void AttachDebugWindow(DlssRRDebugWindow window)
        {
            s_DebugWindow = window;
            window.Repaint();
        }

        internal static void DetachDebugWindow(DlssRRDebugWindow window)
        {
            if (ReferenceEquals(s_DebugWindow, window)) s_DebugWindow = null;
        }

        internal static void RunFromDebugWindow()
        {
            if (Active) return;
            if (!Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (!PipelineAllowsRR() || !DlssRRUserSettings.FollowPipelineAsset) return;
                EditorApplication.EnterPlaymode();
                return;
            }
            StartIfAllowed();
        }

        [MenuItem("Tools/DLSS-RR/Ray Reconstruction/Stop RR and Exit Play Mode")]
        internal static void StopAndExitPlayMode()
        {
            if (!CanStopAndExitPlayMode()) return;
            if (!Active)
            {
                EditorApplication.ExitPlaymode();
                return;
            }
            s_ExitPlayRequested = true;
            s_StartAfterStop = false;
            RequestStop("stop RR and exit Play Mode");
        }

        [MenuItem("Tools/DLSS-RR/Ray Reconstruction/Stop RR and Exit Play Mode", true)]
        static bool CanStopAndExitPlayMode() => EditorApplication.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode;

        public static void RequestStop() => RequestStop("user requested stop");

        public static void ApplySettings(int outputWidth, int outputHeight, DlssRRQualityMode quality,
            DlssRRPreset preset, int inputWidth, int inputHeight, DlssRRHostDisplayMode display)
        {
            ApplyDisplaySettings(outputWidth, outputHeight, display);
        }

        internal static void ApplyDisplaySettings(int outputWidth, int outputHeight, DlssRRHostDisplayMode display)
        {
            DlssRREditorHostSettings.Display = display;
            DlssRREditorHostSettings.OutputWidth = outputWidth;
            DlssRREditorHostSettings.OutputHeight = outputHeight;
            RestartForSettings();
        }

        static void RestartForSettings()
        {
            if (Active)
            {
                s_StartAfterStop = true;
                RequestStop("Editor RR host display settings changed");
            }
            else if (Application.isPlaying)
            {
                EditorApplication.delayCall += StartIfAllowed;
            }
        }

        static void RequestStop(string reason)
        {
            if (!Active || s_StopReason != null) return;
            s_StopReason = reason;
            s_Backend?.StopExecutionAdmission();
        }

        public static void StartIfAllowed()
        {
            if (!Application.isPlaying || !EditorApplication.isPlayingOrWillChangePlaymode ||
                s_QuitRequested || s_ExitPlayRequested || s_ReloadRequested || EditorApplication.isCompiling) return;
            if (s_Recovery != null || RrHostRetirementFence.EditorRecoveryActive) return;
            if (Active)
            {
                if (s_StopReason != null) s_StartAfterStop = true;
                return;
            }
            s_WaitingForSrRetirement = false;
            if (!DlssRRUserSettings.FollowPipelineAsset || !PipelineAllowsRR()) return;
            if (SessionState.GetBool(NativeSessionQuarantinedKey, false))
            {
                Debug.LogWarning("[Glx.DLSSRR] Restart the Editor before using RR again: the previous native session did not retire safely.");
                return;
            }
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                Debug.LogWarning("[Glx.DLSSRR] Editor RR requires a graphical Windows D3D12 session (set Windows Graphics API to D3D12 or launch the Editor with -force-d3d12); falling back to Classic.");
                return;
            }
            var srHandoff = DlssSREditorHost.RrHandoffState;
            if (srHandoff == SrTransitionState.DrainingSafe)
            {
                s_WaitingForSrRetirement = true;
                return;
            }
            if (srHandoff == SrTransitionState.UnknownOrFaulted)
            {
                Debug.LogWarning("[Glx.DLSSRR] Editor RR host not started: SR retirement could not be verified. Restart the Editor before switching features.");
                return;
            }
            var plugins = Path.Combine(Application.dataPath, "Plugins/Glx.DLSSRR/x86_64");
            foreach (var name in new[] { "GlxDLSSRREditorHost.dll", "sl.interposer.dll", "sl.common.dll", "sl.dlss_d.dll", "nvngx_dlssd.dll", "NvLowLatencyVk.dll" })
            {
                if (File.Exists(Path.Combine(plugins, name))) continue;
                Debug.LogWarning($"[Glx.DLSSRR] Missing {name} in the local RR plugin directory; falling back to Classic.");
                return;
            }
            var pipeline = ActivePipeline();
            if (!pipeline || !pipeline.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction ||
                !pipeline.currentPlatformRenderPipelineSettings.allowDLSSRRPresent)
            {
                Debug.LogWarning("[Glx.DLSSRR] Active HDRP pipeline asset does not allow DLSS Ray Reconstruction and Present; falling back to Classic.");
                return;
            }
            if (UnityEngine.FrameDebugger.enabled)
            {
                Debug.LogWarning("[Glx.DLSSRR] Frame Debugger is enabled; RR host cannot run and falls back to Classic. Close Frame Debugger and re-enter Play Mode.");
                return;
            }
            DLSSRRRuntimeService.EnsureEditorService();
            var service = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            if (service == null)
            {
                Debug.LogWarning("[Glx.DLSSRR] Runtime RR service is unavailable; falling back to Classic.");
                return;
            }
            var pipelineSettings = pipeline.currentPlatformRenderPipelineSettings;
            service.SetPipelineRRSettings(true, true,
                DlssResolutionRules.ToRrMode(pipelineSettings.dlssResolutionPreset),
                pipelineSettings.dlssRRPreset);
            service.SetPipelineContentProfile(new DlssRRContentProfileSnapshot(
                pipelineSettings.dlssRRContentProfileId, pipelineSettings.dlssRRContentProfileVersion,
                pipelineSettings.dlssRRContentProfileProducerVersion, pipelineSettings.dlssRRContentSupportedClasses,
                pipelineSettings.dlssRRContentTransparencyPolicy, pipelineSettings.dlssRRContentSssGuideExpected,
                pipelineSettings.dlssRRContentRtSssGuideExpected, pipelineSettings.dlssRRContentSpecularHitDistanceExpected),
                pipelineSettings.dlssRRUseCustomContentProfile);
            if (service.RequestedMode != DlssRRRequestedMode.RayReconstruction)
            {
                Debug.LogWarning("[Glx.DLSSRR] Editor RR host not started: RR is not requested (a CLI mode lock or runtime override may block it).");
                return;
            }
            var requirements = service.Support.Requirements;
            if ((requirements.PresetMask & 0xF) != 0xF)
                service.SetRendererRequirements(new DlssRRRequirements(requirements.MinWidth, requirements.MinHeight,
                    requirements.MaxWidth, requirements.MaxHeight, 0xF, requirements.ModeMask));
            AppliedQuality = service.RequestedQuality;
            AppliedPreset = service.RequestedPreset;
            s_SrRetirementFence ??= RrHostRetirementFence.Begin();
            if (s_SrRetirementFence == null || RrHostRetirementFence.State == SrTransitionState.UnknownOrFaulted)
            {
                bool faulted = RrHostRetirementFence.State == SrTransitionState.UnknownOrFaulted;
                Debug.LogWarning(faulted
                    ? "[Glx.DLSSRR] Editor RR host not started: the previous RR Streamline session retirement is faulted or unverified. Restart the Editor before retrying."
                    : "[Glx.DLSSRR] Editor RR host not started: the previous Streamline session is still draining or its reservation is held.");
                return;
            }
            ApplyNativeInfoQueueLogging(true);
            try
            {
                if (!HasWarmSession) RestoreHost();
            }
            catch (Exception cleanup)
            {
                RrHostRetirementFence.Complete(s_SrRetirementFence, false);
                SessionState.SetBool(RrRetirementUnverifiedKey, true);
                Debug.LogWarning("[Glx.DLSSRR] Resetting stale native Editor RR host state failed: " + cleanup.Message);
                return;
            }
            ResetReport();
            s_StopReason = null;
            StartRun(Run(pipeline, service, plugins));
        }

        static void StartRun(IEnumerator run)
        {
            if (s_SrRetirementFence == null)
                return;
            s_SrFenceSdkIssued |= HasWarmSession;
            EditorApplication.LockReloadAssemblies();
            s_ReloadLocked = true;
            s_Run = run;
            EditorApplication.update += Tick;
        }

        static void ResetReport()
        {
            Completed = false;
            Error = CleanupError = null;
            State = "Starting";
            s_HostLogDirectory = null;
            DeviceGeneration = 0;
            SdkStartTarget = SdkStartCompleted = 0;
            ResetExecutionReport();
            FirstFrameRgba = null;
            FirstFrameSize = default;
            TargetWidth = TargetHeight = 0;
            ActualInputWidth = ActualInputHeight = OptimalInputWidth = OptimalInputHeight = 0;
            InputMinWidth = InputMinHeight = InputMaxWidth = InputMaxHeight = 0;
            GameViewOutput = false;
            SdkStopTarget = SdkStopCompleted = SdkStopFenceTarget = SdkStopFenceCompleted = 0;
            SdkStopStatus = SdkUnloadStatus = PresentRestoreStatus = HostResetStatus = -1;
            SdkRetiredWithResidentNgx = false;
        }

        static void ResetExecutionReport()
        {
            ResourceGeneration = 0;
            RegistrationTicket = 0;
            RegistrationTarget = RegistrationCompletedFence = 0;
            RegistrationCompleted = false;
            SuccessfulFrames = 0;
            LastOrdinal = LastUnityFrame = 0;
            LastViewport = LastHandle = 0;
            LastCreate = LastAllocate = LastEvaluate = 0;
            LastTarget = LastBoundary = LastCompletedFence = 0;
            LastOutcome = DlssRRExecutionOutcome.NotSubmitted;
            LastSdkResult = null;
            LastFailure = 0;
            LastHandoffAccepted = false;
            LastReset = false;
            LastPreExposure = LastExposureScale = 0;
            VisibleProofVerified = false;
            VisibleProofDetail = null;
            ReleaseSubmitted = false;
            ReleaseTicket = 0;
            ReleaseLastWork = ReleaseTarget = ReleaseCompletedFence = 0;
            RegistrationDiscarded = false;
            s_ReadbackFrame = 0;
            s_Reads.Clear();
        }

        static void Tick()
        {
            if (s_Run == null) return;
            try
            {
                if (EditorApplication.isCompiling) OnCompilationStarted();
                if (s_DebugWindow) s_DebugWindow.Repaint();
                if (s_Run.MoveNext()) return;
                FinishRun(null);
            }
            catch (Exception error)
            {
                FinishRun(error);
            }
        }

        static void FinishRun(Exception error)
        {
            EditorApplication.update -= Tick;
            var run = s_Run;
            s_Run = null;
            if (run is IDisposable disposable)
            {
                try { disposable.Dispose(); }
                catch (Exception cleanup) { CleanupError = (CleanupError ?? string.Empty) + " Run cleanup: " + cleanup.Message; }
            }
            if (!HasWarmSession)
            {
                bool hostRestored = HostResetStatus == 0 && PresentRestoreStatus == 0 && string.IsNullOrEmpty(CleanupError);
                bool retired = hostRestored && (!s_SrFenceSdkIssued ||
                    (SdkStopStatus == 0 && SdkStopFenceTarget != 0 && (SdkUnloadStatus == 0 || SdkRetiredWithResidentNgx)));
                RrHostRetirementFence.Complete(s_SrRetirementFence, retired,
                    s_SrFenceSdkIssued ? (bool?)SdkRetiredWithResidentNgx : null);
                if (!hostRestored)
                    SessionState.SetBool(NativeSessionQuarantinedKey, true);
                if (!retired)
                    SessionState.SetBool(RrRetirementUnverifiedKey, true);
                s_SrRetirementFence = null;
                s_SrFenceSdkIssued = false;
            }
            if (error != null) Error = error.ToString();
            if (string.IsNullOrEmpty(Error) && !string.IsNullOrEmpty(CleanupError)) Error = CleanupError;
            Completed = true;
            State = string.IsNullOrEmpty(Error) ? "Stopped" : "Failed";
            try { SessionStopped?.Invoke(); }
            finally { UnlockReload(); }

            if (!string.IsNullOrEmpty(Error)) Debug.LogError("[Glx.DLSSRR] Editor RR host failed: " + Error);
            else Debug.Log($"[Glx.DLSSRR] Editor RR host stopped after {SuccessfulFrames} successful RR frame(s).");
            if (s_QuitRequested)
            {
                s_QuitRequested = false;
                Debug.Log("[Glx.DLSSRR] Editor RR shutdown finished. Close the Editor again to quit.");
            }
            if (s_ExitPlayRequested)
            {
                s_ExitPlayRequested = false;
                if (HostResetStatus == 0 && PresentRestoreStatus == 0)
                {
                    if (CanStopAndExitPlayMode()) EditorApplication.ExitPlaymode();
                }
                else Debug.LogWarning("[Glx.DLSSRR] RR did not retire safely; automatic Play Mode exit was cancelled.");
            }
            else if (s_StartAfterStop)
            {
                s_StartAfterStop = false;
                EditorApplication.delayCall += StartIfAllowed;
            }
        }

        static void UnlockReload()
        {
            if (s_ReloadLocked)
            {
                s_ReloadLocked = false;
                EditorApplication.UnlockReloadAssemblies();
            }
        }

        static bool TryAdvance(IEnumerator step, out Exception failure)
        {
            failure = null;
            try { return step.MoveNext(); }
            catch (Exception error) { failure = error; return false; }
        }

        static void DestroyHostObject(UnityEngine.Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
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

        static void CheckNative(int status, string stage)
        {
            if (status != 0)
                throw new InvalidOperationException($"{stage}: {status} {LastNativeErrorText()}");
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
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
            Require(function != IntPtr.Zero && id >= 0, "Invalid Editor host render event.");
            using var commands = new CommandBuffer { name = "GLX Editor RR host lifecycle" };
            commands.IssuePluginEventAndData(function, id, new IntPtr(checked((long)generation)));
            Graphics.ExecuteCommandBuffer(commands);
        }

        static void RenderRaw(Camera camera)
        {
            if (!camera) throw new InvalidOperationException("No primary camera is available for the RR Editor host.");
            bool wasEnabled = camera.enabled;
            camera.enabled = true;
            try
            {
                Require(Camera.main == camera && camera.cameraType == CameraType.Game &&
                    CoreUtils.ArePostProcessesEnabled(camera), "Manual RR host render requires the primary Game camera with post-processing.");
                camera.Render();
            }
            finally { camera.enabled = wasEnabled; }
        }

        static void BeginReadbacks(uint frame)
        {
            s_ReadbackFrame = frame;
            s_Reads.Clear();
            s_ReadsInvalid = false;
        }

        static void OnExecutionReadback(uint frame, string name, int texture, Vector2Int size, byte[] bytes)
        {
            if (frame != s_ReadbackFrame) return;
            if (s_Reads.ContainsKey(name))
            {
                s_ReadsInvalid = true;
                return;
            }
            s_Reads[name] = (texture, size, bytes);
        }

        static bool ReadbacksComplete()
        {
            if (s_ReadsInvalid) return true;
            return s_Reads.Count >= 5 && s_Reads.ContainsKey("BeforeNative") && s_Reads.ContainsKey("Fallback") &&
                (s_Reads.ContainsKey("NativeOutput") || s_Reads.ContainsKey("ManagedOutput")) &&
                s_Reads.ContainsKey("BeforePost") && s_Reads.ContainsKey("PostChainInput");
        }

        static bool ValidateVisibleProof(out string detail)
        {
            detail = string.Empty;
            if (s_ReadsInvalid) { detail = "duplicate or invalid execution readback"; return false; }
            if (!s_Reads.ContainsKey("NativeOutput"))
            {
                detail = s_Reads.ContainsKey("ManagedOutput") ? "sdk submitted no native output (ManagedOutput observed)" : "NativeOutput readback missing";
                return false;
            }
            if (!ReadbacksComplete()) { detail = "execution readback set is incomplete"; return false; }
            var before = s_Reads["BeforeNative"];
            var fallback = s_Reads["Fallback"];
            var output = s_Reads["NativeOutput"];
            var post = s_Reads["BeforePost"];
            var postChain = s_Reads["PostChainInput"];
            if (before.bytes == null || fallback.bytes == null || output.bytes == null || post.bytes == null || postChain.bytes == null)
            {
                detail = "one or more execution readbacks failed";
                return false;
            }
            if (before.texture != output.texture || post.texture != postChain.texture ||
                new HashSet<int> { fallback.texture, output.texture, post.texture }.Count != 3)
            {
                detail = $"unexpected texture identities before={before.texture} fallback={fallback.texture} output={output.texture} post={post.texture} chain={postChain.texture}";
                return false;
            }
            if (!output.bytes.SequenceEqual(post.bytes)) { detail = "NativeOutput differs from BeforePost"; return false; }
            if (!post.bytes.SequenceEqual(postChain.bytes)) { detail = "BeforePost differs from PostChainInput"; return false; }
            if (output.bytes.SequenceEqual(fallback.bytes)) { detail = "NativeOutput is identical to Fallback"; return false; }
            bool varying = false;
            int pixelCount = output.size.x * output.size.y;
            int stride = pixelCount > 0 ? output.bytes.Length / pixelCount : 0;
            if (stride < 4) { detail = "NativeOutput has an invalid pixel stride"; return false; }
            for (int i = stride; i + stride <= output.bytes.Length && !varying; i += stride)
                for (int c = 0; c < stride; ++c)
                    if (output.bytes[i + c] != output.bytes[c]) { varying = true; break; }
            if (!varying) { detail = "NativeOutput is uniform/empty"; return false; }
            using var sha = System.Security.Cryptography.SHA256.Create();
            detail = $"NativeOutput==BeforePost==PostChainInput, NativeOutput!=Fallback; size={output.size.x}x{output.size.y}; " +
                $"sha256={BitConverter.ToString(sha.ComputeHash(output.bytes)).Replace("-", "").ToLowerInvariant()}";
            return true;
        }

        static bool TryRenderCleanupClassic(Camera camera, ref int frames, ref int lastAdmittedFrame)
        {
            if (!camera) return false;
            int unityFrame = Time.frameCount;
            if (unityFrame <= lastAdmittedFrame) return false;
            var backend = s_Backend;
            if (backend == null) return false;
            int next = frames + 1;
            try
            {
                backend.AdmitExecutionRender((uint)next, (uint)unityFrame, 0);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            frames = next;
            lastAdmittedFrame = unityFrame;
            RenderRaw(camera);
            return true;
        }

        static (ulong generation, int startId, IntPtr hwnd, string logs) TakeWarmSession()
            => (0, -1, IntPtr.Zero, null);

        static void CloseWarmSession()
        {
            if (!HasWarmSession) return;
            SessionState.EraseString(WarmSessionKey);
            ResetReport();
            s_StopReason = "closing idle SDK session";
            StartRun(Close());

            IEnumerator Close()
            {
                var warm = TakeWarmSession();
                try
                {
                    var deadline = EditorApplication.timeSinceStartup + StopDeadlineSeconds;
                    using var stop = ShutdownSdk(warm.generation, warm.startId);
                    while (stop.MoveNext())
                    {
                        Require(EditorApplication.timeSinceStartup < deadline, "Warm RR SDK retirement timed out.");
                        EditorApplication.QueuePlayerLoopUpdate();
                        yield return null;
                    }
                    RestoreHost();
                }
                finally { }
            }
        }

        static IEnumerator<object> ShutdownSdk(ulong generation, int sdkStartId)
        {
            if (sdkStartId < 0) yield break;
            State = "StoppingSdk";
            int status;
            ulong startTarget;
            while ((status = glx_rr_editor_host_sdk_result_v2(generation, sdkStartId, out startTarget, out _)) == PendingStatus)
                yield return null;
            int startStatus = status;
            int stopEventId, stopTicket;
            IntPtr stopCallback;
            while ((status = glx_rr_editor_host_stage_sdk_stop_v2(generation, sdkStartId, out stopEventId, out stopTicket, out stopCallback)) == PendingStatus)
                yield return null;
            if (startStatus == 0 || status != UnavailableStatus)
            {
                CheckNative(status, "stage SDK stop");
                Issue(stopCallback, stopEventId, (ulong)stopTicket);
                ulong target, completed;
                while ((status = glx_rr_editor_host_sdk_result_v2(generation, stopTicket, out target, out completed)) == PendingStatus)
                    yield return null;
                SdkStopStatus = status;
                Require(target > startTarget && completed >= target && completed != ulong.MaxValue, "Invalid SDK stop fence receipt.");
                SdkStopTarget = SdkStopFenceTarget = target;
                SdkStopCompleted = SdkStopFenceCompleted = completed;
                if (status == 0)
                {
                    while ((status = glx_rr_editor_host_sdk_unload_result_v2(generation, stopTicket)) == PendingStatus)
                        yield return null;
                    SdkUnloadStatus = status;
                    SdkRetiredWithResidentNgx = status == UnavailableStatus &&
                        glx_rr_editor_host_rr_restart_with_resident_ngx_v2(generation, stopTicket) == 1;
                    if (SdkRetiredWithResidentNgx)
                        Debug.Log("[Glx.DLSSRR] SDK stopped with only the verified RR-only NGX module still loaded; shared Streamline modules are no longer resident.");
                    else if (status != 0)
                        CleanupError = $"SDK unload verification returned {status}: {LastNativeErrorText()}";
                }
                else CleanupError = $"SDK stop returned {status}: {LastNativeErrorText()}";
            }
        }

        sealed class EditorRecoveryContext
        {
            public double Deadline, NextIssueTime;
            public bool LeaseDone, SdkDone, PresentStopped, HostResetDone, SdkStopStaged;
            public bool CancelledPreparationAttempted, CancelledReleaseFallback, ResidentNgx;
            public int ReleaseTicket, SdkStopEventId = -1, SdkStopTicket;
        }

        static void StartEditorRecovery()
        {
            s_Recovery = new EditorRecoveryContext { Deadline = EditorApplication.timeSinceStartup + RecoveryDeadlineSeconds };
            EditorApplication.update += TickEditorRecovery;
            EditorApplication.QueuePlayerLoopUpdate();
        }

        static void TickEditorRecovery()
        {
            var ctx = s_Recovery;
            if (ctx == null)
            {
                EditorApplication.update -= TickEditorRecovery;
                return;
            }
            bool finished = false;
            try
            {
                finished = StepEditorRecovery(ctx);
                if (!finished)
                {
                    if (EditorApplication.timeSinceStartup < ctx.Deadline)
                    {
                        EditorApplication.QueuePlayerLoopUpdate();
                        return;
                    }
                    throw new TimeoutException("cross-domain retirement recovery timed out.");
                }
            }
            catch (Exception error)
            {
                FailEditorRecovery(ctx, error.Message);
                return;
            }

            s_Recovery = null;
            EditorApplication.update -= TickEditorRecovery;
            RrHostRetirementFence.CompleteEditorRecovery(true, ctx.SdkStopStaged ? (bool?)ctx.ResidentNgx : null);
            UnlockReload();
            s_LastPipelineAllowsRR = false;
            Debug.Log("[Glx.DLSSRR] Completed the interrupted RR Streamline session retirement after domain reload; Editor session is safe to reuse.");
        }

        static void FailEditorRecovery(EditorRecoveryContext ctx, string reason)
        {
            if (s_Recovery != null)
            {
                s_Recovery = null;
                EditorApplication.update -= TickEditorRecovery;
            }
            UnlockReload();
            RrHostRetirementFence.CompleteEditorRecovery(false);
            SessionState.SetBool(RrRetirementUnverifiedKey, true);
            if (!ctx.HostResetDone)
                SessionState.SetBool(NativeSessionQuarantinedKey, true);
            CleanupError = string.IsNullOrEmpty(CleanupError) ? reason : CleanupError + " " + reason;
            Error = CleanupError;
            State = "Failed";
            Debug.LogWarning($"[Glx.DLSSRR] Editor RR cross-domain retirement recovery failed: {reason} Restart the Editor before switching features.");
        }

        static NativeRREditorHost.RetirementSnapshot ReadRecoverySnapshot()
        {
            var snapshot = new NativeRREditorHost.RetirementSnapshot
            {
                structSize = (ulong)Marshal.SizeOf(typeof(NativeRREditorHost.RetirementSnapshot))
            };
            var result = NativeRREditorHost.glx_rr_editor_host_retirement_snapshot_v1(ref snapshot);
            if (result != RRResult.Ok)
                throw new InvalidOperationException($"retirement snapshot query returned {result}");
            return snapshot;
        }

        static void IssueData(IntPtr callback, int eventId, IntPtr data)
        {
            Require(callback != IntPtr.Zero, "Invalid recovery render event callback.");
            using var commands = new CommandBuffer { name = "GLX Editor RR cross-domain retirement" };
            commands.IssuePluginEventAndData(callback, eventId, data);
            Graphics.ExecuteCommandBuffer(commands);
        }

        static void IssueRecoveryHint(in NativeRREditorHost.RetirementSnapshot snap, ref double nextIssueTime)
        {
            if (snap.issueKind == 0 || snap.issueCallback == IntPtr.Zero)
                return;
            double now = EditorApplication.timeSinceStartup;
            if (now < nextIssueTime)
                return;
            nextIssueTime = now + 0.1;
            using (var commands = new CommandBuffer { name = "GLX Editor RR recovery fence progress" })
            {
                commands.IssuePluginEventAndData(snap.issueCallback, snap.issueEventId, snap.issuePayload);
                Graphics.ExecuteCommandBuffer(commands);
            }
            // The boundary must be recorded on a different command list than the batch that set a.list.
            if (snap.issueKind == 6 && snap.issueSecondaryEventId > 0 && (snap.allocFlags & 1) != 0)
            {
                using var boundary = new CommandBuffer { name = "GLX Editor RR recovery post boundary" };
                boundary.IssuePluginEventAndData(snap.issueCallback, snap.issueSecondaryEventId, snap.issuePayload);
                Graphics.ExecuteCommandBuffer(boundary);
            }
        }

        static void DestroyLeaseRenderTextures()
        {
            string persisted = SessionState.GetString(NativeLeaseTexturesKey, "");
            if (!string.IsNullOrEmpty(persisted))
            {
                foreach (var part in persisted.Split(','))
                {
                    if (!int.TryParse(part, out int instanceId) || instanceId == 0) continue;
                    if (EditorUtility.InstanceIDToObject(instanceId) is RenderTexture texture &&
                        texture.hideFlags == HideFlags.HideAndDontSave && texture.name != null &&
                        texture.name.StartsWith("RR ", StringComparison.Ordinal))
                        UnityEngine.Object.DestroyImmediate(texture);
                }
            }
            SessionState.EraseString(NativeLeaseTexturesKey);
        }

        static bool StepEditorRecovery(EditorRecoveryContext ctx)
        {
            var snap = ReadRecoverySnapshot();
            IssueRecoveryHint(snap, ref ctx.NextIssueTime);

            if (!ctx.LeaseDone)
            {
                if ((snap.allocFlags & 16) != 0)
                    throw new InvalidOperationException("native allocation entered an unsafe state and cannot be retired automatically.");
                if (snap.regTicket == 0)
                {
                    if (snap.allocHandle != 0 || (snap.allocFlags & 1) != 0)
                        throw new InvalidOperationException("registration ticket is gone while native allocation state is still active.");
                    DestroyLeaseRenderTextures();
                    ctx.LeaseDone = true;
                    return false;
                }

                var key = new NativeRRGenerationKey
                {
                    deviceGeneration = snap.keyDeviceGeneration,
                    resourceGeneration = snap.keyResourceGeneration,
                    viewportId = snap.keyViewportId
                };
                bool cancelled = (snap.allocFlags & 2) != 0;
                bool started = (snap.allocFlags & 1) != 0;

                if (snap.allocHandle == 0)
                {
                    var discard = NativeRREditorHost.glx_rr_editor_host_discard_unpublished_registration(key, snap.regTicket);
                    if (discard == RRResult.Pending) return false;
                    if (discard != RRResult.Ok)
                        throw new InvalidOperationException($"discard unused RR registration returned {discard}");
                    DestroyLeaseRenderTextures();
                    ctx.LeaseDone = true;
                    RegistrationDiscarded = true;
                    return false;
                }

                if (!started && !cancelled && !ctx.CancelledPreparationAttempted)
                {
                    ctx.CancelledPreparationAttempted = true;
                    RRResult cancel = snap.regStorage == 5
                        ? NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_execution(key, snap.regTicket, snap.allocHandle,
                            snap.allocCreate, snap.allocAllocate, snap.allocEvaluate)
                        : snap.regStorage == 2
                            ? NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_allocation(key, snap.regTicket, snap.allocHandle,
                                new NativeRRAllocationTickets { create = snap.allocCreate, allocate = snap.allocAllocate })
                            : RRResult.Unavailable;
                    if (cancel == RRResult.Pending) { ctx.CancelledPreparationAttempted = false; return false; }
                    if (cancel == RRResult.Ok) return false;
                }

                if (cancelled && snap.allocBoundary == 0)
                    return false;

                if (cancelled && !ctx.CancelledReleaseFallback)
                {
                    var discard = NativeRREditorHost.glx_rr_editor_host_discard_unpublished_registration(key, snap.regTicket);
                    if (discard == RRResult.Ok)
                    {
                        DestroyLeaseRenderTextures();
                        ctx.LeaseDone = true;
                        RegistrationDiscarded = true;
                        return false;
                    }
                    if (discard == RRResult.Pending) return false;
                    if (discard != RRResult.InvalidArg)
                        throw new InvalidOperationException($"discard cancelled RR registration returned {discard}");
                    ctx.CancelledReleaseFallback = true;
                }

                if (snap.allocRelease == 0 && ctx.ReleaseTicket == 0)
                {
                    var prepare = NativeRREditorHost.glx_rr_editor_host_prepare_allocation_release(key, snap.regTicket,
                        snap.allocHandle, out int releaseTicket, out int releaseEvent, out IntPtr releaseCallback);
                    if (prepare == RRResult.Pending) return false;
                    if (prepare != RRResult.Ok)
                        throw new InvalidOperationException($"prepare RR allocation release returned {prepare}");
                    ctx.ReleaseTicket = releaseTicket;
                    IssueData(releaseCallback, releaseEvent, new IntPtr(releaseTicket));
                    return false;
                }

                int ticket = ctx.ReleaseTicket != 0 ? ctx.ReleaseTicket : snap.allocRelease;
                ctx.ReleaseTicket = ticket;
                var receiptStatus = NativeRREditorHost.glx_rr_editor_host_allocation_release_receipt(key, snap.regTicket,
                    snap.allocHandle, ticket, out var receipt);
                if (receiptStatus == RRResult.Pending) return false;
                if (receiptStatus != RRResult.Ok)
                    throw new InvalidOperationException($"RR release fence receipt returned {receiptStatus}");
                Require(receipt.releaseTarget != 0 && receipt.completed >= receipt.releaseTarget && receipt.completed != ulong.MaxValue,
                    "Invalid release fence receipt during cross-domain recovery.");

                DestroyLeaseRenderTextures();
                var ack = NativeRREditorHost.glx_rr_editor_host_ack_allocation_retired(key, snap.regTicket, snap.allocHandle, ticket);
                if (ack == RRResult.Pending) return false;
                if (ack != RRResult.Ok)
                    throw new InvalidOperationException($"ack RR allocation retirement returned {ack}");

                ReleaseSubmitted = true;
                ReleaseTicket = ticket;
                ReleaseLastWork = receipt.lastWorkTarget;
                ReleaseTarget = receipt.releaseTarget;
                ReleaseCompletedFence = receipt.completed;
                ctx.LeaseDone = true;
                return false;
            }

            if (!ctx.SdkDone)
            {
                if (snap.sdkEndId < 0)
                {
                    bool moduleLive = snap.sessionModule != 0 || snap.sessionInitialized != 0;
                    if (!moduleLive)
                    {
                        ctx.SdkDone = true;
                        return false;
                    }
                    if (snap.sdkStartId >= 0 && snap.sdkStartResult == PendingStatus)
                        return false;
                    if (snap.sdkStartFenceTarget != 0 && snap.completedFence < snap.sdkStartFenceTarget)
                        return false;

                    int stage = glx_rr_editor_host_stage_sdk_stop_v2(snap.sdkGeneration, snap.sdkStartTicket,
                        out int stopEventId, out int stopTicket, out IntPtr stopCallback);
                    if (stage == PendingStatus || stage == UnavailableStatus) return false;
                    CheckNative(stage, "stage SDK stop during recovery");
                    ctx.SdkStopStaged = true;
                    ctx.SdkStopEventId = stopEventId;
                    ctx.SdkStopTicket = stopTicket;
                    IssueData(stopCallback, stopEventId, new IntPtr(stopTicket));
                    return false;
                }

                int endTicket = snap.sdkEndTicket > 0 ? snap.sdkEndTicket : ctx.SdkStopTicket;
                int stopStatus = glx_rr_editor_host_sdk_result_v2(snap.sdkGeneration, endTicket, out ulong stopTarget, out ulong stopCompleted);
                if (stopStatus == PendingStatus) return false;
                SdkStopStatus = stopStatus;
                Require(stopStatus == 0 && stopTarget > snap.sdkStartFenceTarget && stopCompleted >= stopTarget &&
                    stopCompleted != ulong.MaxValue, "Invalid SDK stop fence receipt during cross-domain recovery.");
                SdkStopTarget = SdkStopFenceTarget = stopTarget;
                SdkStopCompleted = SdkStopFenceCompleted = stopCompleted;

                int unloadStatus = glx_rr_editor_host_sdk_unload_result_v2(snap.sdkGeneration, endTicket);
                if (unloadStatus == PendingStatus) return false;
                SdkUnloadStatus = unloadStatus;
                SdkRetiredWithResidentNgx = unloadStatus == UnavailableStatus &&
                    glx_rr_editor_host_rr_restart_with_resident_ngx_v2(snap.sdkGeneration, endTicket) == 1;
                ctx.ResidentNgx = SdkRetiredWithResidentNgx;
                if (!ctx.SdkStopStaged && snap.sdkEndId >= 0) ctx.SdkStopStaged = true;
                if (SdkRetiredWithResidentNgx)
                    Debug.Log("[Glx.DLSSRR] SDK stopped with only the verified RR-only NGX module still loaded; shared Streamline modules are no longer resident.");
                Require(unloadStatus == 0 || SdkRetiredWithResidentNgx, $"SDK unload verification failed during recovery: {unloadStatus}");
                ctx.SdkDone = true;
                return false;
            }

            if (!ctx.PresentStopped)
            {
                PresentRestoreStatus = glx_rr_editor_host_present_stop();
                if (PresentRestoreStatus == PendingStatus) return false;
                CheckNative(PresentRestoreStatus, "restore native Present entrypoints during recovery");
                ctx.PresentStopped = true;
                return false;
            }

            if (!ctx.HostResetDone)
            {
                HostResetStatus = glx_rr_editor_host_reset();
                if (HostResetStatus == PendingStatus) return false;
                CheckNative(HostResetStatus, "reset retired Editor RR state during recovery");
                ctx.HostResetDone = true;
            }

            var finalSnap = ReadRecoverySnapshot();
            Require(finalSnap.regTicket == 0 && finalSnap.allocHandle == 0 && finalSnap.sessionModule == 0 &&
                finalSnap.sessionInitialized == 0, "native RR state is not clean after host reset.");
            return true;
        }

        static void RestoreHost()
        {
            PresentRestoreStatus = glx_rr_editor_host_present_stop();
            CheckNative(PresentRestoreStatus, "restore native Present entrypoints");
            HostResetStatus = glx_rr_editor_host_reset();
            CheckNative(HostResetStatus, "reset retired Editor RR state");
        }

        static IEnumerator Run(HDRenderPipelineAsset pipeline, DLSSRRRuntimeService service, string plugins)
        {
            var warm = TakeWarmSession();
            ulong generation = warm.generation;
            int sdkStartId = warm.startId;
            bool observationIssued = false;
            int frames = 0;
            int lastAdmittedFrame = -1;
            Camera camera = null;
            HDAdditionalCameraData hd = null;
            RenderPipeline renderedPipeline = null;
            IntPtr hwnd = warm.hwnd;
            int cameraId = 0;
            bool cameraSettingsTracked = false;
            Rect cameraRect = default;
            bool expectedCustomRenderingSettings = false;
            FrameSettings expectedCameraSettings = default;
            FrameSettingsOverrideMask expectedCameraMask = default;
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            Action restoreCamera = null;
            var initialSettings = pipeline.currentPlatformRenderPipelineSettings;
            int qualityLevel = QualitySettings.GetQualityLevel();
            var qualityAsset = QualitySettings.renderPipeline;
            var displayMode = DlssRREditorHostSettings.Display;
            bool gameView = displayMode == DlssRRHostDisplayMode.GameView;
            GameViewOutput = gameView;
            double startupDeadline = EditorApplication.timeSinceStartup + StartupDeadlineSeconds;

            string StopReason()
            {
                if (s_StopReason != null) return s_StopReason;
                if (!Application.isPlaying) return "Play Mode ended";
                if (service.RequestedMode != DlssRRRequestedMode.RayReconstruction)
                    return "RR is no longer requested";
                if (!ReferenceEquals(DlssRRServiceRegistry.Service, service)) return "RR runtime service changed";
                if (UnityEngine.FrameDebugger.enabled) return "Frame Debugger was enabled";
                if (ActivePipeline() != pipeline || QualitySettings.GetQualityLevel() != qualityLevel ||
                    QualitySettings.renderPipeline != qualityAsset ||
                    (renderedPipeline != null && !ReferenceEquals(renderedPipeline, RenderPipelineManager.currentPipeline)))
                    return "render pipeline or Quality changed";
                var settings = pipeline.currentPlatformRenderPipelineSettings;
                if (!settings.allowDLSSRayReconstruction || !settings.allowDLSSRRPresent || !settings.supportRayTracing || !settings.supportSSR || !settings.supportSSGI ||
                    settings.colorBufferFormat != initialSettings.colorBufferFormat ||
                    settings.postProcessSettings.bufferFormat != initialSettings.postProcessSettings.bufferFormat ||
                    settings.dlssRRPreset != initialSettings.dlssRRPreset)
                {
                    if (settings.allowDLSSRayReconstruction && settings.allowDLSSRRPresent) s_StartAfterStop = true;
                    return "HDRP RR settings changed";
                }
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene() != activeScene) return "active scene changed";
                var expectedTarget = gameView ? null : s_Target;
                if (camera && (!hd || !hd.isActiveAndEnabled ||
                    !camera.gameObject.activeInHierarchy || !camera.CompareTag("MainCamera") || camera.targetTexture != expectedTarget ||
                    camera.enabled != gameView || Camera.main != (gameView ? camera : null) || camera.rect != cameraRect ||
                    (!gameView && (!hd.hasPersistentHistory || !s_Target || !s_Target.IsCreated()))))
                    return "RR camera or target changed";
                if (cameraSettingsTracked && (hd.customRenderingSettings != expectedCustomRenderingSettings ||
                    !hd.renderingPathCustomFrameSettings.Equals(expectedCameraSettings) ||
                    !hd.renderingPathCustomFrameSettingsOverrideMask.mask.Equals(expectedCameraMask.mask)))
                    return "HDRP camera frame settings changed";
                // hwnd is resolved in ObservingDevice after the observation fence yields; zero only means "not yet probed".
                if (renderedPipeline != null && hwnd != IntPtr.Zero && !IsWindow(hwnd))
                    return "Unity Editor main window unavailable";
                if (cameraSettingsTracked)
                {
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    if (snapshot.Availability == DlssRRAvailability.Faulted)
                        return "RR camera faulted: " + snapshot.FailureReason;
                }
                return null;
            }

            IEnumerator<object> Execute()
            {
                var outputWidth = DlssRREditorHostSettings.OutputWidth;
                var outputHeight = DlssRREditorHostSettings.OutputHeight;
                if (!gameView)
                {
                    Require(outputWidth >= DlssRREditorHostSettings.MinOutput && outputWidth <= DlssRREditorHostSettings.MaxOutput &&
                        outputHeight >= DlssRREditorHostSettings.MinOutput && outputHeight <= DlssRREditorHostSettings.MaxOutput &&
                        (outputWidth & 1) == 0 && (outputHeight & 1) == 0,
                        $"RR output size must use even dimensions in {DlssRREditorHostSettings.MinOutput}..{DlssRREditorHostSettings.MaxOutput}: {outputWidth}x{outputHeight}.");
                }
                var settings = initialSettings;
                if (settings.colorBufferFormat == RenderPipelineSettings.ColorBufferFormat.R11G11B10)
                    Debug.LogWarning("[Glx.DLSSRR] HDRP color buffer is R11G11B10; reduced HDR precision and missing alpha may affect DLSS-RR quality. Continuing.");
                else
                    Require(settings.colorBufferFormat == RenderPipelineSettings.ColorBufferFormat.R16G16B16A16,
                        "RR requires an FP16 or R11G11B10 HDRP color buffer on the active pipeline asset.");
                if (settings.postProcessSettings.bufferFormat == PostProcessBufferFormat.R11G11B10)
                    Debug.LogWarning("[Glx.DLSSRR] HDRP post-processing buffer is R11G11B10; the RR source is quantized to 11/10-bit HDR and may lose alpha and precision, which may affect DLSS-RR quality. Continuing.");
                else
                    Require(settings.postProcessSettings.bufferFormat == PostProcessBufferFormat.R16G16B16A16 ||
                        settings.postProcessSettings.bufferFormat == PostProcessBufferFormat.R32G32B32A32,
                        "RR requires an R16G16B16A16, R11G11B10 or R32G32B32A32 HDRP post-processing buffer on the active pipeline asset.");
                Require(settings.supportRayTracing && settings.supportSSR && settings.supportSSGI,
                    "RR requires Ray Tracing, SSR and SSGI to be supported by the active pipeline asset.");
                Require(!UnityEngine.FrameDebugger.enabled,
                    "Frame Debugger is enabled; close it and re-enter Play Mode before running RR.");

                State = "PreparingScene";
                camera = Camera.main;
                Require(camera && Camera.allCameras.Count(candidate => candidate.CompareTag("MainCamera")) == 1,
                    "The RR Editor host requires exactly one enabled MainCamera.");
                hd = camera.GetComponent<HDAdditionalCameraData>();
                Require(hd != null, "The primary camera requires HDAdditionalCameraData.");
                cameraRect = camera.rect;

                if (gameView)
                {
                    var originalTarget = camera.targetTexture;
                    if (originalTarget != null)
                    {
                        camera.targetTexture = null;
                        restoreCamera = () =>
                        {
                            if (camera) camera.targetTexture = originalTarget;
                        };
                    }
                    TargetWidth = TargetHeight = 0;
                }
                else
                {
                    var originalEnabled = camera.enabled;
                    var originalTarget = camera.targetTexture;
                    var persistent = hd.hasPersistentHistory;
                    var otherCameras = UnityEngine.Object.FindObjectsOfType<Camera>()
                        .Where(other => other != camera && other.enabled).ToArray();
                    restoreCamera = () =>
                    {
                        if (camera)
                        {
                            camera.enabled = originalEnabled;
                            camera.targetTexture = originalTarget;
                        }
                        if (hd) hd.hasPersistentHistory = persistent;
                        foreach (var other in otherCameras)
                            if (other) other.enabled = true;
                    };
                    foreach (var other in otherCameras) other.enabled = false;
                    // The camera is disabled between manual renders, but its HDRP history must survive.
                    hd.hasPersistentHistory = true;
                    camera.enabled = false;
                    s_Target = new RenderTexture(outputWidth, outputHeight, 0, GraphicsFormat.R8G8B8A8_SRGB);
                    Require(s_Target.Create(), "Could not create the RR preview target.");
                    TargetWidth = s_Target.width;
                    TargetHeight = s_Target.height;
                    camera.targetTexture = s_Target;
                }

                if (sdkStartId >= 0 && !gameView)
                {
                    using var stop = ShutdownSdk(generation, sdkStartId);
                    while (stop.MoveNext()) yield return null;
                    RestoreHost();
                    generation = 0;
                    hwnd = IntPtr.Zero;
                    sdkStartId = -1;
                    PresentRestoreStatus = HostResetStatus = -1;
                }
                if (sdkStartId < 0)
                {
                    s_HostLogDirectory = Path.Combine(Application.temporaryCachePath, "GlxDLSSRR",
                        $"EditorHost-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}");
                    Directory.CreateDirectory(s_HostLogDirectory);
                }
                else s_HostLogDirectory = warm.logs;
                if (gameView)
                {
                    void MeasureOutput(ScriptableRenderContext _, Camera rendered)
                    {
                        if (rendered != camera) return;
                        TargetWidth = rendered.pixelWidth;
                        TargetHeight = rendered.pixelHeight;
                    }
                    RenderPipelineManager.beginCameraRendering += MeasureOutput;
                    try { while (TargetWidth <= 0 || TargetHeight <= 0) yield return null; }
                    finally { RenderPipelineManager.beginCameraRendering -= MeasureOutput; }
                    Require(TargetWidth >= DlssRREditorHostSettings.MinOutput && TargetHeight >= DlssRREditorHostSettings.MinOutput,
                        $"Game View output resolution {TargetWidth}x{TargetHeight} is too small for RR; resize the Game View.");
                    Require((TargetWidth & 1) == 0 && (TargetHeight & 1) == 0,
                        $"Game View output resolution {TargetWidth}x{TargetHeight} must use even dimensions; resize the Game View or use Offscreen Preview.");
                }
                else
                    for (int i = 0; i < 8; ++i) { RenderRaw(camera); yield return null; }

                void SyncGameViewSize()
                {
                    if (!gameView || !camera) return;
                    var width = camera.pixelWidth;
                    var height = camera.pixelHeight;
                    if (width <= 0 || height <= 0 || (width == TargetWidth && height == TargetHeight)) return;
                    TargetWidth = width;
                    TargetHeight = height;
                    Debug.Log($"[Glx.DLSSRR] Game View output changed during startup to {width}x{height}.");
                }
                renderedPipeline = RenderPipelineManager.currentPipeline;
                Require(renderedPipeline is HDRenderPipeline, "The scene did not render through HDRP.");

                if (sdkStartId < 0)
                {
                    State = "ObservingDevice";
                    var observation = glx_rr_editor_host_observation_event(out var observationId, out generation);
                    Require(observation != IntPtr.Zero && generation != 0 && observationId >= 0, "Native Editor device observation is unavailable.");
                    observationIssued = true;
                    Issue(observation, observationId, generation);
                    int status;
                    ulong observed;
                    while ((status = glx_rr_get_host_device_generation(out observed)) == PendingStatus || status == 2)
                    {
                        if (gameView) SyncGameViewSize();
                        else RenderRaw(camera);
                        yield return null;
                    }
                    CheckNative(status, "device observation fence");
                    Require(observed == generation, "Unity changed its D3D12 device generation.");
                    DeviceGeneration = generation;

                    for (int attempt = 1; ; ++attempt)
                    {
                        IntPtr observedWindow;
                        while ((observedWindow = FindUnityMainWindow()) == IntPtr.Zero)
                        {
                            if (!gameView) RenderRaw(camera);
                            yield return null;
                        }
                        SyncGameViewSize();
                        var logName = attempt == 1 ? "Dxgi.csv" : $"Dxgi-{attempt}.csv";
                        CheckNative(glx_rr_editor_host_present_observe(generation, observedWindow,
                            Path.Combine(s_HostLogDirectory, logName)), "arm Present observation");
                        while ((status = glx_rr_editor_host_present_candidate(generation)) == PendingStatus)
                        {
                            if (gameView) SyncGameViewSize();
                            else RenderRaw(camera);
                            yield return null;
                        }
                        if (status == UnavailableStatus && attempt < 3)
                        {
                            yield return null;
                            continue;
                        }
                        CheckNative(status, "Present candidate");
                        hwnd = observedWindow;
                        break;
                    }

                    State = "StartingSdk";
                    var config = new InitDesc { size = (uint)Marshal.SizeOf<InitDesc>(), logLevel = 2 };
                    int startEventId;
                    IntPtr startCallback;
                    try
                    {
                        config.plugins = Marshal.StringToCoTaskMemUTF8(plugins);
                        config.logs = Marshal.StringToCoTaskMemUTF8(s_HostLogDirectory);
                        config.app = Marshal.StringToCoTaskMemUTF8("0");
                        config.engine = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
                        CheckNative(glx_rr_editor_host_stage_sdk_start_v2(generation, config, out startEventId, out sdkStartId, out startCallback), "stage SDK start");
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(config.plugins);
                        Marshal.FreeCoTaskMem(config.logs);
                        Marshal.FreeCoTaskMem(config.app);
                        Marshal.FreeCoTaskMem(config.engine);
                    }
                    s_SrFenceSdkIssued = true;
                    Issue(startCallback, startEventId, (ulong)sdkStartId);
                    ulong startTarget, startCompleted;
                    while ((status = glx_rr_editor_host_sdk_result_v2(generation, sdkStartId, out startTarget, out startCompleted)) == PendingStatus)
                    {
                        if (gameView) SyncGameViewSize();
                        else RenderRaw(camera);
                        yield return null;
                    }
                    CheckNative(status, "SDK start fence");
                    Require(startTarget != 0 && startCompleted >= startTarget && startCompleted != ulong.MaxValue, "Invalid SDK start fence receipt.");
                    SdkStartTarget = startTarget;
                    SdkStartCompleted = startCompleted;
                    if (!gameView)
                    {
                        for (int i = 0; i < 8; ++i) { RenderRaw(camera); yield return null; }
                        for (int i = 0; i < 12; ++i) { RenderRaw(camera); yield return null; }
                    }
                    else SyncGameViewSize();
                    CheckNative(glx_rr_editor_host_present_candidate(generation), "Present candidate after resize");
                    Require(FindUnityMainWindow() == hwnd, "Unity Editor main window changed.");
                }
                else
                {
                    Require(FindUnityMainWindow() == hwnd, "The warm RR Present window changed.");
                    CheckNative(glx_rr_editor_host_present_candidate(generation), "warm Present candidate");
                    CheckNative(glx_rr_editor_host_sdk_result_v2(generation, sdkStartId, out var target, out var completed), "warm SDK fence");
                    Require(target != 0 && completed >= target && completed != ulong.MaxValue, "Invalid warm SDK fence receipt.");
                    DeviceGeneration = generation;
                    SdkStartTarget = target;
                    SdkStartCompleted = completed;
                    Debug.Log($"[Glx.DLSSRR] Reusing SDK session for device generation {generation}.");
                }

            }

            bool resizeRequested = false;
            IEnumerator<object> ExecuteSegment()
            {
                State = "InstallingBackend";
                var backend = DlssRREditorRegistrationBackend.BeginExecution(generation,
                    DlssRREditorRegistrationBackend.ExecutionStage.User);
                s_Backend = backend;
                if (!service.TryInstallBackend(backend, out var installReason))
                    throw new InvalidOperationException("Could not install the live Editor RR backend: " + installReason);
                backend.ExecutionReadback = OnExecutionReadback;

                if (!gameView)
                {
                    var guideType = typeof(HDRenderPipeline).Assembly.GetType(
                        "UnityEngine.Rendering.HighDefinition.RRGuideCapture", true);
                    s_FreshInputField = guideType.GetField("ReplayFreshInputVerified", BindingFlags.Static | BindingFlags.NonPublic);
                    Require(s_FreshInputField != null && s_FreshInputField.GetValue(null) == null,
                        "The RR fresh-input hook is unavailable or already owned.");
                    s_FreshInputField.SetValue(null, (Func<bool>)(() => true));
                }

                Require(service.QuerySupport(out var supportCode, out var supportReason),
                    $"RR SDK support query failed: {supportCode} {supportReason}");
                Require(service.RequestedMode == DlssRRRequestedMode.RayReconstruction,
                    "RR is no longer requested before registration.");
                // Resolution validation is per-frame routing (UR-HOST-01): never fail or stop the SDK session here.
                var outputSize = new Vector2Int(TargetWidth, TargetHeight);
                if (service.TryGetInputSizeRange((uint)outputSize.x, (uint)outputSize.y, service.RequestedQuality,
                        out var optimalW, out var optimalH, out var minW, out var minH, out var maxW, out var maxH,
                        out var rangeCode, out var rangeReason))
                {
                    OptimalInputWidth = (int)optimalW;
                    OptimalInputHeight = (int)optimalH;
                    InputMinWidth = (int)minW;
                    InputMinHeight = (int)minH;
                    InputMaxWidth = (int)maxW;
                    InputMaxHeight = (int)maxH;
                }
                else
                {
                    Debug.Log($"[Glx.DLSSRR] Editor RR size range unavailable for {outputSize.x}x{outputSize.y}: {rangeCode} {rangeReason}");
                }
                if (service.TryGetOptimalSettings((uint)outputSize.x, (uint)outputSize.y, service.RequestedQuality,
                        out var inputW, out var inputH, out var sizeCode, out var sizeReason))
                {
                    ActualInputWidth = (int)inputW;
                    ActualInputHeight = (int)inputH;
                    Debug.Log($"[Glx.DLSSRR] Editor RR config: display={displayMode} output={outputSize.x}x{outputSize.y} input={inputW}x{inputH} " +
                        $"({outputSize.x / (float)inputW:F2}x linear) optimal={optimalW}x{optimalH} " +
                        $"allowed={minW}x{minH}..{maxW}x{maxH} quality={service.RequestedQuality} preset={service.RequestedPreset}");
                    if (!DLSSRRRuntimeService.IsSoftwareDrsPinnable((uint)outputSize.x, (uint)outputSize.y, inputW, inputH))
                        Debug.Log($"[Glx.DLSSRR] Editor RR input {inputW}x{inputH} is not currently pinnable for output {outputSize.x}x{outputSize.y}; frames fall back to Classic until the configuration is valid.");
                }
                else
                {
                    Debug.Log($"[Glx.DLSSRR] Editor RR input size currently rejected for {outputSize.x}x{outputSize.y}: {sizeCode} {sizeReason}; frames fall back to Classic until the configuration is valid.");
                }

                cameraId = camera.GetInstanceID();
                expectedCustomRenderingSettings = hd.customRenderingSettings;
                expectedCameraSettings = hd.renderingPathCustomFrameSettings;
                expectedCameraMask = hd.renderingPathCustomFrameSettingsOverrideMask;
                cameraSettingsTracked = true;
                HDCamera.GetOrCreate(camera).Reset();
                service.RequestResetHistory(cameraId);

                State = "Registering";
                bool executionArmed = false;
                bool readbackFrame = false;
                if (gameView)
                {
                    backend.DeferPipelineRender = rendered => rendered == camera && State == "Running" &&
                        s_StopReason == null && backend.ExecutionAwaitingReceipt &&
                        rendered.pixelWidth == TargetWidth && rendered.pixelHeight == TargetHeight;
                    backend.AdmitPipelineFrame = rendered =>
                    {
                        if (rendered != camera || resizeRequested || s_StopReason != null || !EditorApplication.isPlayingOrWillChangePlaymode)
                            return false;
                        if (rendered.pixelWidth != TargetWidth || rendered.pixelHeight != TargetHeight)
                        {
                            resizeRequested = true;
                            backend.StopExecutionAdmission();
                            return false;
                        }
                        // Keep the RR layout while the fences are pending; switching layouts resets exposure history.
                        if (EditorApplication.isPaused || Time.frameCount <= lastAdmittedFrame ||
                            (!executionArmed && (State != "Registering" || backend.HasActiveRegistration)))
                            return true;
                        if (executionArmed)
                        {
                            executionArmed = false;
                            readbackFrame = !VisibleProofVerified;
                            backend.ExecutionReadback = readbackFrame ? OnExecutionReadback : null;
                            if (readbackFrame) BeginReadbacks(unchecked((uint)Time.frameCount));
                        }
                        lastAdmittedFrame = Time.frameCount;
                        backend.AdmitExecutionRender((uint)++frames, (uint)lastAdmittedFrame, unchecked((uint)cameraId));
                        return true;
                    };
                }
                ulong registrationGeneration = 0, registrationTarget = 0, registrationCompleted = 0;
                int registrationTicket = 0;
                bool registered = false;
                string cameraRejection = null;
                for (int wait = 0; wait < 240; ++wait)
                {
                    if (backend.TryFinishRegistration(out registrationGeneration, out registrationTicket,
                        out registrationTarget, out registrationCompleted))
                    {
                        registered = true;
                        break;
                    }
                    if (!gameView && !backend.HasActiveRegistration && !EditorApplication.isPaused && Time.frameCount > lastAdmittedFrame)
                    {
                        lastAdmittedFrame = Time.frameCount;
                        backend.AdmitExecutionRender((uint)++frames, (uint)lastAdmittedFrame, unchecked((uint)cameraId));
                        RenderRaw(camera);
                    }
                    var cameraState = service.GetCameraSnapshot(cameraId);
                    if (!string.IsNullOrEmpty(cameraState.FailureReason)) cameraRejection = cameraState.FailureReason;
                    yield return null;
                }
                Require(registered, "RR resource registration did not complete." +
                    (string.IsNullOrEmpty(cameraRejection) ? string.Empty : " Camera state: " + cameraRejection));
                RegistrationCompleted = true;
                ResourceGeneration = registrationGeneration;
                RegistrationTicket = registrationTicket;
                RegistrationTarget = registrationTarget;
                RegistrationCompletedFence = registrationCompleted;
                Require(registrationGeneration != 0 && registrationTicket != 0 && registrationTarget != 0 &&
                    registrationCompleted >= registrationTarget && registrationCompleted != ulong.MaxValue,
                    "Invalid RR registration fence receipt.");

                State = "Running";
                while (true)
                {
                    if (gameView)
                    {
                        executionArmed = true;
                        while (executionArmed) yield return null;
                    }
                    else
                    {
                        yield return null;
                        if (EditorApplication.isPaused || Time.frameCount <= lastAdmittedFrame) continue;
                        lastAdmittedFrame = Time.frameCount;
                        BeginReadbacks(unchecked((uint)lastAdmittedFrame));
                        backend.AdmitExecutionRender((uint)++frames, (uint)lastAdmittedFrame, unchecked((uint)cameraId));
                        RenderRaw(camera);
                    }
                    int unityFrame = lastAdmittedFrame;
                    int admission = frames;
                    byte[] ldr = null;
                    bool capturePreview = !gameView && FirstFrameRgba == null;
                    if (capturePreview)
                        AsyncGPUReadback.Request(s_Target, 0, read =>
                            ldr = read.hasError ? Array.Empty<byte>() : read.GetData<byte>().ToArray());

                    bool finished = false;
                    (uint ordinal, uint frame, uint viewport, ulong generation, uint handle, int create, int allocate,
                        int evaluate, ulong target, ulong boundary, ulong completed, DlssRRExecutionOutcome outcome,
                        int failure, int? sdkResult, bool handoffAccepted, int handoffEntries, ulong deviceGeneration,
                        bool reset, float preExposure, float exposureScale) receipt = default;
                    for (int wait = 0; wait < 240; ++wait)
                    {
                        if ((!gameView || readbackFrame) && backend.ExecutionAwaitingReadbacks && !ReadbacksComplete())
                        {
                            yield return null;
                            continue;
                        }
                        if (backend.TryFinishExecution(out receipt))
                        {
                            finished = true;
                            break;
                        }
                        yield return null;
                    }
                    Require(finished, "RR execution receipt did not complete. Camera state: " + service.GetCameraSnapshot(cameraId).FailureReason);
                    LastOrdinal = (int)receipt.ordinal;
                    LastUnityFrame = (int)receipt.frame;
                    LastViewport = receipt.viewport;
                    LastHandle = receipt.handle;
                    LastCreate = receipt.create;
                    LastAllocate = receipt.allocate;
                    LastEvaluate = receipt.evaluate;
                    LastTarget = receipt.target;
                    LastBoundary = receipt.boundary;
                    LastCompletedFence = receipt.completed;
                    LastOutcome = receipt.outcome;
                    LastSdkResult = receipt.sdkResult;
                    LastFailure = receipt.failure;
                    LastHandoffAccepted = receipt.handoffAccepted;
                    LastReset = receipt.reset;
                    LastPreExposure = receipt.preExposure;
                    LastExposureScale = receipt.exposureScale;
                    Require(receipt.ordinal == admission && receipt.frame == (uint)unityFrame &&
                        receipt.viewport == unchecked((uint)cameraId), "Native execution receipt does not match the admitted frame.");
                    bool succeeded = receipt.outcome == DlssRRExecutionOutcome.Success && receipt.sdkResult == 0 &&
                        receipt.handoffAccepted && receipt.handoffEntries == 1;
                    if (!succeeded)
                        service.ReportCameraState(cameraId, DlssRRActiveMode.Off, DlssRRAvailability.Faulted,
                            receipt.outcome == DlssRRExecutionOutcome.Success
                                ? DlssRRExecutionOutcome.SpatialFallback : receipt.outcome,
                            receipt.failure, string.Empty);
                    Require(succeeded,
                        $"RR execution failed: outcome={receipt.outcome} sdkResult={receipt.sdkResult} " +
                        $"failure={receipt.failure} handoffAccepted={receipt.handoffAccepted} entries={receipt.handoffEntries}");
                    if (!gameView || readbackFrame)
                    {
                        Require(ValidateVisibleProof(out var proofDetail), "RR visible output proof failed: " + proofDetail);
                        VisibleProofVerified = true;
                        VisibleProofDetail = proofDetail;
                    }
                    if (capturePreview)
                    {
                        for (int wait = 0; ldr == null && wait < 240; ++wait) yield return null;
                        Require(ldr != null && ldr.LongLength == (long)TargetWidth * TargetHeight * 4,
                            "Final camera target readback failed or has an unexpected size.");
                        FirstFrameRgba = ldr;
                        FirstFrameSize = new Vector2Int(TargetWidth, TargetHeight);
                    }
                    ++SuccessfulFrames;
                }

            }

            IEnumerator<object> DrainResources()
            {
                var backend = s_Backend;
                if (backend != null)
                {
                    backend.StopExecutionAdmission();
                    backend.TrySubmitCancelledAllocationBoundary();
                    while (backend.ExecutionAwaitingReceipt)
                    {
                        if (backend.TryFinishExecution(out var final))
                        {
                            LastTarget = final.target;
                            LastBoundary = final.boundary;
                            break;
                        }
                        yield return null;
                    }
                    if (backend.HasActiveRegistration && !RegistrationCompleted)
                    {
                        while (!backend.TryFinishRegistration(out _, out _, out _, out _)) yield return null;
                    }
                }
                if (backend != null && backend.HasActiveRegistration && LastTarget != 0)
                {
                    while (!backend.TrySubmitRelease()) yield return null;
                    ReleaseSubmitted = true;
                    int releaseTicket = 0;
                    ulong lastWork = 0, releaseTarget = 0, releaseCompleted = 0;
                    for (int wait = 0; ; ++wait)
                    {
                        if (backend.TryFinishRetirement(out releaseTicket, out lastWork, out releaseTarget, out releaseCompleted))
                            break;
                        if (!gameView && wait < 8 && Application.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode &&
                            !EditorApplication.isPaused && !UnityEngine.FrameDebugger.enabled && ActivePipeline() == pipeline &&
                            ReferenceEquals(renderedPipeline, RenderPipelineManager.currentPipeline) && camera &&
                            camera.gameObject.activeInHierarchy && camera.targetTexture == s_Target &&
                            camera.CompareTag("MainCamera") && Camera.main == null)
                            TryRenderCleanupClassic(camera, ref frames, ref lastAdmittedFrame);
                        yield return null;
                    }
                    ReleaseTicket = releaseTicket;
                    ReleaseLastWork = lastWork;
                    ReleaseTarget = releaseTarget;
                    ReleaseCompletedFence = releaseCompleted;
                    Require(lastWork == LastTarget && releaseTarget > LastBoundary && releaseCompleted >= releaseTarget,
                        "RR release receipt did not cover the final executed frame.");
                }
                else if (backend != null && backend.HasActiveRegistration)
                {
                    while (!backend.TryDiscardExecutionRegistration()) yield return null;
                    RegistrationDiscarded = true;
                }

                if (backend != null)
                {
                    backend.AdmitPipelineFrame = null;
                    backend.DeferPipelineRender = null;
                    backend.ExecutionReadback = null;
                }
                s_Backend = null;
            }

            IEnumerator<object> Drain()
            {
                State = "Stopping";
                using var resources = DrainResources();
                while (resources.MoveNext()) yield return null;
                if (observationIssued && DeviceGeneration == 0)
                {
                    int status;
                    ulong observed;
                    while ((status = glx_rr_get_host_device_generation(out observed)) == PendingStatus || status == 2)
                        yield return null;
                    CheckNative(status, "drain device observation");
                    Require(observed == generation, "Unity changed its D3D12 device generation during observation.");
                }
                using var stop = ShutdownSdk(generation, sdkStartId);
                while (stop.MoveNext()) yield return null;
                RestoreHost();
            }

            Exception executionError = null;
            string stopReason = null;
            IEnumerator<object> RunWork(IEnumerator<object> work)
            {
                using (work)
                {
                    while (true)
                    {
                        try
                        {
                            stopReason = StopReason();
                            if (stopReason == null && State != "Running" && EditorApplication.timeSinceStartup >= startupDeadline)
                                executionError = new TimeoutException($"Editor RR startup timed out in {State}.");
                        }
                        catch (Exception error) { executionError = error; }
                        if (stopReason != null || executionError != null || resizeRequested || !TryAdvance(work, out executionError)) break;
                        yield return null;
                    }
                }
            }

            IEnumerator<object> WaitForRetirement(IEnumerator<object> drain)
            {
                double deadline = EditorApplication.timeSinceStartup + StopDeadlineSeconds;
                using (drain)
                {
                    while (drain.MoveNext())
                    {
                        if (EditorApplication.timeSinceStartup >= deadline)
                            throw new TimeoutException($"Editor RR retirement timed out in {State}; restart the Editor to use RR again.", executionError);
                        EditorApplication.QueuePlayerLoopUpdate();
                        yield return null;
                    }
                }
            }

            IEnumerator<object> RebuildGameView()
            {
                State = "Resizing";
                using (var drain = WaitForRetirement(DrainResources()))
                    while (drain.MoveNext()) yield return null;
                CheckNative(glx_rr_editor_host_end_user_execution(generation), "end resized RR execution");
                if ((stopReason = StopReason()) != null) yield break;
                Require(service.TryInstallBackend(new DeferredBackend(), out var reason), reason);
                Debug.Log($"[Glx.DLSSRR] Retired RR resource generation {ResourceGeneration} for Game View resize: " +
                    $"release={ReleaseTicket} fence={ReleaseTarget}/{ReleaseCompletedFence}; SDK session retained.");
                var size = Vector2Int.zero;
                double stableSince = EditorApplication.timeSinceStartup;
                while ((stopReason = StopReason()) == null)
                {
                    var current = new Vector2Int(camera.pixelWidth, camera.pixelHeight);
                    double now = EditorApplication.timeSinceStartup;
                    if (current != size)
                    {
                        size = current;
                        stableSince = now;
                    }
                    if (size.x >= DlssRREditorHostSettings.MinOutput && size.y >= DlssRREditorHostSettings.MinOutput &&
                        ((size.x | size.y) & 1) == 0 && now - stableSince >= 0.15)
                    {
                        TargetWidth = size.x;
                        TargetHeight = size.y;
                        break;
                    }
                    yield return null;
                }
                if (stopReason != null) yield break;
                ResetExecutionReport();
                frames = 0;
                resizeRequested = false;
                startupDeadline = EditorApplication.timeSinceStartup + StartupDeadlineSeconds;
            }

            try
            {
                using (var startup = RunWork(Execute()))
                    while (startup.MoveNext()) yield return null;
                while (stopReason == null && executionError == null)
                {
                    using (var segment = RunWork(ExecuteSegment()))
                        while (segment.MoveNext()) yield return null;
                    if (!resizeRequested || stopReason != null || executionError != null) break;
                    using var rebuild = RebuildGameView();
                    while (rebuild.MoveNext()) yield return null;
                }
                if (stopReason != null) Debug.Log($"[Glx.DLSSRR] Stopping Editor RR in {State}: {stopReason}.");
                using (var drain = WaitForRetirement(Drain()))
                    while (drain.MoveNext()) yield return null;
                if (executionError != null) throw new InvalidOperationException("Editor RR execution failed.", executionError);
            }
            finally
            {
                if (s_FreshInputField != null)
                {
                    try { s_FreshInputField.SetValue(null, null); } catch (Exception cleanup) { CleanupError += cleanup.Message; }
                    s_FreshInputField = null;
                }
                if (s_Backend != null)
                {
                    s_Backend.StopExecutionAdmission();
                    s_Backend.AdmitPipelineFrame = null;
                    s_Backend.DeferPipelineRender = null;
                    s_Backend.ExecutionReadback = null;
                }
                s_Backend = null;
                s_ReadbackFrame = 0;
                s_Reads.Clear();
                restoreCamera?.Invoke();
                DestroyHostObject(s_Target);
                s_Target = null;
                if (HostResetStatus == 0)
                    service.TryInstallBackend(new DeferredBackend(), out _);
            }
        }
    }

    internal sealed class DlssRRDebugWindow : EditorWindow
    {
        const float ToolbarHeight = 148f;
        int m_OutputWidth, m_OutputHeight;
        DlssRRHostDisplayMode m_Display;
        string m_Notice;
        bool m_Loaded;

        void OnEnable()
        {
            DlssRREditorHostRuntime.AttachDebugWindow(this);
            minSize = new Vector2(480f, 280f);
            LoadFields();
        }

        void OnDisable() => DlssRREditorHostRuntime.DetachDebugWindow(this);

        void LoadFields()
        {
            m_Display = DlssRREditorHostSettings.Display;
            m_OutputWidth = DlssRREditorHostSettings.OutputWidth;
            m_OutputHeight = DlssRREditorHostSettings.OutputHeight;
            m_Loaded = true;
        }

        bool ValidateInputs(out string problem)
        {
            problem = null;
            if (m_Display == DlssRRHostDisplayMode.GameView) return true;
            const int min = DlssRREditorHostSettings.MinOutput;
            const int max = DlssRREditorHostSettings.MaxOutput;
            if (m_OutputWidth < min || m_OutputWidth > max || m_OutputHeight < min || m_OutputHeight > max)
                problem = $"Output size must be in {min}..{max}.";
            else if ((m_OutputWidth & 1) != 0 || (m_OutputHeight & 1) != 0)
                problem = "Output width and height must be even.";
            return problem == null;
        }

        void ApplyDisplay()
        {
            if (!ValidateInputs(out var problem))
            {
                m_Notice = problem;
                return;
            }
            m_Notice = "Restarting RR host with the requested display mode...";
            DlssRREditorHostRuntime.ApplyDisplaySettings(m_OutputWidth, m_OutputHeight, m_Display);
        }

        static string Shorten(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int newline = text.IndexOfAny(new[] { '\r', '\n' });
            if (newline >= 0) text = text.Substring(0, newline);
            return text.Length > 160 ? text.Substring(0, 160) + "..." : text;
        }

        string PipelineText()
        {
            var asset = DlssRREditorHostRuntime.ActivePipelineAsset;
            if (!asset) return "Pipeline: none";
            var settings = asset.currentPlatformRenderPipelineSettings;
            return $"Pipeline: RR {(settings.allowDLSSRayReconstruction ? "On" : "Off")} | " +
                $"Present {(settings.allowDLSSRRPresent ? "On" : "Off")} | " +
                $"Resolution {settings.dlssResolutionMode} {settings.dlssResolutionPreset}" +
                (settings.dlssResolutionMode == DlssResolutionMode.CustomScale ? $" {settings.dlssResolutionCustomScale:F2}" : "") + " | " +
                $"Preset {settings.dlssRRPreset}";
        }

        string StatusText()
        {
            var state = DlssRREditorHostRuntime.State;
            var targetWidth = DlssRREditorHostRuntime.TargetWidth;
            var targetHeight = DlssRREditorHostRuntime.TargetHeight;
            var actualInputWidth = DlssRREditorHostRuntime.ActualInputWidth;
            var actualInputHeight = DlssRREditorHostRuntime.ActualInputHeight;
            var text = new StringBuilder();
            text.Append("State: ").Append(string.IsNullOrEmpty(state) ? "Idle" : state);
            if (targetWidth > 0 && targetHeight > 0)
                text.Append($" | Output {targetWidth}x{targetHeight}");
            if (actualInputWidth > 0 && actualInputHeight > 0)
                text.Append($" | Input {actualInputWidth}x{actualInputHeight} " +
                    $"({targetWidth / (float)actualInputWidth:F2}x)");
            else
                text.Append(" | Input SDK optimal");
            text.Append($" | Quality {DlssRREditorHostRuntime.AppliedQuality} | Preset {DlssRREditorHostRuntime.AppliedPreset}");
            if (!string.IsNullOrEmpty(DlssRREditorHostRuntime.Error))
                text.Append(" | ").Append(Shorten(DlssRREditorHostRuntime.Error));
            return text.ToString();
        }

        static string RangeText()
        {
            if (DlssRREditorHostRuntime.InputMinWidth <= 0) return string.Empty;
            return $"SDK allowed {DlssRREditorHostRuntime.InputMinWidth}x{DlssRREditorHostRuntime.InputMinHeight}.." +
                $"{DlssRREditorHostRuntime.InputMaxWidth}x{DlssRREditorHostRuntime.InputMaxHeight} | " +
                $"Optimal {DlssRREditorHostRuntime.OptimalInputWidth}x{DlssRREditorHostRuntime.OptimalInputHeight}";
        }

        void OnGUI()
        {
            if (!m_Loaded) LoadFields();
            bool gameView = m_Display == DlssRRHostDisplayMode.GameView;
            minSize = gameView ? new Vector2(480f, 280f) : new Vector2(900f, 520f);
            GUILayout.BeginArea(new Rect(8f, 6f, Mathf.Max(160f, position.width - 16f), ToolbarHeight - 8f));
            GUILayout.Label(PipelineText(), EditorStyles.miniLabel);

            GUILayout.BeginHorizontal();
            GUI.enabled = !DlssRREditorHostRuntime.Active;
            if (GUILayout.Button("Run", GUILayout.Width(72f))) DlssRREditorHostRuntime.RunFromDebugWindow();
            GUI.enabled = DlssRREditorHostRuntime.Active;
            if (GUILayout.Button("Stop", GUILayout.Width(72f))) DlssRREditorHostRuntime.RequestStop();
            GUI.enabled = true;
            GUILayout.Space(8f);
            GUILayout.Label("Display", GUILayout.Width(50f));
            m_Display = (DlssRRHostDisplayMode)EditorGUILayout.EnumPopup(m_Display, GUILayout.Width(126f));
            if (!gameView)
            {
                GUILayout.Label("Output", GUILayout.Width(46f));
                m_OutputWidth = EditorGUILayout.IntField(m_OutputWidth, GUILayout.Width(58f));
                GUILayout.Label("x", GUILayout.Width(10f));
                m_OutputHeight = EditorGUILayout.IntField(m_OutputHeight, GUILayout.Width(58f));
            }
            if (GUILayout.Button("Apply Display", GUILayout.Width(104f))) ApplyDisplay();
            GUILayout.EndHorizontal();

            GUILayout.Label(StatusText(), EditorStyles.miniLabel);
            var range = RangeText();
            if (!string.IsNullOrEmpty(range))
                GUILayout.Label(range, EditorStyles.miniLabel);
            if (!string.IsNullOrEmpty(m_Notice))
                GUILayout.Label(Shorten(m_Notice), EditorStyles.miniLabel);
            GUILayout.EndArea();

            if (gameView) return;
            var target = DlssRREditorHostRuntime.PreviewTexture;
            if (!target) return;
            GUI.DrawTexture(new Rect(0, ToolbarHeight, position.width,
                Mathf.Max(1, position.height - ToolbarHeight)), target, ScaleMode.ScaleToFit, false);
        }
    }
}
#endif
