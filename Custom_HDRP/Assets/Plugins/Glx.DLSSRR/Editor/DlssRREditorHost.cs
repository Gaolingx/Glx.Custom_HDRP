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
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Debug = UnityEngine.Debug;

namespace Glx.DLSSRR.Editor
{
    internal static class DlssRREditorHostRuntime
    {
        const string Dll = "GlxDLSSRREditorHost";
        const string PreviewTitleValue = "GLX DLSS-RR Editor Preview";
        const int PendingStatus = 8;
        const int UnavailableStatus = 1;
        const int TargetWidthValue = 1920;
        const int TargetHeightValue = 1080;
        const double RunDeadlineSeconds = 180;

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
        [DllImport(Dll)] static extern int glx_rr_editor_host_force_reset();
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
                failureCode = UnavailableStatus;
                reason = "RR Editor host is not ready yet.";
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
        static double s_Deadline;
        static bool s_StopRequested;
        static string s_HostLogDirectory;

        static uint s_ReadbackFrame;
        static bool s_ReadsInvalid;
        static readonly Dictionary<string, (int texture, Vector2Int size, byte[] bytes)> s_Reads =
            new Dictionary<string, (int, Vector2Int, byte[])>();

        public static bool Active => s_Run != null;
        public static bool Completed { get; private set; }
        public static string State { get; private set; } = "Idle";
        public static string Error { get; private set; }
        public static string CleanupError { get; private set; }
        public static string HostLogDirectory => s_HostLogDirectory;
        public static RenderTexture PreviewTexture => s_Target;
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
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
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
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                if (DlssRRUserSettings.RayReconstructionEnabled)
                    StartIfAllowed();
            }
            else if (state == PlayModeStateChange.ExitingPlayMode)
            {
                s_StopRequested = true;
                if (s_Run != null) FinishRun(null);
            }
        }

        [MenuItem("Tools/DLSS-RR/Ray Reconstruction/Enable User Option")]
        static void MenuEnable()
        {
            if (!DlssRRUserSettings.SetRayReconstructionEnabled(true))
                Debug.LogWarning("[Glx.DLSSRR] User option saved, but the active runtime mode is locked by command-line configuration.");
            if (EditorApplication.isPlaying) StartIfAllowed();
            else Debug.Log("[Glx.DLSSRR] User option enabled. Enter Play Mode with an RR-enabled HDRP pipeline asset to run the Editor host.");
        }

        [MenuItem("Tools/DLSS-RR/Ray Reconstruction/Disable User Option")]
        static void MenuDisable()
        {
            DlssRRUserSettings.SetRayReconstructionEnabled(false);
            RequestStop();
        }

        public static void RequestStop() => s_StopRequested = true;

        public static void StartIfAllowed()
        {
            if (s_Run != null || !Application.isPlaying) return;
            if (!DlssRRUserSettings.RayReconstructionEnabled)
            {
                Debug.Log("[Glx.DLSSRR] Editor RR host not started: explicit user option is off.");
                return;
            }
            if (Application.platform != RuntimePlatform.WindowsEditor || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                Debug.LogWarning("[Glx.DLSSRR] Editor RR host requires Windows D3D12; falling back to Classic.");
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
            try
            {
                int previous = glx_rr_editor_host_force_reset();
                if (previous != 0)
                {
                    Debug.LogWarning("[Glx.DLSSRR] Resetting stale native Editor RR host state failed: " + previous + " " + LastNativeErrorText());
                    return;
                }
            }
            catch (Exception cleanup)
            {
                Debug.LogWarning("[Glx.DLSSRR] Resetting stale native Editor RR host state failed: " + cleanup.Message);
                return;
            }
            ResetReport();
            s_StopRequested = false;
            State = "Starting";
            s_Deadline = EditorApplication.timeSinceStartup + RunDeadlineSeconds;
            s_Run = Run(pipeline, service);
            EditorApplication.update -= Tick;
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
                if (!Application.isPlaying && State != "Stopping" && State != "StoppingSdk")
                {
                    FinishRun(null);
                    return;
                }
                if (State != "Stopping" && EditorApplication.timeSinceStartup > s_Deadline)
                    throw new TimeoutException("RR Editor host did not complete before its deadline.");
                if (s_Window) s_Window.Repaint();
                bool moved;
                try { moved = s_Run.MoveNext(); }
                catch (Exception error)
                {
                    FinishRun(error);
                    return;
                }
                if (moved) return;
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
            if (error != null) Error = error.ToString();
            if (string.IsNullOrEmpty(Error) && !string.IsNullOrEmpty(CleanupError)) Error = CleanupError;
            Completed = true;
            State = string.IsNullOrEmpty(Error) ? "Stopped" : "Failed";
            if (!string.IsNullOrEmpty(Error)) Debug.LogError("[Glx.DLSSRR] Editor RR host failed: " + Error);
            else Debug.Log($"[Glx.DLSSRR] Editor RR host stopped after {SuccessfulFrames} successful RR frame(s).");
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

        static IntPtr FindTargetWindow()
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

        static byte[] ReadTargetBytes(RenderTexture target)
        {
            var read = AsyncGPUReadback.Request(target, 0);
            read.WaitForCompletion();
            Require(!read.hasError, "Could not read the final camera target.");
            var data = read.GetData<byte>().ToArray();
            Require(data.LongLength == (long)target.width * target.height * 4, "Final camera target readback has an unexpected size.");
            return data;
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

        static IEnumerator Run(HDRenderPipelineAsset pipeline, DLSSRRRuntimeService service)
        {
            bool sdkStarted = false;
            bool presentArmed = false;
            bool sdkStopped = false;
            int frames = 0;
            int lastAdmittedFrame = -1;
            Camera camera = null;
            try
            {
                Application.runInBackground = true;
                Require(pipeline != null && pipeline.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction,
                    "Active HDRP pipeline asset does not allow DLSS Ray Reconstruction.");
                var settings = pipeline.currentPlatformRenderPipelineSettings;
                if (settings.colorBufferFormat == RenderPipelineSettings.ColorBufferFormat.R11G11B10)
                    Debug.LogWarning("[Glx.DLSSRR] HDRP color buffer is R11G11B10; reduced HDR precision and missing alpha may affect DLSS-RR quality. Continuing.");
                else
                    Require(settings.colorBufferFormat == RenderPipelineSettings.ColorBufferFormat.R16G16B16A16,
                        "RR requires an FP16 or R11G11B10 HDRP color buffer on the active pipeline asset.");
                if (settings.postProcessSettings.bufferFormat == PostProcessBufferFormat.R11G11B10)
                    Debug.LogWarning("[Glx.DLSSRR] HDRP post-processing buffer is R11G11B10; the RR source is quantized to 11/10-bit HDR and may lose alpha and precision, which may affect DLSS-RR quality. Continuing.");
                else
                    Require(settings.postProcessSettings.bufferFormat == PostProcessBufferFormat.R16G16B16A16,
                        "RR requires an FP16 or R11G11B10 HDRP post-processing buffer on the active pipeline asset.");
                Require(settings.supportRayTracing && settings.supportSSR && settings.supportSSGI,
                    "RR requires Ray Tracing, SSR and SSGI to be supported by the active pipeline asset.");
                Require(!UnityEngine.FrameDebugger.enabled,
                    "Frame Debugger is enabled; close it and re-enter Play Mode before running RR.");

                State = "PreparingScene";
                camera = Camera.main;
                Require(camera, "No primary camera is available for the RR Editor host.");
                s_Camera = camera;
                var binding = camera.GetComponent<DlssRRCameraBinding>();
                Require(binding && binding.profile && binding.profile.certified,
                    "The primary camera requires the certified Sponza Camera_1 content profile.");
                var hd = camera.GetComponent<HDAdditionalCameraData>();
                Require(hd != null, "The primary camera requires HDAdditionalCameraData.");

                s_OriginalCameras = UnityEngine.Object.FindObjectsOfType<Camera>();
                s_OriginalEnabled = new bool[s_OriginalCameras.Length];
                s_OriginalTargets = new RenderTexture[s_OriginalCameras.Length];
                for (int i = 0; i < s_OriginalCameras.Length; ++i)
                {
                    s_OriginalEnabled[i] = s_OriginalCameras[i].enabled;
                    s_OriginalTargets[i] = s_OriginalCameras[i].targetTexture;
                    if (s_OriginalCameras[i] != camera) s_OriginalCameras[i].enabled = false;
                }
                foreach (var behaviour in camera.GetComponents<MonoBehaviour>())
                    if (behaviour && !(behaviour is HDAdditionalCameraData) && !(behaviour is DlssRRCameraBinding))
                        behaviour.enabled = false;
                camera.enabled = false;
                hd.xrRendering = hd.allowDynamicResolution = hd.allowDeepLearningSuperSampling = false;
                camera.stereoTargetEye = StereoTargetEyeMask.None;

                s_Target = new RenderTexture(TargetWidthValue, TargetHeightValue, 0, GraphicsFormat.R8G8B8A8_SRGB);
                Require(s_Target.Create(), "Could not create the RR preview target.");
                TargetWidth = s_Target.width;
                TargetHeight = s_Target.height;
                camera.targetTexture = s_Target;

                s_HostLogDirectory = Path.Combine(Application.temporaryCachePath, "GlxDLSSRR",
                    "EditorHost-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(s_HostLogDirectory);

                s_Window = ScriptableObject.CreateInstance<DlssRREditorPreviewWindow>();
                s_Window.titleContent = new GUIContent(PreviewTitleValue);
                s_Window.ShowUtility();
                s_Window.position = new Rect(70, 100, 740, 480);
                for (int i = 0; i < 8; ++i) { RenderRaw(camera); yield return null; }
                Require(RenderPipelineManager.currentPipeline is HDRenderPipeline, "The scene did not render through HDRP.");

                State = "ObservingDevice";
                var observation = glx_rr_editor_host_observation_event(out var observationId, out var generation);
                Require(observation != IntPtr.Zero && generation != 0 && observationId >= 0, "Native Editor device observation is unavailable.");
                Issue(observation, observationId, generation);
                int status;
                ulong observed;
                while ((status = glx_rr_get_host_device_generation(out observed)) == PendingStatus || status == 2)
                {
                    RenderRaw(camera);
                    yield return null;
                }
                CheckNative(status, "device observation fence");
                Require(observed == generation, "Unity changed its D3D12 device generation.");
                DeviceGeneration = generation;

                var hwnd = FindTargetWindow();
                CheckNative(glx_rr_editor_host_present_observe(generation, hwnd,
                    Path.Combine(s_HostLogDirectory, "Dxgi.csv")), "arm preview Present observation");
                presentArmed = true;
                while ((status = glx_rr_editor_host_present_candidate(generation)) == PendingStatus)
                {
                    RenderRaw(camera);
                    yield return null;
                }
                CheckNative(status, "preview Present candidate");

                State = "StartingSdk";
                var plugins = Path.Combine(Application.dataPath, "Plugins/Glx.DLSSRR/x86_64");
                Require(Directory.Exists(plugins) && File.Exists(Path.Combine(plugins, "sl.interposer.dll")),
                    "Local Streamline SDK files are not staged in the plugin x86_64 directory.");
                var config = new InitDesc { size = (uint)Marshal.SizeOf<InitDesc>(), logLevel = 2 };
                int startId;
                IntPtr startCallback;
                try
                {
                    config.plugins = Marshal.StringToCoTaskMemUTF8(plugins);
                    config.logs = Marshal.StringToCoTaskMemUTF8(s_HostLogDirectory);
                    config.app = Marshal.StringToCoTaskMemUTF8("0");
                    config.engine = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
                    CheckNative(glx_rr_editor_host_stage_sdk_start(generation, config, out startId, out startCallback), "stage SDK start");
                }
                finally
                {
                    Marshal.FreeCoTaskMem(config.plugins);
                    Marshal.FreeCoTaskMem(config.logs);
                    Marshal.FreeCoTaskMem(config.app);
                    Marshal.FreeCoTaskMem(config.engine);
                }
                sdkStarted = true;
                Issue(startCallback, startId, generation);
                ulong startTarget, startCompleted;
                while ((status = glx_rr_editor_host_sdk_result(generation, startId, out startTarget, out startCompleted)) == PendingStatus)
                {
                    RenderRaw(camera);
                    yield return null;
                }
                CheckNative(status, "SDK start fence");
                Require(startTarget != 0 && startCompleted >= startTarget && startCompleted != ulong.MaxValue, "Invalid SDK start fence receipt.");
                SdkStartTarget = startTarget;
                SdkStartCompleted = startCompleted;
                for (int i = 0; i < 8; ++i) { RenderRaw(camera); yield return null; }
                s_Window.position = new Rect(70, 100, 900, 560);
                for (int i = 0; i < 12; ++i) { RenderRaw(camera); yield return null; }
                CheckNative(glx_rr_editor_host_present_candidate(generation), "preview Present candidate after resize");
                Require(FindTargetWindow() == hwnd, "Preview window changed after resize.");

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

                var guideType = typeof(HDRenderPipeline).Assembly.GetType(
                    "UnityEngine.Rendering.HighDefinition.RRGuideCapture", true);
                s_FreshInputField = guideType.GetField("ReplayFreshInputVerified", BindingFlags.Static | BindingFlags.NonPublic);
                Require(s_FreshInputField != null && s_FreshInputField.GetValue(null) == null,
                    "The RR fresh-input hook is unavailable or already owned.");
                s_FreshInputField.SetValue(null, (Func<bool>)(() => true));

                binding.Rebind();
                Require(binding.CertifyContent(Array.Empty<ulong>()), "Could not certify the signed Sponza Camera_1 content.");
                Require(service.QuerySupport(out var supportCode, out var supportReason),
                    $"RR SDK support query failed: {supportCode} {supportReason}");
                Require(service.RequestedMode == DlssRRRequestedMode.RayReconstruction &&
                    DlssRRUserSettings.RayReconstructionEnabled,
                    "The explicit RR user option was disabled before registration.");

                int cameraId = camera.GetInstanceID();
                HDCamera.GetOrCreate(camera).Reset();
                service.RequestResetHistory(cameraId);

                State = "Registering";
                yield return null;
                int registrationFrame = Time.frameCount;
                lastAdmittedFrame = registrationFrame;
                frames = 1;
                backend.AdmitExecutionRender((uint)frames, (uint)registrationFrame, unchecked((uint)cameraId));
                RenderRaw(camera);
                ulong registrationGeneration = 0, registrationTarget = 0, registrationCompleted = 0;
                int registrationTicket = 0;
                bool registered = false;
                for (int wait = 0; wait < 240; ++wait)
                {
                    if (backend.TryFinishRegistration(out registrationGeneration, out registrationTicket,
                        out registrationTarget, out registrationCompleted))
                    {
                        registered = true;
                        break;
                    }
                    yield return null;
                }
                Require(registered, "RR resource registration did not complete.");
                RegistrationCompleted = true;
                RegistrationTicket = registrationTicket;
                RegistrationTarget = registrationTarget;
                RegistrationCompletedFence = registrationCompleted;
                Require(registrationGeneration != 0 && registrationTicket != 0 && registrationTarget != 0 &&
                    registrationCompleted >= registrationTarget && registrationCompleted != ulong.MaxValue,
                    "Invalid RR registration fence receipt.");

                State = "Running";
                while (!s_StopRequested && DlssRRUserSettings.RayReconstructionEnabled &&
                    service.RequestedMode == DlssRRRequestedMode.RayReconstruction)
                {
                    if (UnityEngine.FrameDebugger.enabled)
                    {
                        Debug.LogWarning("[Glx.DLSSRR] Frame Debugger is enabled; stopping the RR Editor host and returning to Classic.");
                        break;
                    }
                    yield return null;
                    if (s_StopRequested || !DlssRRUserSettings.RayReconstructionEnabled ||
                        service.RequestedMode != DlssRRRequestedMode.RayReconstruction) break;
                    if (UnityEngine.FrameDebugger.enabled)
                    {
                        Debug.LogWarning("[Glx.DLSSRR] Frame Debugger is enabled; stopping the RR Editor host and returning to Classic.");
                        break;
                    }
                    if (Time.frameCount <= lastAdmittedFrame) continue;

                    int unityFrame = Time.frameCount;
                    int admission = frames + 1;
                    BeginReadbacks(unchecked((uint)unityFrame));
                    backend.AdmitExecutionRender((uint)admission, (uint)unityFrame, unchecked((uint)cameraId));
                    frames = admission;
                    lastAdmittedFrame = unityFrame;
                    RenderRaw(camera);
                    var ldr = ReadTargetBytes(s_Target);

                    bool finished = false;
                    (uint ordinal, uint frame, uint viewport, ulong generation, uint handle, int create, int allocate,
                        int evaluate, ulong target, ulong boundary, ulong completed, DlssRRExecutionOutcome outcome,
                        int failure, int? sdkResult, bool handoffAccepted, int handoffEntries, ulong deviceGeneration,
                        bool reset, float preExposure, float exposureScale) receipt = default;
                    for (int wait = 0; wait < 240; ++wait)
                    {
                        if (backend.ExecutionAwaitingReadbacks && !ReadbacksComplete())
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
                    Require(ValidateVisibleProof(out var proofDetail), "RR visible output proof failed: " + proofDetail);
                    VisibleProofVerified = true;
                    VisibleProofDetail = proofDetail;
                    if (FirstFrameRgba == null)
                    {
                        FirstFrameRgba = ldr;
                        FirstFrameSize = new Vector2Int(s_Target.width, s_Target.height);
                    }
                    ++SuccessfulFrames;
                }

                State = "Stopping";
                s_StopRequested = true;
                if (SuccessfulFrames > 0)
                {
                    Require(backend.TrySubmitRelease(), "RR RELEASE could not be submitted.");
                    ReleaseSubmitted = true;
                    int releaseTicket = 0;
                    ulong lastWork = 0, releaseTarget = 0, releaseCompleted = 0;
                    for (int wait = 0; ; ++wait)
                    {
                        if (backend.TryFinishRetirement(out releaseTicket, out lastWork, out releaseTarget, out releaseCompleted))
                            break;
                        Require(wait < 240, "RR RELEASE or exact resource retirement acknowledgement did not complete.");
                        if (wait < 8)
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
                else
                {
                    bool discarded = false;
                    for (int wait = 0; wait < 120; ++wait)
                    {
                        if (backend.TryDiscardExecutionRegistration()) { discarded = true; break; }
                        yield return null;
                    }
                    Require(discarded, "Unused RR registration could not be discarded.");
                    RegistrationDiscarded = true;
                }

                State = "StoppingSdk";
                int stopId = -1;
                IntPtr stopCallback = IntPtr.Zero;
                for (int wait = 0; ; ++wait)
                {
                    status = glx_rr_editor_host_stage_sdk_stop(generation, out stopId, out stopCallback);
                    if (status != PendingStatus) break;
                    Require(wait < 240, "Editor SDK stop staging did not become ready.");
                    yield return null;
                }
                CheckNative(status, "stage SDK stop");
                Issue(stopCallback, stopId, generation);
                bool stopFenceObserved = false;
                ulong stopTarget = 0, stopCompleted = 0;
                for (int wait = 0; ; ++wait)
                {
                    status = glx_rr_editor_host_sdk_result(generation, stopId, out stopTarget, out stopCompleted);
                    if (!stopFenceObserved && stopTarget > startTarget && stopCompleted >= stopTarget && stopCompleted != ulong.MaxValue)
                    {
                        stopFenceObserved = true;
                        SdkStopTarget = stopTarget;
                        SdkStopCompleted = stopCompleted;
                        SdkStopFenceTarget = stopTarget;
                        SdkStopFenceCompleted = stopCompleted;
                    }
                    if (status != PendingStatus) break;
                    Require(wait < 600, "Editor SDK stop fence did not complete.");
                    yield return null;
                }
                SdkStopStatus = status;
                CheckNative(status, "SDK shutdown and stop fence");
                Require(stopFenceObserved, "Invalid SDK stop fence receipt.");
                sdkStopped = true;
                int unload = PendingStatus;
                double unloadDeadline = EditorApplication.timeSinceStartup + 6;
                while ((unload = glx_rr_editor_host_sdk_unload_result(generation, stopId)) == PendingStatus)
                {
                    Require(EditorApplication.timeSinceStartup < unloadDeadline,
                        "Editor SDK module unload observation did not complete.");
                    yield return null;
                }
                SdkUnloadStatus = unload;
                int restore = glx_rr_editor_host_present_stop();
                PresentRestoreStatus = restore;
                presentArmed = false;
                if (restore != 0)
                    CleanupError = "restore native Present entrypoints: " + restore + " " + LastNativeErrorText();
                State = "Stopped";
            }
            finally
            {
                if (s_FreshInputField != null)
                {
                    try { s_FreshInputField.SetValue(null, null); } catch (Exception cleanup) { CleanupError += cleanup.Message; }
                    s_FreshInputField = null;
                }
                if (s_Backend != null) s_Backend.ExecutionReadback = null;
                s_Backend = null;
                if (s_Window) { s_Window.Close(); s_Window = null; }
                if (s_VolumeObject) UnityEngine.Object.Destroy(s_VolumeObject);
                s_VolumeObject = null;
                if (s_VolumeProfile) UnityEngine.Object.Destroy(s_VolumeProfile);
                s_VolumeProfile = null;
                if (s_Camera) s_Camera.targetTexture = null;
                if (s_Target)
                {
                    s_Target.Release();
                    UnityEngine.Object.Destroy(s_Target);
                }
                s_Target = null;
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
                try
                {
                    int normalReset = glx_rr_editor_host_reset();
                    if (normalReset == 0) HostResetStatus = 0;
                    else
                    {
                        int forcedReset = glx_rr_editor_host_force_reset();
                        HostResetStatus = forcedReset;
                        if (forcedReset == 0)
                            Debug.Log("[Glx.DLSSRR] Editor RR host required forced cleanup after normal reset returned " + normalReset + ".");
                        else
                            CleanupError = (CleanupError ?? string.Empty) + " Editor host reset: " + normalReset +
                                " force: " + forcedReset + " " + LastNativeErrorText() + ".";
                    }
                }
                catch (Exception cleanup)
                {
                    HostResetStatus = int.MinValue;
                    CleanupError = (CleanupError ?? string.Empty) + cleanup.Message;
                }
                if (presentArmed)
                {
                    try
                    {
                        int restore = glx_rr_editor_host_present_stop();
                        PresentRestoreStatus = restore;
                        presentArmed = false;
                        if (restore != 0)
                            CleanupError = (CleanupError ?? string.Empty) + " Present restore after failure: " + restore + ".";
                    }
                    catch (Exception cleanup) { CleanupError = (CleanupError ?? string.Empty) + cleanup.Message; }
                }
                if (HostResetStatus == 0)
                    service.TryInstallBackend(new DeferredBackend(), out _);
                if (!sdkStopped && sdkStarted && HostResetStatus != 0)
                    CleanupError = (CleanupError ?? string.Empty) + " SDK stop not completed before cleanup.";
            }
        }
    }

    internal sealed class DlssRREditorPreviewWindow : EditorWindow
    {
        void OnGUI()
        {
            var target = DlssRREditorHostRuntime.PreviewTexture;
            if (!target) return;
            GUI.DrawTexture(new Rect(0, 0, position.width, position.height), target, ScaleMode.ScaleToFit, false);
        }
    }
}
#endif
