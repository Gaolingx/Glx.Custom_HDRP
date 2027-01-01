#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.IO;
using System.Linq;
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
    internal static class DlssRREditorHostSettings
    {
        internal const string Prefix = "Glx.DLSSRR.EditorHost.";

        public static bool InfoQueueLogging
        {
            get => EditorPrefs.GetBool(Prefix + "InfoQueueLogging", false);
            set => EditorPrefs.SetBool(Prefix + "InfoQueueLogging", value);
        }
    }

    internal static partial class DlssRREditorHostRuntime
    {
        const string FollowPipelinePath = "Tools/DLSS-RR/Ray Reconstruction/Follow Pipeline Asset";
        const string InfoQueueLoggingPath = "Tools/DLSS-RR/Ray Reconstruction/Log D3D12 InfoQueue";
        static readonly string[] InfoQueueLoggingForceFlags =
            { "-glxRRReleaseInfoQueueProbe", "-glxRRLocalEditorHost" };
        const int PendingStatus = 8;
        const int UnavailableStatus = 1;
        const int MinGameViewDimension = 64;
        const double StartupDeadlineSeconds = 45;
        const double StopDeadlineSeconds = 20;
        const string ResumeAfterReloadKey = "Glx.DLSSRR.ResumeEditorHost";
        const string LeavingPlay = "leaving Play Mode";
        const string NativeSessionQuarantinedKey = "Glx.DLSSRR.NativeSessionQuarantined";
        const string RrRetirementUnverifiedKey = "Glx.DLSSRR.RrRetirementUnverified";
        const string NativeLeaseTexturesKey = "Glx.DLSSRR.NativeLeaseRenderTextures";
        const double RecoveryDeadlineSeconds = 30;

        static IEnumerator s_Run;
        static DlssRREditorRegistrationBackend s_Backend;
        static EditorRecoveryContext s_Recovery;
        static object s_SrRetirementFence;
        static string s_StopReason;
        static bool s_ReloadLocked, s_QuitRequested, s_ExitPlayRequested, s_StartAfterStop;
        static bool s_ReloadRequested, s_CompilationFailed, s_SrFenceSdkIssued;
        static bool s_LastPipelineAllowsRR, s_WaitingForSrRetirement, s_FrameDebuggerBlocked;
        static double s_NextFdRetryTime;
        static int s_SdkUnloadStatus = -1;
        static bool s_SdkRetiredWithResidentNgx;
        static string s_CleanupError;

        public static bool Active => s_Run != null;
        public static string State { get; private set; } = "Idle";
        public static string Error { get; private set; }
        public static string HostLogDirectory { get; private set; }
        public static int SuccessfulFrames { get; private set; }
        public static int SdkStopStatus { get; private set; } = -1;
        public static ulong SdkStartTarget { get; private set; }
        public static ulong SdkStopFenceTarget { get; private set; }
        public static ulong SdkStopFenceCompleted { get; private set; }
        public static int PresentRestoreStatus { get; private set; } = -1;
        public static int HostResetStatus { get; private set; } = -1;

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            ClearLegacyDisplayPreferences();
            bool retirementUnverified = SessionState.GetBool(NativeSessionQuarantinedKey, false) ||
                SessionState.GetBool(RrRetirementUnverifiedKey, false);
            if (retirementUnverified)
                RrHostRetirementFence.QuarantineEditorSession();
            else if (RrHostRetirementFence.HasOrphanedEditorReservation && RrHostRetirementFence.BeginEditorRecovery())
                StartEditorRecovery();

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

        static void ClearLegacyDisplayPreferences()
        {
            EditorPrefs.DeleteKey(DlssRREditorHostSettings.Prefix + "Display");
            EditorPrefs.DeleteKey(DlssRREditorHostSettings.Prefix + "OutputWidth");
            EditorPrefs.DeleteKey(DlssRREditorHostSettings.Prefix + "OutputHeight");
        }

        static HDRenderPipelineAsset ActivePipeline() =>
            (QualitySettings.renderPipeline ?? GraphicsSettings.currentRenderPipeline) as HDRenderPipelineAsset;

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
            backend = new DeferredBackend();
            return true;
        }

        static void WatchPipeline()
        {
            bool allows = Application.isPlaying && EditorApplication.isPlayingOrWillChangePlaymode &&
                PipelineAllowsRR() && DlssRRUserSettings.FollowPipelineAsset;
            if (!allows)
            {
                s_WaitingForSrRetirement = false;
                s_FrameDebuggerBlocked = false;
                if (s_LastPipelineAllowsRR)
                    RequestStop("RR is no longer requested");
            }
            else if (!s_LastPipelineAllowsRR)
                StartIfAllowed();
            else if (s_FrameDebuggerBlocked && !UnityEngine.FrameDebugger.enabled)
            {
                double now = EditorApplication.timeSinceStartup;
                if (State == "Running")
                    s_FrameDebuggerBlocked = false;
                else if (!EditorApplication.isPaused && !Active && now >= s_NextFdRetryTime)
                {
                    s_NextFdRetryTime = now + 1.0;
                    StartIfAllowed();
                }
                else if (!EditorApplication.isPaused && Active && State == "ClassicFallback" && now >= s_NextFdRetryTime)
                {
                    // Registration can give up while Frame Debugger's editor pause is still active;
                    // restart once rendering resumes instead of leaving RR parked in Classic fallback.
                    s_NextFdRetryTime = now + 3.0;
                    s_StartAfterStop = true;
                    RequestStop("Frame Debugger closed; retrying RR");
                }
            }
            else if (s_WaitingForSrRetirement && DlssSREditorHost.RrHandoffState != SrTransitionState.DrainingSafe &&
                RrHostRetirementFence.State == SrTransitionState.Ready)
                StartIfAllowed();
            if (allows && UnityEngine.FrameDebugger.enabled)
                s_FrameDebuggerBlocked = true;
            s_LastPipelineAllowsRR = allows;
        }

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                s_FrameDebuggerBlocked = false;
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
            if (!Active) return true;
            s_QuitRequested = true;
            s_StartAfterStop = false;
            RequestStop("Editor quit requested");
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
                Debug.LogWarning("[Glx.DLSSRR][RR] Follow Pipeline Asset saved, but the active runtime mode stayed unchanged (command-line configuration may lock it).");
            if (!follow)
            {
                RequestStop("Follow Pipeline Asset disabled");
                Debug.Log("[Glx.DLSSRR][RR] RR is globally disabled in the Editor. Volume settings were not changed.");
                return;
            }
            if (EditorApplication.isPlaying) StartIfAllowed();
            else Debug.Log("[Glx.DLSSRR][RR] RR follows the active HDRP pipeline asset.");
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
            if (!force && !Active) return;
            try
            {
                CheckNative(glx_rr_editor_host_set_info_queue_logging(
                    DlssRREditorHostSettings.InfoQueueLogging ? 1u : 0u), "configure InfoQueue logging");
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Glx.DLSSRR][RR] Could not apply InfoQueue logging setting: " + error.Message);
            }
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
                Debug.LogWarning("[Glx.DLSSRR][RR] Restart the Editor before using RR again: the previous native session did not retire safely.");
                return;
            }
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                Debug.LogWarning("[Glx.DLSSRR][RR] Editor RR requires a graphical Windows D3D12 session (set Windows Graphics API to D3D12 or launch the Editor with -force-d3d12); falling back to Classic.");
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
                Debug.LogWarning("[Glx.DLSSRR][RR] Editor RR host not started: SR retirement could not be verified. Restart the Editor before switching features.");
                return;
            }
            var plugins = Path.Combine(Application.dataPath, "Plugins/Glx.DLSSRR/x86_64");
            foreach (var name in new[] { "GlxDLSSRREditorHost.dll", "sl.interposer.dll", "sl.common.dll", "sl.dlss_d.dll", "nvngx_dlssd.dll", "NvLowLatencyVk.dll" })
            {
                if (File.Exists(Path.Combine(plugins, name))) continue;
                Debug.LogWarning($"[Glx.DLSSRR][RR] Missing {name} in the local RR plugin directory; falling back to Classic.");
                return;
            }
            var pipeline = ActivePipeline();
            if (!pipeline || !pipeline.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction ||
                !pipeline.currentPlatformRenderPipelineSettings.allowDLSSRRPresent)
            {
                Debug.LogWarning("[Glx.DLSSRR][RR] Active HDRP pipeline asset does not allow DLSS Ray Reconstruction and Present; falling back to Classic.");
                return;
            }
            if (UnityEngine.FrameDebugger.enabled)
            {
                s_FrameDebuggerBlocked = true;
                Debug.LogWarning("[Glx.DLSSRR][RR] Frame Debugger is enabled; RR host cannot run and falls back to Classic until Frame Debugger is closed.");
                return;
            }
            DLSSRRRuntimeService.EnsureEditorService();
            var service = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            if (service == null)
            {
                Debug.LogWarning("[Glx.DLSSRR][RR] Runtime RR service is unavailable; falling back to Classic.");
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
                Debug.LogWarning("[Glx.DLSSRR][RR] Editor RR host not started: RR is not requested (a CLI mode lock or runtime override may block it).");
                return;
            }
            var requirements = service.Support.Requirements;
            if ((requirements.PresetMask & 0xF) != 0xF)
                service.SetRendererRequirements(new DlssRRRequirements(requirements.MinWidth, requirements.MinHeight,
                    requirements.MaxWidth, requirements.MaxHeight, 0xF, requirements.ModeMask));
            s_SrRetirementFence ??= RrHostRetirementFence.Begin();
            if (s_SrRetirementFence == null || RrHostRetirementFence.State == SrTransitionState.UnknownOrFaulted)
            {
                bool faulted = RrHostRetirementFence.State == SrTransitionState.UnknownOrFaulted;
                s_WaitingForSrRetirement = !faulted;
                Debug.LogWarning(faulted
                    ? "[Glx.DLSSRR][RR] Editor RR host not started: the previous RR Streamline session retirement is faulted or unverified. Restart the Editor before retrying."
                    : "[Glx.DLSSRR][RR] Editor RR host not started: the previous Streamline session is still draining or its reservation is held.");
                return;
            }
            ApplyNativeInfoQueueLogging(true);
            HostResetStatus = PresentRestoreStatus = 0;

            Error = s_CleanupError = null;
            State = "Starting";
            HostLogDirectory = null;
            SuccessfulFrames = 0;
            SdkStartTarget = SdkStopFenceTarget = SdkStopFenceCompleted = 0;
            SdkStopStatus = s_SdkUnloadStatus = -1;
            PresentRestoreStatus = HostResetStatus = -1;
            s_SdkRetiredWithResidentNgx = false;
            s_StopReason = null;
            s_SrFenceSdkIssued = false;
            StartRun(new GameViewSession(pipeline, service, plugins).Run());
        }

        static void StartRun(IEnumerator run)
        {
            if (s_SrRetirementFence == null) return;
            EditorApplication.LockReloadAssemblies();
            s_ReloadLocked = true;
            s_Run = run;
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            if (s_Run == null) return;
            try
            {
                if (EditorApplication.isCompiling) OnCompilationStarted();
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
                catch (Exception cleanup) { s_CleanupError = (s_CleanupError ?? string.Empty) + " Run cleanup: " + cleanup.Message; }
            }
            bool hostRestored = HostResetStatus == 0 && PresentRestoreStatus == 0 && string.IsNullOrEmpty(s_CleanupError);
            bool retired = hostRestored && (!s_SrFenceSdkIssued ||
                (SdkStopStatus == 0 && SdkStopFenceTarget != 0 && (s_SdkUnloadStatus == 0 || s_SdkRetiredWithResidentNgx)));
            RrHostRetirementFence.Complete(s_SrRetirementFence, retired,
                s_SrFenceSdkIssued ? (bool?)s_SdkRetiredWithResidentNgx : null);
            if (!hostRestored)
                SessionState.SetBool(NativeSessionQuarantinedKey, true);
            if (!retired)
                SessionState.SetBool(RrRetirementUnverifiedKey, true);
            s_SrRetirementFence = null;
            s_SrFenceSdkIssued = false;

            Error = error?.ToString();
            if (string.IsNullOrEmpty(Error) && !string.IsNullOrEmpty(s_CleanupError)) Error = s_CleanupError;
            State = string.IsNullOrEmpty(Error) ? "Stopped" : "Failed";
            UnlockReload();

            if (!string.IsNullOrEmpty(Error)) Debug.LogError("[Glx.DLSSRR][RR] Editor RR host failed: " + Error);
            else Debug.Log($"[Glx.DLSSRR][RR] Editor RR host stopped after {SuccessfulFrames} successful RR frame(s).");
            if (s_QuitRequested)
            {
                s_QuitRequested = false;
                Debug.Log("[Glx.DLSSRR][RR] Editor RR shutdown finished. Close the Editor again to quit.");
            }
            if (s_ExitPlayRequested)
            {
                s_ExitPlayRequested = false;
                if (HostResetStatus == 0 && PresentRestoreStatus == 0)
                {
                    if (CanStopAndExitPlayMode()) EditorApplication.ExitPlaymode();
                }
                else Debug.LogWarning("[Glx.DLSSRR][RR] RR did not retire safely; automatic Play Mode exit was cancelled.");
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
    }
}
#endif
