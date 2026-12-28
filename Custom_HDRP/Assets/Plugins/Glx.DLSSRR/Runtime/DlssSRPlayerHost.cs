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
            internal bool Retiring;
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
        readonly Dictionary<ulong, Entry> m_Entries = new Dictionary<ulong, Entry>();
        readonly Dictionary<ulong, Entry> m_ByResourceGeneration = new Dictionary<ulong, Entry>();
        ulong m_NextResourceGeneration = 1;
        bool m_Disposed, m_Closing, m_SessionClosed, m_RuntimeFaulted;

        internal DlssSRHostBackend(ulong sessionGeneration, ulong deviceGeneration, SrHostScope scope,
            SrAvailability availability, SrApiResult reason, uint featureMajor, uint featureMinor, uint featurePatch,
            Action<string> log)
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
                m_Log("SR optimal query failed: " + error.Message);
                return new SrOptimalSize(0, 0, 0, 0, 0, 0, settings.Revision, SrApiResult.Unavailable);
            }
            if (status != SrApiResult.Ok ||
                !NativeSR.SameHeader(optimal.header, NativeSR.Header<SrOptimalV1>()))
                return new SrOptimalSize(0, 0, 0, 0, 0, 0, settings.Revision,
                    status == SrApiResult.Ok ? SrApiResult.InvalidState : status);
            return new SrOptimalSize(optimal.optimalWidth, optimal.optimalHeight, optimal.minWidth, optimal.minHeight,
                optimal.maxWidth, optimal.maxHeight, settings.Revision, SrApiResult.Ok);
        }

        public bool TryGetWritableViewport(int cameraId, uint viewId, ulong frameId, Vector2Int inputExtent,
            in SrSettings settings, out DlssSRHostSubmission host)
        {
            host = null;
            if (!Available || inputExtent.x <= 0 || inputExtent.y <= 0 ||
                settings.Width == 0 || settings.Height == 0 ||
                inputExtent.x > settings.Width || inputExtent.y > settings.Height)
                return false;
            ulong mapKey = ((ulong)(uint)cameraId << 32) | viewId;
            if (m_Entries.TryGetValue(mapKey, out var existing))
            {
                if (!existing.Retiring && existing.Host.Accepting &&
                    existing.InputExtent == inputExtent && SameSettings(existing.Settings, in settings))
                {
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
                m_Log("SR viewport reservation failed: " + error.Message);
                return false;
            }
            if (status != SrApiResult.Ok || !NativeSR.SameHeader(reserved.header, NativeSR.Header<SrKeyV1>()) ||
                reserved.sessionGeneration != request.sessionGeneration || reserved.deviceGeneration != request.deviceGeneration ||
                reserved.resourceGeneration != request.resourceGeneration || reserved.cameraId != request.cameraId ||
                reserved.viewId != request.viewId || reserved.featureKind != 1 || reserved.viewportId == 0)
            {
                m_Log($"SR viewport reservation rejected: {status}");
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
                    m_Log("SR viewport textures could not be created for the requested extent/format.");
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
                host = submission;
                return true;
            }
            catch (Exception error)
            {
                m_Log("SR viewport creation failed: " + error.Message);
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
            if (!Available || !m_ByResourceGeneration.TryGetValue(frame.ResourceGeneration, out var entry) ||
                entry.Retiring)
                return new SrOutcomeSnapshot(true, frame.FrameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Unavailable, 0);
            var outcome = entry.Host.SubmitFrame(in frame);
            if (outcome.Outcome == SrOutcome.Faulted && outcome.Failure != SrApiResult.Ok)
            {
                m_RuntimeFaulted = true;
                m_Log($"SR runtime faulted ({outcome.Failure}); HDRP falls back to Classic on the next frame.");
            }
            return outcome;
        }

        public SrOutcomeSnapshot SubmitGraphFrame(in SrFrameSnapshot frame, CommandBuffer commandBuffer, out bool handed)
        {
            handed = false;
            if (!Available || commandBuffer == null ||
                !m_ByResourceGeneration.TryGetValue(frame.ResourceGeneration, out var entry) || entry.Retiring)
                return new SrOutcomeSnapshot(true, frame.FrameId, 0, SrHandoff.NotHanded, SrOutcome.Rejected,
                    SrDisposition.None, SrSdkObservation.NoCall, SrApiResult.Unavailable, 0);
            var outcome = entry.Host.SubmitGraphFrame(in frame,
                (callback, eventId, data) => commandBuffer.IssuePluginEventAndData(callback, eventId, data), out handed);
            if (outcome.Outcome == SrOutcome.Faulted && outcome.Failure != SrApiResult.Ok)
            {
                m_RuntimeFaulted = true;
                handed = false;
                m_Log($"SR runtime faulted ({outcome.Failure}); HDRP falls back to Classic on the next frame.");
            }
            return outcome;
        }

        internal bool SessionClosed => m_SessionClosed;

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
                if (!entry.Retiring && (entry.Host.Quarantined || !entry.Host.Accepting))
                    entry.Retiring = true;
                if (entry.Retiring)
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
                    m_Log("SR viewport retirement threw: " + error.Message);
                    Remove(entry);
                    continue;
                }
                if (status == SrApiResult.Ok)
                    Remove(entry);
                else if (status != SrApiResult.Pending && status != SrApiResult.Busy)
                {
                    m_Log($"SR viewport retirement failed: {status}");
                    Remove(entry);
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
                    close.fenceTarget == 0 || close.fenceObserved < close.fenceTarget || close.fenceObserved == ulong.MaxValue)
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

        internal static string PluginDirectory => Path.Combine(Application.dataPath, "Plugins/x86_64");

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
            var enable = drs.GetType().GetField("enableDLSS", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return enable != null && enable.GetValue(drs) is bool allowed && allowed;
        }

        internal static bool PluginsPresent(out string missing)
        {
            foreach (var name in new[] { "GlxDLSSRR.dll", "sl.interposer.dll", "sl.common.dll",
                "sl.dlss.dll", "nvngx_dlss.dll", "NvLowLatencyVk.dll" })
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
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartAfterSceneLoad()
        {
            if (!ActivePipelineAllowsSR())
            {
                Debug.Log("[Glx.DLSSRR] SR Player host not started: the active HDRP pipeline asset does not enable DLSS Super Resolution.");
                return;
            }
            if (!PluginsPresent(out var missing))
            {
                Debug.LogWarning($"[Glx.DLSSRR] SR Player host not started: missing {missing} in the Player plugin directory; falling back to Classic.");
                return;
            }
            var host = new GameObject("Glx DLSS-SR Player Host") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<DlssSRPlayerHostRunner>();
        }
#endif
    }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
    public sealed class DlssSRPlayerHostRunner : MonoBehaviour
    {
        const float StartupWaitSeconds = 45f;
        const float ShutdownWaitSeconds = 20f;
        const int Pending = (int)RRResult.Pending;
        const int NotInitialized = (int)RRResult.NotInitialized;

        DlssSRHostBackend backend;
        DlssSRRuntimeService service;
        ulong generation;
        bool observationIssued, sessionOpened, quitRequested, quitDrained, finished, failed;
        string state = "Starting";
        string stopReason;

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
            backend?.MarkClosing();
        }

        void Update()
        {
            if (finished || stopReason != null || state != "Running") return;
            if (!Application.isPlaying) Stop("player stopped");
            else if (!DlssSRPlayerHost.ActivePipelineAllowsSR()) Stop("active HDRP pipeline asset disabled DLSS Super Resolution");
            else if (service == null || !ReferenceEquals(DlssSRServiceRegistry.Service, service)) Stop("SR runtime service changed");
            backend?.Pump();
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

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static void Issue(IntPtr function, int id, ulong data)
        {
            Require(function != IntPtr.Zero && id >= 0, "Invalid SR Player host render event.");
            using var commands = new CommandBuffer { name = "GLX Player SR host lifecycle" };
            commands.IssuePluginEventAndData(function, id, new IntPtr(checked((long)data)));
            Graphics.ExecuteCommandBuffer(commands);
        }

        static string LastNativeError()
        {
            IntPtr buffer = IntPtr.Zero;
            try
            {
                buffer = Marshal.AllocHGlobal(512);
                Marshal.Copy(new byte[512], 0, buffer, 512);
                NativeRR.glx_rr_get_last_error(buffer, 512);
                return Marshal.PtrToStringUTF8(buffer) ?? string.Empty;
            }
            catch (Exception error) { return error.Message; }
            finally { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); }
        }

        IEnumerator Start()
        {
            var work = Run();
            Exception failure = null;
            while (true)
            {
                bool moved;
                try { moved = work.MoveNext(); }
                catch (Exception error) { failure = error; break; }
                if (!moved) break;
                yield return work.Current;
            }
            if (failure != null)
            {
                failed = true;
                if (stopReason == null) stopReason = "failure";
                Debug.LogError("[Glx.DLSSRR] Player SR host failed: " + failure);
            }
            var cleanup = Cleanup();
            while (cleanup.MoveNext()) yield return cleanup.Current;
            if (!failed && stopReason == null)
                Debug.Log("[Glx.DLSSRR] Player SR host stopped.");
            else
                Debug.Log($"[Glx.DLSSRR] Player SR host stopped ({stopReason ?? "complete"}).");
            Complete();
        }

        IEnumerator Run()
        {
            string logDirectory = Path.Combine(Application.temporaryCachePath, "GlxDLSSRR",
                $"PlayerSRHost-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(logDirectory);
            Debug.Log($"[Glx.DLSSRR] Player SR host log directory: {logDirectory}");
            float deadline = Time.realtimeSinceStartup + StartupWaitSeconds;
            try
            {
                NativeRREditorHost.glx_rr_editor_host_present_stop();
                NativeRREditorHost.glx_rr_editor_host_reset();
            }
            catch (Exception reset)
            {
                throw new InvalidOperationException("Resetting stale native Player host state failed: " + reset.Message);
            }
            var staleReset = NativeSR.ForceReset();
            if (staleReset != SrApiResult.Ok)
                Debug.LogWarning($"[Glx.DLSSRR] Player SR stale session reset returned {staleReset}.");
            if (RrHostRetirementFence.State != SrTransitionState.Ready)
                throw new InvalidOperationException("Player SR host not started: the Streamline session is owned by another feature.");

            state = "ObservingDevice";
            var observation = NativeRREditorHost.glx_rr_editor_host_observation_event(out var observationId, out generation);
            Require(observation != IntPtr.Zero && generation != 0 && observationId >= 0,
                "Native Player device observation is unavailable.");
            observationIssued = true;
            Issue(observation, observationId, generation);
            RRResult status;
            ulong observed;
            while ((status = NativeRREditorHost.glx_rr_get_host_device_generation(out observed)) == RRResult.Pending ||
                   status == RRResult.NotInitialized)
            {
                if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Player device observation fence timed out.");
                yield return null;
            }
            Require(status == RRResult.Ok && observed == generation,
                $"Player device observation failed: {status} (observed={observed}, expected={generation})");

            state = "ArmingPresent";
            for (int attempt = 1; ; ++attempt)
            {
                var logName = attempt == 1 ? "Dxgi.csv" : $"Dxgi-{attempt}.csv";
                var armed = NativeRREditorHost.glx_rr_editor_host_present_observe(generation, IntPtr.Zero,
                    Path.Combine(logDirectory, logName));
                Require(armed == RRResult.Ok, $"arm Player Present observation: {armed} {LastNativeError()}");
                while ((status = NativeRREditorHost.glx_rr_editor_host_present_candidate(generation)) == RRResult.Pending)
                {
                    if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Player Present candidate timed out.");
                    if (stopReason != null) yield break;
                    yield return null;
                }
                if (status == RRResult.Unavailable && attempt < 3)
                {
                    yield return null;
                    continue;
                }
                Require(status == RRResult.Ok, $"Player Present candidate: {status} {LastNativeError()}");
                break;
            }

            state = "OpeningSession";
            SrApiResult opened;
            var stateResult = new SrSessionStateV1 { header = NativeSR.Header<SrSessionStateV1>() };
            IntPtr root = Marshal.StringToCoTaskMemUTF8(DlssSRPlayerHost.PluginDirectory);
            IntPtr engine = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
            try
            {
                var open = new SrSessionOpenV1
                {
                    header = NativeSR.Header<SrSessionOpenV1>(), profileMask = 1,
                    hostScope = (uint)SrHostScope.AdmittedPlayer, adapterLuid = 0, deviceGeneration = generation,
                    runtimeRoot = root, runtimeRootBytes = (uint)Encoding.UTF8.GetByteCount(DlssSRPlayerHost.PluginDirectory),
                    authorizationRefBytes = (uint)Encoding.UTF8.GetByteCount(Application.unityVersion),
                    authorizationRef = engine, appId = 0, reserved = 0
                };
                opened = NativeSR.glx_sr_session_open_v1(in open, ref stateResult);
            }
            finally
            {
                Marshal.FreeCoTaskMem(root);
                Marshal.FreeCoTaskMem(engine);
            }
            Require(opened == SrApiResult.Ok && stateResult.sessionGeneration != 0,
                $"SR session could not be opened: {opened}; falling back to Classic.");
            sessionOpened = true;
            var support = new SrSupportV1 { header = NativeSR.Header<SrSupportV1>(), featureKind = 1 };
            var queried = NativeSR.glx_sr_query_support_v1(stateResult.sessionGeneration, 1, ref support);
            var availability = queried == SrApiResult.Ok && support.featureKind == 1
                ? (SrAvailability)support.availability : SrAvailability.Unavailable;
            var reason = queried == SrApiResult.Ok ? (SrApiResult)support.reasonCode : queried;
            Debug.Log($"[Glx.DLSSRR] Player SR session opened: session={stateResult.sessionGeneration} device={stateResult.deviceGeneration} " +
                $"availability={availability} sdk={support.sdkMajor}.{support.sdkMinor}.{support.sdkPatch}");

            state = "Registering";
            backend = new DlssSRHostBackend(stateResult.sessionGeneration, stateResult.deviceGeneration,
                SrHostScope.AdmittedPlayer, availability, reason, support.sdkMajor, support.sdkMinor, support.sdkPatch,
                message => Debug.LogWarning("[Glx.DLSSRR] " + message));
            Require(DlssSRBackendRegistry.TryRegister(backend, out service),
                "Streamline SR runtime service is already registered.");
            DlssSRPlayerHost.SetActive(backend, service);
            state = "Running";
            Debug.Log("[Glx.DLSSRR] Player SR host registered; SR follows the active HDRP pipeline asset enableDLSS.");
            while (stopReason == null)
                yield return null;
        }

        IEnumerator Cleanup()
        {
            state = "Stopping";
            bool shutdownFailed = false;
            if (backend != null)
            {
                backend.MarkClosing();
                var shutdown = backend.Shutdown(ShutdownWaitSeconds);
                while (true)
                {
                    bool moved;
                    try { moved = shutdown.MoveNext(); }
                    catch (Exception error)
                    {
                        shutdownFailed = true;
                        Debug.LogError("[Glx.DLSSRR] Player SR host shutdown failed: " + error.Message);
                        break;
                    }
                    if (!moved) break;
                    yield return shutdown.Current;
                }
                shutdownFailed |= !backend.SessionClosed;
            }
            if (shutdownFailed || backend == null)
            {
                var forced = NativeSR.ForceReset();
                if (forced != SrApiResult.Ok)
                    Debug.LogWarning($"[Glx.DLSSRR] Player SR forced session reset returned {forced}.");
                else if (shutdownFailed)
                    Debug.LogWarning("[Glx.DLSSRR] Player SR session was force-reset after shutdown failure.");
            }
            if (backend != null)
            {
                try { backend.Dispose(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR] Player SR backend dispose: " + error.Message); }
            }
            if (service != null)
            {
                try { service.Dispose(); }
                catch (Exception error) { Debug.LogWarning("[Glx.DLSSRR] Player SR service dispose: " + error.Message); }
                service = null;
            }
            DlssSRPlayerHost.SetActive(null, null);
            backend = null;
            try
            {
                NativeRREditorHost.glx_rr_editor_host_present_stop();
                NativeRREditorHost.glx_rr_editor_host_reset();
            }
            catch (Exception error)
            {
                Debug.LogWarning("[Glx.DLSSRR] Player SR Present restore: " + error.Message);
            }
        }

        void OnDisable()
        {
            if (!finished && Application.isPlaying) Stop("host disabled");
        }

        void OnDestroy()
        {
            if (!finished) backend?.MarkClosing();
            Application.wantsToQuit -= OnWantsToQuit;
        }
    }
#endif
}
