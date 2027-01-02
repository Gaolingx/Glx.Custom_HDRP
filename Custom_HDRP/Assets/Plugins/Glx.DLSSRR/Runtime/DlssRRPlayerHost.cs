#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.Rendering;

namespace Glx.DLSSRR.Runtime
{
    // Pipeline-asset driven Player host. Present is routed through Unity's own swapchain.
    internal static class DlssRRPlayerHost
    {
        internal const string InfoQueueFlag = "-glxRRInfoQueue";
        static bool s_Requested;
        static bool s_LogicalSessionActiveOrAttaching;
        internal static DlssRRPlayerHostRunner s_Runner;

        internal sealed class DeferredBackend : IDlssRRBackend
        {
            static bool NotReady(out int failureCode, out string reason)
            {
                failureCode = (int)RRResult.Pending;
                reason = "RR Player host is initializing.";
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

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Initialize()
        {
            s_Requested = false;
            s_LogicalSessionActiveOrAttaching = false;
            s_Runner = null;
            DlssRRBackendRegistry.RegisterProvider(ProvideBackend);
        }

        internal static bool PlatformSupported => Application.platform == RuntimePlatform.WindowsPlayer &&
            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;

        internal static bool IsLogicalSessionActiveOrAttaching => s_LogicalSessionActiveOrAttaching;

        internal static void SetLogicalSessionActiveOrAttaching(bool value) => s_LogicalSessionActiveOrAttaching = value;

        internal static bool HasArgument(string flag)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; ++i)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static object ActivePipelineSettings()
        {
            var asset = QualitySettings.renderPipeline ?? GraphicsSettings.currentRenderPipeline;
            if (!asset) return null;
            var property = asset.GetType().GetProperty("currentPlatformRenderPipelineSettings",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return property?.GetValue(asset);
        }

        internal static object ActivePipelineFieldValue(string name)
        {
            var settings = ActivePipelineSettings();
            if (settings == null) return null;
            var field = settings.GetType().GetField(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return field?.GetValue(settings);
        }

        static bool ActivePipelineField(string name) =>
            ActivePipelineFieldValue(name) is bool allowed && allowed;

        internal static bool ActivePipelineAllowsRR() =>
            ActivePipelineField("allowDLSSRayReconstruction") && ActivePipelineField("allowDLSSRRPresent");

        internal static void ApplyPipelineSettings(DLSSRRRuntimeService service)
        {
            if (service == null) return;
            service.SetPipelineAllowsRayReconstruction(ActivePipelineField("allowDLSSRayReconstruction"));
        }

        internal static string PluginDirectory => Path.Combine(Application.dataPath, "Plugins/x86_64");

        internal static bool SupervisionPluginsPresent(out string missing)
        {
            foreach (var name in new[] { "GlxDLSSRR.dll", "sl.interposer.dll", "sl.common.dll",
                "sl.dlss.dll", "sl.dlss_d.dll", "nvngx_dlss.dll", "nvngx_dlssd.dll", "NvLowLatencyVk.dll" })
            {
                if (File.Exists(Path.Combine(PluginDirectory, name))) continue;
                missing = name;
                return false;
            }
            missing = null;
            return true;
        }

        internal static bool PluginsPresent(out string missing) => SupervisionPluginsPresent(out missing);

        static bool ProvideBackend(DlssRRConfiguration configuration, out IDlssRRBackend backend, out string reason)
        {
            backend = null;
            reason = string.Empty;
            if (Application.platform != RuntimePlatform.WindowsPlayer ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                reason = "RR Player host requires Windows D3D12.";
                return false;
            }
            bool requested = HasArgument("-glxRRMode=RayReconstruction") ||
                (configuration != null && configuration.mode == DlssRRRequestedMode.RayReconstruction) ||
                DlssRRUserSettings.ResolveRayReconstructionRequested(ActivePipelineAllowsRR());
            if (!requested)
            {
                reason = "RR is not requested by the HDRP pipeline asset or the Follow Pipeline Asset local setting.";
                return false;
            }
            if (!SupervisionPluginsPresent(out var missing))
            {
                reason = $"Missing {missing} in the local RR Player plugin directory.";
                return false;
            }
            s_Requested = true;
            backend = new DeferredBackend();
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartAfterSceneLoad()
        {
            if (s_Runner != null) return;
            if (!PlatformSupported)
            {
                Debug.Log("[Glx.DLSSRR][RR] RR Player supervisor not started: requires Windows Player on D3D12.");
                return;
            }
            if (!SupervisionPluginsPresent(out var missing))
            {
                Debug.LogWarning($"[Glx.DLSSRR][RR] RR Player supervisor not started: missing {missing}; staying on Classic.");
                return;
            }
            var host = new GameObject("Glx DLSS-RR Player Host") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);
            s_Runner = host.AddComponent<DlssRRPlayerHostRunner>();
        }
    }

    public sealed class DlssRRPlayerHostRunner : MonoBehaviour
    {
        DLSSRRRuntimeService service;
        DlssRREditorRegistrationBackend backend;
        Camera camera;
        UnityEngine.SceneManagement.Scene activeScene;
        int cameraId, targetWidth, targetHeight;
        int lastAdmittedFrame = -1;
        ulong lastTarget, lastBoundary;
        int? lastSdkResult;
        int successfulFrames;
        ulong generation;
        bool registered, executionBegun, installedBackend;
        bool layoutDeferred, quitRequested, quitDrained, quarantined;
        double quitFirstRequestedAt = -1;
        object srRetirementFence;
        string state = "Idle";
        string stopReason;
        PlayerRrInputLayoutKey inputLayoutKey;
        bool leaseRetirementVerified = true, featureStoppedOk = true;

        void Awake()
        {
            Application.wantsToQuit += OnWantsToQuit;
        }

        void Update()
        {
            service = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            if (service != null)
            {
                try { DlssRRPlayerHost.ApplyPipelineSettings(service); }
                catch (Exception) { }
            }
        }

        bool OnWantsToQuit()
        {
            if (quitDrained) return true;
            double now = Time.realtimeSinceStartupAsDouble;
            if (quitFirstRequestedAt < 0) quitFirstRequestedAt = now;
            quitRequested = true;
            Stop("application quit");
            bool runnerStopped = quarantined || state == "Quarantined" ||
                RrHostRetirementFence.State == SrTransitionState.UnknownOrFaulted;
            if (!PlayerQuitDrainPolicy.ShouldVetoQuit(runnerStopped, now - quitFirstRequestedAt,
                    PlayerJointConstants.LogicalAttachTimeoutSeconds))
            {
                quitDrained = true;
                Application.wantsToQuit -= OnWantsToQuit;
                return true;
            }
            return false;
        }

        void FinishQuit()
        {
            if (quitDrained) return;
            quitDrained = true;
            Application.wantsToQuit -= OnWantsToQuit;
            Application.Quit();
        }

        void Stop(string reason)
        {
            if (stopReason == null) stopReason = reason;
            if (backend != null)
            {
                try { backend.StopExecutionAdmission(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR][RR] Player host stop admission: " + error.Message); }
            }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        void ResetIterationFields()
        {
            backend = null;
            camera = null;
            cameraId = targetWidth = targetHeight = 0;
            lastAdmittedFrame = -1;
            lastTarget = lastBoundary = 0;
            lastSdkResult = null;
            successfulFrames = 0;
            generation = 0;
            registered = executionBegun = installedBackend = layoutDeferred = false;
            leaseRetirementVerified = featureStoppedOk = true;
            stopReason = null;
            inputLayoutKey = default;
        }

        static PlayerRrInputLayoutKey ReadInputLayoutKey(DLSSRRRuntimeService rrService)
        {
            int resolutionMode = 0, resolutionPreset = 0;
            float customScale = 0f;
            if (DlssRRPlayerHost.ActivePipelineFieldValue("dlssResolutionMode") is Enum modeValue)
                resolutionMode = Convert.ToInt32(modeValue);
            if (DlssRRPlayerHost.ActivePipelineFieldValue("dlssResolutionPreset") is Enum presetValue)
                resolutionPreset = Convert.ToInt32(presetValue);
            if (DlssRRPlayerHost.ActivePipelineFieldValue("dlssResolutionCustomScale") is float scaleValue)
                customScale = scaleValue;
            return new PlayerRrInputLayoutKey(rrService.RequestedQuality, rrService.RequestedPreset,
                resolutionMode, resolutionPreset, customScale);
        }

        bool InputLayoutDirty => PlayerJointHandoffPolicy.InputLayoutChanged(inputLayoutKey, ReadInputLayoutKey(service));

        bool QuitOrFaulted => quitRequested || quarantined || RrHostRetirementFence.State == SrTransitionState.UnknownOrFaulted;

        PlayerJointHandoffInputs BuildInputs(bool ownsFence)
        {
            service = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            bool rrFenceReady = RrHostRetirementFence.State == SrTransitionState.Ready;
            return new PlayerJointHandoffInputs
            {
                PlatformSupported = DlssRRPlayerHost.PlatformSupported,
                PipelineAllowsRr = DlssRRPlayerHost.ActivePipelineAllowsRR(),
                RrRequested = service != null && ReferenceEquals(DlssRRServiceRegistry.Service, service) &&
                    service.RequestedMode == DlssRRRequestedMode.RayReconstruction,
                RrActiveOrAttaching = DlssRRPlayerHost.IsLogicalSessionActiveOrAttaching,
                ServiceAvailable = service != null && ReferenceEquals(DlssRRServiceRegistry.Service, service),
                PipelineAllowsSr = DlssSRPlayerHost.ActivePipelineAllowsSR(),
                FenceReady = rrFenceReady,
                RrOwnsFence = ownsFence && srRetirementFence != null,
                JointFaulted = PlayerStreamlineJointSession.Faulted,
                SrLogicalSessionActive = DlssSRPlayerHost.IsLogicalSessionActive,
                BlocksRrHost = NativeSR.BlocksRrHost
            };
        }

        bool WantsRrNow()
        {
            return !QuitOrFaulted && PlayerJointHandoffPolicy.WantsRr(BuildInputs(srRetirementFence != null));
        }

        IEnumerator Start()
        {
            while (!quitDrained)
            {
                ResetIterationFields();
                if (quarantined || RrHostRetirementFence.State == SrTransitionState.UnknownOrFaulted)
                {
                    state = "Quarantined";
                    break;
                }
                if (quitRequested)
                {
                    FinishQuit();
                    yield break;
                }
                if (!WantsRrNow())
                {
                    state = "Idle";
                    DlssRRPlayerHost.SetLogicalSessionActiveOrAttaching(false);
                    yield return null;
                    continue;
                }

                state = "Attaching";
                DlssRRPlayerHost.SetLogicalSessionActiveOrAttaching(true);
                Exception outerFailure = null, sessionFailure = null, cleanupFailure = null;

                var attach = AttachContext();
                yield return Drive(attach, e => outerFailure = e);
                if (srRetirementFence != null && !m_AttachCancelled)
                {
                    var run = RunLogicalSession();
                    yield return Drive(run, e => sessionFailure = e);
                }

                if (backend != null || srRetirementFence != null)
                {
                    var cleanup = Cleanup();
                    yield return Drive(cleanup, e => cleanupFailure = e);
                }

                bool verified = leaseRetirementVerified && featureStoppedOk && cleanupFailure == null;
                if (srRetirementFence != null)
                {
                    RrHostRetirementFence.Complete(srRetirementFence, verified);
                    srRetirementFence = null;
                }
                DlssRRPlayerHost.SetLogicalSessionActiveOrAttaching(false);

                if (!verified)
                {
                    Quarantine($"leaseVerified={leaseRetirementVerified}, featureStopped={featureStoppedOk}, " +
                        $"detail={cleanupFailure?.Message ?? sessionFailure?.Message ?? stopReason}");
                    yield break;
                }

                string reason = stopReason ?? sessionFailure?.Message ?? outerFailure?.Message ?? "complete";
                Debug.Log($"[Glx.DLSSRR][RR] Player RR logical session stopped: {reason} ({successfulFrames} RR frames).");
                if (quitRequested)
                {
                    FinishQuit();
                    yield break;
                }
                if (sessionFailure != null || outerFailure != null || layoutDeferred || (stopReason != null && stopReason.Contains("output")))
                    yield return new WaitForSecondsRealtime((float)PlayerJointConstants.HostRetryBackoffSeconds);
                else
                    yield return null;
            }
            DlssRRPlayerHost.SetLogicalSessionActiveOrAttaching(false);
        }

        bool m_AttachCancelled;

        IEnumerator AttachContext()
        {
            m_AttachCancelled = false;
            state = "WaitingFence";
            double fenceDeadline = Time.realtimeSinceStartup + PlayerJointConstants.LogicalAttachTimeoutSeconds;
            while (!quitRequested)
            {
                if (!PlayerJointHandoffPolicy.WantsRr(BuildInputs(false)))
                {
                    m_AttachCancelled = true;
                    yield break;
                }
                if (RrHostRetirementFence.State == SrTransitionState.Ready && !NativeSR.BlocksRrHost)
                    break;
                if (Time.realtimeSinceStartup >= fenceDeadline)
                {
                    layoutDeferred = true;
                    stopReason = "waited for SR/retirement handoff fence";
                    m_AttachCancelled = true;
                    yield break;
                }
                yield return null;
            }
            if (quitRequested) { m_AttachCancelled = true; yield break; }

            state = "EnsuringJointSdk";
            Exception ensureError = null;
            var ensure = PlayerStreamlineJointSession.EnsureStarted(DlssRRPlayerHost.PluginDirectory);
            while (true)
            {
                bool moved;
                try { moved = ensure.MoveNext(); }
                catch (Exception error) { ensureError = error; break; }
                if (!moved) break;
                yield return ensure.Current;
            }
            (ensure as IDisposable)?.Dispose();
            if (ensureError != null)
            {
                layoutDeferred = true;
                throw new InvalidOperationException("Joint Streamline cold start failed: " + ensureError.Message);
            }

            if (PlayerStreamlineJointSession.Faulted || !PlayerStreamlineJointSession.IsReady(out ulong gen))
            {
                m_AttachCancelled = true;
                if (PlayerStreamlineJointSession.Faulted) layoutDeferred = true;
                stopReason ??= "joint session not ready";
                yield break;
            }
            generation = gen;

            srRetirementFence = RrHostRetirementFence.Begin();
            if (srRetirementFence == null)
            {
                layoutDeferred = true;
                stopReason = "retirement fence claim deferred";
                m_AttachCancelled = true;
            }
        }

        IEnumerator RunLogicalSession()
        {
            Debug.Log("[Glx.DLSSRR][RR] Player RR logical session attaching on joint Streamline session.");
            state = "WaitingForCamera";
            double cameraDeadline = Time.realtimeSinceStartup + PlayerJointConstants.LogicalAttachTimeoutSeconds;
            while ((camera = Camera.main) == null || !camera.isActiveAndEnabled)
            {
                if (stopReason != null || !WantsRrNow()) { stopReason ??= "attach cancelled"; yield break; }
                if (Time.realtimeSinceStartup >= cameraDeadline)
                {
                    layoutDeferred = true;
                    stopReason = "no active MainCamera";
                    yield break;
                }
                yield return null;
            }
            yield return null;
            camera = Camera.main;
            if (!camera || !camera.isActiveAndEnabled) { layoutDeferred = true; stopReason = "camera changed"; yield break; }
            if (!WantsRrNow()) { stopReason = "RR request withdrawn"; yield break; }

            targetWidth = camera.pixelWidth;
            targetHeight = camera.pixelHeight;
            if (targetWidth < 64 || targetHeight < 64 || (targetWidth & 1) != 0 || (targetHeight & 1) != 0)
            {
                layoutDeferred = true;
                stopReason = $"output {targetWidth}x{targetHeight} must be even and at least 64";
                Debug.Log($"[Glx.DLSSRR][RR] Player RR deferred to Classic: {stopReason}");
                yield break;
            }
            activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            cameraId = camera.GetInstanceID();

            service = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            generation = PlayerStreamlineJointSession.DeviceGeneration;
            NativeRREditorHost.glx_rr_editor_host_set_info_queue_logging(
                DlssRRPlayerHost.HasArgument(DlssRRPlayerHost.InfoQueueFlag) ? 1u : 0u);

            backend = DlssRREditorRegistrationBackend.BeginExecution(generation);
            executionBegun = true;
            if (!service.TryInstallBackend(backend, out var installReason))
            {
                layoutDeferred = true;
                stopReason = "install backend deferred: " + installReason;
                yield break;
            }
            installedBackend = true;
            var requirements = service.Support.Requirements;
            if ((requirements.PresetMask & 0xF) != 0xF)
                service.SetRendererRequirements(new DlssRRRequirements(requirements.MinWidth, requirements.MinHeight,
                    requirements.MaxWidth, requirements.MaxHeight, 0xF, requirements.ModeMask));
            ResetHDCamera(camera);
            service.RequestResetHistory(cameraId);
            inputLayoutKey = ReadInputLayoutKey(service);

            void DrainReadyReceipts()
            {
                while (backend.TryFinishExecution(out var receipt))
                {
                    lastTarget = Math.Max(lastTarget, receipt.target);
                    lastBoundary = Math.Max(lastBoundary, receipt.boundary);
                    lastSdkResult = receipt.sdkResult;
                    bool ok = receipt.outcome == DlssRRExecutionOutcome.Success && receipt.sdkResult == 0 &&
                        receipt.handoffAccepted;
                    bool nonFatalFallback = receipt.outcome == DlssRRExecutionOutcome.SpatialFallback && receipt.sdkResult == 0;
                    if (!ok)
                        service.ReportCameraState(cameraId, DlssRRActiveMode.Off, DlssRRAvailability.Faulted,
                            receipt.outcome == DlssRRExecutionOutcome.Success
                                ? DlssRRExecutionOutcome.SpatialFallback : receipt.outcome,
                            receipt.failure, string.Empty);
                    Require(ok || nonFatalFallback,
                        $"Player RR execution failed: outcome={receipt.outcome} sdkResult={receipt.sdkResult} " +
                        $"failure={receipt.failure} handoffAccepted={receipt.handoffAccepted}");
                    if (ok)
                    {
                        ++successfulFrames;
                        if (successfulFrames == 1)
                            Debug.Log($"[Glx.DLSSRR][RR] Player RR first frame delivered: frame={receipt.frame} " +
                                $"target={receipt.target} boundary={receipt.boundary} preExposure={receipt.preExposure} reset={receipt.reset}");
                    }
                }
            }

            bool backpressureWarned = false;
            backend.AdmitPipelineFrame = rendered =>
            {
                if (rendered != camera || stopReason != null) return false;
                if (InputLayoutDirty)
                {
                    Stop("input layout changed");
                    return false;
                }
                if (rendered.pixelWidth != targetWidth || rendered.pixelHeight != targetHeight)
                {
                    Stop("output resolution changed");
                    return false;
                }
                backend.PruneExpiredAdmissions((uint)Time.frameCount);
                if (Time.frameCount <= lastAdmittedFrame)
                    return backend.IsPipelineFrameAdmitted(unchecked((uint)cameraId), (uint)Time.frameCount);
                var backpressure = System.Diagnostics.Stopwatch.StartNew();
                while (backend.InFlightWindowFull)
                {
                    DrainReadyReceipts();
                    if (!backend.InFlightWindowFull) break;
                    if (backpressure.Elapsed.TotalSeconds >= 0.1)
                    {
                        if (!backpressureWarned)
                        {
                            backpressureWarned = true;
                            Debug.LogWarning("[Glx.DLSSRR][RR] Player RR admission backpressure timed out; frame stays on Classic.");
                        }
                        return false;
                    }
                    System.Threading.Thread.Sleep(1);
                }
                if (stopReason != null) return false;
                lastAdmittedFrame = Time.frameCount;
                backend.AdmitNextPipelineFrame((uint)lastAdmittedFrame, unchecked((uint)cameraId));
                return true;
            };

            state = "Registering";
            double registerDeadline = Time.realtimeSinceStartup + PlayerJointConstants.LeaseRetirementTimeoutSeconds;
            while (!registered && stopReason == null)
            {
                if (quitRequested) { Stop("application quit"); break; }
                if (InputLayoutDirty) { Stop("input layout changed"); break; }
                DrainReadyReceipts();
                if (backend.TryFinishRegistration(out var registrationGeneration, out var registrationTicket,
                        out var registrationTarget, out var registrationCompleted))
                {
                    registered = true;
                    Require(registrationGeneration != 0 && registrationTicket != 0 && registrationTarget != 0 &&
                        registrationCompleted >= registrationTarget && registrationCompleted != ulong.MaxValue,
                        "Invalid Player RR registration fence receipt.");
                    var rrInput = ReadRRTargetSize(camera, targetWidth, targetHeight);
                    Debug.Log($"[Glx.DLSSRR][RR] Player RR config: display=GameView output={targetWidth}x{targetHeight} " +
                        $"input={rrInput.x}x{rrInput.y} quality={service.RequestedQuality} preset={service.RequestedPreset}");
                    Debug.Log($"[Glx.DLSSRR][RR] Player RR registered viewport={cameraId} generation={registrationGeneration} " +
                        $"ticket={registrationTicket} target={registrationTarget} completed={registrationCompleted}");
                    break;
                }
                if (Time.realtimeSinceStartup >= registerDeadline)
                {
                    layoutDeferred = true;
                    Stop("registration timed out; deferred to Classic");
                    break;
                }
                yield return null;
            }

            state = "Running";
            while (stopReason == null)
            {
                if (quitRequested || !Application.isPlaying) { Stop("application quit"); break; }
                if (PlayerStreamlineJointSession.Faulted) { Stop("joint session faulted"); break; }
                if (!registered) { Stop("registration did not complete"); break; }
                if (!WantsRrNow()) { Stop("logical detach: mode or handoff changed"); break; }
                if (InputLayoutDirty) { Stop("input layout changed"); break; }
                if (!camera || !camera.isActiveAndEnabled || Camera.main != camera) { Stop("camera changed"); break; }
                if (camera.pixelWidth != targetWidth || camera.pixelHeight != targetHeight) { Stop("output resolution changed"); break; }
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene() != activeScene) { Stop("active scene changed"); break; }
                DrainReadyReceipts();
                yield return null;
            }
        }

        IEnumerator Cleanup()
        {
            state = "Stopping";
            leaseRetirementVerified = true;
            if (backend != null)
            {
                backend.StopExecutionAdmission();
                backend.AdmitPipelineFrame = _ => false;
                try { backend.TrySubmitCancelledAllocationBoundary(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR][RR] Player RR fallback boundary: " + error.Message); }
                double drainDeadline = Time.realtimeSinceStartup + PlayerJointConstants.LeaseRetirementTimeoutSeconds;
                while ((backend.ExecutionAwaitingReceipt || backend.InFlightWindowCount != 0) &&
                    Time.realtimeSinceStartup < drainDeadline)
                {
                    try
                    {
                        while (backend.TryFinishExecution(out var final))
                        {
                            lastTarget = Math.Max(lastTarget, final.target);
                            lastBoundary = Math.Max(lastBoundary, final.boundary);
                        }
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning("[Glx.DLSSRR][RR] Player RR drain receipt: " + error.Message);
                        break;
                    }
                    if (!backend.ExecutionAwaitingReceipt && backend.InFlightWindowCount == 0) break;
                    yield return null;
                }
                if (backend.HasActiveRegistration && !registered)
                {
                    double deadline = Time.realtimeSinceStartup + PlayerJointConstants.LeaseRetirementTimeoutSeconds;
                    bool finishedReg = false;
                    while (Time.realtimeSinceStartup < deadline)
                    {
                        try
                        {
                            if (backend.TryFinishRegistration(out _, out _, out _, out _)) { finishedReg = true; break; }
                        }
                        catch (Exception error)
                        {
                            Debug.LogWarning("[Glx.DLSSRR][RR] Player RR registration drain: " + error.Message);
                            break;
                        }
                        yield return null;
                    }
                    if (!finishedReg && backend.HasActiveRegistration)
                        leaseRetirementVerified = false;
                }
                if (backend.HasActiveRegistration && lastTarget != 0 && leaseRetirementVerified)
                {
                    double deadline = Time.realtimeSinceStartup + PlayerJointConstants.LeaseRetirementTimeoutSeconds;
                    while (!backend.TrySubmitRelease() && Time.realtimeSinceStartup < deadline) yield return null;
                    bool retired = false;
                    while (Time.realtimeSinceStartup < deadline)
                    {
                        try
                        {
                            if (backend.TryFinishRetirement(out _, out var lastWork, out var releaseTarget, out var releaseCompleted))
                            {
                                Require(lastWork == lastTarget && releaseTarget > lastBoundary &&
                                    releaseCompleted >= releaseTarget && releaseCompleted != ulong.MaxValue,
                                    "Player RR release receipt did not cover the final executed frame.");
                                Debug.Log($"[Glx.DLSSRR][RR] Player RR release/retirement verified: lastWork={lastWork} " +
                                    $"target={releaseTarget} completed={releaseCompleted}");
                                retired = true;
                                break;
                            }
                        }
                        catch (Exception error)
                        {
                            Debug.LogWarning("[Glx.DLSSRR][RR] Player RR retirement: " + error.Message);
                            break;
                        }
                        yield return null;
                    }
                    leaseRetirementVerified = retired;
                }
                else if (backend.HasActiveRegistration)
                {
                    double deadline = Time.realtimeSinceStartup + PlayerJointConstants.LeaseRetirementTimeoutSeconds;
                    bool discarded = false;
                    while (!discarded && Time.realtimeSinceStartup < deadline)
                    {
                        try { discarded = backend.TryDiscardExecutionRegistration(); }
                        catch (Exception error)
                        {
                            Debug.LogWarning("[Glx.DLSSRR][RR] Player RR discard registration: " + error.Message);
                            break;
                        }
                        if (!discarded) yield return null;
                    }
                    leaseRetirementVerified = discarded;
                }
                leaseRetirementVerified &= !backend.HasActiveRegistration && !backend.ExecutionAwaitingReceipt;
            }

            featureStoppedOk = true;
            if (executionBegun || backend != null)
            {
                bool jointOk = PlayerStreamlineJointSession.IsReady(out _);
                if (jointOk && leaseRetirementVerified)
                {
                    if (executionBegun)
                    {
                        double endDeadline = Time.realtimeSinceStartup + PlayerJointConstants.JointFeatureStopTimeoutSeconds;
                        RRResult endStatus = NativeRREditorHost.glx_rr_editor_host_end_user_execution(generation);
                        while (endStatus == RRResult.Pending && Time.realtimeSinceStartup < endDeadline)
                        {
                            yield return null;
                            endStatus = NativeRREditorHost.glx_rr_editor_host_end_user_execution(generation);
                        }
                        if (endStatus != RRResult.Ok && endStatus != RRResult.Unavailable)
                        {
                            featureStoppedOk = false;
                            Debug.LogWarning($"[Glx.DLSSRR][RR] Player RR end_user_execution returned {endStatus}.");
                        }
                    }
                    if (featureStoppedOk)
                    {
                        var stopFeature = PlayerStreamlineJointSession.StopFeature(generation);
                        try
                        {
                            while (true)
                            {
                                bool moved = false;
                                Exception stepError = null;
                                try { moved = stopFeature.MoveNext(); }
                                catch (Exception error) { stepError = error; }
                                if (stepError != null)
                                {
                                    featureStoppedOk = false;
                                    Debug.LogWarning("[Glx.DLSSRR][RR] Player RR joint feature stop failed: " + stepError.Message);
                                    break;
                                }
                                if (!moved) break;
                                yield return stopFeature.Current;
                            }
                        }
                        finally { (stopFeature as IDisposable)?.Dispose(); }
                    }
                }
                else
                    featureStoppedOk = false;
            }

            if (backend != null) backend.AdmitPipelineFrame = null;
            backend = null;
            registered = false;
            executionBegun = false;
            if (service != null)
            {
                try { service.TryInstallBackend(new DlssRRPlayerHost.DeferredBackend(), out _); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR][RR] Player RR deferred backend restore: " + error.Message); }
            }
        }

        static IEnumerator Drive(IEnumerator routine, Action<Exception> onError)
        {
            if (routine == null) yield break;
            try
            {
                while (true)
                {
                    bool moved = false;
                    Exception stepError = null;
                    try { moved = routine.MoveNext(); }
                    catch (Exception error) { stepError = error; }
                    if (stepError != null) { onError(stepError); yield break; }
                    if (!moved) yield break;
                    yield return routine.Current;
                }
            }
            finally { (routine as IDisposable)?.Dispose(); }
        }

        void Quarantine(string reason)
        {
            quarantined = true;
            state = "Quarantined";
            if (srRetirementFence != null)
            {
                RrHostRetirementFence.Complete(srRetirementFence, false);
                srRetirementFence = null;
            }
            Debug.LogError($"[Glx.DLSSRR][RR] Player RR session quarantined (restart Player required): {reason}");
        }

        static Vector2Int ReadRRTargetSize(Camera target, int fallbackWidth, int fallbackHeight)
        {
            try
            {
                var hdType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDCamera, Unity.RenderPipelines.HighDefinition.Runtime");
                var prop = hdType?.GetProperty("RRTargetSize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (hdType != null && prop != null)
                {
                    foreach (var method in hdType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    {
                        if (method.Name != "GetOrCreate") continue;
                        var parameters = method.GetParameters();
                        if (parameters.Length == 2 && parameters[0].ParameterType == typeof(Camera) &&
                            method.Invoke(null, new object[] { target, 0 }) is object hd &&
                            prop.GetValue(hd) is Vector2Int size && size.x > 0 && size.y > 0)
                            return size;
                        break;
                    }
                }
            }
            catch (Exception) { }
            return new Vector2Int(fallbackWidth, fallbackHeight);
        }

        static void ResetHDCamera(Camera target)
        {
            try
            {
                var hdType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDCamera, Unity.RenderPipelines.HighDefinition.Runtime");
                if (hdType == null) return;
                object hd = null;
                foreach (var method in hdType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (method.Name != "GetOrCreate") continue;
                    var parameters = method.GetParameters();
                    if (parameters.Length == 2 && parameters[0].ParameterType == typeof(Camera))
                    {
                        hd = method.Invoke(null, new object[] { target, 0 });
                        break;
                    }
                }
                if (hd == null) return;
                var reset = hdType.GetMethod("Reset", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null, Type.EmptyTypes, null);
                reset?.Invoke(hd, null);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Glx.DLSSRR][RR] Player RR could not reset HDCamera: " + error.Message);
            }
        }

        void OnDisable()
        {
            if (!quitDrained && Application.isPlaying && !quarantined) Stop("host disabled");
        }

        void OnDestroy()
        {
            if (srRetirementFence != null)
            {
                RrHostRetirementFence.Complete(srRetirementFence, false);
                srRetirementFence = null;
            }
            DlssRRPlayerHost.SetLogicalSessionActiveOrAttaching(false);
            Application.wantsToQuit -= OnWantsToQuit;
        }
    }
}
#endif
