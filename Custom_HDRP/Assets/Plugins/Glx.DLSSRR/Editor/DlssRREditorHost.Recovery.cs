#if UNITY_EDITOR_WIN
using System;
using System.Runtime.InteropServices;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Glx.DLSSRR.Editor
{
    internal static partial class DlssRREditorHostRuntime
    {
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
            bool finished;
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
            Debug.Log("[Glx.DLSSRR][RR] Completed the interrupted RR Streamline session retirement after domain reload; Editor session is safe to reuse.");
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
            s_CleanupError = string.IsNullOrEmpty(s_CleanupError) ? reason : s_CleanupError + " " + reason;
            Error = s_CleanupError;
            State = "Failed";
            Debug.LogWarning($"[Glx.DLSSRR][RR] Editor RR cross-domain retirement recovery failed: {reason} Restart the Editor before switching features.");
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

                // Unity textures are only released/destroyed after native release fence completes; native ack follows destruction.
                DestroyLeaseRenderTextures();
                var ack = NativeRREditorHost.glx_rr_editor_host_ack_allocation_retired(key, snap.regTicket, snap.allocHandle, ticket);
                if (ack == RRResult.Pending) return false;
                if (ack != RRResult.Ok)
                    throw new InvalidOperationException($"ack RR allocation retirement returned {ack}");
                ctx.LeaseDone = true;
                return false;
            }

            if (EditorStreamlineJointSession.IsReady(out ulong jointGen))
            {
                if (!ctx.HostResetDone)
                {
                    int stopFeature = EditorStreamlineJointSession.StopFeatureOnce(jointGen);
                    if (stopFeature == PendingStatus) return false;
                    CheckNative(stopFeature, "stop RR feature on joint session during recovery");
                    ctx.SdkDone = ctx.PresentStopped = ctx.HostResetDone = true;
                    ctx.SdkStopStaged = false;
                }
                var jointSnap = ReadRecoverySnapshot();
                Require(jointSnap.regTicket == 0 && jointSnap.allocHandle == 0,
                    "native RR feature state is not clean after joint stop_feature.");
                return true;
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
                Require(stopStatus == 0 && stopTarget > snap.sdkStartFenceTarget && stopCompleted >= stopTarget &&
                    stopCompleted != ulong.MaxValue, "Invalid SDK stop fence receipt during cross-domain recovery.");
                SdkStopFenceTarget = stopTarget;
                SdkStopFenceCompleted = stopCompleted;

                int unloadStatus = glx_rr_editor_host_sdk_unload_result_v2(snap.sdkGeneration, endTicket);
                if (unloadStatus == PendingStatus) return false;
                bool residentNgx = unloadStatus == UnavailableStatus &&
                    glx_rr_editor_host_rr_restart_with_resident_ngx_v2(snap.sdkGeneration, endTicket) == 1;
                ctx.ResidentNgx = residentNgx;
                if (!ctx.SdkStopStaged && snap.sdkEndId >= 0) ctx.SdkStopStaged = true;
                if (residentNgx)
                    Debug.Log("[Glx.DLSSRR][RR] SDK stopped with only the verified RR-only NGX module still loaded; shared Streamline modules are no longer resident.");
                Require(unloadStatus == 0 || residentNgx, $"SDK unload verification failed during recovery: {unloadStatus}");
                ctx.SdkDone = true;
                return false;
            }

            if (!ctx.PresentStopped)
            {
                int presentStatus = glx_rr_editor_host_present_stop();
                if (presentStatus == PendingStatus) return false;
                CheckNative(presentStatus, "restore native Present entrypoints during recovery");
                ctx.PresentStopped = true;
                return false;
            }

            if (!ctx.HostResetDone)
            {
                int resetStatus = glx_rr_editor_host_reset();
                if (resetStatus == PendingStatus) return false;
                CheckNative(resetStatus, "reset retired Editor RR state during recovery");
                ctx.HostResetDone = true;
            }

            var finalSnap = ReadRecoverySnapshot();
            Require(finalSnap.regTicket == 0 && finalSnap.allocHandle == 0 && finalSnap.sessionModule == 0 &&
                finalSnap.sessionInitialized == 0, "native RR state is not clean after host reset.");
            return true;
        }
    }
}
#endif
