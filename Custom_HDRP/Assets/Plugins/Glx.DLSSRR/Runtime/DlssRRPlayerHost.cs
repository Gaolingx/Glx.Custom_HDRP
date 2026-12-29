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
        internal const string InfoQueueFlag = "-glxRRReleaseInfoQueueProbe";
        static bool s_Requested;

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
            DlssRRBackendRegistry.RegisterProvider(ProvideBackend);
        }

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

        static bool ActivePipelineField(string name)
        {
            var settings = ActivePipelineSettings();
            if (settings == null) return false;
            var field = settings.GetType().GetField(name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return field != null && field.GetValue(settings) is bool allowed && allowed;
        }

        internal static bool ActivePipelineAllowsRR() =>
            ActivePipelineField("allowDLSSRayReconstruction") && ActivePipelineField("allowDLSSRRPresent");

        static void ApplyPipelineSettings(DLSSRRRuntimeService service)
        {
            var settings = ActivePipelineSettings();
            if (settings == null) return;
            var type = settings.GetType();
            float scale = type.GetField("dlssRRRenderScale",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(settings) is float value ? value : 0f;
            var preset = type.GetField("dlssRRPreset",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(settings) is DlssRRPreset configured
                ? configured : service.RequestedPreset;
            service.SetPipelineRRSettings(ActivePipelineField("allowDLSSRayReconstruction"),
                ActivePipelineField("allowDLSSRRPresent"),
                scale > 0f ? DlssRRScale.QualityForScale(scale) : service.RequestedQuality, preset);
        }

        internal static string PluginDirectory => Path.Combine(Application.dataPath, "Plugins/x86_64");

        internal static bool PluginsPresent(out string missing)
        {
            foreach (var name in new[] { "GlxDLSSRR.dll", "sl.interposer.dll", "sl.common.dll",
                "sl.dlss_d.dll", "nvngx_dlssd.dll", "NvLowLatencyVk.dll" })
            {
                if (File.Exists(Path.Combine(PluginDirectory, name))) continue;
                missing = name;
                return false;
            }
            missing = null;
            return true;
        }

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
            if (!PluginsPresent(out var missing))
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
            if (!s_Requested) return;
            s_Requested = false;
            if (!(DlssRRServiceRegistry.Service is DLSSRRRuntimeService service))
            {
                Debug.LogWarning("[Glx.DLSSRR] Player RR host not started: the runtime service is unavailable.");
                return;
            }
            ApplyPipelineSettings(service);
            if (service.RequestedMode != DlssRRRequestedMode.RayReconstruction)
            {
                Debug.LogWarning("[Glx.DLSSRR] Player RR host not started: the runtime service did not request RayReconstruction.");
                return;
            }
            if (!ActivePipelineAllowsRR())
            {
                Debug.LogWarning("[Glx.DLSSRR] Player RR host not started: the active HDRP pipeline asset does not allow DLSS Ray Reconstruction and Present.");
                return;
            }
            var host = new GameObject("Glx DLSS-RR Player Host") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<DlssRRPlayerHostRunner>();
        }
    }

    public sealed class DlssRRPlayerHostRunner : MonoBehaviour
    {
        const int StartupWaitSeconds = 45;
        const int ShutdownWaitSeconds = 20;

        DLSSRRRuntimeService service;
        DlssRREditorRegistrationBackend backend;
        Camera camera;
        UnityEngine.SceneManagement.Scene activeScene;
        int cameraId, targetWidth, targetHeight, frames;
        int lastAdmittedFrame = -1;
        ulong lastTarget, lastBoundary;
        int? lastSdkResult;
        int successfulFrames;
        ulong generation;
        int sdkStartId = -1;
        bool observationIssued, executionArmed, registered;
        bool nativeHostTouched, sdkRetirementVerified, nativeRetirementVerified;
        object srRetirementFence;
        bool quitRequested, quitDrained, finished;
        string state = "Starting";
        string stopReason;
        bool failed;

        static bool HasArgument(string flag) => DlssRRPlayerHost.HasArgument(flag);

        void Awake()
        {
            Application.wantsToQuit += OnWantsToQuit;
        }

        bool OnWantsToQuit()
        {
            if (quitDrained || finished) return true;
            quitRequested = true;
            Stop("application quit");
            return false;
        }

        void Stop(string reason)
        {
            if (stopReason == null) stopReason = reason;
            if (backend != null)
            {
                try { backend.StopExecutionAdmission(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR] Player host stop admission: " + error.Message); }
            }
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static void CheckNative(RRResult status, string stage)
        {
            if (status != RRResult.Ok)
                throw new InvalidOperationException($"{stage}: {(int)status} {LastNativeError()}");
        }

        static void Issue(IntPtr function, int id, ulong generationData)
        {
            Require(function != IntPtr.Zero && id >= 0, "Invalid RR Player host render event.");
            using var commands = new CommandBuffer { name = "GLX Player RR host lifecycle" };
            commands.IssuePluginEventAndData(function, id, new IntPtr(checked((long)generationData)));
            Graphics.ExecuteCommandBuffer(commands);
        }

        void Complete()
        {
            if (finished) return;
            finished = true;
            Application.wantsToQuit -= OnWantsToQuit;
            if (quitRequested)
            {
                quitDrained = true;
                Application.Quit();
            }
            else if (this && gameObject) Destroy(gameObject);
        }

        IEnumerator Start()
        {
            service = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            if (service == null)
            {
                Debug.LogWarning("[Glx.DLSSRR] Player RR host: runtime service unavailable.");
                yield break;
            }
            srRetirementFence = RrHostRetirementFence.Begin();
            if (srRetirementFence == null)
            {
                Debug.LogWarning("[Glx.DLSSRR] Player RR host not started: the previous Streamline session has not retired.");
                Complete();
                yield break;
            }
            Exception failure = null;
            var work = Run();
            while (true)
            {
                bool moved;
                try { moved = work.MoveNext(); }
                catch (Exception error)
                {
                    failure = error;
                    break;
                }
                if (!moved) break;
                yield return work.Current;
            }
            if (failure != null)
            {
                failed = true;
                if (stopReason == null) stopReason = "failure";
                Debug.LogError("[Glx.DLSSRR] Player RR host failed: " + failure);
            }
            bool cleanupFinished = false;
            try
            {
                var cleanup = Cleanup();
                while (cleanup.MoveNext()) yield return cleanup.Current;
                cleanupFinished = true;
            }
            finally
            {
                RrHostRetirementFence.Complete(srRetirementFence, cleanupFinished && (!nativeHostTouched || nativeRetirementVerified));
                srRetirementFence = null;
            }
            if (!failed && stopReason == null)
                Debug.Log($"[Glx.DLSSRR] Player RR host stopped after {successfulFrames} successful RR frame(s).");
            else
                Debug.Log($"[Glx.DLSSRR] Player RR host stopped ({stopReason ?? "complete"}) after {successfulFrames} successful RR frame(s).");
            Complete();
        }

        IEnumerator Run()
        {
            Debug.Log("[Glx.DLSSRR] Player RR host starting from pipeline configuration.");
            state = "WaitingForCamera";
            float cameraDeadline = Time.realtimeSinceStartup + 15f;
            while ((camera = Camera.main) == null || !camera.isActiveAndEnabled)
            {
                if (Time.realtimeSinceStartup >= cameraDeadline)
                    throw new TimeoutException("Player RR host found no active MainCamera.");
                yield return null;
            }
            yield return null;
            camera = Camera.main;
            if (!camera || !camera.isActiveAndEnabled)
                throw new InvalidOperationException("MainCamera changed before Player RR startup.");
            if (!DlssRRPlayerHost.ActivePipelineAllowsRR())
                throw new InvalidOperationException("The active HDRP pipeline asset does not allow DLSS Ray Reconstruction and Present.");
            targetWidth = camera.pixelWidth;
            targetHeight = camera.pixelHeight;
            if (targetWidth < 64 || targetHeight < 64 || (targetWidth & 1) != 0 || (targetHeight & 1) != 0)
                throw new InvalidOperationException($"Player RR output {targetWidth}x{targetHeight} must be even and at least 64.");
            activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            cameraId = camera.GetInstanceID();

            string logDirectory = Path.Combine(Application.temporaryCachePath, "GlxDLSSRR",
                $"PlayerHost-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(logDirectory);
            Debug.Log($"[Glx.DLSSRR] Player RR host log directory: {logDirectory}");

            nativeHostTouched = true;
            try
            {
                NativeRREditorHost.glx_rr_editor_host_present_stop();
                NativeRREditorHost.glx_rr_editor_host_reset();
            }
            catch (Exception reset)
            {
                throw new InvalidOperationException("Resetting stale native Player RR host state failed: " + reset.Message);
            }
            NativeRREditorHost.glx_rr_editor_host_set_info_queue_logging(
                HasArgument(DlssRRPlayerHost.InfoQueueFlag) ? 1u : 0u);

            float deadline = Time.realtimeSinceStartup + StartupWaitSeconds;
            state = "ObservingDevice";
            var observation = NativeRREditorHost.glx_rr_editor_host_observation_event(out var observationId, out generation);
            if (observation == IntPtr.Zero || generation == 0 || observationId < 0)
                throw new InvalidOperationException("Native Player device observation is unavailable.");
            observationIssued = true;
            Issue(observation, observationId, generation);
            RRResult status;
            ulong observedGeneration;
            while ((status = NativeRREditorHost.glx_rr_get_host_device_generation(out observedGeneration)) == RRResult.Pending ||
                   status == RRResult.NotInitialized)
            {
                if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Player device observation fence timed out.");
                yield return null;
            }
            if (status != RRResult.Ok)
                throw new InvalidOperationException($"device observation fence: {(int)status} {LastNativeError()}");
            if (observedGeneration != generation)
                throw new InvalidOperationException("Unity changed its D3D12 device generation during observation.");

            state = "ArmingPresent";
            CheckNative(NativeRREditorHost.glx_rr_editor_host_present_observe(generation, IntPtr.Zero,
                Path.Combine(logDirectory, "Dxgi.csv")), "arm Player Present observation");
            while ((status = NativeRREditorHost.glx_rr_editor_host_present_candidate(generation)) == RRResult.Pending)
            {
                if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Player Present candidate timed out.");
                yield return null;
            }
            CheckNative(status, "Player Present candidate");

            state = "StartingSdk";
            var config = new NativeRRInitDesc { structSize = (uint)Marshal.SizeOf<NativeRRInitDesc>(), logLevel = 2 };
            int startEventId;
            IntPtr startCallback;
            try
            {
                config.pluginDir = Marshal.StringToCoTaskMemUTF8(DlssRRPlayerHost.PluginDirectory);
                config.logDir = Marshal.StringToCoTaskMemUTF8(logDirectory);
                config.appId = Marshal.StringToCoTaskMemUTF8("0");
                config.engineVersion = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
                CheckNative(NativeRREditorHost.glx_rr_editor_host_stage_sdk_start_v2(generation, config, out startEventId, out sdkStartId, out startCallback),
                    "stage SDK start");
            }
            finally
            {
                Marshal.FreeCoTaskMem(config.pluginDir);
                Marshal.FreeCoTaskMem(config.logDir);
                Marshal.FreeCoTaskMem(config.appId);
                Marshal.FreeCoTaskMem(config.engineVersion);
            }
            Issue(startCallback, startEventId, (ulong)sdkStartId);
            ulong startTarget = 0, startCompleted = 0;
            while ((status = NativeRREditorHost.glx_rr_editor_host_sdk_result_v2(generation, sdkStartId,
                       out startTarget, out startCompleted)) == RRResult.Pending)
            {
                if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Player SDK start fence timed out.");
                yield return null;
            }
            CheckNative(status, "Player SDK start fence");
            Require(startTarget != 0 && startCompleted >= startTarget && startCompleted != ulong.MaxValue,
                "Invalid Player SDK start fence receipt.");

            state = "InstallingBackend";
            backend = DlssRREditorRegistrationBackend.BeginExecution(generation,
                DlssRREditorRegistrationBackend.ExecutionStage.User);
            if (!service.TryInstallBackend(backend, out var installReason))
                throw new InvalidOperationException("Could not install the live Player RR backend: " + installReason);
            var requirements = service.Support.Requirements;
            if ((requirements.PresetMask & 0xF) != 0xF)
                service.SetRendererRequirements(new DlssRRRequirements(requirements.MinWidth, requirements.MinHeight,
                    requirements.MaxWidth, requirements.MaxHeight, 0xF, requirements.ModeMask));
            ResetHDCamera(camera);
            service.RequestResetHistory(cameraId);

            backend.DeferPipelineRender = rendered => rendered == camera && state == "Running" && stopReason == null &&
                backend.ExecutionAwaitingReceipt && rendered.pixelWidth == targetWidth && rendered.pixelHeight == targetHeight;
            backend.AdmitPipelineFrame = rendered =>
            {
                if (rendered != camera || stopReason != null) return false;
                if (rendered.pixelWidth != targetWidth || rendered.pixelHeight != targetHeight)
                {
                    Stop("output resolution changed");
                    return false;
                }
                if (Time.frameCount <= lastAdmittedFrame) return true;
                if (!executionArmed && (state != "Registering" || backend.HasActiveRegistration)) return true;
                if (executionArmed) executionArmed = false;
                lastAdmittedFrame = Time.frameCount;
                backend.AdmitExecutionRender((uint)++frames, unchecked((uint)lastAdmittedFrame), unchecked((uint)cameraId));
                return true;
            };

            state = "Registering";
            ulong registrationGeneration = 0, registrationTarget = 0, registrationCompleted = 0;
            int registrationTicket = 0;
            float registerDeadline = Time.realtimeSinceStartup + 20f;
            while (!registered && stopReason == null)
            {
                if (backend.TryFinishRegistration(out registrationGeneration, out registrationTicket,
                        out registrationTarget, out registrationCompleted))
                {
                    registered = true;
                    break;
                }
                if (Time.realtimeSinceStartup >= registerDeadline)
                    throw new TimeoutException("Player RR resource registration timed out.");
                yield return null;
            }
            if (registered)
            {
                Require(registrationGeneration != 0 && registrationTicket != 0 && registrationTarget != 0 &&
                    registrationCompleted >= registrationTarget && registrationCompleted != ulong.MaxValue,
                    "Invalid Player RR registration fence receipt.");
                Debug.Log($"[Glx.DLSSRR] Player RR registered viewport={cameraId} generation={registrationGeneration} " +
                    $"ticket={registrationTicket} target={registrationTarget} completed={registrationCompleted}");
            }

            while (stopReason == null)
            {
                if (!Application.isPlaying) { Stop("player stopped"); break; }
                if (!registered) { Stop("registration did not complete"); break; }
                if (!camera || !camera.isActiveAndEnabled || Camera.main != camera) { Stop("camera changed"); break; }
                if (camera.pixelWidth != targetWidth || camera.pixelHeight != targetHeight) { Stop("output resolution changed"); break; }
                if (UnityEngine.SceneManagement.SceneManager.GetActiveScene() != activeScene) { Stop("active scene changed"); break; }
                if (!ReferenceEquals(DlssRRServiceRegistry.Service, service) ||
                    service.RequestedMode != DlssRRRequestedMode.RayReconstruction)
                {
                    Stop("RR is no longer requested");
                    break;
                }
                state = "Running";
                executionArmed = true;
                while (executionArmed && stopReason == null) yield return null;
                if (stopReason != null) break;
                int unityFrame = lastAdmittedFrame;
                uint admission = unchecked((uint)frames);
                bool finishedFrame = false;
                (uint ordinal, uint frame, uint viewport, ulong generation, uint handle, int create, int allocate,
                    int evaluate, ulong target, ulong boundary, ulong completed, DlssRRExecutionOutcome outcome,
                    int failure, int? sdkResult, bool handoffAccepted, int handoffEntries, ulong deviceGeneration,
                    bool reset, float preExposure, float exposureScale) receipt = default;
                float receiptDeadline = Time.realtimeSinceStartup + 10f;
                for (int wait = 0; wait < 240; ++wait)
                {
                    if (backend.TryFinishExecution(out receipt))
                    {
                        finishedFrame = true;
                        break;
                    }
                    if (stopReason != null) break;
                    if (Time.realtimeSinceStartup >= receiptDeadline)
                        throw new TimeoutException("Player RR execution receipt timed out.");
                    yield return null;
                }
                if (!finishedFrame)
                {
                    if (stopReason != null) break;
                    throw new InvalidOperationException("Player RR execution receipt did not complete: " +
                        service.GetCameraSnapshot(cameraId).FailureReason);
                }
                Require(receipt.ordinal == admission && receipt.frame == (uint)unityFrame &&
                    receipt.viewport == unchecked((uint)cameraId),
                    $"Player RR receipt does not match the admitted frame: ordinal={receipt.ordinal}/{admission} " +
                    $"frame={receipt.frame}/{unityFrame} viewport={receipt.viewport}/{cameraId}");
                bool succeeded = receipt.outcome == DlssRRExecutionOutcome.Success && receipt.sdkResult == 0 &&
                    receipt.handoffAccepted && receipt.handoffEntries == 1;
                if (!succeeded)
                    service.ReportCameraState(cameraId, DlssRRActiveMode.Off, DlssRRAvailability.Faulted,
                        receipt.outcome == DlssRRExecutionOutcome.Success
                            ? DlssRRExecutionOutcome.SpatialFallback : receipt.outcome,
                        receipt.failure, string.Empty);
                Require(succeeded,
                    $"Player RR execution failed: outcome={receipt.outcome} sdkResult={receipt.sdkResult} " +
                    $"failure={receipt.failure} handoffAccepted={receipt.handoffAccepted} entries={receipt.handoffEntries}");
                lastTarget = receipt.target;
                lastBoundary = receipt.boundary;
                lastSdkResult = receipt.sdkResult;
                ++successfulFrames;
                if (successfulFrames == 1)
                    Debug.Log($"[Glx.DLSSRR] Player RR first frame delivered: frame={receipt.frame} " +
                        $"target={receipt.target} boundary={receipt.boundary} preExposure={receipt.preExposure} reset={receipt.reset}");
            }
        }

        IEnumerator Cleanup()
        {
            state = "Stopping";
            bool leaseRetirementVerified = true;
            if (backend != null)
            {
                backend.StopExecutionAdmission();
                backend.AdmitPipelineFrame = null;
                backend.DeferPipelineRender = null;
                try { backend.TrySubmitCancelledAllocationBoundary(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR] Player RR fallback boundary: " + error.Message); }
                float drainDeadline = Time.realtimeSinceStartup + ShutdownWaitSeconds;
                while (backend.ExecutionAwaitingReceipt && Time.realtimeSinceStartup < drainDeadline)
                {
                    try
                    {
                        if (backend.TryFinishExecution(out var final))
                        {
                            lastTarget = final.target;
                            lastBoundary = final.boundary;
                            break;
                        }
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning("[Glx.DLSSRR] Player RR drain receipt: " + error.Message);
                        break;
                    }
                    yield return null;
                }
                if (backend.HasActiveRegistration && !registered)
                {
                    float deadline = Time.realtimeSinceStartup + ShutdownWaitSeconds;
                    while (Time.realtimeSinceStartup < deadline)
                    {
                        try
                        {
                            if (backend.TryFinishRegistration(out _, out _, out _, out _)) break;
                        }
                        catch (Exception error)
                        {
                            Debug.LogWarning("[Glx.DLSSRR] Player RR registration drain: " + error.Message);
                            break;
                        }
                        yield return null;
                    }
                }
                if (backend.HasActiveRegistration && lastTarget != 0)
                {
                    float deadline = Time.realtimeSinceStartup + ShutdownWaitSeconds;
                    while (!backend.TrySubmitRelease() && Time.realtimeSinceStartup < deadline) yield return null;
                    bool retired = false;
                    while (Time.realtimeSinceStartup < deadline)
                    {
                        try
                        {
                            if (backend.TryFinishRetirement(out _, out var lastWork, out var releaseTarget, out var releaseCompleted))
                            {
                                Require(lastWork == lastTarget && releaseTarget > lastBoundary && releaseCompleted >= releaseTarget,
                                    "Player RR release receipt did not cover the final executed frame.");
                                Debug.Log($"[Glx.DLSSRR] Player RR release/retirement verified: lastWork={lastWork} " +
                                    $"target={releaseTarget} completed={releaseCompleted}");
                                retired = true;
                                break;
                            }
                        }
                        catch (Exception error)
                        {
                            Debug.LogWarning("[Glx.DLSSRR] Player RR retirement: " + error.Message);
                            break;
                        }
                        yield return null;
                    }
                    leaseRetirementVerified = retired;
                    if (!retired) Debug.LogWarning("[Glx.DLSSRR] Player RR retirement did not complete; native session stays pinned.");
                }
                else if (backend.HasActiveRegistration)
                {
                    float deadline = Time.realtimeSinceStartup + ShutdownWaitSeconds;
                    while (Time.realtimeSinceStartup < deadline)
                    {
                        try
                        {
                            if (backend.TryDiscardExecutionRegistration()) break;
                        }
                        catch (Exception error)
                        {
                            Debug.LogWarning("[Glx.DLSSRR] Player RR discard registration: " + error.Message);
                            break;
                        }
                        yield return null;
                    }
                }
                leaseRetirementVerified &= !backend.HasActiveRegistration && !backend.ExecutionAwaitingReceipt;
            }
            if (observationIssued && generation == 0)
            {
                float deadline = Time.realtimeSinceStartup + 5f;
                while (Time.realtimeSinceStartup < deadline)
                {
                    var status = NativeRREditorHost.glx_rr_get_host_device_generation(out var observed);
                    if (status != RRResult.Pending && status != RRResult.NotInitialized)
                    {
                        if (status == RRResult.Ok && observed != generation)
                            Debug.LogWarning("[Glx.DLSSRR] Player device generation changed during observation drain.");
                        break;
                    }
                    yield return null;
                }
            }
            if (generation != 0 && sdkStartId >= 0)
            {
                var stop = ShutdownSdk(generation, sdkStartId);
                while (stop.MoveNext()) yield return null;
                RestoreHost();
                nativeRetirementVerified = sdkRetirementVerified && leaseRetirementVerified;
            }
            else if (generation != 0 || sdkStartId >= 0)
            {
                try { NativeRREditorHost.glx_rr_editor_host_present_stop(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR] Player RR present restore: " + error.Message); }
                try { NativeRREditorHost.glx_rr_editor_host_reset(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR] Player RR reset: " + error.Message); }
            }
            if (backend != null)
            {
                backend.AdmitPipelineFrame = null;
                backend.DeferPipelineRender = null;
                backend = null;
            }
            if (service != null)
            {
                try { service.TryInstallBackend(new DlssRRPlayerHost.DeferredBackend(), out _); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR] Player RR deferred backend restore: " + error.Message); }
            }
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
                Debug.LogWarning("[Glx.DLSSRR] Player RR could not reset HDCamera: " + error.Message);
            }
        }

        IEnumerator ShutdownSdk(ulong deviceGeneration, int startId)
        {
            if (startId < 0) yield break;
            state = "StoppingSdk";
            RRResult status;
            ulong startTarget;
            float deadline = Time.realtimeSinceStartup + ShutdownWaitSeconds;
            while ((status = NativeRREditorHost.glx_rr_editor_host_sdk_result_v2(deviceGeneration, startId, out startTarget, out _)) == RRResult.Pending &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            int startStatus = (int)status;
            int stopEventId, stopTicket;
            IntPtr stopCallback;
            while ((status = NativeRREditorHost.glx_rr_editor_host_stage_sdk_stop_v2(deviceGeneration, startId, out stopEventId, out stopTicket, out stopCallback)) == RRResult.Pending &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            if (status != RRResult.Ok)
            {
                Debug.LogWarning($"[Glx.DLSSRR] Player RR SDK stop not staged: {(int)status} {LastNativeError()}");
                yield break;
            }
            if (startStatus != 0 && status == RRResult.Unavailable) yield break;
            CheckNative(status, "stage SDK stop");
            Issue(stopCallback, stopEventId, (ulong)stopTicket);
            ulong target, completed;
            while ((status = NativeRREditorHost.glx_rr_editor_host_sdk_result_v2(deviceGeneration, stopTicket, out target, out completed)) == RRResult.Pending &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            if (status != RRResult.Ok || target <= startTarget || completed < target || completed == ulong.MaxValue)
            {
                Debug.LogWarning($"[Glx.DLSSRR] Player RR SDK stop receipt invalid: status={(int)status} target={target} completed={completed}");
                yield break;
            }
            while ((status = NativeRREditorHost.glx_rr_editor_host_sdk_unload_result_v2(deviceGeneration, stopTicket)) == RRResult.Pending &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            sdkRetirementVerified = status == RRResult.Ok;
            if (!sdkRetirementVerified)
                Debug.LogWarning($"[Glx.DLSSRR] Player RR SDK unload result: {(int)status} {LastNativeError()}");
            else
                Debug.Log($"[Glx.DLSSRR] Player RR SDK stop/unload verified: target={target} completed={completed} unload=0.");
        }

        static void RestoreHost()
        {
            CheckNative(NativeRREditorHost.glx_rr_editor_host_present_stop(), "restore native Present entrypoints");
            CheckNative(NativeRREditorHost.glx_rr_editor_host_reset(), "reset retired Player RR state");
            Debug.Log("[Glx.DLSSRR] Player RR Present restored and native host reset.");
        }

        void OnDisable()
        {
            if (!finished && Application.isPlaying) Stop("host disabled");
        }

        void OnDestroy()
        {
            RrHostRetirementFence.Complete(srRetirementFence, false);
            Application.wantsToQuit -= OnWantsToQuit;
        }

        static string LastNativeError()
        {
            var buffer = new byte[512];
            var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                NativeRR.glx_rr_get_last_error(handle.AddrOfPinnedObject(), (uint)buffer.Length);
                return Encoding.UTF8.GetString(buffer).TrimEnd('\0');
            }
            catch (Exception error) { return error.Message; }
            finally { handle.Free(); }
        }
    }
}
#endif
