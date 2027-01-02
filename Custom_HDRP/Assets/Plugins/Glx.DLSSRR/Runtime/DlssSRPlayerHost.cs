using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace Glx.DLSSRR.Runtime
{
    internal sealed class SrOwnedRenderTexture
    {
        RTHandle m_Handle;
        readonly RenderTexture m_Texture;

        internal SrOwnedRenderTexture(RTHandle handle)
        {
            m_Handle = handle ?? throw new ArgumentNullException(nameof(handle));
            m_Texture = handle.rt;
            if (m_Texture == null || handle.useScaling || m_Texture.useDynamicScale)
                throw new ArgumentException("An owned, fixed-capacity RenderTexture is required.", nameof(handle));
        }

        internal RenderTexture Texture => m_Texture;
        internal RTHandle Handle => m_Handle;

        internal bool Matches(in SrResolvedResource resource) => m_Handle != null && m_Texture != null &&
            m_Handle.rt == m_Texture && m_Texture.IsCreated() &&
            m_Texture.width == resource.AllocationWidth && m_Texture.height == resource.AllocationHeight &&
            m_Texture.GetNativeTexturePtr() == resource.NativeResource;

        internal bool PollReleased()
        {
            if (m_Handle != null)
            {
                m_Handle.Release();
                m_Handle = null;
            }
            return m_Texture == null;
        }
    }

    internal sealed class SrOwnedViewportTextures
    {
        readonly SrOwnedRenderTexture[] m_Textures;

        internal SrOwnedViewportTextures(RTHandle inputColor, RTHandle outputColor, RTHandle depth, RTHandle motionVectors)
        {
            m_Textures = new[] { new SrOwnedRenderTexture(inputColor), new SrOwnedRenderTexture(outputColor),
                new SrOwnedRenderTexture(depth), new SrOwnedRenderTexture(motionVectors) };
            for (int i = 0; i < m_Textures.Length; ++i)
                for (int j = 0; j < i; ++j)
                    if (m_Textures[i].Texture == m_Textures[j].Texture)
                        throw new ArgumentException("An SR viewport cannot share a RenderTexture across slots.");
        }

        internal RTHandle GetHandle(SrResourceSlot slot) => m_Textures[(int)slot - 1].Handle;

        internal bool Matches(SrResourceSlot slot, in SrResolvedResource resource)
        {
            uint index = (uint)slot - (uint)SrResourceSlot.InputColor;
            return index < m_Textures.Length && m_Textures[index].Matches(in resource);
        }

        internal bool PollReleased()
        {
            bool released = true;
            foreach (var texture in m_Textures)
                released &= texture.PollReleased();
            return released;
        }
    }

    // Host-owned Streamline SR execution backend shared by the Editor and Player hosts.
    // It reserves one native viewport per (camera, view), owns the fixed-capacity staging
    // textures and routes frame submission, leases and retirement through DlssSRHostSubmission.
    internal sealed class DlssSRHostBackend : ISrBackend, ISrViewportBackend, ISrResourceLeaseBackend,
        ISrExecutionBackend, ISrGraphExecutionBackend, IDisposable
    {
        const float ShutdownStepTimeoutSeconds = 10f;

        sealed class Entry
        {
            internal DlssSRHostSubmission Host;
            internal SrKeyV1 Key;
            internal SrSettings Settings;
            internal Vector2Int InputExtent;
            internal bool Retiring, RetireFaulted;
        }

        sealed class UnityHostCommandBuffer : ISrHostCommandBuffer
        {
            readonly CommandBuffer m_Buffer = new CommandBuffer { name = "GLX SR host handoff" };
            internal CommandBuffer Buffer => m_Buffer;

            public void IssuePluginEventAndData(IntPtr callback, int eventId, IntPtr data) =>
                m_Buffer.IssuePluginEventAndData(callback, eventId, data);

            public void Release() => m_Buffer.Dispose();
        }

        sealed class UnityHostHandoffExecutor : ISrHostHandoffExecutor
        {
            internal static readonly UnityHostHandoffExecutor Instance = new UnityHostHandoffExecutor();
            public void Execute(ISrHostCommandBuffer commandBuffer) =>
                Graphics.ExecuteCommandBuffer(((UnityHostCommandBuffer)commandBuffer).Buffer);
        }

        readonly ulong m_SessionGeneration, m_DeviceGeneration;
        readonly SrHostScope m_Scope;
        readonly SrAvailability m_Availability;
        readonly SrApiResult m_Reason;
        readonly uint m_FeatureMajor, m_FeatureMinor, m_FeaturePatch;
        readonly Action<string> m_Log;
        readonly DlssLogGate m_Logs = new DlssLogGate();
        readonly Dictionary<ulong, Entry> m_Entries = new Dictionary<ulong, Entry>();
        readonly Dictionary<ulong, Entry> m_ByResourceGeneration = new Dictionary<ulong, Entry>();
        Func<bool> m_PresentHealthProbe;
        ulong m_NextResourceGeneration = 1;
        bool m_Disposed, m_Closing, m_SessionClosed, m_RuntimeFaulted;

        internal DlssSRHostBackend(ulong sessionGeneration, ulong deviceGeneration, SrHostScope scope,
            SrAvailability availability, SrApiResult reason, uint featureMajor, uint featureMinor, uint featurePatch,
            Action<string> log, Func<bool> presentHealthProbe = null)
        {
            m_SessionGeneration = sessionGeneration;
            m_DeviceGeneration = deviceGeneration;
            m_Scope = scope;
            m_Availability = availability;
            m_Reason = reason;
            m_FeatureMajor = featureMajor;
            m_FeatureMinor = featureMinor;
            m_FeaturePatch = featurePatch;
            m_Log = log ?? (_ => { });
            m_PresentHealthProbe = presentHealthProbe;
        }

        internal bool RuntimeFaulted => m_RuntimeFaulted;
        internal int SuccessfulFrames { get; private set; }

        void LogWarningOnce(string scope, string message)
        {
            if (m_Logs.ShouldLog(scope, message))
                m_Log(message);
        }
        internal Func<bool> PresentHealthProbe { get => m_PresentHealthProbe; set => m_PresentHealthProbe = value; }

        internal static bool IsSessionFatalFault(in SrOutcomeSnapshot outcome) =>
            outcome.Failure == SrApiResult.DeviceLost || outcome.Handoff == SrHandoff.Unknown;

        internal bool PresentHealthy()
        {
            if (m_Scope != SrHostScope.AdmittedEditor && m_Scope != SrHostScope.AdmittedPlayer)
                return true;
            try
            {
                if (m_PresentHealthProbe != null) return m_PresentHealthProbe();
                return QueryNativePresentHealth();
            }
            catch (Exception) { return false; }
        }

        static bool QueryNativePresentHealth()
        {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            return NativeRREditorHost.glx_rr_present_common_health_v1(out _, out _, out uint healthy) == RRResult.Ok && healthy != 0;
#else
            return true;
#endif
        }

        bool Available => !m_Disposed && !m_Closing && m_Availability == SrAvailability.Available && !m_RuntimeFaulted;

        internal ulong SessionGeneration => m_SessionGeneration;
        internal ulong DeviceGeneration => m_DeviceGeneration;

        public SrCapabilitySnapshot Capability => !Available
            ? new SrCapabilitySnapshot(false, SrAvailability.Unavailable, m_Scope, 0, 0, 0, 0, 0, SrApiResult.Unavailable)
            : new SrCapabilitySnapshot(true, m_Availability, m_Scope, m_SessionGeneration, m_DeviceGeneration,
                m_FeatureMajor, m_FeatureMinor, m_FeaturePatch, m_Reason);

        public SrOptimalSize GetOptimalSettings(in SrSettings settings)
        {
            if (!Available || settings.Width == 0 || settings.Height == 0)
                return new SrOptimalSize(0, 0, 0, 0, 0, 0, settings.Revision, SrApiResult.Unavailable);
            var options = new SrOptionsV1
            {
                header = NativeSR.Header<SrOptionsV1>(), optionsRevision = settings.Revision,
                quality = (uint)settings.Quality, preset = (uint)settings.Preset,
                outputWidth = settings.Width, outputHeight = settings.Height,
                colorHdr = settings.ColorHdr ? 1u : 0u, alphaUpscaling = settings.AlphaUpscaling ? 1u : 0u,
                exposurePolicy = (uint)settings.ExposurePolicy
            };
            var optimal = new SrOptimalV1 { header = NativeSR.Header<SrOptimalV1>() };
            SrApiResult status;
            try { status = NativeSR.glx_sr_get_optimal_settings_v1(m_SessionGeneration, in options, ref optimal); }
            catch (Exception error)
            {
                LogWarningOnce("optimal", "SR optimal query failed: " + error.Message);
                return new SrOptimalSize(0, 0, 0, 0, 0, 0, settings.Revision, SrApiResult.Unavailable);
            }
            if (status != SrApiResult.Ok ||
                !NativeSR.SameHeader(optimal.header, NativeSR.Header<SrOptimalV1>()))
                return new SrOptimalSize(0, 0, 0, 0, 0, 0, settings.Revision,
                    status == SrApiResult.Ok ? SrApiResult.InvalidState : status);
            m_Logs.Clear("optimal");
            return new SrOptimalSize(optimal.optimalWidth, optimal.optimalHeight, optimal.minWidth, optimal.minHeight,
                optimal.maxWidth, optimal.maxHeight, settings.Revision, SrApiResult.Ok);
        }

        public bool TryGetWritableViewport(int cameraId, uint viewId, ulong frameId, Vector2Int inputExtent,
            in SrSettings settings, out DlssSRHostSubmission host)
        {
            host = null;
            if (!Available || !PresentHealthy() || inputExtent.x <= 0 || inputExtent.y <= 0 ||
                settings.Width == 0 || settings.Height == 0 ||
                inputExtent.x > settings.Width || inputExtent.y > settings.Height)
                return false;
            ulong mapKey = ((ulong)(uint)cameraId << 32) | viewId;
            if (m_Entries.TryGetValue(mapKey, out var existing))
            {
                if (!existing.Retiring && existing.Host.Accepting &&
                    existing.InputExtent == inputExtent && SameSettings(existing.Settings, in settings))
                {
                    m_Logs.Clear("viewport");
                    host = existing.Host;
                    return true;
                }
                if (!existing.Retiring)
                    existing.Retiring = true;
                return false;
            }

            var request = new SrKeyV1
            {
                header = NativeSR.Header<SrKeyV1>(), sessionGeneration = m_SessionGeneration,
                deviceGeneration = m_DeviceGeneration, resourceGeneration = m_NextResourceGeneration++,
                cameraId = cameraId, viewId = viewId, viewportId = 0, featureKind = 1
            };
            var reserved = new SrKeyV1 { header = NativeSR.Header<SrKeyV1>() };
            SrApiResult status;
            try { status = NativeSR.glx_sr_reserve_viewport_v1(in request, ref reserved); }
            catch (Exception error)
            {
                LogWarningOnce("viewport", "SR viewport reservation failed: " + error.Message);
                return false;
            }
            if (status != SrApiResult.Ok || !NativeSR.SameHeader(reserved.header, NativeSR.Header<SrKeyV1>()) ||
                reserved.sessionGeneration != request.sessionGeneration || reserved.deviceGeneration != request.deviceGeneration ||
                reserved.resourceGeneration != request.resourceGeneration || reserved.cameraId != request.cameraId ||
                reserved.viewId != request.viewId || reserved.featureKind != 1 || reserved.viewportId == 0)
            {
                LogWarningOnce("viewport", $"SR viewport reservation rejected: {status}");
                return false;
            }

            RTHandle input = null, output = null, depth = null, motion = null;
            try
            {
                input = CreateOwnedTexture(inputExtent.x, inputExtent.y, GraphicsFormat.R16G16B16A16_SFloat, "SR InputColor");
                output = CreateOwnedTexture((int)settings.Width, (int)settings.Height, GraphicsFormat.R16G16B16A16_SFloat, "SR OutputColor");
                depth = CreateOwnedTexture(inputExtent.x, inputExtent.y, GraphicsFormat.R32_SFloat, "SR Depth");
                motion = CreateOwnedTexture(inputExtent.x, inputExtent.y, GraphicsFormat.R16G16_SFloat, "SR MotionVectors");
                if (input == null || output == null || depth == null || motion == null)
                {
                    LogWarningOnce("viewport", "SR viewport textures could not be created for the requested extent/format.");
                    return false;
                }
                var textures = new SrOwnedViewportTextures(input, output, depth, motion);
                var submission = new DlssSRHostSubmission(new DlssSRResourceLeaseTable(),
                    () => new UnityHostCommandBuffer(), UnityHostHandoffExecutor.Instance, in reserved, textures);
                input = output = depth = motion = null;
                var entry = new Entry
                {
                    Host = submission, Key = reserved, Settings = settings, InputExtent = inputExtent
                };
                m_Entries.Add(mapKey, entry);
                m_ByResourceGeneration.Add(reserved.resourceGeneration, entry);
                m_Logs.Clear("viewport");
                host = submission;
                return true;
            }
            catch (Exception error)
            {
                LogWarningOnce("viewport", "SR viewport creation failed: " + error.Message);
                return false;
            }
            finally
            {
                if (input != null) input.Release();
                if (output != null) output.Release();
                if (depth != null) depth.Release();
                if (motion != null) motion.Release();
            }
        }

        static bool SameSettings(in SrSettings a, in SrSettings b) =>
            a.Quality == b.Quality && a.Preset == b.Preset && a.ExposurePolicy == b.ExposurePolicy &&
            a.UseOptimalSettings == b.UseOptimalSettings && a.ColorHdr == b.ColorHdr && a.AlphaUpscaling == b.AlphaUpscaling &&
            a.Width == b.Width && a.Height == b.Height && a.Revision == b.Revision;

        static RTHandle CreateOwnedTexture(int width, int height, GraphicsFormat format, string name)
        {
            if (width <= 0 || height <= 0 || !SystemInfo.IsFormatSupported(format, FormatUsage.Render) ||
                !SystemInfo.IsFormatSupported(format, FormatUsage.LoadStore))
                return null;
            var desc = new RenderTextureDescriptor(width, height, format, 0)
            {
                depthStencilFormat = GraphicsFormat.None,
                enableRandomWrite = true,
                msaaSamples = 1,
                useMipMap = false,
                useDynamicScale = false,
                dimension = TextureDimension.Tex2D,
                sRGB = false
            };
            var rt = new RenderTexture(desc)
            {
                name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            var handle = RTHandles.Alloc(rt);
            if (!rt.Create() || rt.width != width || rt.height != height || rt.graphicsFormat != format ||
                !rt.enableRandomWrite || rt.GetNativeTexturePtr() == IntPtr.Zero)
            {
                if (handle != null)
                    handle.Release();
                else if (rt != null)
                    UnityEngine.Object.Destroy(rt);
                return null;
            }
            return handle;
        }

        public bool TryBindResourceLease(in SrLeaseRequest request, in SrResolvedResource resource,
            out SrResourceBinding binding)
        {
            binding = default;
            if (!Available || !m_ByResourceGeneration.TryGetValue(request.ResourceGeneration, out var entry))
                return false;
            return entry.Host.TryBindResourceLease(in request, in resource, out binding);
        }

        public bool TryRetireResourceLease(ulong leaseId)
        {
            if (m_Disposed || leaseId == 0)
                return false;
            foreach (var entry in m_Entries.Values)
                if (entry.Host.TryRetireResourceLease(leaseId))
                    return true;
            return false;
        }

        public SrOutcomeSnapshot SubmitFrame(in SrFrameSnapshot frame)
        {
            if (!Available || !PresentHealthy() || !m_ByResourceGeneration.TryGetValue(frame.ResourceGeneration, out var entry) ||
                entry.Retiring)
                return new SrOutcomeSnapshot(true, frame.FrameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Unavailable, 0);
            var outcome = entry.Host.SubmitFrame(in frame);
            if (outcome.Handoff == SrHandoff.Handed && outcome.BatchId != 0 && outcome.Failure == SrApiResult.Ok)
                SuccessfulFrames++;
            if (outcome.Outcome == SrOutcome.Faulted && outcome.Failure != SrApiResult.Ok)
            {
                if (IsSessionFatalFault(in outcome))
                {
                    m_RuntimeFaulted = true;
                    LogWarningOnce($"fault:{frame.ResourceGeneration}", $"SR runtime faulted ({outcome.Failure}); HDRP falls back to Classic on the next frame.");
                }
                else
                {
                    entry.Retiring = true;
                    LogWarningOnce($"fault:{frame.ResourceGeneration}", $"SR viewport frame faulted ({outcome.Failure}); retiring the viewport and falling back to Classic.");
                }
            }
            return outcome;
        }

        public SrOutcomeSnapshot SubmitGraphFrame(in SrFrameSnapshot frame, CommandBuffer commandBuffer, out bool handed)
        {
            handed = false;
            if (!Available || !PresentHealthy() || commandBuffer == null ||
                !m_ByResourceGeneration.TryGetValue(frame.ResourceGeneration, out var entry) || entry.Retiring)
                return new SrOutcomeSnapshot(true, frame.FrameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Unavailable, 0);
            var outcome = entry.Host.SubmitGraphFrame(in frame,
                (callback, eventId, data) => commandBuffer.IssuePluginEventAndData(callback, eventId, data), out handed);
            if (outcome.Handoff == SrHandoff.Handed && outcome.BatchId != 0 && outcome.Failure == SrApiResult.Ok)
                SuccessfulFrames++;
            if (outcome.Outcome == SrOutcome.Faulted && outcome.Failure != SrApiResult.Ok)
            {
                if (IsSessionFatalFault(in outcome))
                {
                    m_RuntimeFaulted = true;
                    handed = false;
                    LogWarningOnce($"fault:{frame.ResourceGeneration}", $"SR runtime faulted ({outcome.Failure}); HDRP falls back to Classic on the next frame.");
                }
                else
                {
                    entry.Retiring = true;
                    handed = false;
                    LogWarningOnce($"fault:{frame.ResourceGeneration}", $"SR viewport frame faulted ({outcome.Failure}); retiring the viewport and falling back to Classic.");
                }
            }
            return outcome;
        }

        internal bool SessionClosed => m_SessionClosed;
        internal bool SessionOpen => !m_SessionClosed;
        internal bool MarkedClosing => m_Closing;

        internal void MarkClosing() => m_Closing = true;

        // Main-thread pump: retires stale viewports (size/settings changes) and removes them
        // once the release receipt, host texture release and ACK have all completed.
        internal void Pump()
        {
            if (m_Disposed || m_Entries.Count == 0)
                return;
            List<Entry> entries = null;
            foreach (var entry in m_Entries.Values)
            {
                if (!entry.Retiring && !entry.RetireFaulted && (entry.Host.Quarantined || !entry.Host.Accepting))
                    entry.Retiring = true;
                if (entry.Retiring && !entry.RetireFaulted)
                    (entries ??= new List<Entry>()).Add(entry);
            }
            if (entries == null)
                return;
            foreach (var entry in entries)
            {
                SrApiResult status;
                try { status = entry.Host.PollRetirement(TimeSpan.FromSeconds(ShutdownStepTimeoutSeconds)); }
                catch (Exception error)
                {
                    entry.RetireFaulted = true;
                    m_RuntimeFaulted = true;
                    LogWarningOnce("retire", "SR viewport retirement threw: " + error.Message);
                    continue;
                }
                if (status == SrApiResult.Ok)
                {
                    m_Logs.Clear("retire");
                    Remove(entry);
                }
                else if (status != SrApiResult.Pending && status != SrApiResult.Busy)
                {
                    entry.RetireFaulted = true;
                    m_RuntimeFaulted = true;
                    LogWarningOnce("retire", $"SR viewport retirement failed: {status}");
                }
            }
        }

        void Remove(Entry entry)
        {
            m_Entries.Remove(((ulong)(uint)entry.Key.cameraId << 32) | entry.Key.viewId);
            m_ByResourceGeneration.Remove(entry.Key.resourceGeneration);
            entry.Host.Dispose();
        }

        // Driven by a coroutine during Editor Play Mode exit / Player quit.
        internal IEnumerator Shutdown(float timeoutSeconds)
        {
            m_Closing = true;
            var clock = Stopwatch.StartNew();
            var timeout = TimeSpan.FromSeconds(timeoutSeconds);
            foreach (var entry in m_Entries.Values)
                entry.Retiring = true;
            while (m_Entries.Count > 0)
            {
                Pump();
                if (m_Entries.Count == 0)
                    break;
                if (clock.Elapsed >= timeout)
                    throw new TimeoutException("Streamline SR viewport retirement timed out.");
                yield return null;
            }
            if (!m_SessionClosed)
            {
                int closeTicket = 0;
                while (true)
                {
                    var prepared = NativeSR.glx_sr_prepare_close_v1(m_SessionGeneration, m_DeviceGeneration, out closeTicket);
                    if (prepared == SrApiResult.Ok && closeTicket > 0)
                        break;
                    if (prepared != SrApiResult.Pending && prepared != SrApiResult.Busy)
                        throw new InvalidOperationException($"SR session close could not be prepared: {prepared}");
                    if (clock.Elapsed >= timeout)
                        throw new TimeoutException("Streamline SR session close preparation timed out.");
                    yield return null;
                }
                var eventStatus = NativeSR.glx_sr_get_render_event_v1(3, out var callback, out var eventId);
                if (eventStatus != SrApiResult.Ok || callback == IntPtr.Zero || eventId <= 0)
                    throw new InvalidOperationException($"SR close render event is unavailable: {eventStatus}");
                var dispatch = new SrDispatchV1
                {
                    header = NativeSR.Header<SrDispatchV1>(), sessionGeneration = m_SessionGeneration,
                    deviceGeneration = m_DeviceGeneration, dispatchTicket = closeTicket, eventKind = 3
                };
                var begun = NativeSR.glx_sr_begin_handoff_v1(in dispatch);
                if (begun != SrApiResult.Ok)
                    throw new InvalidOperationException($"SR close handoff could not begin: {begun}");
                try
                {
                    using (var commands = new CommandBuffer { name = "GLX SR host close" })
                    {
                        commands.IssuePluginEventAndData(callback, eventId, new IntPtr(closeTicket));
                        Graphics.ExecuteCommandBuffer(commands);
                    }
                }
                catch (Exception)
                {
                    try { NativeSR.glx_sr_complete_handoff_v1(in dispatch, SrHandoff.Unknown); }
                    catch (Exception) { }
                    throw;
                }
                var completed = NativeSR.glx_sr_complete_handoff_v1(in dispatch, SrHandoff.Handed);
                if (completed != SrApiResult.Ok)
                    throw new InvalidOperationException($"SR close handoff could not complete: {completed}");
                var close = new SrCloseV1();
                while (true)
                {
                    close = new SrCloseV1 { header = NativeSR.Header<SrCloseV1>() };
                    var status = NativeSR.glx_sr_get_close_result_v1(m_SessionGeneration, m_DeviceGeneration, closeTicket, ref close);
                    if (status == SrApiResult.Ok)
                        break;
                    if (status != SrApiResult.Pending && status != SrApiResult.Busy)
                        throw new InvalidOperationException($"SR session close failed: {status}");
                    if (clock.Elapsed >= timeout)
                        throw new TimeoutException("Streamline SR session close fence timed out.");
                    yield return null;
                }
                if (!NativeSR.SameHeader(close.header, NativeSR.Header<SrCloseV1>()) ||
                    close.sessionGeneration != m_SessionGeneration || close.deviceGeneration != m_DeviceGeneration ||
                    close.closeTicket != closeTicket || close.stopStatus != (uint)SrApiResult.Ok ||
                    close.fenceObserved < close.fenceTarget || close.fenceObserved == ulong.MaxValue)
                    throw new InvalidOperationException("Streamline SR session close receipt is invalid.");
                NativeSR.ObserveUnitySessionClose(in close);
                m_SessionClosed = true;
            }
            m_Disposed = true;
        }

        public void Dispose()
        {
            m_Disposed = true;
            foreach (var entry in new List<Entry>(m_Entries.Values))
                entry.Host.Dispose();
            m_Entries.Clear();
            m_ByResourceGeneration.Clear();
        }
    }

    internal static class DlssSRPlayerHost
    {
        const string PluginTag = "SR-HOST-P";
        static DlssSRHostBackend s_Backend;
        static DlssSRRuntimeService s_Service;
        static MonoBehaviour s_Runner;

        internal static string PluginDirectory => Path.Combine(Application.dataPath, "Plugins/x86_64");

        internal static bool PlatformSupported => Application.platform == RuntimePlatform.WindowsPlayer &&
            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;

        internal static bool IsLogicalSessionActive => s_Backend != null && !s_Backend.MarkedClosing && s_Backend.SessionOpen;

        internal static bool EvaluatePipelineAllowsSr(bool enableDlss, bool allowRr, bool allowRrPresent) =>
            enableDlss && !(allowRr && allowRrPresent);

        static bool ReadBoolField(object instance, string fieldName)
        {
            if (instance == null) return false;
            var field = instance.GetType().GetField(fieldName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return field != null && field.GetValue(instance) is bool value && value;
        }

        internal static bool ActivePipelineAllowsSR()
        {
            var asset = QualitySettings.renderPipeline ?? GraphicsSettings.currentRenderPipeline;
            if (!asset) return false;
            var property = asset.GetType().GetProperty("currentPlatformRenderPipelineSettings",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var settings = property?.GetValue(asset);
            if (settings == null) return false;
            var field = settings.GetType().GetField("dynamicResolutionSettings",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var drs = field?.GetValue(settings);
            if (drs == null) return false;
            return EvaluatePipelineAllowsSr(ReadBoolField(drs, "enableDLSS"),
                ReadBoolField(settings, "allowDLSSRayReconstruction"),
                ReadBoolField(settings, "allowDLSSRRPresent"));
        }

        internal static bool PluginsPresent(out string missing)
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

        internal static bool TryProvide(out ISrExecutionBackend backend, out DlssSRRuntimeService service, out string reason)
        {
            backend = null;
            service = null;
            if (Application.platform != RuntimePlatform.WindowsPlayer ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D12)
            {
                reason = $"{PluginTag}: Streamline SR Player host requires a Windows D3D12 host.";
                return false;
            }
            if (!ActivePipelineAllowsSR())
            {
                reason = $"{PluginTag}: The active HDRP pipeline asset does not enable DLSS Super Resolution.";
                return false;
            }
            if (!PluginsPresent(out var missing))
            {
                reason = $"{PluginTag}: Missing {missing} in the Player plugin directory.";
                return false;
            }
            if (s_Backend == null || s_Service == null)
            {
                reason = $"{PluginTag}: Streamline SR Player host session is not active.";
                return false;
            }
            backend = s_Backend;
            service = s_Service;
            reason = string.Empty;
            return true;
        }

        internal static void SetActive(DlssSRHostBackend backend, DlssSRRuntimeService service)
        {
            s_Backend = backend;
            s_Service = service;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Initialize()
        {
            s_Backend = null;
            s_Service = null;
            s_Runner = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartAfterSceneLoad()
        {
            if (s_Runner != null) return;
            if (!PlatformSupported)
            {
                DlssLog.Info(true, "SR Player supervisor not started: requires Windows Player on D3D12.");
                return;
            }
            if (!PluginsPresent(out var missing))
            {
                DlssLog.Warn(true, $"SR Player supervisor not started: missing {missing}; falling back to Classic.");
                return;
            }
            var host = new GameObject("Glx DLSS-SR Player Host") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);
            s_Runner = host.AddComponent<DlssSRPlayerHostRunner>();
        }
#endif
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    public sealed class DlssSRPlayerHostRunner : MonoBehaviour
    {
        DlssSRHostBackend backend;
        DlssSRRuntimeService service;
        bool quitRequested, quitDrained, s_SrFaulted;
        string state = "Idle";
        readonly DlssLogGate m_Logs = new DlssLogGate();
        static readonly DlssLogGate s_OpenLogs = new DlssLogGate();

        void Awake()
        {
            Application.wantsToQuit += OnWantsToQuit;
        }

        bool OnWantsToQuit()
        {
            if (quitDrained) return true;
            if (s_SrFaulted)
            {
                quitDrained = true;
                Application.wantsToQuit -= OnWantsToQuit;
                return true;
            }
            quitRequested = true;
            backend?.MarkClosing();
            return false;
        }

        void Update()
        {
            if (backend != null) backend.Pump();
        }

        bool WantsSrNow()
        {
            if (s_SrFaulted || quitRequested) return false;
            var rrService = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            bool rrRequested = (rrService != null && rrService.RequestedMode == DlssRRRequestedMode.RayReconstruction) ||
                DlssRRPlayerHost.ActivePipelineAllowsRR();
            var inputs = new PlayerJointHandoffInputs
            {
                PipelineAllowsSr = DlssSRPlayerHost.ActivePipelineAllowsSR(),
                JointFaulted = PlayerStreamlineJointSession.Faulted,
                RrRequested = rrRequested,
                RrActiveOrAttaching = DlssRRPlayerHost.IsLogicalSessionActiveOrAttaching,
                FenceReady = RrHostRetirementFence.State == SrTransitionState.Ready,
                BlocksRrHost = NativeSR.BlocksRrHost
            };
            return PlayerJointHandoffPolicy.WantsSr(inputs);
        }

        // Keep-running check once SR itself holds m_Reserved (NativeSR.BlocksRrHost is true by design while SR is open).
        string SrKeepAliveStopReason()
        {
            if (s_SrFaulted) return "session faulted";
            if (quitRequested) return "application quit";
            if (!DlssSRPlayerHost.ActivePipelineAllowsSR()) return "pipeline disabled DLSS Super Resolution";
            if (PlayerStreamlineJointSession.Faulted) return "joint session faulted";
            var rrService = DlssRRServiceRegistry.Service as DLSSRRRuntimeService;
            if ((rrService != null && rrService.RequestedMode == DlssRRRequestedMode.RayReconstruction) ||
                DlssRRPlayerHost.ActivePipelineAllowsRR()) return "RR requested";
            if (DlssRRPlayerHost.IsLogicalSessionActiveOrAttaching) return "RR session active";
            if (RrHostRetirementFence.State != SrTransitionState.Ready) return "retirement fence not ready";
            return null;
        }

        IEnumerator Start()
        {
            while (!s_SrFaulted)
            {
                if (quitRequested)
                {
                    if (backend != null || service != null)
                    {
                        var quitClose = CloseLogicalSession();
                        while (quitClose.MoveNext()) yield return quitClose.Current;
                        (quitClose as IDisposable)?.Dispose();
                    }
                    FinishQuit();
                    yield break;
                }
                if (!WantsSrNow())
                {
                    state = "Idle";
                    yield return null;
                    continue;
                }

                state = "EnsuringJointSdk";
                Exception ensureError = null;
                var ensure = PlayerStreamlineJointSession.EnsureStarted(DlssSRPlayerHost.PluginDirectory);
                try
                {
                    while (true)
                    {
                        bool moved;
                        try { moved = ensure.MoveNext(); }
                        catch (Exception error) { ensureError = error; break; }
                        if (!moved) break;
                        yield return ensure.Current;
                    }
                }
                finally { (ensure as IDisposable)?.Dispose(); }

                if (ensureError != null || PlayerStreamlineJointSession.Faulted ||
                    !PlayerStreamlineJointSession.IsReady(out ulong deviceGen))
                {
                    string ensureDetail = ensureError?.Message ?? "unavailable";
                    m_Logs.WarnScoped(true, "joint-not-ready", ensureDetail, "Player SR joint session not ready: " + ensureDetail);
                    yield return new WaitForSecondsRealtime((float)PlayerJointConstants.HostRetryBackoffSeconds);
                    continue;
                }
                m_Logs.Clear("joint-not-ready");

                state = "OpeningSession";
                bool openedAndRegistered = false;
                while (!openedAndRegistered && !s_SrFaulted && !quitRequested)
                {
                    if (!WantsSrNow() || !PlayerStreamlineJointSession.IsReady(out deviceGen))
                        break;
                    if (RrHostRetirementFence.State != SrTransitionState.Ready || NativeSR.BlocksRrHost)
                    {
                        yield return null;
                        continue;
                    }
                    SrSessionStateV1 sessionState;
                    SrApiResult opened = OpenNativeSession(deviceGen, out sessionState);
                    if (opened == SrApiResult.Ok && sessionState.sessionGeneration != 0)
                    {
                        if (TryRegisterSession(sessionState, out backend, out service))
                        {
                            DlssSRPlayerHost.SetActive(backend, service);
                            openedAndRegistered = true;
                            state = "Running";
                            m_Logs.Clear("session-open");
                        s_OpenLogs.Clear("open-throw");
                        Debug.Log("[Glx.DLSSRR][SR] Player SR logical session registered on joint Streamline session.");
                        }
                        else
                        {
                            DlssSRHostBackend orphan = backend;
                            DlssSRRuntimeService orphanService = service;
                            backend = null;
                            service = null;
                            DlssSRPlayerHost.SetActive(null, null);
                            var orphanResult = new bool[1];
                            var orphanClose = CloseBackend(orphan, orphanResult);
                            while (orphanClose.MoveNext()) yield return orphanClose.Current;
                            (orphanClose as IDisposable)?.Dispose();
                            if (orphanService != null) { try { orphanService.Dispose(); } catch (Exception) { } }
                            if (!orphanResult[0])
                            {
                                EnterSrQuarantine("Failed to close an SR logical session after registry handoff failure.");
                                yield break;
                            }
                            yield return new WaitForSecondsRealtime((float)PlayerJointConstants.HostRetryBackoffSeconds);
                        }
                    }
                    else if (opened == SrApiResult.Unavailable || opened == SrApiResult.Busy || opened == SrApiResult.Pending)
                    {
                        yield return new WaitForSecondsRealtime((float)PlayerJointConstants.HostRetryBackoffSeconds);
                    }
                    else
                    {
                        if (NativeSR.BlocksRrHost || NativeSR.HasStaleReservation)
                        {
                            EnterSrQuarantine($"SR session open returned {opened} with an unreleased native reservation.");
                            yield break;
                        }
                        m_Logs.WarnScoped(true, "session-open", opened.ToString(), $"Player SR session open returned {opened}; backing off.");
                        yield return new WaitForSecondsRealtime((float)PlayerJointConstants.HostRetryBackoffSeconds);
                    }
                }

                if (s_SrFaulted) break;
                if (!openedAndRegistered)
                {
                    if (quitRequested) { FinishQuit(); yield break; }
                    yield return null;
                    continue;
                }

                state = "Running";
                string keepAliveStop = null;
                while (!quitRequested && !s_SrFaulted && (keepAliveStop = SrKeepAliveStopReason()) == null)
                {
                    if (service == null || !ReferenceEquals(DlssSRServiceRegistry.Service, service))
                    {
                        keepAliveStop = "SR runtime service changed";
                        break;
                    }
                    yield return null;
                }
                if (quitRequested) keepAliveStop = "application quit";
                else if (s_SrFaulted) keepAliveStop = "session faulted";
                else if (keepAliveStop == null) keepAliveStop = "SR runtime service changed";
                int closedFrames = backend?.SuccessfulFrames ?? 0;
                backend?.MarkClosing();
                var runningClose = CloseLogicalSession();
                while (runningClose.MoveNext()) yield return runningClose.Current;
                (runningClose as IDisposable)?.Dispose();
                if (s_SrFaulted) break;
                Debug.Log($"[Glx.DLSSRR][SR] Player SR logical session stopped on joint session: {keepAliveStop} ({closedFrames} SR frames).");
                if (quitRequested)
                {
                    FinishQuit();
                    yield break;
                }
                yield return null;
            }
        }

        static SrApiResult OpenNativeSession(ulong deviceGen, out SrSessionStateV1 stateResult)
        {
            stateResult = new SrSessionStateV1 { header = NativeSR.Header<SrSessionStateV1>() };
            string rootText = DlssSRPlayerHost.PluginDirectory;
            string engineText = Application.unityVersion;
            IntPtr root = Marshal.StringToCoTaskMemUTF8(rootText);
            IntPtr engine = Marshal.StringToCoTaskMemUTF8(engineText);
            try
            {
                var open = new SrSessionOpenV1
                {
                    header = NativeSR.Header<SrSessionOpenV1>(), profileMask = 1,
                    hostScope = (uint)SrHostScope.AdmittedPlayer, adapterLuid = 0, deviceGeneration = deviceGen,
                    runtimeRoot = root, runtimeRootBytes = (uint)Encoding.UTF8.GetByteCount(rootText),
                    authorizationRefBytes = (uint)Encoding.UTF8.GetByteCount(engineText),
                    authorizationRef = engine, appId = 0, reserved = 0
                };
                return NativeSR.glx_sr_session_open_v1(in open, ref stateResult);
            }
            catch (Exception error)
            {
                s_OpenLogs.WarnScoped(true, "open-throw", error.Message, "Player SR session open threw: " + error.Message);
                return SrApiResult.Internal;
            }
            finally
            {
                Marshal.FreeCoTaskMem(root);
                Marshal.FreeCoTaskMem(engine);
            }
        }

        static bool TryRegisterSession(in SrSessionStateV1 sessionState, out DlssSRHostBackend createdBackend,
            out DlssSRRuntimeService createdService)
        {
            createdBackend = null;
            createdService = null;
            var support = new SrSupportV1 { header = NativeSR.Header<SrSupportV1>(), featureKind = 1 };
            var queried = NativeSR.glx_sr_query_support_v1(sessionState.sessionGeneration, 1, ref support);
            var availability = queried == SrApiResult.Ok && support.featureKind == 1
                ? (SrAvailability)support.availability : SrAvailability.Unavailable;
            var reason = queried == SrApiResult.Ok ? (SrApiResult)support.reasonCode : queried;
            Debug.Log($"[Glx.DLSSRR][SR] Player SR session opened: session={sessionState.sessionGeneration} " +
                $"device={sessionState.deviceGeneration} availability={availability} " +
                $"sdk={support.sdkMajor}.{support.sdkMinor}.{support.sdkPatch}");
            createdBackend = new DlssSRHostBackend(sessionState.sessionGeneration, sessionState.deviceGeneration,
                SrHostScope.AdmittedPlayer, availability, reason, support.sdkMajor, support.sdkMinor, support.sdkPatch,
                message => DlssLog.Warn(true, message));
            if (!DlssSRBackendRegistry.TryRegister(createdBackend, out createdService))
            {
                createdService = null;
                return false;
            }
            return true;
        }

        static IEnumerator CloseBackend(DlssSRHostBackend target, bool[] resultBox)
        {
            if (target == null) { resultBox[0] = true; yield break; }
            resultBox[0] = false;
            target.MarkClosing();
            var shutdown = target.Shutdown((float)PlayerJointConstants.LogicalAttachTimeoutSeconds);
            bool failed = false;
            try
            {
                while (true)
                {
                    bool moved;
                    try { moved = shutdown.MoveNext(); }
                    catch (Exception) { failed = true; break; }
                    if (!moved) break;
                    yield return shutdown.Current;
                }
                resultBox[0] = !failed && target.SessionClosed;
            }
            finally
            {
                (shutdown as IDisposable)?.Dispose();
                try { target.Dispose(); } catch (Exception) { }
            }
        }

        IEnumerator CloseLogicalSession()
        {
            var closingBackend = backend;
            var closingService = service;
            backend = null;
            service = null;
            bool verified = true;
            bool sessionClosed = closingBackend == null || closingBackend.SessionClosed;
            if (closingBackend != null)
            {
                closingBackend.MarkClosing();
                var shutdown = closingBackend.Shutdown((float)PlayerJointConstants.LogicalAttachTimeoutSeconds);
                bool shutdownFailed = false;
                try
                {
                    while (true)
                    {
                        bool moved;
                        try { moved = shutdown.MoveNext(); }
                        catch (Exception error)
                        {
                            shutdownFailed = true;
                            Debug.LogWarning("[Glx.DLSSRR][SR] Player SR close exception: " + error.Message);
                            break;
                        }
                        if (!moved) break;
                        yield return shutdown.Current;
                    }
                }
                finally { (shutdown as IDisposable)?.Dispose(); }
                shutdownFailed |= !closingBackend.SessionClosed;
                sessionClosed = closingBackend.SessionClosed;
                verified = !shutdownFailed;
                try { closingBackend.Dispose(); } catch (Exception) { }
            }
            if (closingService != null)
            {
                try { closingService.Dispose(); } catch (Exception) { }
            }
            DlssSRPlayerHost.SetActive(null, null);
            state = "Idle";
            if (!verified)
            {
                s_SrFaulted = true;
                Debug.LogError("[Glx.DLSSRR][SR] Player SR session quarantined (restart Player required): " +
                    $"close receipt not verified (sessionClosed={sessionClosed}).");
            }
        }

        void EnterSrQuarantine(string reason)
        {
            s_SrFaulted = true;
            state = "Quarantined";
            DlssSRPlayerHost.SetActive(null, null);
            backend = null;
            service = null;
            Debug.LogError($"[Glx.DLSSRR][SR] Player SR session quarantined (restart Player required): {reason}");
        }

        void FinishQuit()
        {
            if (quitDrained) return;
            quitDrained = true;
            Application.wantsToQuit -= OnWantsToQuit;
            Application.Quit();
        }

        void OnDisable()
        {
            if (Application.isPlaying && !quitDrained && !s_SrFaulted)
                backend?.MarkClosing();
        }

        void OnDestroy()
        {
            backend?.MarkClosing();
            Application.wantsToQuit -= OnWantsToQuit;
        }
    }
#endif
}
