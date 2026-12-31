#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace Glx.DLSSRR.Editor
{
    internal static partial class DlssRREditorHostRuntime
    {
        readonly struct InputLayoutKey : IEquatable<InputLayoutKey>
        {
            readonly DlssRRQualityMode m_Quality;
            readonly DlssResolutionMode m_Mode;
            readonly DlssResolutionPreset m_Preset;
            readonly float m_CustomScale;

            public InputLayoutKey(DlssRRQualityMode quality, DlssResolutionMode mode,
                DlssResolutionPreset preset, float customScale)
            {
                m_Quality = quality;
                m_Mode = mode;
                m_Preset = preset;
                m_CustomScale = customScale;
            }

            public bool Equals(InputLayoutKey other) =>
                m_Quality == other.m_Quality && m_Mode == other.m_Mode &&
                m_Preset == other.m_Preset && m_CustomScale.Equals(other.m_CustomScale);

            public override bool Equals(object obj) => obj is InputLayoutKey other && Equals(other);
            public override int GetHashCode() => unchecked((((int)m_Quality * 397 ^ (int)m_Mode) * 397 ^ (int)m_Preset) * 397) ^ m_CustomScale.GetHashCode();
        }

        sealed class GameViewSession
        {
            readonly HDRenderPipelineAsset m_Pipeline;
            readonly DLSSRRRuntimeService m_Service;
            readonly string m_Plugins;
            readonly int m_QualityLevel;
            readonly RenderPipelineAsset m_QualityAsset;
            readonly RenderPipelineSettings m_InitialSettings;
            readonly Scene m_ActiveScene;

            ulong m_Generation;
            IntPtr m_Hwnd;
            Camera m_Camera;
            HDAdditionalCameraData m_Hd;
            int m_CameraId;
            RenderPipeline m_RenderedPipeline;
            Rect m_CameraRect;
            bool m_CameraSettingsTracked;
            bool m_ExpectedCustomRenderingSettings;
            FrameSettings m_ExpectedCameraSettings;
            FrameSettingsOverrideMask m_ExpectedCameraMask;
            Action m_RestoreCamera;
            DlssRREditorRegistrationBackend m_Backend;

            int m_TargetWidth, m_TargetHeight;
            bool m_SegmentDirty, m_RegistrationCompleted;
            int m_LastAdmittedFrame = -1;
            ulong m_LastTarget, m_LastBoundary;

            public GameViewSession(HDRenderPipelineAsset pipeline, DLSSRRRuntimeService service, string plugins)
            {
                m_Pipeline = pipeline;
                m_Service = service;
                m_Plugins = plugins;
                m_QualityLevel = QualitySettings.GetQualityLevel();
                m_QualityAsset = QualitySettings.renderPipeline;
                m_InitialSettings = pipeline.currentPlatformRenderPipelineSettings;
                m_ActiveScene = SceneManager.GetActiveScene();
            }

            string StopReason()
            {
                if (s_StopReason != null) return s_StopReason;
                if (!Application.isPlaying) return "Play Mode ended";
                if (m_Service.RequestedMode != DlssRRRequestedMode.RayReconstruction) return "RR is no longer requested";
                if (!ReferenceEquals(DlssRRServiceRegistry.Service, m_Service)) return "RR runtime service changed";
                if (UnityEngine.FrameDebugger.enabled)
                {
                    s_StartAfterStop = true;
                    return "Frame Debugger was enabled";
                }
                if (ActivePipeline() != m_Pipeline || QualitySettings.GetQualityLevel() != m_QualityLevel ||
                    QualitySettings.renderPipeline != m_QualityAsset ||
                    (m_RenderedPipeline != null && !ReferenceEquals(m_RenderedPipeline, RenderPipelineManager.currentPipeline)))
                    return "render pipeline or Quality changed";
                var settings = m_Pipeline.currentPlatformRenderPipelineSettings;
                if (!settings.allowDLSSRayReconstruction || !settings.allowDLSSRRPresent || !settings.supportRayTracing ||
                    !settings.supportSSR || !settings.supportSSGI ||
                    settings.colorBufferFormat != m_InitialSettings.colorBufferFormat ||
                    settings.postProcessSettings.bufferFormat != m_InitialSettings.postProcessSettings.bufferFormat ||
                    settings.dlssRRPreset != m_InitialSettings.dlssRRPreset)
                {
                    if (settings.allowDLSSRayReconstruction && settings.allowDLSSRRPresent) s_StartAfterStop = true;
                    return "HDRP RR settings changed";
                }
                if (SceneManager.GetActiveScene() != m_ActiveScene) return "active scene changed";
                if (m_Camera && (!m_Hd || !m_Hd.isActiveAndEnabled || !m_Camera.gameObject.activeInHierarchy ||
                    !m_Camera.CompareTag("MainCamera") || m_Camera.targetTexture != null || !m_Camera.enabled ||
                    Camera.main != m_Camera || m_Camera.rect != m_CameraRect))
                    return "RR camera or target changed";
                if (m_CameraSettingsTracked && (m_Hd.customRenderingSettings != m_ExpectedCustomRenderingSettings ||
                    !m_Hd.renderingPathCustomFrameSettings.Equals(m_ExpectedCameraSettings) ||
                    !m_Hd.renderingPathCustomFrameSettingsOverrideMask.mask.Equals(m_ExpectedCameraMask.mask)))
                    return "HDRP camera frame settings changed";
                if (m_RenderedPipeline != null && m_Hwnd != IntPtr.Zero && !IsWindow(m_Hwnd))
                    return "Unity Editor main window unavailable";
                if (m_CameraSettingsTracked)
                {
                    var snapshot = m_Service.GetCameraSnapshot(m_CameraId);
                    if (snapshot.Availability == DlssRRAvailability.Faulted)
                        return "RR camera faulted: " + snapshot.FailureReason;
                }
                return null;
            }

            InputLayoutKey ReadInputKey()
            {
                var settings = m_Pipeline.currentPlatformRenderPipelineSettings;
                return new InputLayoutKey(m_Service.RequestedQuality, settings.dlssResolutionMode,
                    settings.dlssResolutionPreset, settings.dlssResolutionCustomScale);
            }

            void SyncTargetSize()
            {
                if (!m_Camera) return;
                int width = m_Camera.pixelWidth, height = m_Camera.pixelHeight;
                if (width <= 0 || height <= 0 || (width == m_TargetWidth && height == m_TargetHeight)) return;
                m_TargetWidth = width;
                m_TargetHeight = height;
            }

            public IEnumerator<object> Run()
            {
                string stopReason = null;
                Exception failure = null;
                try
                {
                    double startupDeadline = EditorApplication.timeSinceStartup + StartupDeadlineSeconds;
                    using (var startup = Startup())
                    {
                        while (true)
                        {
                            stopReason = StopReason();
                            if (stopReason != null) break;
                            if (EditorApplication.timeSinceStartup >= startupDeadline)
                                throw new TimeoutException($"Editor RR startup timed out in {State}.");
                            bool moved;
                            try { moved = startup.MoveNext(); }
                            catch (Exception error) { throw new InvalidOperationException("Editor RR startup failed.", error); }
                            if (!moved) break;
                            yield return null;
                        }
                    }

                    while (stopReason == null && failure == null)
                    {
                        m_SegmentDirty = false;
                        using (var segment = ExecuteSegment())
                        {
                            while (true)
                            {
                                stopReason = StopReason();
                                if (stopReason != null || m_SegmentDirty) break;
                                bool moved;
                                try { moved = segment.MoveNext(); }
                                catch (Exception error) { failure = error; break; }
                                if (!moved) break;
                                yield return null;
                            }
                        }
                        if (failure != null || stopReason != null) break;

                        // Retire the old resource generation and register the new layout without stopping the SDK session.
                        using (var rebuild = RebuildGeneration())
                        {
                            double deadline = EditorApplication.timeSinceStartup + StopDeadlineSeconds;
                            while (rebuild.MoveNext())
                            {
                                if (EditorApplication.timeSinceStartup >= deadline)
                                    throw new TimeoutException($"Editor RR resource rebuild timed out in {State}.");
                                EditorApplication.QueuePlayerLoopUpdate();
                                yield return null;
                            }
                        }
                        stopReason = StopReason();
                    }

                    using (var drain = DrainAll())
                    {
                        double deadline = EditorApplication.timeSinceStartup + StopDeadlineSeconds;
                        while (drain.MoveNext())
                        {
                            if (EditorApplication.timeSinceStartup >= deadline)
                                throw new TimeoutException($"Editor RR retirement timed out in {State}; restart the Editor to use RR again.", failure);
                            EditorApplication.QueuePlayerLoopUpdate();
                            yield return null;
                        }
                    }
                    if (failure != null) throw new InvalidOperationException("Editor RR execution failed.", failure);
                    if (!string.IsNullOrEmpty(stopReason))
                        Debug.Log($"[Glx.DLSSRR][RR] Stopping Editor RR in {State}: {stopReason}.");
                }
                finally
                {
                    var backend = m_Backend;
                    if (backend != null)
                    {
                        backend.StopExecutionAdmission();
                        backend.AdmitPipelineFrame = null;
                        backend.ExecutionReadback = null;
                    }
                    m_Backend = null;
                    s_Backend = null;
                    m_RestoreCamera?.Invoke();
                    m_RestoreCamera = null;
                    try
                    {
                        var release = EditorStreamlineJointSession.StopFeature(m_Generation);
                        try { while (release.MoveNext()) { } }
                        finally { (release as IDisposable)?.Dispose(); }
                        HostResetStatus = 0;
                        PresentRestoreStatus = 0;
                    }
                    catch (Exception cleanup)
                    {
                        s_CleanupError = (s_CleanupError ?? string.Empty) + " Joint feature release: " + cleanup.Message;
                    }
                    if (HostResetStatus == 0)
                        m_Service.TryInstallBackend(new DeferredBackend(), out _);
                }
            }

            IEnumerator<object> Startup()
            {
                var settings = m_InitialSettings;
                if (settings.colorBufferFormat == RenderPipelineSettings.ColorBufferFormat.R11G11B10)
                    Debug.LogWarning("[Glx.DLSSRR][RR] HDRP color buffer is R11G11B10; reduced HDR precision and missing alpha may affect DLSS-RR quality. Continuing.");
                else
                    Require(settings.colorBufferFormat == RenderPipelineSettings.ColorBufferFormat.R16G16B16A16,
                        "RR requires an FP16 or R11G11B10 HDRP color buffer on the active pipeline asset.");
                if (settings.postProcessSettings.bufferFormat == PostProcessBufferFormat.R11G11B10)
                    Debug.LogWarning("[Glx.DLSSRR][RR] HDRP post-processing buffer is R11G11B10; the RR source is quantized to 11/10-bit HDR and may lose alpha and precision. Continuing.");
                else
                    Require(settings.postProcessSettings.bufferFormat == PostProcessBufferFormat.R16G16B16A16 ||
                        settings.postProcessSettings.bufferFormat == PostProcessBufferFormat.R32G32B32A32,
                        "RR requires an R16G16B16A16, R11G11B10 or R32G32B32A32 HDRP post-processing buffer on the active pipeline asset.");
                Require(settings.supportRayTracing && settings.supportSSR && settings.supportSSGI,
                    "RR requires Ray Tracing, SSR and SSGI to be supported by the active pipeline asset.");
                Require(!UnityEngine.FrameDebugger.enabled,
                    "Frame Debugger is enabled; close Frame Debugger before running RR.");

                State = "PreparingScene";
                m_Camera = Camera.main;
                Require(m_Camera && Camera.allCameras.Count(candidate => candidate.CompareTag("MainCamera")) == 1,
                    "The RR Editor host requires exactly one enabled MainCamera.");
                m_Hd = m_Camera.GetComponent<HDAdditionalCameraData>();
                Require(m_Hd != null, "The primary camera requires HDAdditionalCameraData.");
                m_CameraRect = m_Camera.rect;
                m_CameraId = m_Camera.GetInstanceID();

                var originalTarget = m_Camera.targetTexture;
                if (originalTarget != null)
                {
                    m_Camera.targetTexture = null;
                    m_RestoreCamera = () =>
                    {
                        if (m_Camera) m_Camera.targetTexture = originalTarget;
                    };
                }

                HostLogDirectory = Path.Combine(Application.temporaryCachePath, "GlxDLSSRR",
                    $"EditorHost-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}");
                Directory.CreateDirectory(HostLogDirectory);
                if (DlssLog.HostDirectoryLogging)
                    Debug.Log($"[Glx.DLSSRR][RR] Editor RR host log directory: {HostLogDirectory}");

                void MeasureOutput(ScriptableRenderContext _, Camera rendered)
                {
                    if (rendered != m_Camera) return;
                    m_TargetWidth = rendered.pixelWidth;
                    m_TargetHeight = rendered.pixelHeight;
                }
                RenderPipelineManager.beginCameraRendering += MeasureOutput;
                try { while (m_TargetWidth <= 0 || m_TargetHeight <= 0) yield return null; }
                finally { RenderPipelineManager.beginCameraRendering -= MeasureOutput; }
                Require(m_TargetWidth >= MinGameViewDimension && m_TargetHeight >= MinGameViewDimension,
                    $"Game View output resolution {m_TargetWidth}x{m_TargetHeight} is too small for RR; resize the Game View.");
                Require((m_TargetWidth & 1) == 0 && (m_TargetHeight & 1) == 0,
                    $"Game View output resolution {m_TargetWidth}x{m_TargetHeight} must use even dimensions; resize the Game View.");

                m_RenderedPipeline = RenderPipelineManager.currentPipeline;
                Require(m_RenderedPipeline is HDRenderPipeline, "The scene did not render through HDRP.");

                State = "EnsuringJointSdk";
                var joint = EditorStreamlineJointSession.EnsureStarted(m_Plugins);
                try
                {
                    while (joint.MoveNext())
                    {
                        SyncTargetSize();
                        yield return null;
                    }
                }
                finally { (joint as IDisposable)?.Dispose(); }
                m_Generation = EditorStreamlineJointSession.DeviceGeneration;
                m_Hwnd = FindUnityMainWindow();
            }

            const double BackpressureTimeoutSeconds = 0.1;

            bool HarvestOneExecution(DlssRREditorRegistrationBackend backend, bool requireSuccess = true)
            {
                if (!backend.TryFinishExecution(out var receipt)) return false;
                Require(receipt.viewport == unchecked((uint)m_CameraId), "Native execution receipt viewport mismatch.");
                if (requireSuccess)
                {
                    bool succeeded = receipt.outcome == DlssRRExecutionOutcome.Success && receipt.sdkResult == 0 &&
                        receipt.handoffAccepted;
                    Require(succeeded, $"RR execution failed: outcome={receipt.outcome} sdkResult={receipt.sdkResult} " +
                        $"failure={receipt.failure} handoffAccepted={receipt.handoffAccepted}");
                    ++SuccessfulFrames;
                }
                m_LastTarget = receipt.target > m_LastTarget ? receipt.target : m_LastTarget;
                m_LastBoundary = receipt.boundary > m_LastBoundary ? receipt.boundary : m_LastBoundary;
                return true;
            }

            void HarvestAllReady(DlssRREditorRegistrationBackend backend, bool requireSuccess = true)
            {
                while (HarvestOneExecution(backend, requireSuccess)) { }
            }

            IEnumerator<object> ExecuteSegment()
            {
                State = "InstallingBackend";
                var backend = DlssRREditorRegistrationBackend.BeginExecution(m_Generation);
                m_Backend = s_Backend = backend;
                m_RegistrationCompleted = false;
                m_LastTarget = m_LastBoundary = 0;
                m_LastAdmittedFrame = Time.frameCount - 1;
                Require(m_Service.TryInstallBackend(backend, out var installReason),
                    "Could not install the live Editor RR backend: " + installReason);
                Require(m_Service.QuerySupport(out var supportCode, out var supportReason),
                    $"RR SDK support query failed: {supportCode} {supportReason}");
                Require(m_Service.RequestedMode == DlssRRRequestedMode.RayReconstruction,
                    "RR is no longer requested before registration.");

                var key = ReadInputKey();
                m_ExpectedCustomRenderingSettings = m_Hd.customRenderingSettings;
                m_ExpectedCameraSettings = m_Hd.renderingPathCustomFrameSettings;
                m_ExpectedCameraMask = m_Hd.renderingPathCustomFrameSettingsOverrideMask;
                m_CameraSettingsTracked = true;
                HDCamera.GetOrCreate(m_Camera).Reset();
                m_Service.RequestResetHistory(m_CameraId);

                State = "Registering";
                int lastAdmittedFrame = m_LastAdmittedFrame;
                bool backpressureWarned = false;
                backend.AdmitPipelineFrame = rendered =>
                {
                    if (rendered != m_Camera || m_SegmentDirty || s_StopReason != null ||
                        !Application.isPlaying || !EditorApplication.isPlayingOrWillChangePlaymode)
                        return false;
                    if (rendered.pixelWidth != m_TargetWidth || rendered.pixelHeight != m_TargetHeight ||
                        !ReadInputKey().Equals(key))
                    {
                        m_SegmentDirty = true;
                        backend.StopExecutionAdmission();
                        return false;
                    }
                    if (EditorApplication.isPaused) return false;
                    uint cameraId = unchecked((uint)rendered.GetInstanceID());
                    backend.PruneExpiredAdmissions((uint)Time.frameCount);
                    if (Time.frameCount <= lastAdmittedFrame)
                        return backend.IsPipelineFrameAdmitted(cameraId, (uint)Time.frameCount);

                    var backpressure = System.Diagnostics.Stopwatch.StartNew();
                    while (backend.InFlightWindowFull || (!m_RegistrationCompleted && backend.InFlightWindowCount != 0))
                    {
                        HarvestAllReady(backend);
                        if (!backend.InFlightWindowFull && (m_RegistrationCompleted || backend.InFlightWindowCount == 0)) break;
                        if (backpressure.Elapsed.TotalSeconds >= BackpressureTimeoutSeconds)
                        {
                            if (!backpressureWarned)
                            {
                                backpressureWarned = true;
                                Debug.LogWarning("[Glx.DLSSRR][RR] Editor RR admission backpressure timed out; frame stays on Classic.");
                            }
                            return false;
                        }
                        System.Threading.Thread.Sleep(1);
                    }
                    if (m_SegmentDirty || s_StopReason != null) return false;
                    lastAdmittedFrame = Time.frameCount;
                    m_LastAdmittedFrame = lastAdmittedFrame;
                    backend.AdmitNextPipelineFrame((uint)lastAdmittedFrame, cameraId);
                    return true;
                };

                bool registered = false;
                string lastRejection = null;
                for (int wait = 0; wait < 240; ++wait)
                {
                    if (backend.TryFinishRegistration(out var generation, out var ticket, out var target, out var completed))
                    {
                        registered = true;
                        m_RegistrationCompleted = true;
                        Require(generation != 0 && ticket != 0 && target != 0 && completed >= target && completed != ulong.MaxValue,
                            "Invalid RR registration fence receipt.");
                        break;
                    }
                    HarvestAllReady(backend);
                    if (m_SegmentDirty || s_StopReason != null) yield break;
                    var cameraState = m_Service.GetCameraSnapshot(m_CameraId);
                    if (!string.IsNullOrEmpty(cameraState.FailureReason)) lastRejection = cameraState.FailureReason;
                    yield return null;
                }
                if (!registered)
                {
                    var rejectedState = m_Service.GetCameraSnapshot(m_CameraId);
                    Require(rejectedState.Availability != DlssRRAvailability.Faulted && !backend.HasActiveRegistration,
                        "RR resource registration did not complete." +
                        (string.IsNullOrEmpty(lastRejection) ? string.Empty : " Camera state: " + lastRejection));
                    Debug.LogWarning($"[Glx.DLSSRR][RR] Editor RR deferred to Classic fallback (registration pending): {lastRejection}");
                    using (var standby = ClassicStandby(key)) while (standby.MoveNext()) yield return null;
                    yield break;
                }

                LogSegmentConfig();
                State = "Running";
                while (!m_SegmentDirty && s_StopReason == null)
                {
                    HarvestAllReady(backend);
                    if (m_SegmentDirty || s_StopReason != null) yield break;
                    EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                }
            }

            IEnumerator<object> ClassicStandby(InputLayoutKey key)
            {
                string previousState = State;
                State = "ClassicFallback";
                while (s_StopReason == null && !m_SegmentDirty && StopReason() == null)
                {
                    if (!ReadInputKey().Equals(key) || m_Camera.pixelWidth != m_TargetWidth || m_Camera.pixelHeight != m_TargetHeight)
                        break;
                    yield return null;
                }
                State = previousState;
            }

            static readonly PropertyInfo s_RRTargetSizeProperty = typeof(HDCamera).GetProperty("RRTargetSize",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            void LogSegmentConfig()
            {
                var target = s_RRTargetSizeProperty != null ? (Vector2Int)s_RRTargetSizeProperty.GetValue(HDCamera.GetOrCreate(m_Camera))
                    : new Vector2Int(m_TargetWidth, m_TargetHeight);
                Debug.Log($"[Glx.DLSSRR][RR] Editor RR config: display=GameView output={m_TargetWidth}x{m_TargetHeight} input={target.x}x{target.y} " +
                    $"quality={m_Service.RequestedQuality} preset={m_Service.RequestedPreset}");
            }

            IEnumerator<object> RebuildGeneration()
            {
                State = "RebuildingResources";
                using (var drain = DrainResources(m_Backend))
                    while (drain.MoveNext()) yield return null;
                if (StopReason() != null) yield break;

                // Debounce output window resize before opening the next resource generation; quality-only changes skip this.
                if (m_Camera && (m_Camera.pixelWidth != m_TargetWidth || m_Camera.pixelHeight != m_TargetHeight))
                {
                    var size = Vector2Int.zero;
                    double stableSince = EditorApplication.timeSinceStartup;
                    while (StopReason() == null)
                    {
                        var current = new Vector2Int(m_Camera.pixelWidth, m_Camera.pixelHeight);
                        double now = EditorApplication.timeSinceStartup;
                        if (current != size) { size = current; stableSince = now; }
                        if (size.x >= MinGameViewDimension && size.y >= MinGameViewDimension &&
                            ((size.x | size.y) & 1) == 0 && now - stableSince >= 0.15)
                            break;
                        yield return null;
                    }
                    if (StopReason() != null) yield break;
                }

                int status;
                while ((status = glx_rr_editor_host_end_user_execution(m_Generation)) == PendingStatus) yield return null;
                CheckNative(status, "end resized/reconfigured RR execution");
                SyncTargetSize();
                if (m_Camera)
                {
                    m_TargetWidth = m_Camera.pixelWidth;
                    m_TargetHeight = m_Camera.pixelHeight;
                }
                Debug.Log($"[Glx.DLSSRR][RR] Rebuilt RR resource generation for Game View/layout change; SDK session retained (generation {m_Generation}).");
            }

            IEnumerator<object> DrainResources(DlssRREditorRegistrationBackend backend)
            {
                if (backend == null) yield break;
                backend.StopExecutionAdmission();
                backend.TrySubmitCancelledAllocationBoundary();
                while (backend.ExecutionAwaitingReceipt || backend.InFlightWindowCount != 0)
                {
                    HarvestAllReady(backend, requireSuccess: false);
                    if (backend.ExecutionAwaitingReceipt || backend.InFlightWindowCount != 0)
                    {
                        EditorApplication.QueuePlayerLoopUpdate();
                        yield return null;
                    }
                }
                if (backend.HasActiveRegistration && !m_RegistrationCompleted)
                    while (!backend.TryFinishRegistration(out _, out _, out _, out _)) yield return null;

                if (backend.HasActiveRegistration && (m_LastTarget != 0 || backend.AllocationHandoffIdentity.handle != 0))
                {
                    while (!backend.TrySubmitRelease()) yield return null;
                    int releasedTicket;
                    ulong lastWork, releaseTarget, releaseCompleted;
                    while (!backend.TryFinishRetirement(out releasedTicket, out lastWork, out releaseTarget, out releaseCompleted))
                        yield return null;
                    if (m_LastTarget != 0)
                        Require(lastWork == m_LastTarget, "RR release receipt did not cover the final executed frame.");
                    Require(releaseTarget > m_LastBoundary && releaseCompleted >= releaseTarget,
                        "Invalid RR release fence coverage.");
                }
                else if (backend.HasActiveRegistration)
                {
                    while (!backend.TryDiscardExecutionRegistration()) yield return null;
                }

                // Keep a rejecting admission delegate until native user execution ends or session shutdown completes,
                // so the retired backend cannot re-register or submit while still referenced by the service.
                backend.AdmitPipelineFrame = _ => false;
                backend.ExecutionReadback = null;
                if (ReferenceEquals(m_Backend, backend)) m_Backend = null;
                if (ReferenceEquals(s_Backend, backend)) s_Backend = null;
            }

            IEnumerator<object> DrainAll()
            {
                State = "Stopping";
                using (var resources = DrainResources(m_Backend))
                    while (resources.MoveNext()) yield return null;
                State = "ReleasingFeature";
                var stop = EditorStreamlineJointSession.StopFeature(m_Generation);
                try
                {
                    while (stop.MoveNext())
                    {
                        EditorApplication.QueuePlayerLoopUpdate();
                        yield return null;
                    }
                }
                finally { (stop as IDisposable)?.Dispose(); }
                HostResetStatus = 0;
                PresentRestoreStatus = 0;
                m_Service.SetPipelineRRSettings(false, false, m_Service.RequestedQuality, m_Service.RequestedPreset);
            }
        }
    }
}
#endif
