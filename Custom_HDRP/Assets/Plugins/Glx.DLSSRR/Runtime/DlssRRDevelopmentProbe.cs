using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    // Supplied by the authorized host for one synchronous call. Never serialized or auto-discovered.
    public struct DlssRRDevelopmentConfig
    {
        public bool OwnerApprovedLocalDevelopment;
        public string PluginDirectory, LogDirectory, AppId, EngineVersion;
        public IntPtr D3D12Device; // borrowed, must remain live through shutdown
        public byte[] AdapterLuid;
    }

    internal interface IN1Api
    {
        RRResult Init(in NativeRRInitDesc desc);
        RRResult Bind(IntPtr device);
        RRResult Query(in NativeRRAdapterInfo adapter, ref NativeRRSupport support);
        RRResult Optimal(in NativeRRViewportDesc viewport, out uint width, out uint height, out string detail);
        RRResult Shutdown();
    }

    // Capability diagnostic only. Never registers a backend or authorizes an RR submission.
    public sealed class DlssRRDevelopmentProbe
    {
        readonly IN1Api api;
        bool ownsSession;
        public uint MaxViewports { get; private set; }
        public ulong DriverVersion { get; private set; } // opaque; zero means not supplied

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && DEVELOPMENT_BUILD && !UNITY_EDITOR)
        sealed class WindowsApi : IN1Api
        {
            public RRResult Init(in NativeRRInitDesc d) => NativeRR.glx_rr_init(d);
            public RRResult Bind(IntPtr device) => NativeRR.glx_rr_set_d3d12_device(device);
            public RRResult Query(in NativeRRAdapterInfo a, ref NativeRRSupport s) => NativeRR.glx_rr_query_support(a, ref s);
            public unsafe RRResult Optimal(in NativeRRViewportDesc viewport, out uint width, out uint height, out string detail)
            {
                var code = NativeRR.glx_rr_get_optimal_settings(viewport, out width, out height);
                detail = code.ToString();
                if (code != RRResult.Ok)
                {
                    byte* buffer = stackalloc byte[320];
                    if (NativeRR.glx_rr_get_last_error((IntPtr)buffer, 320) == RRResult.Ok)
                        detail = Marshal.PtrToStringUTF8((IntPtr)buffer);
                }
                return code;
            }
            public RRResult Shutdown() => NativeRR.glx_rr_shutdown();
        }
        public DlssRRDevelopmentProbe() : this(IntPtr.Size == 8 ? new WindowsApi() : null) { }
#else
        public DlssRRDevelopmentProbe() { }
