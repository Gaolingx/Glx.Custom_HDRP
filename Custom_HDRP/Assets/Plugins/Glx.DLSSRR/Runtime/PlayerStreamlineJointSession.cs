using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.Rendering;

namespace Glx.DLSSRR.Runtime
{
    // PJ-CONST-01: single definition point for joint session and supervision constants.
    internal static class PlayerJointConstants
    {
        internal const double JointSdkStartTimeoutSeconds = 45.0;
        internal const double JointPresentStopTimeoutSeconds = 5.0;
        internal const int JointPresentArmMaxAttempts = 3;
        internal const double JointFeatureStopTimeoutSeconds = 10.0;
        internal const double LogicalAttachTimeoutSeconds = 30.0;
        internal const double LeaseRetirementTimeoutSeconds = 20.0;
        internal const double HostRetryBackoffSeconds = 2.0;
        internal const double SwitchSettleSeconds = 3.0;
    }

    internal struct PlayerJointHandoffInputs
    {
        public bool PlatformSupported;
        public bool PipelineAllowsRr;
        public bool RrRequested;
        public bool RrActiveOrAttaching;
        public bool ServiceAvailable;
        public bool PipelineAllowsSr;
        public bool FenceReady;
        public bool RrOwnsFence;
        public bool JointFaulted;
        public bool SrLogicalSessionActive;
        public bool BlocksRrHost;
    }

    internal static class PlayerJointHandoffPolicy
    {
        internal static bool WantsRr(in PlayerJointHandoffInputs p) =>
            p.PlatformSupported && p.PipelineAllowsRr && p.ServiceAvailable && p.RrRequested &&
            !p.JointFaulted && !p.SrLogicalSessionActive && !p.BlocksRrHost && (p.FenceReady || p.RrOwnsFence);

        internal static bool WantsSr(in PlayerJointHandoffInputs p) =>
            p.PipelineAllowsSr && !p.JointFaulted && !p.RrRequested && !p.RrActiveOrAttaching &&
            p.FenceReady && !p.BlocksRrHost;

        internal static bool InputLayoutChanged(in PlayerRrInputLayoutKey expected, in PlayerRrInputLayoutKey current) =>
            !expected.Equals(current);
    }

    internal readonly struct PlayerRrInputLayoutKey : IEquatable<PlayerRrInputLayoutKey>
    {
        internal readonly DlssRRQualityMode Quality;
        internal readonly DlssRRPreset Preset;
        internal readonly int ResolutionMode;
        internal readonly int ResolutionPreset;
        internal readonly float CustomScale;

        internal PlayerRrInputLayoutKey(DlssRRQualityMode quality, DlssRRPreset preset,
            int resolutionMode, int resolutionPreset, float customScale)
        {
            Quality = quality;
            Preset = preset;
            ResolutionMode = resolutionMode;
            ResolutionPreset = resolutionPreset;
            CustomScale = customScale;
        }

        public bool Equals(PlayerRrInputLayoutKey other) =>
            Quality == other.Quality && Preset == other.Preset &&
            ResolutionMode == other.ResolutionMode && ResolutionPreset == other.ResolutionPreset &&
            CustomScale.Equals(other.CustomScale);

        public override bool Equals(object obj) => obj is PlayerRrInputLayoutKey other && Equals(other);

        public override int GetHashCode() => unchecked((((((int)Quality * 397 ^ (int)Preset) * 397 ^ ResolutionMode) * 397 ^ ResolutionPreset) * 397) ^ CustomScale.GetHashCode());
    }

    // Bounded quit drain: veto only while a live session can still clean up and never past the deadline
    // or once the runner has reached a terminal state that no coroutine will resume from.
    internal static class PlayerQuitDrainPolicy
    {
        internal static bool ShouldVetoQuit(bool runnerStopped, double elapsedSinceQuitRequestSeconds, double drainTimeoutSeconds) =>
            !runnerStopped && elapsedSinceQuitRequestSeconds < drainTimeoutSeconds;
    }

    internal sealed class PlayerJointColdStartState
    {
        public IEnumerator Routine;
        public bool Done;
        public bool Failed;
        public string Error;
        public bool SdkStartSubmitted;
        public ulong DeviceGeneration;
    }

    // Coalesces concurrent EnsureStarted callers onto one cold start state. Pure managed, Editor-testable.
    internal sealed class PlayerJointColdStartGate
    {
        PlayerJointColdStartState m_Current;

