#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Glx.DLSSRR.Editor
{
    // Owns the single process-wide Streamline session shared by the SR and RR Editor hosts.
    // The SDK session and Present observation stay resident for the whole Editor process once started;
    // feature hosts only attach/detach logical sessions and never call slShutdown / FreeLibrary.
    internal static class EditorStreamlineJointSession
    {
        const string Dll = "GlxDLSSRREditorHost";
        const uint JointFeatureFlags = 1;
        const int PendingStatus = 8;
        const int UnavailableStatus = 1;
        const double StartupDeadlineSeconds = 45;

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        struct InitDesc
        {
            public uint size;
            public IntPtr plugins, logs, app, engine;
            public uint logLevel, flags;
        }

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
        [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_start_v2(ulong generation, in InitDesc config,
            out int eventId, out int startTicket, out IntPtr callback);
        [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_result_v2(ulong generation, int ticket,
            out ulong target, out ulong completed);
        [DllImport(Dll)] static extern int glx_rr_editor_host_joint_status(out ulong deviceGeneration, out ulong beginFenceTarget);
        [DllImport(Dll)] static extern int glx_rr_editor_host_joint_stop_feature(ulong generation);
        [DllImport(Dll)] static extern int glx_rr_get_last_error([Out] byte[] buffer, uint size);

        public static ulong DeviceGeneration { get; private set; }
        public static string LogDirectory { get; private set; }

        public static bool IsReady(out ulong deviceGeneration)
        {
            try
            {
                int status = glx_rr_editor_host_joint_status(out deviceGeneration, out _);
                if (status == 0 && deviceGeneration != 0)
                {
                    DeviceGeneration = deviceGeneration;
                    return true;
                }
                return false;
            }
            catch (EntryPointNotFoundException)
            {
                deviceGeneration = 0;
                return false;
            }
        }

        public static int StopFeatureOnce(ulong generation)
        {
            if (!IsReady(out ulong activeGen) || generation == 0 || generation != activeGen) return 0;
            return glx_rr_editor_host_joint_stop_feature(generation);
        }

        public static IEnumerator StopFeature(ulong generation)
        {
            if (!IsReady(out ulong activeGen) || generation == 0 || generation != activeGen) yield break;
            double deadline = EditorApplication.timeSinceStartup + 10.0;
            int status;
            while ((status = glx_rr_editor_host_joint_stop_feature(generation)) == PendingStatus)
            {
                if (EditorApplication.timeSinceStartup >= deadline)
                    throw new TimeoutException("Joint RR feature stop timed out.");
                yield return null;
            }
            if (status != 0) throw new InvalidOperationException($"Joint RR feature stop failed: {status} {LastErrorText()}");
        }

        sealed class ColdStartState
        {
            public IEnumerator Routine;
            public bool Done, Failed;
            public string Error;
        }

        static ColdStartState s_ColdStart;

        public static IEnumerator EnsureStarted(string plugins)
        {
            if (IsReady(out _)) yield break;
            if (s_ColdStart == null)
            {
                s_ColdStart = new ColdStartState { Routine = ColdStart(plugins) };
                EditorApplication.update += PumpColdStart;
            }
            ColdStartState state = s_ColdStart;
            while (!state.Done) yield return null;
            if (state.Failed) throw new InvalidOperationException(state.Error);
            if (!IsReady(out _))
                throw new InvalidOperationException("Joint Streamline session reported not ready after startup.");
        }

        static void PumpColdStart()
        {
            var state = s_ColdStart;
            if (state == null || state.Done)
            {
                EditorApplication.update -= PumpColdStart;
                return;
            }
            try
            {
                if (state.Routine.MoveNext())
                {
                    EditorApplication.QueuePlayerLoopUpdate();
                    return;
                }
            }
            catch (Exception error)
            {
                state.Failed = true;
                state.Error = error.Message;
            }
            (state.Routine as IDisposable)?.Dispose();
            state.Done = true;
            EditorApplication.update -= PumpColdStart;
        }

        static IEnumerator ColdStart(string plugins)
        {
            double deadline = EditorApplication.timeSinceStartup + StartupDeadlineSeconds;
            LogDirectory = Path.Combine(Application.temporaryCachePath, "GlxDLSSRR",
                $"EditorJoint-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(LogDirectory);
            if (Glx.DLSSRR.Runtime.DlssLog.HostDirectoryLogging)
                Debug.Log($"[Glx.DLSSRR][Joint] Editor joint Streamline host log directory: {LogDirectory}");

            int status;
            double stopDeadline = EditorApplication.timeSinceStartup + 5.0;
            while ((status = glx_rr_editor_host_present_stop()) == PendingStatus)
            {
                if (EditorApplication.timeSinceStartup >= stopDeadline)
                    throw new TimeoutException("Joint host present_stop timed out.");
                yield return null;
            }
            CheckNative(status, "joint host present_stop");
            CheckNative(glx_rr_editor_host_reset(), "joint host reset");

            var observation = glx_rr_editor_host_observation_event(out var observationId, out ulong generation);
            Require(observation != IntPtr.Zero && generation != 0 && observationId >= 0,
                "Native joint device observation is unavailable.");
            Issue(observation, observationId, generation);
            ulong observed;
            while ((status = glx_rr_get_host_device_generation(out observed)) == PendingStatus || status == 2)
            {
                if (EditorApplication.timeSinceStartup >= deadline)
                    throw new TimeoutException("Joint device observation timed out.");
                yield return null;
            }
            CheckNative(status, "joint device observation fence");
            Require(observed == generation, "Unity changed its D3D12 device generation during joint observation.");

            IntPtr window;
            for (int attempt = 1; ; ++attempt)
            {
                while ((window = FindUnityMainWindow()) == IntPtr.Zero)
                {
                    if (EditorApplication.timeSinceStartup >= deadline)
                        throw new TimeoutException("Unity Editor main window unavailable for joint Present observation.");
                    yield return null;
                }
                var logName = attempt == 1 ? "Dxgi.csv" : $"Dxgi-{attempt}.csv";
                CheckNative(glx_rr_editor_host_present_observe(generation, window, Path.Combine(LogDirectory, logName)),
                    "arm joint Present observation");
                while ((status = glx_rr_editor_host_present_candidate(generation)) == PendingStatus)
                {
                    if (EditorApplication.timeSinceStartup >= deadline)
                        throw new TimeoutException("Joint Present candidate timed out.");
                    yield return null;
                }
                if (status == UnavailableStatus && attempt < 3)
                {
                    yield return null;
                    continue;
                }
                CheckNative(status, "joint Present candidate");
                break;
            }

            IntPtr nativePlugins = Marshal.StringToCoTaskMemUTF8(plugins);
            IntPtr nativeLogs = Marshal.StringToCoTaskMemUTF8(LogDirectory);
            IntPtr app = Marshal.StringToCoTaskMemUTF8("0");
            IntPtr engine = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
            IntPtr startCallback;
            int startEventId, startTicket;
            try
            {
                var config = new InitDesc
                {
                    size = (uint)Marshal.SizeOf<InitDesc>(),
                    plugins = nativePlugins, logs = nativeLogs, app = app, engine = engine,
                    logLevel = 2, flags = JointFeatureFlags
                };
                CheckNative(glx_rr_editor_host_stage_sdk_start_v2(generation, config, out startEventId, out startTicket,
                    out startCallback), "stage joint SDK start");
            }
            finally
            {
                Marshal.FreeCoTaskMem(nativePlugins);
                Marshal.FreeCoTaskMem(nativeLogs);
                Marshal.FreeCoTaskMem(app);
                Marshal.FreeCoTaskMem(engine);
            }
            Issue(startCallback, startEventId, (ulong)startTicket);
            ulong startTarget, startCompleted;
            while ((status = glx_rr_editor_host_sdk_result_v2(generation, startTicket, out startTarget, out startCompleted)) == PendingStatus)
            {
                if (EditorApplication.timeSinceStartup >= deadline)
                    throw new TimeoutException("Joint SDK start fence timed out.");
                yield return null;
            }
            CheckNative(status, "joint SDK start fence");
            Require(startTarget != 0 && startCompleted >= startTarget && startCompleted != ulong.MaxValue,
                "Invalid joint SDK start fence receipt.");
            CheckNative(glx_rr_editor_host_present_candidate(generation), "joint Present candidate after SDK start");
            DeviceGeneration = generation;
            Debug.Log($"[Glx.DLSSRR][Joint] Editor joint Streamline session started (DLSS + DLSS_RR): device={generation} sdkFence={startTarget}.");
        }

        static void Issue(IntPtr function, int id, ulong generation)
        {
            Require(function != IntPtr.Zero && id >= 0, "Invalid joint session render event.");
            using var commands = new CommandBuffer { name = "GLX Editor joint Streamline lifecycle" };
            commands.IssuePluginEventAndData(function, id, new IntPtr(checked((long)generation)));
            Graphics.ExecuteCommandBuffer(commands);
        }

        static IntPtr FindUnityMainWindow()
        {
            using var process = Process.GetCurrentProcess();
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

        static string LastErrorText()
        {
            var buffer = new byte[512];
            glx_rr_get_last_error(buffer, (uint)buffer.Length);
            return Encoding.UTF8.GetString(buffer).TrimEnd('\0');
        }

        static void CheckNative(int status, string stage)
        {
            if (status != 0) throw new InvalidOperationException($"{stage}: {status} {LastErrorText()}");
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