#endif
        internal DlssRRDevelopmentProbe(IN1Api api) => this.api = api;

        static DlssRRSupport Report(RRResult code, string reason) =>
            new DlssRRSupport(DLSSRRRuntimeService.SupportStatus((int)code), (int)code, reason, default);

        static DlssRRSupport Failure(Exception ex) =>
            Report((RRResult)DLSSRRRuntimeService.ExceptionCode(ex), ex.GetType().Name + ": " + ex.Message);

        static bool LocalDirectory(string path) => !string.IsNullOrWhiteSpace(path) && path.Length >= 3 &&
            path[1] == ':' && (path[2] == '/' || path[2] == '\\') && path.IndexOf('\0') < 0 && Directory.Exists(path);

        public DlssRRSupport Probe(in DlssRRDevelopmentConfig config) => Probe(config, null, out _, out _);

        internal DlssRRSupport ProbeOptimalSettings(in DlssRRDevelopmentConfig config, uint outputWidth, uint outputHeight,
            DlssRRQualityMode mode, DlssRRPreset preset, out uint width, out uint height)
        {
            width = height = 0;
            if (!NativeRRConvert.OptimalSettings(outputWidth, outputHeight, mode, preset, out var viewport))
                return Report(RRResult.InvalidArg, "Invalid optimal settings dimensions, mode or preset");
            return Probe(config, viewport, out width, out height);
        }

        DlssRRSupport Probe(in DlssRRDevelopmentConfig config, NativeRRViewportDesc? viewport, out uint width, out uint height)
        {
            width = height = 0;
            MaxViewports = 0;
            DriverVersion = 0;
            if (ownsSession) return Report(RRResult.Internal, "Shutdown retry required");
            if (api == null) return Report(RRResult.Unavailable, "Windows x64 development only");
            if (!config.OwnerApprovedLocalDevelopment || config.AppId != "0" || config.EngineVersion != "2022.3.62f1" ||
                config.D3D12Device == IntPtr.Zero || config.AdapterLuid?.Length != 8 ||
                !LocalDirectory(config.PluginDirectory) || (config.LogDirectory != null && !LocalDirectory(config.LogDirectory)))
                return Report(RRResult.InvalidArg, "Missing approval or invalid local development configuration");

            DlssRRSupport result;
            DlssRRSupport cleanup = default;
            uint measuredWidth = 0, measuredHeight = 0;
            try
            {
                result = Run(config);
                if (result.Code == 0 && viewport.HasValue)
                {
                    var desc = viewport.Value;
                    var code = api.Optimal(desc, out measuredWidth, out measuredHeight, out var detail);
                    if (code == RRResult.Ok && (measuredWidth == 0 || measuredHeight == 0 ||
                        measuredWidth > desc.outputWidth || measuredHeight > desc.outputHeight ||
                        (desc.dlssMode == (int)DlssRRQualityMode.DLAA &&
                            (measuredWidth != desc.outputWidth || measuredHeight != desc.outputHeight))))
                    {
                        code = RRResult.Internal;
                        detail = $"invalid size {measuredWidth}x{measuredHeight} for {desc.outputWidth}x{desc.outputHeight}";
                    }
                    result = Report(code, "optimal: " + detail);
                }
            }
            catch (Exception ex) { result = Failure(ex); }
            finally { if (ownsSession) cleanup = Close(); }
            if (cleanup.Code != 0)
            {
                MaxViewports = 0;
                DriverVersion = 0;
                return Report((RRResult)cleanup.Code, $"{result.Code}: {result.Reason}; shutdown: {cleanup.Reason}");
            }
            if (result.Code == 0)
            {
                width = measuredWidth;
                height = measuredHeight;
            }
            return result;
        }

        // N1 pins the session on shutdown failure. No new init until this succeeds.
        public bool TryRetryShutdown(out int failureCode, out string reason)
        {
            var result = Close();
            failureCode = result.Code;
            reason = result.Reason;
            return failureCode == 0;
        }

        DlssRRSupport Close()
        {
            if (!ownsSession) return Report(RRResult.NotInitialized, "No owned session");
            try
            {
                var code = api.Shutdown();
                ownsSession = code != RRResult.Ok;
                return Report(code, code.ToString());
            }
            catch (Exception ex) { return Failure(ex); }
        }

        static byte[] Utf8(string text) => text == null ? null : Encoding.UTF8.GetBytes(text + "\0");

        unsafe DlssRRSupport Run(in DlssRRDevelopmentConfig config)
        {
            var adapter = NativeRRConvert.Adapter();
            adapter.luidSize = 8;
            for (int i = 0; i < 8; ++i) adapter.deviceLuid[i] = config.AdapterLuid[i];
            RRResult code;
            fixed (byte* plugins = Utf8(config.PluginDirectory), logs = Utf8(config.LogDirectory),
                id = Utf8(config.AppId), version = Utf8(config.EngineVersion))
            {
                var init = NativeRRConvert.Init();
                init.pluginDir = (IntPtr)plugins;
                init.logDir = (IntPtr)logs;
                init.appId = (IntPtr)id;
                init.engineVersion = (IntPtr)version;
                code = api.Init(init);
            }
            ownsSession = code == RRResult.Ok;
            // InvalidArg can mean another session owns the bridge. Do not query or close it.
            if (code == RRResult.InvalidArg) return Report(code, "init: invalid configuration or session busy");
            string stage = "init";
            if (ownsSession)
            {
                stage = "device";
                code = api.Bind(config.D3D12Device);
            }
            // N1 exposes recorded init/bind diagnostics through query_support, not get_last_error.
            var support = NativeRRConvert.Support();
            var queried = api.Query(adapter, ref support);
            if (code != RRResult.Ok && queried != code) return Report(code, stage + ": " + code);
            if (code == RRResult.Ok) stage = "support";
            if (support.structSize != sizeof(NativeRRSupport) || support.result != (int)queried ||
                support.supported != (queried == RRResult.Ok ? 1 : 0))
                return Report(RRResult.Internal, "Inconsistent N1 support response");
            int length = 0;
            while (length < 256 && support.reason[length] != 0) ++length;
            string detail = length == 0 ? queried.ToString() : Encoding.UTF8.GetString(support.reason, length);
            if (queried == RRResult.Ok)
            {
                MaxViewports = support.maxViewports;
                DriverVersion = support.driverVersion;
            }
            return Report(queried, stage + ": " + detail);
        }
    }