        public PlayerJointColdStartState GetOrCreate(bool isReady, Func<PlayerJointColdStartState> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            if (isReady) return null;
            if (m_Current != null && (!m_Current.Done || !m_Current.Failed))
                return m_Current;
            m_Current = factory() ?? throw new InvalidOperationException("Cold start factory returned null.");
            return m_Current;
        }
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    internal sealed class PlayerJointSessionPump : MonoBehaviour
    {
        internal PlayerJointColdStartState State;

        void Update()
        {
            if (State == null || State.Done)
            {
                UnityEngine.Object.Destroy(gameObject);
                return;
            }
            bool moved;
            try
            {
                moved = State.Routine != null && State.Routine.MoveNext();
            }
            catch (Exception error)
            {
                State.Failed = true;
                State.Error = error.Message;
                if (State.SdkStartSubmitted)
                    PlayerStreamlineJointSession.MarkFaulted("cold start failed after SDK start: " + error.Message);
                else
                    PlayerStreamlineJointSession.DeferNextColdStart(PlayerJointConstants.HostRetryBackoffSeconds);
                State.Done = true;
                moved = false;
            }
            if (!moved || State.Done)
            {
                if (!State.Done)
                {
                    State.Done = true;
                    if (!State.Failed && !PlayerStreamlineJointSession.IsReady(out _))
                    {
                        State.Failed = true;
                        State.Error = "Joint cold start ended before the session became ready.";
                    }
                }
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        void OnDestroy()
        {
            PlayerStreamlineJointSession.NotifyPumpDestroyed(this);
        }
    }

    // Owns the single process-wide Streamline session shared by the SR and RR Player hosts.
    internal static class PlayerStreamlineJointSession
    {
        const uint JointFeatureFlags = 1u;
        static readonly PlayerJointColdStartGate s_Gate = new PlayerJointColdStartGate();
        static PlayerJointSessionPump s_Pump;
        static double s_NextColdStartAllowedTime;
        static bool s_Faulted;
        static bool s_StartLogged;

        internal static ulong JointFenceTarget { get; private set; }
        internal static ulong DeviceGeneration { get; private set; }
        internal static bool Faulted => s_Faulted;

        internal static bool IsReady(out ulong deviceGeneration)
        {
            try
            {
                RRResult ret = NativeRREditorHost.glx_rr_editor_host_joint_status(out deviceGeneration, out ulong fenceTarget);
                if (ret == RRResult.Ok && deviceGeneration != 0 && fenceTarget != 0)
                {
                    JointFenceTarget = fenceTarget;
                    DeviceGeneration = deviceGeneration;
                    return true;
                }
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            deviceGeneration = 0;
            return false;
        }

        internal static int StopFeatureOnce(ulong generation)
        {
            if (!IsReady(out _) || generation == 0) return 0;
            return (int)NativeRREditorHost.glx_rr_editor_host_joint_stop_feature(generation);
        }

        internal static IEnumerator StopFeature(ulong generation)
        {
            if (!IsReady(out _) || generation == 0) yield break;
            double deadline = Time.realtimeSinceStartup + PlayerJointConstants.JointFeatureStopTimeoutSeconds;
            int status;
            while ((status = StopFeatureOnce(generation)) != 0)
            {
                if (status != (int)RRResult.Pending)
                    throw new InvalidOperationException($"Joint RR feature stop failed: {status} {LastNativeError()}");
                if (Time.realtimeSinceStartup >= deadline)
                    throw new TimeoutException("Joint RR feature stop timed out.");
                yield return null;
            }
        }

        internal static IEnumerator EnsureStarted(string pluginsDirectory)
        {
            if (IsReady(out ulong readyGen))
            {
                DeviceGeneration = readyGen;
                yield break;
            }
            if (s_Faulted)
                throw new InvalidOperationException("Player joint Streamline session is faulted; restart Player.");

            if (Time.realtimeSinceStartup < s_NextColdStartAllowedTime)
            {
                double until = s_NextColdStartAllowedTime;
                while (Time.realtimeSinceStartup < until)
                {
                    if (IsReady(out readyGen))
                    {
                        DeviceGeneration = readyGen;
                        yield break;
                    }
                    if (s_Faulted)
                        throw new InvalidOperationException("Player joint Streamline session is faulted; restart Player.");
                    yield return null;
                }
            }

            PlayerJointColdStartState state = null;
            while (state == null)
            {
                if (IsReady(out readyGen))
                {
                    DeviceGeneration = readyGen;
                    yield break;
                }
                if (s_Faulted)
                    throw new InvalidOperationException("Player joint Streamline session is faulted; restart Player.");
                state = s_Gate.GetOrCreate(false, () =>
                {
                    var created = new PlayerJointColdStartState();
                    created.Routine = ColdStart(pluginsDirectory, created);
                    return created;
                });
                if (state == null) yield return null;
            }

            EnsurePump(state);
            while (!state.Done) yield return null;
            if (state.Failed)
                throw new InvalidOperationException(state.Error ?? "Player joint Streamline cold start failed.");
            if (!IsReady(out readyGen))
            {
                if (state.SdkStartSubmitted)
                    MarkFaulted("session not ready after SDK start fence.");
                throw new InvalidOperationException("Player joint Streamline session reported not ready after startup.");
            }
            DeviceGeneration = readyGen;
        }

        static void EnsurePump(PlayerJointColdStartState state)
        {
            if (s_Pump != null && s_Pump.State == state) return;
            var go = new GameObject("Glx Player Joint Session Pump") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            var pump = go.AddComponent<PlayerJointSessionPump>();
            pump.State = state;
            s_Pump = pump;
        }

        internal static void NotifyPumpDestroyed(PlayerJointSessionPump pump)
        {
            if (ReferenceEquals(s_Pump, pump)) s_Pump = null;
        }

        internal static void MarkFaulted(string reason)
        {
            if (s_Faulted) return;
            s_Faulted = true;
            Debug.LogError("[Glx.DLSSRR][Joint] Player joint Streamline session faulted (restart Player required): " + reason);
        }

        internal static void DeferNextColdStart(double seconds)
        {
            s_NextColdStartAllowedTime = Time.realtimeSinceStartup + seconds;
        }

        static IEnumerator ColdStart(string pluginsDirectory, PlayerJointColdStartState state)
        {
            double deadline = Time.realtimeSinceStartup + PlayerJointConstants.JointSdkStartTimeoutSeconds;
            string logDirectory = Path.Combine(Application.persistentDataPath, "GlxDLSSRR",
                "PlayerJoint-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(logDirectory);
            if (DlssLog.HostDirectoryLogging)
                Debug.Log($"[Glx.DLSSRR][Joint] Player joint Streamline host log directory: {logDirectory}");

            int status;
            double stopDeadline = Math.Min(deadline, Time.realtimeSinceStartup + PlayerJointConstants.JointPresentStopTimeoutSeconds);
            while ((status = (int)NativeRREditorHost.glx_rr_editor_host_present_stop()) == (int)RRResult.Pending)
            {
                if (Time.realtimeSinceStartup >= stopDeadline)
                {
                    MarkFaulted("present_stop drain timed out; residual native session present.");
                    throw new TimeoutException("Joint host present_stop timed out.");
                }
                yield return null;
            }
            CheckNative(status, "joint host present_stop");
            int resetStatus = (int)NativeRREditorHost.glx_rr_editor_host_reset();
            if (resetStatus != 0)
            {
                MarkFaulted($"joint host reset returned {resetStatus}; residual native session present.");
                throw new InvalidOperationException($"Joint host reset failed: {resetStatus} {LastNativeError()}");
            }

            var observation = NativeRREditorHost.glx_rr_editor_host_observation_event(out var observationId, out var generation);
            Require(observation != IntPtr.Zero && generation != 0 && observationId >= 0,
                "Native joint device observation is unavailable.");
            Issue(observation, observationId, generation);
            ulong observed;
            RRResult devStatus;
            while ((devStatus = NativeRREditorHost.glx_rr_get_host_device_generation(out observed)) == RRResult.Pending ||
                   devStatus == RRResult.NotInitialized)
            {
                if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Joint device observation timed out.");
                yield return null;
            }
            CheckNative((int)devStatus, "joint device observation fence");
            Require(observed == generation, "Unity changed its D3D12 device generation during joint observation.");

            for (int attempt = 1; ; ++attempt)
            {
                var logName = attempt == 1 ? "Dxgi.csv" : $"Dxgi-{attempt}.csv";
                int armStatus = (int)NativeRREditorHost.glx_rr_editor_host_present_observe(generation, IntPtr.Zero,
                    Path.Combine(logDirectory, logName));
                if (armStatus != 0)
                {
                    if (attempt < PlayerJointConstants.JointPresentArmMaxAttempts && Time.realtimeSinceStartup < deadline)
                    {
                        double retryAt = Time.realtimeSinceStartup + PlayerJointConstants.HostRetryBackoffSeconds;
                        while (Time.realtimeSinceStartup < retryAt) yield return null;
                        continue;
                    }
                    CheckNative(armStatus, "arm Player joint Present observation");
                }
                while ((status = (int)NativeRREditorHost.glx_rr_editor_host_present_candidate(generation)) == (int)RRResult.Pending)
                {
                    if (Time.realtimeSinceStartup >= deadline)
                        throw new TimeoutException("Player joint Present candidate timed out.");
                    yield return null;
                }
                if (status == (int)RRResult.Unavailable && attempt < PlayerJointConstants.JointPresentArmMaxAttempts)
                {
                    double retryAt = Time.realtimeSinceStartup + PlayerJointConstants.HostRetryBackoffSeconds;
                    while (Time.realtimeSinceStartup < retryAt) yield return null;
                    continue;
                }
                CheckNative(status, "Player joint Present candidate");
                break;
            }

            var config = new NativeRRInitDesc
            {
                structSize = (uint)Marshal.SizeOf<NativeRRInitDesc>(),
                logLevel = 2,
                flags = JointFeatureFlags
            };
            IntPtr startCallback;
            int startEventId, startTicket;
            try
            {
                config.pluginDir = Marshal.StringToCoTaskMemUTF8(pluginsDirectory);
                config.logDir = Marshal.StringToCoTaskMemUTF8(logDirectory);
                config.appId = Marshal.StringToCoTaskMemUTF8("0");
                config.engineVersion = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
                CheckNative((int)NativeRREditorHost.glx_rr_editor_host_stage_sdk_start_v2(generation, config,
                    out startEventId, out startTicket, out startCallback), "stage joint SDK start");
            }
            finally
            {
                if (config.pluginDir != IntPtr.Zero) Marshal.FreeCoTaskMem(config.pluginDir);
                if (config.logDir != IntPtr.Zero) Marshal.FreeCoTaskMem(config.logDir);
                if (config.appId != IntPtr.Zero) Marshal.FreeCoTaskMem(config.appId);
                if (config.engineVersion != IntPtr.Zero) Marshal.FreeCoTaskMem(config.engineVersion);
            }
            state.SdkStartSubmitted = true;
            Issue(startCallback, startEventId, (ulong)startTicket);

            ulong startTarget = 0, startCompleted = 0;
            while ((status = (int)NativeRREditorHost.glx_rr_editor_host_sdk_result_v2(generation, startTicket,
                       out startTarget, out startCompleted)) == (int)RRResult.Pending)
            {
                if (Time.realtimeSinceStartup >= deadline)
                    throw new TimeoutException("Joint SDK start fence timed out.");
                yield return null;
            }
            CheckNative(status, "joint SDK start fence");
            Require(startTarget != 0 && startCompleted >= startTarget && startCompleted != ulong.MaxValue,
                "Invalid joint SDK start fence receipt.");

            while ((status = (int)NativeRREditorHost.glx_rr_editor_host_present_candidate(generation)) == (int)RRResult.Pending)
            {
                if (Time.realtimeSinceStartup >= deadline)
                    throw new TimeoutException("Joint Present candidate after SDK start timed out.");
                yield return null;
            }
            CheckNative(status, "joint Present candidate after SDK start");
            Require(IsReady(out ulong activeGen) && activeGen == generation,
                "Joint status not ready after SDK start fence.");
            DeviceGeneration = activeGen;
            state.DeviceGeneration = activeGen;
            if (!s_StartLogged)
            {
                s_StartLogged = true;
                Debug.Log($"[Glx.DLSSRR][Joint] Player joint Streamline session started (DLSS + DLSS_RR): device={activeGen} sdkFence={startTarget}.");
            }
        }

        static void Issue(IntPtr function, int id, ulong data)
        {
            Require(function != IntPtr.Zero && id >= 0, "Invalid joint session render event.");
            using var commands = new CommandBuffer { name = "GLX Player joint Streamline lifecycle" };
            commands.IssuePluginEventAndData(function, id, new IntPtr(checked((long)data)));
            Graphics.ExecuteCommandBuffer(commands);
        }

        static string LastNativeError()
        {
            var buffer = new byte[512];
            var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                NativeRREditorHost.glx_rr_get_last_error(handle.AddrOfPinnedObject(), (uint)buffer.Length);
                return Encoding.UTF8.GetString(buffer).TrimEnd('\0');
            }
            catch (Exception error) { return error.Message; }
            finally { handle.Free(); }
        }

        static void CheckNative(int status, string stage)
        {
            if (status != 0) throw new InvalidOperationException($"{stage}: {status} {LastNativeError()}");
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
#else
    internal static class PlayerStreamlineJointSession
    {
        internal static ulong JointFenceTarget => 0;
        internal static ulong DeviceGeneration => 0;
        internal static bool Faulted => false;

        internal static bool IsReady(out ulong deviceGeneration)
        {
            deviceGeneration = 0;
            return false;
        }

        internal static int StopFeatureOnce(ulong generation) => 0;

        internal static IEnumerator StopFeature(ulong generation) => EmptyRoutine();

        internal static IEnumerator EnsureStarted(string pluginsDirectory) => EmptyRoutine();

        static IEnumerator EmptyRoutine() { yield break; }
    }
#endif
}
