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

        public static bool HasQuality => EditorPrefs.HasKey(Prefix + "Quality");
        public static DlssRRQualityMode Quality
        {
            get
            {
                var value = (DlssRRQualityMode)EditorPrefs.GetInt(Prefix + "Quality", (int)DlssRRQualityMode.Quality);
                return value >= DlssRRQualityMode.Quality && value <= DlssRRQualityMode.DLAA ? value : DlssRRQualityMode.Quality;
            }
            set => EditorPrefs.SetInt(Prefix + "Quality", (int)value);
        }

        public static bool HasPreset => EditorPrefs.HasKey(Prefix + "Preset");
        public static DlssRRPreset Preset
        {
            get
            {
                var value = (DlssRRPreset)EditorPrefs.GetInt(Prefix + "Preset", (int)DlssRRPreset.Default);
                return value >= DlssRRPreset.Default && value <= DlssRRPreset.F ? value : DlssRRPreset.Default;
            }
            set => EditorPrefs.SetInt(Prefix + "Preset", (int)value);
        }

        public static int InputWidth
        {
            get => Mathf.Max(0, EditorPrefs.GetInt(Prefix + "InputWidth", 0));
            set => EditorPrefs.SetInt(Prefix + "InputWidth", Mathf.Max(0, value));
        }

        public static int InputHeight
        {
            get => Mathf.Max(0, EditorPrefs.GetInt(Prefix + "InputHeight", 0));
            set => EditorPrefs.SetInt(Prefix + "InputHeight", Mathf.Max(0, value));
        }

        public static bool InfoQueueLogging
        {
            get => EditorPrefs.GetBool(Prefix + "InfoQueueLogging", false);
            set => EditorPrefs.SetBool(Prefix + "InfoQueueLogging", value);
        }

        public static void Save(int outputWidth, int outputHeight, DlssRRQualityMode quality, DlssRRPreset preset,
            int inputWidth, int inputHeight, DlssRRHostDisplayMode display = DlssRRHostDisplayMode.GameView)
        {
            Display = display;
            OutputWidth = outputWidth;
            OutputHeight = outputHeight;
            Quality = quality;
            Preset = preset;
            InputWidth = inputWidth;
            InputHeight = inputHeight;
        }

        public static void ApplyTo(DLSSRRRuntimeService service)
        {
            if (HasQuality) service.RequestedQuality = Quality;
            if (HasPreset) service.RequestedPreset = Preset;
            service.SetRequestedInputSize((uint)InputWidth, (uint)InputHeight);
        }
    }

    internal static class DlssRREditorHostRuntime
    {
        const string Dll = "GlxDLSSRREditorHost";
        const string PreviewTitleValue = "GLX DLSS-RR Editor Preview";
        const string EnableOptionPath = "Tools/DLSS-RR/Ray Reconstruction/Enable User Option";
        const string DisableOptionPath = "Tools/DLSS-RR/Ray Reconstruction/Disable User Option";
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
        [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_start(ulong generation, in InitDesc config,
            out int id, out IntPtr callback);
        [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_stop(ulong generation, out int id, out IntPtr callback);
        [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_result(ulong generation, int id,
            out ulong target, out ulong completed);
        [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_unload_result(ulong generation, int id);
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
        static EditorWindow s_Window;
        static RenderTexture s_Target;
        static Camera s_Camera;
        static Camera[] s_OriginalCameras;
        static bool[] s_OriginalEnabled;
        static RenderTexture[] s_OriginalTargets;
        static GameObject s_VolumeObject;
        static VolumeProfile s_VolumeProfile;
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
        internal static bool HasWarmSession => SessionState.GetString(WarmSessionKey, string.Empty).Length != 0;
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
            DlssRRBackendRegistry.RegisterProvider(ProvideBackend);
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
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

        static bool ProvideBackend(DlssRRConfiguration configuration, out IDlssRRBackend backend, out string reason)
        {
            backend = null;
            reason = string.Empty;
            if (!DlssRRUserSettings.RayReconstructionEnabled)
            {
                reason = "RR user option is off.";
                return false;
            }
            if (Application.platform != RuntimePlatform.WindowsEditor || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                reason = "RR Editor host requires Windows D3D12.";
                return false;
            }
            var pipeline = ActivePipeline();
            if (!pipeline || !pipeline.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction)
            {
                reason = "Active HDRP pipeline asset does not allow DLSS Ray Reconstruction.";
                return false;
            }
            backend = new DeferredBackend();
            return true;
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && DlssRRUserSettings.RayReconstructionEnabled)
                StartIfAllowed();
            else if (state == PlayModeStateChange.ExitingPlayMode)
            {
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
                EditorApplication.isPlayingOrWillChangePlaymode && DlssRRUserSettings.RayReconstructionEnabled);
        }

        static void ResumeAfterReload()
        {
            SessionState.EraseBool(ResumeAfterReloadKey);
            if (!Application.isPlaying || !DlssRRUserSettings.RayReconstructionEnabled) return;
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

        static bool IsUserOptionEnabled()
        {
            if (DlssRRServiceRegistry.Service is IDlssRRRuntimeService service)
                return service.RequestedMode == DlssRRRequestedMode.RayReconstruction;
            return DlssRRUserSettings.RayReconstructionEnabled;
        }

        [MenuItem(EnableOptionPath, true)]
        static bool ValidateMenuEnable()
        {
            var enabled = IsUserOptionEnabled();
            Menu.SetChecked(EnableOptionPath, enabled);
            Menu.SetChecked(DisableOptionPath, !enabled);
            return !enabled;
        }

        [MenuItem(DisableOptionPath, true)]
        static bool ValidateMenuDisable()
        {
            var enabled = IsUserOptionEnabled();
            Menu.SetChecked(EnableOptionPath, enabled);
            Menu.SetChecked(DisableOptionPath, !enabled);
            return enabled;
        }

        [MenuItem(EnableOptionPath)]
        static void MenuEnable()
        {
            if (!DlssRRUserSettings.SetRayReconstructionEnabled(true))
                Debug.LogWarning("[Glx.DLSSRR] User option saved, but the active runtime mode is locked by command-line configuration.");
            if (EditorApplication.isPlaying) StartIfAllowed();
            else Debug.Log("[Glx.DLSSRR] User option enabled. Enter Play Mode with an RR-enabled HDRP pipeline asset to run the Editor host.");
        }

        [MenuItem(DisableOptionPath)]
        static void MenuDisable()
        {
            DlssRRUserSettings.SetRayReconstructionEnabled(false);
            if (Active) RequestStop();
            else CloseWarmSession();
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

        [MenuItem("Tools/DLSS-RR/Ray Reconstruction/Editor Host Settings...")]
        static void MenuHostSettings()
        {
            var window = ScriptableObject.CreateInstance<DlssRREditorPreviewWindow>();
            window.titleContent = new GUIContent("GLX DLSS-RR Host Settings");
            window.ShowUtility();
            window.position = new Rect(70, 100, 1100, 320);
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
            DlssRREditorHostSettings.Save(outputWidth, outputHeight, quality, preset, inputWidth, inputHeight, display);
            if (Active)
            {
                s_StartAfterStop = true;
                RequestStop("Editor RR host settings changed");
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
            if (Active)
            {
                if (s_StopReason != null) s_StartAfterStop = true;
                return;
            }
            if (!DlssRRUserSettings.RayReconstructionEnabled)
            {
                Debug.Log("[Glx.DLSSRR] Editor RR host not started: explicit user option is off.");
                return;
            }
            if (SessionState.GetBool(NativeSessionQuarantinedKey, false))
            {
                Debug.LogWarning("[Glx.DLSSRR] Restart the Editor before using RR again: the previous native session did not retire safely.");
                return;
            }
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12 ||
                !Environment.GetCommandLineArgs().Contains("-force-d3d12-debug", StringComparer.OrdinalIgnoreCase))
            {
                Debug.LogWarning("[Glx.DLSSRR] Editor RR requires a graphical Windows D3D12 session started with -force-d3d12-debug; falling back to Classic.");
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
            if (!pipeline || !pipeline.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction)
            {
                Debug.LogWarning("[Glx.DLSSRR] Active HDRP pipeline asset does not allow DLSS Ray Reconstruction; falling back to Classic.");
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
            if (service.RequestedMode != DlssRRRequestedMode.RayReconstruction)
            {
                Debug.LogWarning("[Glx.DLSSRR] RR user option is on but the runtime service did not switch to RayReconstruction; falling back to Classic.");
                return;
            }
            DlssRREditorHostSettings.ApplyTo(service);
            var requirements = service.Support.Requirements;
            if ((requirements.PresetMask & 0xF) != 0xF)
                service.SetRendererRequirements(new DlssRRRequirements(requirements.MinWidth, requirements.MinHeight,
                    requirements.MaxWidth, requirements.MaxHeight, 0xF, requirements.ModeMask));
            AppliedQuality = service.RequestedQuality;
            AppliedPreset = service.RequestedPreset;
            ApplyNativeInfoQueueLogging(true);
            try
            {
                if (!HasWarmSession) RestoreHost();
            }
            catch (Exception cleanup)
            {
                Debug.LogWarning("[Glx.DLSSRR] Resetting stale native Editor RR host state failed: " + cleanup.Message);
                return;
            }
            ResetReport();
            s_StopReason = null;
            StartRun(Run(pipeline, service, plugins));
        }

        static void StartRun(IEnumerator run)
        {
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
            FirstFrameRgba = null;
            FirstFrameSize = default;
            TargetWidth = TargetHeight = 0;
            ActualInputWidth = ActualInputHeight = OptimalInputWidth = OptimalInputHeight = 0;
            InputMinWidth = InputMinHeight = InputMaxWidth = InputMaxHeight = 0;
            GameViewOutput = false;
            ReleaseSubmitted = false;
            ReleaseTicket = 0;
            ReleaseLastWork = ReleaseTarget = ReleaseCompletedFence = 0;
            RegistrationDiscarded = false;
            SdkStopTarget = SdkStopCompleted = SdkStopFenceTarget = SdkStopFenceCompleted = 0;
            SdkStopStatus = SdkUnloadStatus = PresentRestoreStatus = HostResetStatus = -1;
        }

        static void Tick()
        {
            if (s_Run == null) return;
            try
            {
                if (EditorApplication.isCompiling) OnCompilationStarted();
                if (s_Window) s_Window.Repaint();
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
            if (!HasWarmSession && (HostResetStatus != 0 || PresentRestoreStatus != 0))
                SessionState.SetBool(NativeSessionQuarantinedKey, true);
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

        static IntPtr FindPreviewWindow()
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var hwnd = IntPtr.Zero;
            var count = 0;
            EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out var owner);
                if (owner != (uint)process.Id) return true;
                var title = new StringBuilder(160);
                GetWindowText(window, title, title.Capacity);
                if (title.ToString() == PreviewTitleValue) { hwnd = window; ++count; }
                return true;
            }, IntPtr.Zero);
            Require(count == 1, $"Expected one RR preview window, found {count}.");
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
                s_Reads.ContainsKey("BeforePost") && s_Reads.ContainsKey("UberInput");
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
            var uber = s_Reads["UberInput"];
            if (before.bytes == null || fallback.bytes == null || output.bytes == null || post.bytes == null || uber.bytes == null)
            {
                detail = "one or more execution readbacks failed";
                return false;
            }
            if (before.texture != output.texture || post.texture != uber.texture ||
                new HashSet<int> { fallback.texture, output.texture, post.texture }.Count != 3)
            {
                detail = $"unexpected texture identities before={before.texture} fallback={fallback.texture} output={output.texture} post={post.texture} uber={uber.texture}";
                return false;
            }
            if (!output.bytes.SequenceEqual(post.bytes)) { detail = "NativeOutput differs from BeforePost"; return false; }
            if (!post.bytes.SequenceEqual(uber.bytes)) { detail = "BeforePost differs from UberInput"; return false; }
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
            detail = $"NativeOutput==BeforePost==UberInput, NativeOutput!=Fallback; size={output.size.x}x{output.size.y}; " +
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
        {
            var saved = SessionState.GetString(WarmSessionKey, string.Empty);
            if (saved.Length == 0) return (0, -1, IntPtr.Zero, null);
            SessionState.EraseString(WarmSessionKey);
            var parts = saved.Split(new[] { '|' }, 5);
            s_Window = EditorUtility.InstanceIDToObject(int.Parse(parts[3])) as DlssRREditorPreviewWindow;
            return (ulong.Parse(parts[0]), int.Parse(parts[1]), new IntPtr(long.Parse(parts[2])), parts[4]);
        }

        static void ClosePreviewWindow()
        {
            if (s_Window) s_Window.Close();
            s_Window = null;
        }

        static void CloseWarmSession()
        {
            if (!HasWarmSession) return;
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
                finally { ClosePreviewWindow(); }
            }
        }

        static IEnumerator<object> ShutdownSdk(ulong generation, int sdkStartId)
        {
            if (sdkStartId < 0) yield break;
            State = "StoppingSdk";
            int status;
            ulong startTarget;
            while ((status = glx_rr_editor_host_sdk_result(generation, sdkStartId, out startTarget, out _)) == PendingStatus)
                yield return null;
            int startStatus = status;
            int stopId;
            IntPtr stopCallback;
            while ((status = glx_rr_editor_host_stage_sdk_stop(generation, out stopId, out stopCallback)) == PendingStatus)
                yield return null;
            if (startStatus == 0 || status != UnavailableStatus)
            {
                CheckNative(status, "stage SDK stop");
                Issue(stopCallback, stopId, generation);
                ulong target, completed;
                while ((status = glx_rr_editor_host_sdk_result(generation, stopId, out target, out completed)) == PendingStatus)
                    yield return null;
                SdkStopStatus = status;
                Require(target > startTarget && completed >= target && completed != ulong.MaxValue, "Invalid SDK stop fence receipt.");
                SdkStopTarget = SdkStopFenceTarget = target;
                SdkStopCompleted = SdkStopFenceCompleted = completed;
                if (status == 0)
                {
                    while ((status = glx_rr_editor_host_sdk_unload_result(generation, stopId)) == PendingStatus)
                        yield return null;
                    SdkUnloadStatus = status;
                }
                else CleanupError = $"SDK stop returned {status}: {LastNativeErrorText()}";
            }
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
            bool keepSession = false;
            int frames = 0;
            int lastAdmittedFrame = -1;
            Camera camera = null;
            DlssRRCameraBinding binding = null;
            HDAdditionalCameraData hd = null;
            RenderPipeline renderedPipeline = null;
            IntPtr hwnd = warm.hwnd;
            int cameraId = 0;
            bool contentCertified = false;
            Rect cameraRect = default;
            bool cameraDynamicResolution = false;
            FrameSettings expectedCameraSettings = default;
            FrameSettingsOverrideMask expectedCameraMask = default;
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            Action restoreCamera = null;
            var originalRunInBackground = Application.runInBackground;
            var initialSettings = pipeline.currentPlatformRenderPipelineSettings;
            int qualityLevel = QualitySettings.GetQualityLevel();
            var qualityAsset = QualitySettings.renderPipeline;
            var requestedQuality = service.RequestedQuality;
            var requestedPreset = service.RequestedPreset;
            var requestedInputWidth = service.RequestedInputWidth;
            var requestedInputHeight = service.RequestedInputHeight;
            var displayMode = DlssRREditorHostSettings.Display;
            bool gameView = displayMode == DlssRRHostDisplayMode.GameView;
            GameViewOutput = gameView;
            double startupDeadline = EditorApplication.timeSinceStartup + StartupDeadlineSeconds;

            string StopReason()
            {
                if (s_StopReason != null) return s_StopReason;
                if (!Application.isPlaying) return "Play Mode ended";
                if (!DlssRRUserSettings.RayReconstructionEnabled || service.RequestedMode != DlssRRRequestedMode.RayReconstruction)
                    return "RR is no longer requested";
                if (!ReferenceEquals(DlssRRServiceRegistry.Service, service) || service.RequestedQuality != requestedQuality ||
                    service.RequestedPreset != requestedPreset || service.RequestedInputWidth != requestedInputWidth ||
                    service.RequestedInputHeight != requestedInputHeight) return "RR runtime configuration changed";
                if (UnityEngine.FrameDebugger.enabled) return "Frame Debugger was enabled";
                if (ActivePipeline() != pipeline || QualitySettings.GetQualityLevel() != qualityLevel ||
                    QualitySettings.renderPipeline != qualityAsset ||
                    (renderedPipeline != null && !ReferenceEquals(renderedPipeline, RenderPipelineManager.currentPipeline)))
                    return "render pipeline or Quality changed";
                var settings = pipeline.currentPlatformRenderPipelineSettings;
                if (!settings.allowDLSSRayReconstruction || !settings.supportRayTracing || !settings.supportSSR || !settings.supportSSGI ||
                    settings.colorBufferFormat != initialSettings.colorBufferFormat ||
                    settings.postProcessSettings.bufferFormat != initialSettings.postProcessSettings.bufferFormat)
                    return "HDRP RR settings changed";
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene() != activeScene) return "active scene changed";
                var expectedTarget = gameView ? null : s_Target;
                if (binding && (!camera || !binding.isActiveAndEnabled || !hd || !hd.isActiveAndEnabled ||
                    !camera.gameObject.activeInHierarchy || !camera.CompareTag("MainCamera") || camera.targetTexture != expectedTarget ||
                    camera.enabled != gameView || Camera.main != (gameView ? camera : null) || camera.rect != cameraRect || camera.allowDynamicResolution != cameraDynamicResolution ||
                    hd.xrRendering || hd.allowDynamicResolution || hd.allowDeepLearningSuperSampling ||
                    (!gameView && !s_Target) || (!gameView && !s_Target.IsCreated())))
                    return "RR camera or target changed";
                if (contentCertified && (!hd.customRenderingSettings || !hd.hasPersistentHistory ||
                    hd.antialiasing != HDAdditionalCameraData.AntialiasingMode.None ||
                    !hd.renderingPathCustomFrameSettings.Equals(expectedCameraSettings) ||
                    !hd.renderingPathCustomFrameSettingsOverrideMask.mask.Equals(expectedCameraMask.mask)))
                    return "HDRP camera frame settings changed";
                if (renderedPipeline != null && (!s_Window || (hwnd != IntPtr.Zero && !IsWindow(hwnd))))
                    return "RR preview window closed";
                if (contentCertified && !service.TryGetCoverageProfile(cameraId, out _, out _, out var reason))
                    return "content certification lost: " + reason;
                if (contentCertified)
                {
                    var snapshot = service.GetCameraSnapshot(cameraId);
                    if (snapshot.Availability == DlssRRAvailability.Faulted)
                        return "RR camera faulted: " + snapshot.FailureReason;
                }
                return null;
            }

            IEnumerator<object> Execute()
            {
                Application.runInBackground = true;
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
                s_Camera = camera;
                binding = camera.GetComponent<DlssRRCameraBinding>();
                Require(binding && binding.profile && binding.profile.certified,
                    "The primary camera requires the certified Sponza Camera_1 content profile.");
                hd = camera.GetComponent<HDAdditionalCameraData>();
                Require(hd != null, "The primary camera requires HDAdditionalCameraData.");
                cameraRect = camera.rect;
                cameraDynamicResolution = camera.allowDynamicResolution;
                var stereo = camera.stereoTargetEye;
                var xr = hd.xrRendering;
                var dynamicResolution = hd.allowDynamicResolution;
                var dlss = hd.allowDeepLearningSuperSampling;
                var aa = hd.antialiasing;
                var persistent = hd.hasPersistentHistory;
                var custom = hd.customRenderingSettings;
                var frameSettings = hd.renderingPathCustomFrameSettings;
                var mask = hd.renderingPathCustomFrameSettingsOverrideMask;
                var disabled = gameView ? Array.Empty<MonoBehaviour>() :
                    camera.GetComponents<MonoBehaviour>().Where(b => b && b.enabled && b != hd && b != binding).ToArray();
                restoreCamera = () =>
                {
                    if (camera) camera.stereoTargetEye = stereo;
                    if (hd)
                    {
                        hd.xrRendering = xr;
                        hd.allowDynamicResolution = dynamicResolution;
                        hd.allowDeepLearningSuperSampling = dlss;
                        hd.antialiasing = aa;
                        hd.hasPersistentHistory = persistent;
                        hd.customRenderingSettings = custom;
                        hd.renderingPathCustomFrameSettings = frameSettings;
                        hd.renderingPathCustomFrameSettingsOverrideMask = mask;
                    }
                    foreach (var behaviour in disabled)
                        if (behaviour) behaviour.enabled = true;
                };

                s_OriginalCameras = UnityEngine.Object.FindObjectsOfType<Camera>();
                s_OriginalEnabled = new bool[s_OriginalCameras.Length];
                s_OriginalTargets = new RenderTexture[s_OriginalCameras.Length];
                for (int i = 0; i < s_OriginalCameras.Length; ++i)
                {
                    s_OriginalEnabled[i] = s_OriginalCameras[i].enabled;
                    s_OriginalTargets[i] = s_OriginalCameras[i].targetTexture;
                    if (!gameView && s_OriginalCameras[i] != camera) s_OriginalCameras[i].enabled = false;
                }
                foreach (var behaviour in disabled) behaviour.enabled = false;
                if (!gameView) camera.enabled = false;
                hd.xrRendering = hd.allowDynamicResolution = hd.allowDeepLearningSuperSampling = false;
                camera.stereoTargetEye = StereoTargetEyeMask.None;

                if (gameView)
                {
                    camera.targetTexture = null;
                    TargetWidth = TargetHeight = 0;
                }
                else
                {
                    s_Target = new RenderTexture(outputWidth, outputHeight, 0, GraphicsFormat.R8G8B8A8_SRGB);
                    Require(s_Target.Create(), "Could not create the RR preview target.");
                    TargetWidth = s_Target.width;
                    TargetHeight = s_Target.height;
                    camera.targetTexture = s_Target;
                }

                if (sdkStartId >= 0 && (!gameView || !s_Window || !IsWindow(hwnd)))
                {
                    using var stop = ShutdownSdk(generation, sdkStartId);
                    while (stop.MoveNext()) yield return null;
                    RestoreHost();
                    ClosePreviewWindow();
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

                    s_Window = ScriptableObject.CreateInstance<DlssRREditorPreviewWindow>();
                    s_Window.titleContent = new GUIContent(PreviewTitleValue);
                    s_Window.ShowUtility();
                    s_Window.position = gameView ? new Rect(48, 96, 500, 146) : new Rect(70, 100, 900, 640);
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
                        if (!gameView) RenderRaw(camera);
                        yield return null;
                    }
                    CheckNative(status, "device observation fence");
                    Require(observed == generation, "Unity changed its D3D12 device generation.");
                    DeviceGeneration = generation;

                    hwnd = FindPreviewWindow();
                    CheckNative(glx_rr_editor_host_present_observe(generation, hwnd,
                        Path.Combine(s_HostLogDirectory, "Dxgi.csv")), "arm Present observation");
                    while ((status = glx_rr_editor_host_present_candidate(generation)) == PendingStatus)
                    {
                        if (!gameView) RenderRaw(camera);
                        yield return null;
                    }
                    CheckNative(status, "Present candidate");

                    State = "StartingSdk";
                    var config = new InitDesc { size = (uint)Marshal.SizeOf<InitDesc>(), logLevel = 2 };
                    IntPtr startCallback;
                    try
                    {
                        config.plugins = Marshal.StringToCoTaskMemUTF8(plugins);
                        config.logs = Marshal.StringToCoTaskMemUTF8(s_HostLogDirectory);
                        config.app = Marshal.StringToCoTaskMemUTF8("0");
                        config.engine = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
                        CheckNative(glx_rr_editor_host_stage_sdk_start(generation, config, out sdkStartId, out startCallback), "stage SDK start");
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(config.plugins);
                        Marshal.FreeCoTaskMem(config.logs);
                        Marshal.FreeCoTaskMem(config.app);
                        Marshal.FreeCoTaskMem(config.engine);
                    }
                    Issue(startCallback, sdkStartId, generation);
                    ulong startTarget, startCompleted;
                    while ((status = glx_rr_editor_host_sdk_result(generation, sdkStartId, out startTarget, out startCompleted)) == PendingStatus)
                    {
                        if (!gameView) RenderRaw(camera);
                        yield return null;
                    }
                    CheckNative(status, "SDK start fence");
                    Require(startTarget != 0 && startCompleted >= startTarget && startCompleted != ulong.MaxValue, "Invalid SDK start fence receipt.");
                    SdkStartTarget = startTarget;
                    SdkStartCompleted = startCompleted;
                    if (!gameView)
                    {
                        for (int i = 0; i < 8; ++i) { RenderRaw(camera); yield return null; }
                        s_Window.position = new Rect(70, 100, 1100, 740);
                        for (int i = 0; i < 12; ++i) { RenderRaw(camera); yield return null; }
                    }
                    CheckNative(glx_rr_editor_host_present_candidate(generation), "preview Present candidate after resize");
                    Require(FindPreviewWindow() == hwnd, "Preview window changed after resize.");
                }
                else
                {
                    Require(FindPreviewWindow() == hwnd, "The warm RR Present window changed.");
                    CheckNative(glx_rr_editor_host_present_candidate(generation), "warm Present candidate");
                    CheckNative(glx_rr_editor_host_sdk_result(generation, sdkStartId, out var target, out var completed), "warm SDK fence");
                    Require(target != 0 && completed >= target && completed != ulong.MaxValue, "Invalid warm SDK fence receipt.");
                    DeviceGeneration = generation;
                    SdkStartTarget = target;
                    SdkStartCompleted = completed;
                    Debug.Log($"[Glx.DLSSRR] Reusing SDK session for device generation {generation}.");
                }

                State = "ConfiguringContent";
                hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
                s_VolumeObject = new GameObject("GLX Editor RR Configuration");
                var volume = s_VolumeObject.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 10000;
                s_VolumeProfile = volume.profile;
                var reflections = s_VolumeProfile.Add<ScreenSpaceReflection>(true);
                reflections.enabled.Override(true);
                reflections.tracing.Override(RayCastingMode.RayTracing);
                reflections.mode.Override(UnityEngine.Rendering.HighDefinition.RayTracingMode.Performance);
                reflections.quality.levelAndOverride = (0, true);
                reflections.fullResolution = true;
                reflections.minSmoothness = 0f;
                reflections.smoothnessFadeStart = .05f;
                reflections.rayLength = 100f;
                reflections.layerMask.Override(-1);
                s_VolumeProfile.Add<SubSurfaceScattering>(true).rayTracing.Override(false);
                var exposure = s_VolumeProfile.Add<Exposure>(true);
                exposure.mode.Override(ExposureMode.Fixed);
                exposure.fixedExposure.Override(10f);
                exposure.compensation.Override(0f);
                s_VolumeProfile.Add<Tonemapping>(true).mode.Override(TonemappingMode.Neutral);
                foreach (var field in new[] { FrameSettingsField.DepthOfField, FrameSettingsField.MotionBlur,
                    FrameSettingsField.PaniniProjection, FrameSettingsField.LensFlareDataDriven,
                    FrameSettingsField.CustomPostProcess, FrameSettingsField.ColorGrading })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.ColorGrading);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                foreach (var field in new[] { FrameSettingsField.Antialiasing, FrameSettingsField.Dithering,
                             FrameSettingsField.FilmGrain, FrameSettingsField.Bloom })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, false);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }
                hd.hasPersistentHistory = true;
                hd.customRenderingSettings = true;
                foreach (var field in new[] { FrameSettingsField.Postprocess, FrameSettingsField.MotionVectors,
                    FrameSettingsField.ObjectMotionVectors, FrameSettingsField.RayTracing, FrameSettingsField.SSR,
                    FrameSettingsField.SubsurfaceScattering, FrameSettingsField.ExposureControl, FrameSettingsField.SSGI })
                {
                    hd.renderingPathCustomFrameSettings.SetEnabled(field, field != FrameSettingsField.SSGI);
                    hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
                }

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

                binding.Rebind();
                Require(binding.CertifyContent(Array.Empty<ulong>()), "Could not certify the signed Sponza Camera_1 content.");
                Require(service.QuerySupport(out var supportCode, out var supportReason),
                    $"RR SDK support query failed: {supportCode} {supportReason}");
                Require(service.RequestedMode == DlssRRRequestedMode.RayReconstruction &&
                    DlssRRUserSettings.RayReconstructionEnabled,
                    "The explicit RR user option was disabled before registration.");
                var outputSize = new Vector2Int(TargetWidth, TargetHeight);
                Require(service.TryGetInputSizeRange((uint)outputSize.x, (uint)outputSize.y, service.RequestedQuality,
                        out var optimalW, out var optimalH, out var minW, out var minH, out var maxW, out var maxH,
                        out var rangeCode, out var rangeReason),
                    $"RR input size range query failed for {outputSize.x}x{outputSize.y}: {rangeCode} {rangeReason}");
                OptimalInputWidth = (int)optimalW;
                OptimalInputHeight = (int)optimalH;
                InputMinWidth = (int)minW;
                InputMinHeight = (int)minH;
                InputMaxWidth = (int)maxW;
                InputMaxHeight = (int)maxH;
                Require(service.TryGetOptimalSettings((uint)outputSize.x, (uint)outputSize.y, service.RequestedQuality,
                        out var inputW, out var inputH, out var sizeCode, out var sizeReason),
                    $"RR input size rejected for {outputSize.x}x{outputSize.y}: {sizeCode} {sizeReason}");
                ActualInputWidth = (int)inputW;
                ActualInputHeight = (int)inputH;
                Debug.Log($"[Glx.DLSSRR] Editor RR config: display={displayMode} output={outputSize.x}x{outputSize.y} input={inputW}x{inputH} " +
                    $"({outputSize.x / (float)inputW:F2}x linear) optimal={optimalW}x{optimalH} " +
                    $"allowed={minW}x{minH}..{maxW}x{maxH} quality={service.RequestedQuality} preset={service.RequestedPreset}");
                Require(DLSSRRRuntimeService.IsSoftwareDrsPinnable((uint)outputSize.x, (uint)outputSize.y, inputW, inputH),
                    $"RR input {inputW}x{inputH} cannot be pinned with software DRS for output {outputSize.x}x{outputSize.y}; keep the input aspect close to the output.");

                cameraId = camera.GetInstanceID();
                expectedCameraSettings = hd.renderingPathCustomFrameSettings;
                expectedCameraMask = hd.renderingPathCustomFrameSettingsOverrideMask;
                contentCertified = true;
                HDCamera.GetOrCreate(camera).Reset();
                service.RequestResetHistory(cameraId);

                State = "Registering";
                bool executionArmed = false;
                bool readbackFrame = false;
                if (gameView)
                    backend.AdmitPipelineFrame = rendered =>
                    {
                        if (rendered != camera || s_StopReason != null || EditorApplication.isPaused ||
                            !EditorApplication.isPlayingOrWillChangePlaymode || Time.frameCount <= lastAdmittedFrame)
                            return false;
                        if (rendered.pixelWidth != TargetWidth || rendered.pixelHeight != TargetHeight)
                        {
                            s_StartAfterStop = true;
                            RequestStop("Game View resolution changed");
                            return false;
                        }
                        if (!executionArmed && (State != "Registering" || backend.HasActiveRegistration)) return false;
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
                else
                {
                    yield return null;
                    lastAdmittedFrame = Time.frameCount;
                    backend.AdmitExecutionRender((uint)++frames, (uint)lastAdmittedFrame, unchecked((uint)cameraId));
                    RenderRaw(camera);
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
                    var cameraState = service.GetCameraSnapshot(cameraId);
                    if (!string.IsNullOrEmpty(cameraState.FailureReason)) cameraRejection = cameraState.FailureReason;
                    yield return null;
                }
                Require(registered, "RR resource registration did not complete." +
                    (string.IsNullOrEmpty(cameraRejection) ? string.Empty : " Camera state: " + cameraRejection));
                RegistrationCompleted = true;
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
                    Require(finished, "RR execution receipt did not complete.");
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
                    Require(receipt.outcome == DlssRRExecutionOutcome.Success && receipt.sdkResult == 0 &&
                        receipt.handoffAccepted && receipt.handoffEntries == 1,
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

            IEnumerator<object> Drain()
            {
                State = "Stopping";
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

                if (observationIssued && DeviceGeneration == 0)
                {
                    int status;
                    ulong observed;
                    while ((status = glx_rr_get_host_device_generation(out observed)) == PendingStatus || status == 2)
                        yield return null;
                    CheckNative(status, "drain device observation");
                    Require(observed == generation, "Unity changed its D3D12 device generation during observation.");
                }
                if (gameView && s_StopReason == LeavingPlay && !s_QuitRequested && !s_ReloadRequested &&
                    SdkStartTarget != 0 && s_Window && IsWindow(hwnd) && DlssRRUserSettings.RayReconstructionEnabled &&
                    glx_rr_editor_host_present_candidate(generation) == 0)
                {
                    if (backend != null) CheckNative(glx_rr_editor_host_end_user_execution(generation), "retire Play admission");
                    SessionState.SetString(WarmSessionKey, $"{generation}|{sdkStartId}|{hwnd.ToInt64()}|{s_Window.GetInstanceID()}|{s_HostLogDirectory}");
                    keepSession = true;
                    yield break;
                }
                using var stop = ShutdownSdk(generation, sdkStartId);
                while (stop.MoveNext()) yield return null;
                RestoreHost();
            }

            Exception executionError = null;
            string stopReason = null;
            try
            {
                using (var work = Execute())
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
                        if (stopReason != null || executionError != null || !TryAdvance(work, out executionError)) break;
                        yield return null;
                    }
                }
                if (stopReason != null) Debug.Log($"[Glx.DLSSRR] Stopping Editor RR in {State}: {stopReason}.");
                double stopDeadline = EditorApplication.timeSinceStartup + StopDeadlineSeconds;
                using (var drain = Drain())
                {
                    while (drain.MoveNext())
                    {
                        if (EditorApplication.timeSinceStartup >= stopDeadline)
                            throw new TimeoutException($"Editor RR retirement timed out in {State}; restart the Editor to use RR again.", executionError);
                        EditorApplication.QueuePlayerLoopUpdate();
                        yield return null;
                    }
                }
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
                    s_Backend.ExecutionReadback = null;
                }
                s_Backend = null;
                s_ReadbackFrame = 0;
                s_Reads.Clear();
                if (!keepSession) ClosePreviewWindow();
                DestroyHostObject(s_VolumeObject);
                s_VolumeObject = null;
                DestroyHostObject(s_VolumeProfile);
                s_VolumeProfile = null;
                if (s_Camera && s_Camera.targetTexture == s_Target) s_Camera.targetTexture = null;
                DestroyHostObject(s_Target);
                s_Target = null;
                restoreCamera?.Invoke();
                Application.runInBackground = originalRunInBackground;
                if (s_OriginalCameras != null)
                {
                    for (int i = 0; i < s_OriginalCameras.Length; ++i)
                    {
                        if (!s_OriginalCameras[i]) continue;
                        s_OriginalCameras[i].targetTexture = s_OriginalTargets[i];
                        s_OriginalCameras[i].enabled = s_OriginalEnabled[i];
                    }
                }
                s_OriginalCameras = null;
                s_OriginalEnabled = null;
                s_OriginalTargets = null;
                s_Camera = null;
                if (keepSession || HostResetStatus == 0)
                    service.TryInstallBackend(new DeferredBackend(), out _);
            }
        }
    }

    internal sealed class DlssRREditorPreviewWindow : EditorWindow
    {
        const float ToolbarHeight = 112f;
        int m_OutputWidth, m_OutputHeight, m_InputWidth, m_InputHeight;
        DlssRRQualityMode m_Quality;
        DlssRRPreset m_Preset;
        DlssRRHostDisplayMode m_Display;
        string m_Notice;
        bool m_Loaded;

        void OnEnable()
        {
            minSize = new Vector2(440f, 130f);
            LoadFields();
        }

        void LoadFields()
        {
            m_Display = DlssRREditorHostSettings.Display;
            m_OutputWidth = DlssRREditorHostSettings.OutputWidth;
            m_OutputHeight = DlssRREditorHostSettings.OutputHeight;
            m_Quality = DlssRREditorHostSettings.HasQuality
                ? DlssRREditorHostSettings.Quality
                : DlssRREditorHostRuntime.AppliedQuality;
            m_Preset = DlssRREditorHostSettings.HasPreset
                ? DlssRREditorHostSettings.Preset
                : DlssRREditorHostRuntime.AppliedPreset;
            m_InputWidth = DlssRREditorHostSettings.InputWidth;
            m_InputHeight = DlssRREditorHostSettings.InputHeight;
            m_Loaded = true;
        }

        bool ValidateInputs(out string problem)
        {
            problem = null;
            const int min = DlssRREditorHostSettings.MinOutput;
            const int max = DlssRREditorHostSettings.MaxOutput;
            bool gameView = m_Display == DlssRRHostDisplayMode.GameView;
            if (!gameView && (m_OutputWidth < min || m_OutputWidth > max || m_OutputHeight < min || m_OutputHeight > max))
                problem = $"Output size must be in {min}..{max}.";
            else if (!gameView && ((m_OutputWidth & 1) != 0 || (m_OutputHeight & 1) != 0))
                problem = "Output width and height must be even.";
            else if ((m_InputWidth == 0) != (m_InputHeight == 0))
                problem = "Input width and height must both be 0 (SDK optimal) or both be set.";
            else if (m_InputWidth != 0 &&
                (m_InputWidth < min || m_InputHeight < min || (m_InputWidth & 1) != 0 || (m_InputHeight & 1) != 0 ||
                 (!gameView && (m_InputWidth > m_OutputWidth || m_InputHeight > m_OutputHeight))))
                problem = gameView
                    ? "Input size must be even and at least 64; input width and height must not exceed the Game View output."
                    : "Input size must be even, at least 64, and no larger than the output size.";
            else if (!gameView && m_InputWidth != 0 &&
                !DLSSRRRuntimeService.IsSoftwareDrsPinnable((uint)m_OutputWidth, (uint)m_OutputHeight,
                    (uint)m_InputWidth, (uint)m_InputHeight))
                problem = "Input size cannot be pinned with software DRS for this output; keep the input aspect close to the output.";
            return problem == null;
        }

        void Apply()
        {
            if (!ValidateInputs(out var problem))
            {
                m_Notice = problem;
                return;
            }
            m_Notice = "Restarting RR host with the requested settings...";
            DlssRREditorHostRuntime.ApplySettings(m_OutputWidth, m_OutputHeight, m_Quality, m_Preset,
                m_InputWidth, m_InputHeight, m_Display);
        }

        static string Shorten(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int newline = text.IndexOfAny(new[] { '\r', '\n' });
            if (newline >= 0) text = text.Substring(0, newline);
            return text.Length > 150 ? text.Substring(0, 150) + "..." : text;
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
            else if (m_InputWidth > 0 && m_InputHeight > 0 && m_OutputWidth > 0)
                text.Append($" | Input {m_InputWidth}x{m_InputHeight} ({m_OutputWidth / (float)m_InputWidth:F2}x)");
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
            minSize = gameView ? new Vector2(440f, 130f) : new Vector2(1000f, 500f);
            GUILayout.BeginArea(new Rect(8f, 6f, Mathf.Max(160f, position.width - 16f), ToolbarHeight - 8f));
            GUILayout.BeginHorizontal();
            GUILayout.Label("Display", GUILayout.Width(50f));
            m_Display = (DlssRRHostDisplayMode)EditorGUILayout.EnumPopup(m_Display, GUILayout.Width(126f));
            GUILayout.Space(8f);
            if (!gameView)
            {
                GUILayout.Label("Output", GUILayout.Width(46f));
                m_OutputWidth = EditorGUILayout.IntField(m_OutputWidth, GUILayout.Width(58f));
                GUILayout.Label("x", GUILayout.Width(10f));
                m_OutputHeight = EditorGUILayout.IntField(m_OutputHeight, GUILayout.Width(58f));
                GUILayout.Space(8f);
            }
            GUILayout.Label("Quality", GUILayout.Width(48f));
            m_Quality = (DlssRRQualityMode)EditorGUILayout.EnumPopup(m_Quality, GUILayout.Width(gameView ? 96f : 112f));
            GUILayout.Space(8f);
            GUILayout.Label("Preset", GUILayout.Width(44f));
            m_Preset = (DlssRRPreset)EditorGUILayout.EnumPopup(m_Preset, GUILayout.Width(gameView ? 76f : 84f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Input", GUILayout.Width(46f));
            m_InputWidth = EditorGUILayout.IntField(m_InputWidth, GUILayout.Width(58f));
            GUILayout.Label("x", GUILayout.Width(10f));
            m_InputHeight = EditorGUILayout.IntField(m_InputHeight, GUILayout.Width(58f));
            if (!gameView)
                GUILayout.Label("(0 = SDK optimal)", EditorStyles.miniLabel, GUILayout.Width(112f));
            GUILayout.Space(8f);
            if (GUILayout.Button("Optimal", GUILayout.Width(72f)))
            {
                m_InputWidth = 0;
                m_InputHeight = 0;
                m_Notice = null;
            }
            if (GUILayout.Button("Apply & Restart", GUILayout.Width(116f))) Apply();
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