#if UNITY_EDITOR_WIN
    public sealed class DlssRREditorRegistrationBackend : IDlssRRBackend
    {
        readonly ulong deviceGeneration;
        NativeRRGenerationKey key;
        Action returnLease;
        Action<int> beginRetirement, destroyTextures;
        Func<int, Func<bool>, bool> acknowledgeTextures;
        static DlssRREditorRegistrationBackend s_PinnedUnresolvedLease;
        readonly bool cancelBeforeHandoff, suppressAllocationAcknowledgment;
        enum AllocationHandoff { NotEntered, Unknown, Accepted, Fenced }
        AllocationHandoff allocationHandoff;
        bool attempted, handed, registered, allocationAttempted, allocationCancelled, destroyed, retired;
        int allocationHandoffEntries;
        int cancellationBoundaryEvent;
        IntPtr cancellationCallback;
        int ticket, releaseTicket;
        uint handle;
        NativeRRAllocationTickets allocationTickets;
        NativeRRReleaseReceipt releaseReceipt;

        public DlssRREditorRegistrationBackend(ulong deviceGeneration, bool allocationOnly = false)
        {
            this.deviceGeneration = deviceGeneration;
            AllocationOnly = allocationOnly;
            var args = Environment.GetCommandLineArgs();
            cancelBeforeHandoff = allocationOnly && Array.IndexOf(args, "-glxRRCancelAllocationControl") >= 0;
            suppressAllocationAcknowledgment = allocationOnly && Array.IndexOf(args, "-glxRRUnknownAllocationHandoffControl") >= 0;
        }

        public bool AllocationOnly { get; }
        public bool AllocationHandoffUnknown => allocationHandoff == AllocationHandoff.Unknown;
        public int AllocationHandoffEntries => allocationHandoffEntries;
        public (uint handle, int create, int allocate) AllocationHandoffIdentity =>
            (handle, allocationTickets.create, allocationTickets.allocate);
        public Action<string, byte[]> AllocationReadback { get; set; }
        public bool WantsRegistration => !attempted && s_PinnedUnresolvedLease == null;
        public bool WantsAllocation => AllocationOnly && registered && !allocationAttempted;
        public bool MatchesAllocation(uint viewport, ulong generation) => WantsAllocation &&
            key.viewportId == viewport && key.resourceGeneration == generation;

        public bool OwnsAllocationLeaseWithoutCapture(uint viewport) => AllocationOnly &&
            returnLease != null && key.viewportId == viewport && !WantsAllocation;

        static bool Report(RRResult status, out int code, out string reason)
        {
            code = (int)status;
            reason = status == RRResult.Ok ? string.Empty : status.ToString();
            return status == RRResult.Ok;
        }

        public bool TryInitialize(out int code, out string reason) => QuerySupport(out code, out reason);

        public bool QuerySupport(out int code, out string reason)
        {
            var support = NativeRRConvert.Support();
            return Report(NativeRREditorHost.glx_rr_editor_host_query_support(deviceGeneration, ref support), out code, out reason);
        }

        public bool TryGetOptimalSettings(uint outputWidth, uint outputHeight, DlssRRQualityMode mode,
            out uint width, out uint height, out int code, out string reason)
        {
            width = height = 0;
            if (!NativeRRConvert.OptimalSettings(outputWidth, outputHeight, mode, DlssRRPreset.Default, out var desc))
                return Report(RRResult.InvalidArg, out code, out reason);
            return Report(NativeRREditorHost.glx_rr_get_optimal_settings(desc, out width, out height), out code, out reason);
        }

        public unsafe void Register(UnityEngine.Rendering.ScriptableRenderContext context, in DlssRRViewportDesc view,
            ulong generation, DlssRRResourceDesc[] resources, IntPtr[] buffers, Action endLease,
            Action<int> beginRelease = null, Action<int> destroy = null, Func<int, Func<bool>, bool> acknowledge = null)
        {
            if (!WantsRegistration) throw new InvalidOperationException("Editor registration intake closed.");
            attempted = true;
            key = new NativeRRGenerationKey { deviceGeneration = deviceGeneration, resourceGeneration = generation, viewportId = view.ViewportId };
            returnLease = endLease;
            s_PinnedUnresolvedLease = this;
            beginRetirement = beginRelease;
            destroyTextures = destroy;
            acknowledgeTextures = acknowledge;
            try
            {
                if ((resources.Length != 10 && resources.Length != 11) || resources.Length != buffers.Length ||
                    !NativeRRConvert.Viewport(view, out var desc))
                    throw new ArgumentException("Invalid Editor registration snapshot.");
                NativeRRResourceDesc* packed = stackalloc NativeRRResourceDesc[resources.Length];
                for (var i = 0; i < resources.Length; ++i)
                    if (!NativeRRConvert.Resource(resources[i], out packed[i]))
                        throw new ArgumentException("Invalid Editor registration resource.");
                int id;
                IntPtr callback;
                if (AllocationOnly && (beginRelease == null || destroy == null || acknowledge == null))
                    throw new ArgumentException("Allocation requires a retirement owner.");
                fixed (IntPtr* renderBuffers = buffers)
                    Require(AllocationOnly
                        ? NativeRREditorHost.glx_rr_editor_host_stage_allocation_registration(key, desc, packed, renderBuffers,
                            (uint)resources.Length, out id, out ticket, out callback)
                        : NativeRREditorHost.glx_rr_editor_host_stage_registration(key, desc, packed, renderBuffers,
                            (uint)resources.Length, out id, out ticket, out callback), "stage");

                using var commands = new UnityEngine.Rendering.CommandBuffer { name = "RR Editor resource registration" };
                commands.IssuePluginEventAndData(callback, id, new IntPtr(ticket));
                handed = true;
                context.ExecuteCommandBuffer(commands);
            }
            catch
            {
                if (!handed)
                {
                    if (ticket != 0)
                        Require(NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_registration(key, ticket), "cancel unhanded");
                    ReturnLease();
                }
                throw;
            }
        }

        public bool TryFinishRegistration(out ulong generation, out int registrationTicket, out ulong target, out ulong completed)
        {
            generation = key.resourceGeneration;
            registrationTicket = ticket;
            target = completed = 0;
            if (!handed || ticket == 0) return false;
            var status = NativeRREditorHost.glx_rr_editor_host_registration_result(key, ticket, out target, out completed);
            if (status == RRResult.Pending) return false;
            if (target == 0 || completed < target || completed == ulong.MaxValue)
                throw new InvalidOperationException($"Editor registration has no completed Unity fence: {status}.");
            if (!AllocationOnly || status != RRResult.Ok)
            {
                Require(NativeRREditorHost.glx_rr_editor_host_discard_unpublished_registration(key, ticket), "discard unpublished");
                ReturnLease();
            }
            Require(status, "registration result");
            registered = true;
            return true;
        }

        public unsafe bool TrySubmitAllocation(UnityEngine.Rendering.ScriptableRenderContext context,
            UnityEngine.Rendering.CommandBuffer producers, in DlssRRFrameSubmission frame)
        {
            if (!WantsAllocation || frame.ViewportId != key.viewportId || frame.RrOutput.ResourceGeneration != key.resourceGeneration)
                return false;
            allocationAttempted = true;
            NativeRRResourceDesc* scratch = stackalloc NativeRRResourceDesc[9];
            try
            {
                if (!NativeRRConvert.Frame(frame, scratch, 9, out var native))
                    throw new ArgumentException("Invalid Editor allocation frame.");
                Require(NativeRREditorHost.glx_rr_editor_host_prepare_allocation(key, ticket, native, out handle,
                    out allocationTickets, out var allocationEvent, out var boundaryEvent, out var callback), "prepare allocation");
                using var batch = new UnityEngine.Rendering.CommandBuffer { name = "RR Editor CREATE/ALLOCATE and post boundary" };
                var payload = new IntPtr(allocationTickets.allocate);
                batch.IssuePluginEventAndData(callback, allocationEvent, payload);
                batch.IssuePluginEventAndData(callback, boundaryEvent, payload);
                if (cancelBeforeHandoff)
                {
                    var wrong = new NativeRRAllocationTickets { create = allocationTickets.allocate, allocate = allocationTickets.create };
                    var wrongGeneration = key;
                    wrongGeneration.resourceGeneration ^= 1UL << 63;
                    RRResult Cancel(in NativeRRGenerationKey identity, in NativeRRAllocationTickets pair) =>
                        NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_allocation(identity, ticket, handle, pair);
                    if (Cancel(key, wrong) != RRResult.InvalidArg || Cancel(wrongGeneration, allocationTickets) != RRResult.InvalidArg)
                        throw new InvalidOperationException("Editor allocation accepted a wrong ticket pair or generation.");
                    Require(Cancel(key, allocationTickets), "cancel never-handed allocation");
                    allocationCancelled = true;
                    if (Cancel(key, allocationTickets) != RRResult.Unavailable ||
                        NativeRREditorHost.glx_rr_editor_host_discard_unpublished_registration(key, ticket) != RRResult.Pending)
                        throw new InvalidOperationException("Editor allocation accepted cancellation replay or early discard.");
                    cancellationBoundaryEvent = boundaryEvent;
                    cancellationCallback = callback;
                    return false;
                }
                context.ExecuteCommandBuffer(producers);
                producers.Clear();
                allocationHandoff = AllocationHandoff.Unknown;
                ++allocationHandoffEntries;
                context.ExecuteCommandBuffer(batch);
                if (!suppressAllocationAcknowledgment) allocationHandoff = AllocationHandoff.Accepted;
                return true;
            }
            catch
            {
                // Producer commands may already use the lease even if this batch never reached Unity.
                if (allocationHandoff == AllocationHandoff.NotEntered && !allocationCancelled && handle != 0)
                    Require(NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_allocation(key, ticket, handle,
                        allocationTickets), "cancel unhanded allocation");
                throw;
            }
        }

        public bool TrySubmitCancelledAllocationBoundary()
        {
            if (!allocationCancelled || cancellationCallback == IntPtr.Zero) return false;
            using var commands = new UnityEngine.Rendering.CommandBuffer { name = "RR Editor cancelled allocation fallback fence" };
            commands.IssuePluginEventAndData(cancellationCallback, cancellationBoundaryEvent, new IntPtr(-allocationTickets.allocate));
            cancellationCallback = IntPtr.Zero;
            UnityEngine.Graphics.ExecuteCommandBuffer(commands);
            return true;
        }

        public bool TryFinishCancelledAllocation(out uint cancelledHandle, out int createTicket, out int allocateTicket,
            out ulong target, out ulong completed)
        {
            cancelledHandle = handle;
            createTicket = allocationTickets.create;
            allocateTicket = allocationTickets.allocate;
            target = completed = 0;
            if (!allocationCancelled || allocationHandoff != AllocationHandoff.NotEntered || returnLease == null) return false;
            var status = NativeRREditorHost.glx_rr_editor_host_cancelled_allocation_result(key, ticket, handle, allocationTickets,
                out target, out completed);
            if (status == RRResult.Pending) return false;
            Require(status, "cancelled allocation fallback fence");
            if (target == 0 || completed < target || completed == ulong.MaxValue)
                throw new InvalidOperationException("Invalid cancelled allocation fallback fence.");
            Require(NativeRREditorHost.glx_rr_editor_host_discard_unpublished_registration(key, ticket), "discard cancelled allocation");
            ReturnLease();
            return true;
        }

        public bool TryFinishAllocation(out uint allocatedHandle, out int createTicket, out int allocateTicket,
            out ulong target, out ulong boundary, out ulong completed, out int sdkResult, out int sdkCode)
        {
            allocatedHandle = handle;
            createTicket = allocationTickets.create;
            allocateTicket = allocationTickets.allocate;
            target = boundary = completed = 0;
            sdkResult = (int)RRResult.Pending;
            sdkCode = -1;
            if (allocationHandoff != AllocationHandoff.Unknown && allocationHandoff != AllocationHandoff.Accepted) return false;
            var status = NativeRREditorHost.glx_rr_editor_host_allocation_result(key, ticket, handle, allocateTicket,
                out target, out boundary, out completed, out var sdk, out sdkCode);
            if (status == RRResult.Pending) return false;
            Require(status, "allocation and post fence");
            if (target == 0 || boundary < target || completed < boundary || completed == ulong.MaxValue)
                throw new InvalidOperationException("Invalid allocation and post fence receipt.");
            sdkResult = (int)sdk;
            allocationHandoff = AllocationHandoff.Fenced;
            return true;
        }

        public bool TrySubmitRelease()
        {
            if (allocationHandoff != AllocationHandoff.Fenced || releaseTicket != 0) return false;
            using var command = new UnityEngine.Rendering.CommandBuffer { name = "RR Editor RELEASE" };
            var status = NativeRREditorHost.glx_rr_editor_host_prepare_allocation_release(key, ticket, handle,
                out releaseTicket, out var eventId, out var callback);
            if (status == RRResult.Pending) return false;
            Require(status, "prepare release");
            beginRetirement(releaseTicket);
            command.IssuePluginEventAndData(callback, eventId, new IntPtr(releaseTicket));
            UnityEngine.Graphics.ExecuteCommandBuffer(command);
            return true;
        }

        public bool TryFinishRetirement(out int releasedTicket, out ulong lastWork, out ulong target, out ulong completed)
        {
            releasedTicket = releaseTicket;
            lastWork = target = completed = 0;
            if (releaseTicket == 0) return false;
            if (!destroyed)
            {
                var status = NativeRREditorHost.glx_rr_editor_host_allocation_release_receipt(key, ticket, handle,
                    releaseTicket, out releaseReceipt);
                if (status == RRResult.Pending) return false;
                Require(status, "release receipt");
                if (releaseReceipt.lastWorkTarget == 0 || releaseReceipt.releaseTarget <= releaseReceipt.lastWorkTarget ||
                    releaseReceipt.completed < releaseReceipt.releaseTarget || releaseReceipt.completed == ulong.MaxValue)
                    throw new InvalidOperationException("Invalid release fence receipt.");
                destroyTextures(releaseTicket);
                destroyed = true;
            }
            if (!retired)
            {
                if (!acknowledgeTextures(releaseTicket, () =>
                {
                    Require(NativeRREditorHost.glx_rr_editor_host_ack_allocation_retired(key, ticket, handle, releaseTicket), "ack retirement");
                    return true;
                })) return false;
                retired = true;
                ClearLease();
            }
            lastWork = releaseReceipt.lastWorkTarget;
            target = releaseReceipt.releaseTarget;
            completed = releaseReceipt.completed;
            return true;
        }

        void ReturnLease()
        {
            returnLease();
            ClearLease();
        }

        void ClearLease()
        {
            returnLease = null;
            beginRetirement = destroyTextures = null;
            acknowledgeTextures = null;
            s_PinnedUnresolvedLease = null;
            ticket = 0;
        }

        static void Require(RRResult status, string stage)
        {
            if (status != RRResult.Ok) throw new InvalidOperationException($"Editor registration {stage}: {status}.");
        }

        public bool TryGetVram(int cameraId, out ulong bytes, out int code, out string reason)
        { bytes = 0; return Report(RRResult.Unavailable, out code, out reason); }

        public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint cameraId, DlssRRViewportDesc viewport,
            out DlssRRRenderEventTicket submission, out int code, out string reason)
        { submission = default; return Report(RRResult.Unavailable, out code, out reason); }

        public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket submissionTicket, out int code, out string reason)
        { submissionTicket = default; return Report(RRResult.Unavailable, out code, out reason); }

        public bool TryGetSubmissionResult(int id, out DlssRRExecutionOutcome outcome, out int code, out string reason)
        { outcome = DlssRRExecutionOutcome.NotSubmitted; return Report(RRResult.Unavailable, out code, out reason); }
    }
#endif
}
