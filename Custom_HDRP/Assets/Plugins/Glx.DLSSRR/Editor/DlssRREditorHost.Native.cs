#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Glx.DLSSRR.Editor
{
    internal static partial class DlssRREditorHostRuntime
    {
        const string Dll = "GlxDLSSRREditorHost";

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
        [DllImport("user32.dll", EntryPoint = "GetWindow")] static extern IntPtr GetWindowOwner(IntPtr window, uint command);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
        [DllImport(Dll)] static extern IntPtr glx_rr_editor_host_observation_event(out int id, out ulong generation);
        [DllImport(Dll)] static extern int glx_rr_get_host_device_generation(out ulong generation);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_observe(ulong generation, IntPtr window,
            [MarshalAs(UnmanagedType.LPWStr)] string path);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_candidate(ulong generation);
        [DllImport(Dll)] static extern int glx_rr_editor_host_present_stop();
        [DllImport(Dll)] static extern int glx_rr_editor_host_reset();
        [DllImport(Dll)] static extern int glx_rr_editor_host_set_info_queue_logging(uint enabled);
        [DllImport(Dll)] static extern int glx_rr_editor_host_end_user_execution(ulong generation);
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
                SdkStopFenceTarget = target;
                SdkStopFenceCompleted = completed;
                if (status == 0)
                {
                    while ((status = glx_rr_editor_host_sdk_unload_result_v2(generation, stopTicket)) == PendingStatus)
                        yield return null;
                    s_SdkUnloadStatus = status;
                    s_SdkRetiredWithResidentNgx = status == UnavailableStatus &&
                        glx_rr_editor_host_rr_restart_with_resident_ngx_v2(generation, stopTicket) == 1;
                    if (s_SdkRetiredWithResidentNgx)
                        Debug.Log("[Glx.DLSSRR][RR] SDK stopped with only the verified RR-only NGX module still loaded; shared Streamline modules are no longer resident.");
                    else if (status != 0)
                        s_CleanupError = $"SDK unload verification returned {status}: {LastNativeErrorText()}";
                }
                else s_CleanupError = $"SDK stop returned {status}: {LastNativeErrorText()}";
            }
        }

        static void RestoreHost()
        {
            PresentRestoreStatus = glx_rr_editor_host_present_stop();
            CheckNative(PresentRestoreStatus, "restore native Present entrypoints");
            HostResetStatus = glx_rr_editor_host_reset();
            CheckNative(HostResetStatus, "reset retired Editor RR state");
        }
    }
}
#endif
