using System;
using System.Collections.Generic;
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

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
    public sealed class DlssRREditorRegistrationBackend : IDlssRRBackend, IDlssRRRenderSizeRangeBackend
    {
        readonly ulong deviceGeneration;
        NativeRRGenerationKey key;
        Action returnLease;
        Action<int> beginRetirement, destroyTextures;
        Func<int, Func<bool>, bool> acknowledgeTextures;
        static DlssRREditorRegistrationBackend s_PinnedUnresolvedLease;
        readonly bool cancelBeforeHandoff, suppressAllocationAcknowledgment;
        readonly bool cancelExecutionBeforeHandoff, suppressExecutionAcknowledgment;
        enum AllocationHandoff { NotEntered, Unknown, Accepted, Fenced }
        AllocationHandoff allocationHandoff;
        bool attempted, handed, registered, allocationAttempted, allocationCancelled, destroyed, retired;
        int cancellationBoundaryEvent;
        IntPtr cancellationCallback;
        int ticket, releaseTicket;
        uint handle;
        NativeRRAllocationTickets allocationTickets;
        NativeRRReleaseReceipt releaseReceipt;
        uint admittedOrdinal, admittedFrame, admittedViewport, executionOrdinal, executionFrame;
        uint nextAdmissionOrdinal;
        ulong executionBoundary;
        int executionTicket;
        bool executionStopped, executionReset;
        float executionPreExposure, executionExposureScale;
        ulong requestedReset, recordedReset, submittedReset;

        public const int MaxInFlight = 2;

        sealed class ExecutionTicket
        {
            public bool submitted, handoffAccepted, reset;
            public uint ordinal, frame, viewport;
            public int create, allocate, evaluate;
            public float preExposure, exposureScale;
        }
        readonly List<ExecutionTicket> inFlight = new List<ExecutionTicket>();
        bool UsesExecutionWindow => BoundExecutionStage == ExecutionStage.User && UsesPipelineScheduling;
        public int InFlightWindowCount => UsesExecutionWindow ? inFlight.Count : (ExecutionAwaitingReceipt ? 1 : 0);
        public bool InFlightWindowFull => InFlightWindowCount >= MaxInFlight;

        public enum ExecutionStage : uint { R5b = 1, B2 = 2, BeforeEvaluate = 3, User = 4 }

        public static DlssRREditorRegistrationBackend BeginExecution(ulong deviceGeneration, ExecutionStage stage)
        {
            if (s_PinnedUnresolvedLease != null) throw new InvalidOperationException("An Editor lease is still pinned.");
            Require(NativeRREditorHost.glx_rr_editor_host_begin_execution(deviceGeneration, (uint)stage), "begin execution");
            return new DlssRREditorRegistrationBackend(deviceGeneration) { BoundExecutionStage = stage };
        }

        public void AdmitExecutionRender(uint ordinal, uint unityFrame, uint rrViewport)
        {
            if (!LiveExecution) throw new InvalidOperationException("No live Editor execution session.");
            if (UsesExecutionWindow)
            {
                inFlight.RemoveAll(e => !e.submitted && e.frame < unityFrame);
                Require(NativeRREditorHost.glx_rr_editor_host_admit_execution_render(deviceGeneration, ordinal, unityFrame, rrViewport),
                    "admit camera render");
                inFlight.Add(new ExecutionTicket { ordinal = ordinal, frame = unityFrame, viewport = rrViewport });
            }
            else
            {
                Require(NativeRREditorHost.glx_rr_editor_host_admit_execution_render(deviceGeneration, ordinal, unityFrame, rrViewport),
                    "admit camera render");
            }
            if (ordinal > nextAdmissionOrdinal) nextAdmissionOrdinal = ordinal;
            admittedOrdinal = ordinal;
            admittedFrame = unityFrame;
            admittedViewport = rrViewport;
        }

        public void PruneExpiredAdmissions(uint unityFrame)
        {
            if (UsesExecutionWindow) inFlight.RemoveAll(e => !e.submitted && e.frame < unityFrame);
        }

        public void AdmitNextPipelineFrame(uint unityFrame, uint viewport) =>
            AdmitExecutionRender(nextAdmissionOrdinal + 1, unityFrame, viewport);

        public Func<UnityEngine.Camera, bool> AdmitPipelineFrame { get; set; }
        public bool UsesPipelineScheduling => AdmitPipelineFrame != null;
        public bool IsPipelineFrameAdmitted(uint viewport, uint frame) =>
            !executionStopped && (UsesExecutionWindow
                ? inFlight.Exists(e => !e.submitted && e.viewport == viewport && e.frame == frame)
                : viewport == admittedViewport && frame == admittedFrame);

        public void StopExecutionAdmission()
        {
            executionStopped = true;
            if (UsesExecutionWindow) inFlight.RemoveAll(e => !e.submitted);
        }

        public (uint frames, uint evaluates) ExecutionCounts()
        {
            if (!LiveExecution) throw new InvalidOperationException("No live Editor execution session.");
            Require(NativeRREditorHost.glx_rr_editor_host_execution_counts(deviceGeneration, out var frames, out var evaluates),
                "execution counts");
            return (frames, evaluates);
        }

        public DlssRREditorRegistrationBackend(ulong deviceGeneration, bool allocationOnly = false, bool frameControl = false)
        {
            this.deviceGeneration = deviceGeneration;
            if (frameControl && !allocationOnly) throw new ArgumentException("Frame control must stay on the inactive capture path.");
            AllocationOnly = allocationOnly;
            FrameControl = frameControl;
            var args = Environment.GetCommandLineArgs();
            cancelBeforeHandoff = allocationOnly && Array.IndexOf(args, "-glxRRCancelAllocationControl") >= 0;
            suppressAllocationAcknowledgment = allocationOnly && Array.IndexOf(args, "-glxRRUnknownAllocationHandoffControl") >= 0;
            motionControl = frameControl && Array.IndexOf(args, "-glxRRScenarioMotionDryRun") >= 0;
            cancelExecutionBeforeHandoff = Array.IndexOf(args, "-glxRRCancelExecutionProof") >= 0;
            suppressExecutionAcknowledgment = Array.IndexOf(args, "-glxRRUnknownExecutionProof") >= 0;
        }

        public bool AllocationOnly { get; }
        public bool FrameControl { get; }
        public ulong DeviceGeneration => deviceGeneration;
        public ExecutionStage? BoundExecutionStage { get; private set; }
        public bool LiveExecution => BoundExecutionStage.HasValue;
        public bool ExecutionAwaitingReceipt => LiveExecution && (UsesExecutionWindow
            ? inFlight.Exists(e => e.submitted)
            : executionTicket != 0 && allocationHandoff != AllocationHandoff.Fenced);
        public bool ExecutionAwaitingReadbacks => ExecutionAwaitingReceipt &&
            (allocationHandoff == AllocationHandoff.Accepted || BoundExecutionStage == ExecutionStage.BeforeEvaluate &&
                (allocationCancelled || allocationHandoff == AllocationHandoff.Unknown));
        public bool HoldsExecutionLease => AllocationOnly || LiveExecution;
        public bool HasActiveRegistration => ticket != 0 || registered || s_PinnedUnresolvedLease == this;
        public bool HasPendingExecutionReset => requestedReset != (UsesExecutionWindow ? submittedReset : recordedReset);
        public bool RequiresExecutionReset => handle == 0 || HasPendingExecutionReset;
        public bool OwnsExecutionViewport(uint viewport) => LiveExecution && !executionStopped && viewport != 0 &&
            (viewport == admittedViewport || (registered && viewport == key.viewportId));

        internal void StageExecutionReset(uint viewport)
        {
            if (OwnsExecutionViewport(viewport) && (requestedReset == recordedReset || requestedReset == submittedReset))
                ++requestedReset;
        }
        public int FrameControlTicket { get; private set; }
        public uint FrameControlIndex { get; private set; }
        public (float multiplier, float scale) FrameControlMarshalledExposure { get; private set; }
        public bool AllocationHandoffUnknown => allocationHandoff == AllocationHandoff.Unknown;
        public (uint handle, int create, int allocate) AllocationHandoffIdentity =>
            (handle, allocationTickets.create, allocationTickets.allocate);
        public Action<string, byte[]> AllocationReadback { get; set; }
        public Action<uint, string, int, UnityEngine.Vector2Int, byte[]> ExecutionReadback { get; set; }
        bool WantsRegistration => !attempted && s_PinnedUnresolvedLease == null;
        public bool WantsRegistrationFor(uint viewport, uint frame) => WantsRegistration &&
            (!LiveExecution || (!executionStopped && viewport != 0 && viewport == admittedViewport && frame == admittedFrame));
        readonly bool motionControl;
        uint motionControlFrame;
        public void ArmMotionControlFrame(uint frame)
        {
            if (!motionControl || !registered || ticket == 0 || releaseTicket != 0 || allocationCancelled ||
                frame <= motionControlFrame || frame <= FrameControlIndex || (allocationAttempted && allocationHandoff != AllocationHandoff.Fenced))
                throw new InvalidOperationException("Motion control needs a new frame after the preceding receipt.");
            motionControlFrame = frame;
            allocationAttempted = false;
        }

        public bool WantsAllocation => AllocationOnly && registered && !allocationAttempted;

        bool WantsExecutionFrame(uint viewport, uint frame) => LiveExecution && registered && !executionStopped &&
            !allocationCancelled && releaseTicket == 0 && viewport != 0 && (UsesExecutionWindow
                ? inFlight.Exists(e => !e.submitted && e.viewport == viewport && e.frame == frame)
                : viewport == admittedViewport && frame == admittedFrame &&
                  admittedOrdinal != executionOrdinal && (allocationHandoff == AllocationHandoff.NotEntered || allocationHandoff == AllocationHandoff.Fenced));

        bool WantsAllocationFrame(uint frame) => WantsAllocation && (!motionControl || (frame != 0 && frame == motionControlFrame));

        public bool MatchesAllocation(uint viewport, ulong generation, uint frame) =>
            key.viewportId == viewport && key.resourceGeneration == generation && (WantsAllocationFrame(frame) || WantsExecutionFrame(viewport, frame));

        public bool OwnsAllocationLeaseWithoutCapture(uint viewport, uint frame) => HoldsExecutionLease &&
            returnLease != null && key.viewportId == viewport && !WantsAllocationFrame(frame) && !WantsExecutionFrame(viewport, frame);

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

        public bool TryGetOptimalSettingsRange(uint outputWidth, uint outputHeight, DlssRRQualityMode mode, DlssRRPreset preset,
            out uint optimalWidth, out uint optimalHeight, out uint minWidth, out uint minHeight,
            out uint maxWidth, out uint maxHeight, out int code, out string reason)
        {
            optimalWidth = optimalHeight = minWidth = minHeight = maxWidth = maxHeight = 0;
            if (!NativeRRConvert.OptimalSettings(outputWidth, outputHeight, mode, preset, out var desc))
                return Report(RRResult.InvalidArg, out code, out reason);
            return Report(NativeRREditorHost.glx_rr_get_optimal_settings_range(desc,
                out optimalWidth, out optimalHeight, out minWidth, out minHeight, out maxWidth, out maxHeight), out code, out reason);
        }

        public unsafe void Register(UnityEngine.Rendering.ScriptableRenderContext context, in DlssRRViewportDesc view,
            ulong generation, DlssRRResourceDesc[] resources, IntPtr[] buffers, Action endLease,
            Action<int> beginRelease = null, Action<int> destroy = null, Func<int, Func<bool>, bool> acknowledge = null)
        {
            if (!WantsRegistrationFor(view.ViewportId, unchecked((uint)UnityEngine.Time.frameCount)))
                throw new InvalidOperationException("Editor registration intake closed.");
            if (LiveExecution)
            {
                inFlight.Clear();
                handle = 0;
                executionTicket = releaseTicket = 0;
                allocationTickets = default;
                allocationHandoff = AllocationHandoff.NotEntered;
                handed = registered = allocationCancelled = destroyed = retired = false;
            }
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
                if (HoldsExecutionLease && (beginRelease == null || destroy == null || acknowledge == null))
                    throw new ArgumentException("Execution requires a retirement owner.");
                fixed (IntPtr* renderBuffers = buffers)
                    Require(LiveExecution
                        ? NativeRREditorHost.glx_rr_editor_host_stage_execution_registration(key, desc, packed, renderBuffers,
                            (uint)resources.Length, out id, out ticket, out callback)
                        : FrameControl
                        ? NativeRREditorHost.glx_rr_editor_host_stage_frame_control_registration(key, desc, packed, renderBuffers,
                            (uint)resources.Length, out id, out ticket, out callback)
                        : AllocationOnly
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
            if (!HoldsExecutionLease || status != RRResult.Ok)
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
            if (!WantsAllocationFrame(frame.FrameIndex) || frame.ViewportId != key.viewportId || frame.RrOutput.ResourceGeneration != key.resourceGeneration)
                return false;
            allocationAttempted = true;
            NativeRRResourceDesc* scratch = stackalloc NativeRRResourceDesc[9];
            try
            {
                if (!NativeRRConvert.Frame(frame, scratch, 9, out var native))
                    throw new ArgumentException("Invalid Editor allocation frame.");
                int allocationEvent, boundaryEvent;
                IntPtr callback;
                if (FrameControl)
                {
                    Require(NativeRREditorHost.glx_rr_editor_host_prepare_frame_control(key, ticket, native, out var controlHandle,
                        out var create, out var allocate, out var evaluate, out allocationEvent, out boundaryEvent, out callback),
                        "prepare frame-control dry run");
                    handle = controlHandle;
                    allocationTickets = new NativeRRAllocationTickets { create = create, allocate = allocate };
                    allocationHandoff = AllocationHandoff.NotEntered;
                    FrameControlTicket = evaluate;
                    FrameControlIndex = frame.FrameIndex;
                    FrameControlMarshalledExposure = (native.preExposure, native.exposureScale);
                }
                else
                    Require(NativeRREditorHost.glx_rr_editor_host_prepare_allocation(key, ticket, native, out handle,
                        out allocationTickets, out allocationEvent, out boundaryEvent, out callback), "prepare allocation");
                using var batch = new UnityEngine.Rendering.CommandBuffer { name = "RR Editor frame batch and post boundary" };
                var payload = new IntPtr(FrameControl ? FrameControlTicket : allocationTickets.allocate);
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
                context.ExecuteCommandBuffer(batch);
                if (!suppressAllocationAcknowledgment) allocationHandoff = AllocationHandoff.Accepted;
                return true;
            }
            catch
            {
                // Producer commands may already use the lease even if this batch never reached Unity.
                if (allocationHandoff == AllocationHandoff.NotEntered && !allocationCancelled && handle != 0 &&
                    (!motionControl || (FrameControlIndex == frame.FrameIndex && allocationTickets.create != 0)))
                    Require(FrameControl
                        ? NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_frame_control(key, ticket, handle,
                            allocationTickets.create, allocationTickets.allocate, FrameControlTicket)
                        : NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_allocation(key, ticket, handle,
                            allocationTickets), "cancel unhanded batch");
                throw;
            }
        }

        public unsafe bool TrySubmitExecution(UnityEngine.Rendering.ScriptableRenderContext context,
            UnityEngine.Rendering.CommandBuffer producers, in DlssRRFrameSubmission frame)
        {
            if (UsesExecutionWindow) return TrySubmitWindowExecution(context, producers, in frame);
            if (!LiveExecution || !MatchesAllocation(frame.ViewportId, frame.RrOutput.ResourceGeneration, frame.FrameIndex) ||
                (RequiresExecutionReset && !frame.Constants.Reset)) return false;
            NativeRRResourceDesc* scratch = stackalloc NativeRRResourceDesc[9];
            if (!NativeRRConvert.Frame(frame, scratch, 9, out var native))
                throw new ArgumentException("Invalid Editor execution frame.");
            var status = NativeRREditorHost.glx_rr_editor_host_prepare_execution(key, ticket, admittedOrdinal, native,
                out var nextHandle, out var create, out var allocate, out var evaluate, out var batchEvent, out var boundaryEvent, out var callback);
            if (status == RRResult.Pending || status == RRResult.Unavailable) return false;
            Require(status, "prepare execution");
            handle = nextHandle;
            allocationTickets = new NativeRRAllocationTickets { create = create, allocate = allocate };
            executionTicket = evaluate;
            executionOrdinal = admittedOrdinal;
            executionFrame = frame.FrameIndex;
            executionReset = frame.Constants.Reset;
            executionPreExposure = native.preExposure;
            executionExposureScale = native.exposureScale;
            submittedReset = requestedReset;
            allocationHandoff = AllocationHandoff.NotEntered;
            bool proof = BoundExecutionStage == ExecutionStage.BeforeEvaluate;
            if (proof && cancelExecutionBeforeHandoff)
            {
                CancelUnhandedExecution(create, allocate, evaluate, boundaryEvent, callback);
                if (NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_execution(key, ticket, handle, create, allocate, evaluate) != RRResult.Unavailable ||
                    NativeRREditorHost.glx_rr_editor_host_discard_unpublished_registration(key, ticket) != RRResult.Pending)
                    throw new InvalidOperationException("Cancelled execution accepted replay or early lease discard.");
                return false;
            }
            try
            {
                using var batch = new UnityEngine.Rendering.CommandBuffer { name = "RR Editor execution and post boundary" };
                var payload = new IntPtr(evaluate);
                batch.IssuePluginEventAndData(callback, batchEvent, payload);
                batch.IssuePluginEventAndData(callback, boundaryEvent, payload);
                context.ExecuteCommandBuffer(producers);
                producers.Clear();
                allocationHandoff = AllocationHandoff.Unknown;
                context.ExecuteCommandBuffer(batch);
                // Only the proof withholds acknowledgment after a known Unity handoff; real exceptions still propagate.
                if (proof && suppressExecutionAcknowledgment) StopUnacknowledgedExecution(evaluate);
                else allocationHandoff = AllocationHandoff.Accepted;
                return true;
            }
            catch (Exception error)
            {
                try
                {
                    if (allocationHandoff == AllocationHandoff.NotEntered)
                        CancelUnhandedExecution(create, allocate, evaluate, boundaryEvent, callback);
                    else if (!executionStopped) StopUnacknowledgedExecution(evaluate);
                }
                catch (Exception cleanupError) { throw new AggregateException(error, cleanupError); }
                throw;
            }
        }

        void CancelUnhandedExecution(int create, int allocate, int evaluate, int boundaryEvent, IntPtr callback)
        {
            executionStopped = true;
            Require(NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_execution(key, ticket, handle, create, allocate, evaluate),
                "cancel unhanded execution");
            allocationCancelled = true;
            cancellationBoundaryEvent = boundaryEvent;
            cancellationCallback = callback;
        }

        void StopUnacknowledgedExecution(int evaluate)
        {
            executionStopped = true;
            Require(NativeRREditorHost.glx_rr_editor_host_stop_execution_intake(key, ticket, handle, executionOrdinal, evaluate),
                "stop unacknowledged execution intake");
        }

        public bool TryFinishExecution(out (uint ordinal, uint frame, uint viewport, ulong generation, uint handle,
            int create, int allocate, int evaluate, ulong target, ulong boundary, ulong completed,
            DlssRRExecutionOutcome outcome, int failure, int? sdkResult, bool handoffAccepted, int handoffEntries, ulong deviceGeneration,
            bool reset, float preExposure, float exposureScale) receipt)
        {
            receipt = default;
            if (UsesExecutionWindow) return TryFinishWindowExecution(out receipt);
            if (!LiveExecution || executionTicket == 0 || ticket == 0 || allocationHandoff == AllocationHandoff.Fenced ||
                (!allocationCancelled && allocationHandoff == AllocationHandoff.NotEntered)) return false;
            var status = NativeRREditorHost.glx_rr_editor_host_execution_result(key, ticket, handle, executionOrdinal, executionFrame,
                executionTicket, out var target, out var boundary, out var completed, out var outcome, out var failure, out var called, out var sdk);
            if (status == RRResult.Pending) return false;
            Require(status, "execution and post fence");
            bool validOutcome = allocationCancelled
                ? outcome == DlssRRExecutionOutcome.QueueFailed && called == 0 && failure != 0
                : outcome == DlssRRExecutionOutcome.Success
                    ? called == 1 && sdk == 0 && failure == 0
                    : outcome == DlssRRExecutionOutcome.SpatialFallback && failure != 0 && (called == 0 || sdk != 0);
            bool handoffAccepted = allocationHandoff == AllocationHandoff.Accepted;
            if (target == 0 || boundary < target || completed < boundary || completed == ulong.MaxValue ||
                called > 1 || (called == 0 && sdk != -1) || !validOutcome || (!allocationCancelled && !handoffAccepted))
                throw new InvalidOperationException("Invalid Editor execution receipt.");
            receipt = (executionOrdinal, executionFrame, key.viewportId, key.resourceGeneration, handle, allocationTickets.create,
                allocationTickets.allocate, executionTicket, target, boundary, completed, outcome, failure, called == 1 ? sdk : (int?)null,
                handoffAccepted, handoffAccepted ? 1 : 0, key.deviceGeneration, executionReset,
                executionPreExposure, executionExposureScale);
            executionBoundary = boundary;
            if (outcome == DlssRRExecutionOutcome.Success) recordedReset = submittedReset;
            executionStopped |= outcome != DlssRRExecutionOutcome.Success || allocationHandoff == AllocationHandoff.Unknown;
            if (allocationCancelled && allocationTickets.create != 0)
            {
                Require(NativeRREditorHost.glx_rr_editor_host_discard_unpublished_registration(key, ticket), "discard cancelled execution bootstrap");
                ReturnLease();
            }
            allocationHandoff = AllocationHandoff.Fenced;
            return true;
        }

        unsafe bool TrySubmitWindowExecution(UnityEngine.Rendering.ScriptableRenderContext context,
            UnityEngine.Rendering.CommandBuffer producers, in DlssRRFrameSubmission frame)
        {
            uint viewportId = frame.ViewportId, frameIndex = frame.FrameIndex;
            var item = inFlight.Find(e => !e.submitted && e.viewport == viewportId && e.frame == frameIndex);
            if (item == null || key.viewportId != frame.ViewportId ||
                frame.RrOutput.ResourceGeneration != key.resourceGeneration) return false;
            NativeRRResourceDesc* scratch = stackalloc NativeRRResourceDesc[9];
            if (!NativeRRConvert.Frame(frame, scratch, 9, out var native))
                throw new ArgumentException("Invalid Editor execution frame.");
            var status = NativeRREditorHost.glx_rr_editor_host_prepare_execution(key, ticket, item.ordinal, native,
                out var nextHandle, out var create, out var allocate, out var evaluate, out var batchEvent, out var boundaryEvent, out var callback);
            if (status == RRResult.Pending || status == RRResult.Unavailable)
            {
                inFlight.Remove(item);
                return false;
            }
            Require(status, "prepare execution");
            item.create = create;
            item.allocate = allocate;
            item.evaluate = evaluate;
            bool handed = false;
            try
            {
                using var batch = new UnityEngine.Rendering.CommandBuffer { name = "RR Editor execution and post boundary" };
                var payload = new IntPtr(evaluate);
                batch.IssuePluginEventAndData(callback, batchEvent, payload);
                batch.IssuePluginEventAndData(callback, boundaryEvent, payload);
                context.ExecuteCommandBuffer(producers);
                producers.Clear();
                context.ExecuteCommandBuffer(batch);
                handed = true;
            }
            catch
            {
                inFlight.Remove(item);
                try
                {
                    if (!handed)
                        NativeRREditorHost.glx_rr_editor_host_cancel_unhanded_execution(key, ticket, nextHandle, create, allocate, evaluate);
                    else
                        NativeRREditorHost.glx_rr_editor_host_stop_execution_intake(key, ticket, handle, item.ordinal, evaluate);
                }
                catch { }
                throw;
            }
            handle = nextHandle;
            allocationTickets = new NativeRRAllocationTickets { create = create, allocate = allocate };
            item.handoffAccepted = true;
            item.submitted = true;
            item.reset = frame.Constants.Reset;
            item.preExposure = native.preExposure;
            item.exposureScale = native.exposureScale;
            submittedReset = requestedReset;
            return true;
        }

        bool TryFinishWindowExecution(out (uint ordinal, uint frame, uint viewport, ulong generation, uint handle, int create, int allocate,
            int evaluate, ulong target, ulong boundary, ulong completed, DlssRRExecutionOutcome outcome,
            int failure, int? sdkResult, bool handoffAccepted, int handoffEntries, ulong deviceGeneration,
            bool reset, float preExposure, float exposureScale) receipt)
        {
            receipt = default;
            var item = inFlight.Find(e => e.submitted);
            if (item == null || ticket == 0) return false;
            var status = NativeRREditorHost.glx_rr_editor_host_execution_result(key, ticket, handle, item.ordinal, item.frame,
                item.evaluate, out var target, out var boundary, out var completed, out var outcome, out var failure, out var called, out var sdk);
            if (status == RRResult.Pending) return false;
            Require(status, "execution and post fence");
            if (target == 0 || completed < boundary || completed == ulong.MaxValue)
                throw new InvalidOperationException("Invalid Editor execution receipt.");
            inFlight.Remove(item);
            executionBoundary = System.Math.Max(executionBoundary, boundary);
            executionTicket = 0;
            if (outcome == DlssRRExecutionOutcome.Success) recordedReset = submittedReset;
            if (outcome != DlssRRExecutionOutcome.Success) executionStopped = true;
            receipt = (item.ordinal, item.frame, item.viewport, key.resourceGeneration, handle, item.create,
                item.allocate, item.evaluate, target, boundary, completed, outcome, failure, called == 1 ? sdk : (int?)null,
                item.handoffAccepted, item.handoffAccepted ? 1 : 0, key.deviceGeneration, item.reset,
                item.preExposure, item.exposureScale);
            return true;
        }

        public bool TryDiscardExecutionRegistration()
        {
            if (!LiveExecution || !registered || handle != 0 || ticket == 0) return false;
            var status = NativeRREditorHost.glx_rr_editor_host_discard_unpublished_registration(key, ticket);
            if (status == RRResult.Pending) return false;
            Require(status, "discard unused execution registration");
            ReturnLease();
            return true;
        }

        public bool TrySubmitCancelledAllocationBoundary()
        {
            if (!allocationCancelled || cancellationCallback == IntPtr.Zero) return false;
            using var commands = new UnityEngine.Rendering.CommandBuffer { name = "RR Editor cancelled allocation fallback fence" };
            int cancelledTicket = LiveExecution ? executionTicket : allocationTickets.allocate;
            commands.IssuePluginEventAndData(cancellationCallback, cancellationBoundaryEvent, new IntPtr(-cancelledTicket));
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
            if (LiveExecution || !allocationCancelled || allocationHandoff != AllocationHandoff.NotEntered || returnLease == null) return false;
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
            if (LiveExecution || (allocationHandoff != AllocationHandoff.Unknown && allocationHandoff != AllocationHandoff.Accepted)) return false;
            RRResult status;
            var sdk = RRResult.Pending;
            if (FrameControl)
            {
                status = NativeRREditorHost.glx_rr_editor_host_frame_control_result(key, ticket, handle, FrameControlIndex,
                    FrameControlTicket, out target, out boundary, out completed, out var outcome, out var failure, out var called);
                if (status == RRResult.Ok)
                {
                    if (outcome != DlssRRExecutionOutcome.SpatialFallback || called != 0 || failure != (int)RRResult.Unavailable)
                        throw new InvalidOperationException("Three-ticket dry run did not record a zero-SDK Native fallback.");
                    sdk = (RRResult)failure;
                }
            }
            else
                status = NativeRREditorHost.glx_rr_editor_host_allocation_result(key, ticket, handle, allocateTicket,
                    out target, out boundary, out completed, out sdk, out sdkCode);
            if (status == RRResult.Pending) return false;
            Require(status, "allocation and post fence");
            if (target == 0 || boundary < target || completed < boundary || completed == ulong.MaxValue)
                throw new InvalidOperationException("Invalid allocation and post fence receipt.");
            sdkResult = (int)sdk;
            executionBoundary = boundary;
            allocationHandoff = AllocationHandoff.Fenced;
            return true;
        }

        public bool TrySubmitRelease()
        {
            bool handoffFenced = UsesExecutionWindow ? inFlight.Count == 0 : allocationHandoff == AllocationHandoff.Fenced;
            if (ticket == 0 || !handoffFenced || releaseTicket != 0 ||
                (motionControl && motionControlFrame != FrameControlIndex)) return false;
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
                    releaseReceipt.releaseTarget <= executionBoundary ||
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
            inFlight.Clear();
            returnLease = null;
            beginRetirement = destroyTextures = null;
            acknowledgeTextures = null;
            s_PinnedUnresolvedLease = null;
            ticket = 0;
            if (LiveExecution) attempted = registered = false;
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
