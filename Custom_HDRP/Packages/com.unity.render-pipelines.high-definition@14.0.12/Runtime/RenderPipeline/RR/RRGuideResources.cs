using System;
using Glx.DLSSRR.Contracts;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Experimental.Rendering.RenderGraphModule;
using Slot = Glx.DLSSRR.Contracts.DlssRRResourceSemantic;

namespace UnityEngine.Rendering.HighDefinition
{
    // Frame-local imports, never cached across RenderGraph executions. Fallback is not an SL tag.
    internal readonly struct RRGuideResourceHandles
    {
        internal readonly TextureHandle input, output, depth, motion, albedo, specular, normalRoughness,
            hitDistance, beforeTransparency, sss, fallback;

        internal RRGuideResourceHandles(RenderGraph graph, RTHandle[] textures)
        {
            TextureHandle Import(Slot slot) => textures[(int)slot] == null ? default : graph.ImportTexture(textures[(int)slot]);
            input = Import(Slot.InputColor);
            output = Import(Slot.OutputColor);
            depth = Import(Slot.Depth);
            motion = Import(Slot.MotionVectors);
            albedo = Import(Slot.Albedo);
            specular = Import(Slot.SpecularAlbedo);
            normalRoughness = Import(Slot.NormalRoughness);
            hitDistance = Import(Slot.SpecularHitDistance);
            beforeTransparency = Import(Slot.ColorBeforeTransparency);
            sss = Import(Slot.SubsurfaceScattering);
            fallback = Import(Slot.FallbackColor);
        }
    }

    internal enum RRHandoffState { Prepared, NeverHanded, Accepted, Unknown }

    internal sealed class RRCommandBufferHandoff : IDisposable
    {
        CommandBuffer m_Buffer;
        internal RRHandoffState State { get; private set; }
        internal bool EnteredUnity => State == RRHandoffState.Accepted || State == RRHandoffState.Unknown;

        internal RRCommandBufferHandoff(string name) => m_Buffer = new CommandBuffer { name = name };

        internal void Record(in DlssRRRenderEventTicket ticket)
        {
            if (m_Buffer == null || State != RRHandoffState.Prepared)
                throw new InvalidOperationException("RR command buffer no longer records");
            if (ticket.Callback == IntPtr.Zero || ticket.EventId <= 0 || ticket.SubmissionId <= 0)
                throw new ArgumentException("Invalid RR event ticket", nameof(ticket));
            m_Buffer.IssuePluginEventAndData(ticket.Callback, ticket.EventId, new IntPtr(ticket.SubmissionId));
        }

        internal bool TryCancelNeverHanded(Func<bool> cancelCommittedBatch)
        {
            if (State != RRHandoffState.Prepared) return false;
            State = RRHandoffState.NeverHanded;
            Dispose();
            return cancelCommittedBatch();
        }

        internal bool TryExecute(ScriptableRenderContext context, Action stopIntake) => TryExecute(context, stopIntake, null);

#if GLX_RR_ISOLATED_GUIDE
        internal bool TryExecuteWithAcknowledgment(ScriptableRenderContext context, Action stopIntake, Action acknowledgment) =>
            TryExecute(context, stopIntake, acknowledgment);
#endif

        bool TryExecute(ScriptableRenderContext context, Action stopIntake, Action acknowledgment)
        {
            if (m_Buffer == null || State != RRHandoffState.Prepared) return false;
            State = RRHandoffState.Unknown;
            try
            {
                context.ExecuteCommandBuffer(m_Buffer);
                acknowledgment?.Invoke();
                State = RRHandoffState.Accepted;
                return true;
            }
            catch
            {
                stopIntake();
                throw;
            }
            finally { Dispose(); }
        }

        public void Dispose()
        {
            m_Buffer?.Release();
            m_Buffer = null;
        }
    }

    // Main thread, one persistent set per view/in-flight slot. A busy set cannot be reused,
    // even at unchanged dimensions. The owner must retire it after GPU completion AND present.
    internal sealed class RRGuideResources : IDisposable
    {
        const int Count = (int)Slot.FallbackColor + 1;
        readonly RTHandle[] m_Textures = new RTHandle[Count];
        readonly IntPtr[] m_Pointers = new IntPtr[Count];
        RRInputCapture m_Layout;
#if UNITY_EDITOR_WIN
        const string GenerationKey = "Glx.DLSSRR.ResourceGeneration";
        const string NativeLeaseTexturesKey = "Glx.DLSSRR.NativeLeaseRenderTextures";
        static ulong s_Generation = ulong.Parse(UnityEditor.SessionState.GetString(GenerationKey, "0"));
#else
        static ulong s_Generation;
#endif
        ulong m_Generation, m_Serial, m_Lease, m_NativeGeneration;
        int m_ReleaseTicket;
        RenderTexture[] m_RetiringTextures;
        bool m_Disposed, m_PendingRelease, m_AckAttempted;

        internal bool TryAcquire(in RRInputCapture layout, out ulong lease)
        {
            lease = 0;
            if (m_Disposed || m_Lease != 0 || !layout.valid)
                return false;
            if (!m_Layout.Matches(layout) || !Created())
            {
                Release();
                try
                {
                    for (int i = 1; i < Count; ++i)
                    {
                        var slot = (Slot)i;
                        if (layout.Includes(slot) && !Allocate(layout, slot))
                            return false;
                    }
                    m_Layout = layout;
                    m_Generation = ++s_Generation;
#if UNITY_EDITOR_WIN
                    UnityEditor.SessionState.SetString(GenerationKey, m_Generation.ToString());
#endif
                }
                finally
                {
                    if (m_Generation == 0)
                        Release();
                }
            }
            lease = m_Lease = ++m_Serial;
            return true;
        }

        bool Created()
        {
            for (int i = 1; i < Count; ++i)
                if (m_Layout.Includes((Slot)i) && (m_Textures[i]?.rt == null || !m_Textures[i].rt.IsCreated()))
                    return false;
            return true;
        }

        bool Allocate(in RRInputCapture layout, Slot slot)
        {
            var size = layout.Size(slot);
            var format = layout.Format(slot);
            bool depth = slot == Slot.Depth;
            if (!SystemInfo.IsFormatSupported(format, FormatUsage.Render) ||
                (!depth && !SystemInfo.IsFormatSupported(format, FormatUsage.LoadStore)))
                return false;
            // DepthBits.Depth32 may add stencil; request a depth-only D32 resource explicitly.
            var desc = new RenderTextureDescriptor(size.x, size.y, depth ? GraphicsFormat.None : format, 0)
            {
                depthStencilFormat = depth ? format : GraphicsFormat.None,
                enableRandomWrite = !depth,
                msaaSamples = 1,
                useMipMap = false,
                useDynamicScale = false
            };
            var rt = new RenderTexture(desc)
            {
                name = "RR " + slot, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            int index = (int)slot;
            m_Textures[index] = RTHandles.Alloc(rt);
            if (!rt.Create() || rt.width != size.x || rt.height != size.y ||
                (depth ? rt.depthStencilFormat : rt.graphicsFormat) != format)
                return false;
            m_Pointers[index] = rt.GetNativeTexturePtr();
            return m_Pointers[index] != IntPtr.Zero;
        }

        void Check(ulong lease)
        {
            if (lease == 0 || lease != m_Lease || m_PendingRelease || !Created())
                throw new InvalidOperationException("RR resources unavailable or stale");
        }

        internal RRInputCapture Layout(ulong lease)
        {
            Check(lease);
            return m_Layout;
        }

        internal RTHandle Get(ulong lease, Slot slot)
        {
            Check(lease);
            if (!m_Layout.Includes(slot))
                throw new ArgumentOutOfRangeException(nameof(slot));
            return m_Textures[(int)slot];
        }

        internal RRGuideResourceHandles Import(RenderGraph graph, ulong lease)
        {
            Check(lease);
            return new RRGuideResourceHandles(graph, m_Textures);
        }

        // State is supplied by the producer at the handoff, not inferred from allocation flags.
        internal DlssRRResourceDesc Describe(ulong lease, Slot slot, int state)
        {
            Check(lease);
            if (!m_Layout.Includes(slot))
                throw new ArgumentOutOfRangeException(nameof(slot));
            return m_Layout.Describe(slot, m_Pointers[(int)slot], m_Generation, state);
        }

        internal ulong HoldNativeLease(ulong lease)
        {
            Check(lease);
            if (m_NativeGeneration != 0) throw new InvalidOperationException("RR Native lease already held");
            m_NativeGeneration = m_Generation;
#if UNITY_EDITOR_WIN
            var ids = new string[Count];
            for (int i = 0; i < Count; ++i) ids[i] = (m_Textures[i]?.rt != null ? m_Textures[i].rt.GetInstanceID() : 0).ToString();
            UnityEditor.SessionState.SetString(NativeLeaseTexturesKey, string.Join(",", ids));
#endif
            return m_NativeGeneration;
        }

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        internal void ReturnUnpublishedNativeLease(ulong lease, ulong generation)
        {
            if (!MatchesNativeLease(lease, generation) || m_ReleaseTicket != 0)
                throw new InvalidOperationException("Stale or published RR lease");
            m_NativeGeneration = 0;
#if UNITY_EDITOR_WIN
            UnityEditor.SessionState.EraseString(NativeLeaseTexturesKey);
#endif
            Retire(lease);
        }
#endif

#if UNITY_EDITOR || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        internal bool TrySnapshotUnityRenderBuffers(ulong lease, ulong generation, Func<Slot, int> state,
            out DlssRRResourceDesc[] descriptors, out IntPtr[] buffers)
        {
            descriptors = null;
            buffers = null;
            if (!MatchesNativeLease(lease, generation) || m_Generation != generation || m_PendingRelease || !Created())
                return false;

            int count = Count - (m_Layout.sss ? 1 : 2);
            var snapshot = new DlssRRResourceDesc[count];
            var renderBuffers = new IntPtr[count];
            int index = 0;
            for (int i = 1; i < Count; ++i)
            {
                var slot = (Slot)i;
                if (!m_Layout.Includes(slot)) continue;
                var texture = m_Textures[i].rt;
                var buffer = slot == Slot.Depth ? texture.depthBuffer : texture.colorBuffer;
                var nativeBuffer = buffer.GetNativeRenderBufferPtr();
                if (nativeBuffer == IntPtr.Zero) return false;
                snapshot[index] = m_Layout.Describe(slot, m_Pointers[i], generation, state(slot));
                renderBuffers[index++] = nativeBuffer;
            }
            descriptors = snapshot;
            buffers = renderBuffers;
            return true;
        }
#endif

        internal bool RecordNativeRelease(ulong lease, ulong generation, int ticket)
        {
            if (!MatchesNativeLease(lease, generation) || !m_PendingRelease || m_ReleaseTicket != 0 || ticket <= 0)
                return false;
            m_ReleaseTicket = ticket;
            return true;
        }

        internal bool TryReleaseNativeLease(ulong lease, ulong generation, int ticket, Func<ulong, int, bool> receipt)
        {
            if (!MatchesNativeRelease(lease, generation, ticket) || m_RetiringTextures != null || !receipt(generation, ticket))
                return false;
            m_RetiringTextures = new RenderTexture[Count];
            for (int i = 1; i < Count; ++i) m_RetiringTextures[i] = m_Textures[i]?.rt;
            Release();
#if UNITY_EDITOR_WIN
            UnityEditor.SessionState.EraseString(NativeLeaseTexturesKey);
#endif
            return true;
        }

        internal bool TryAcknowledgeNativeLease(ulong lease, ulong generation, int ticket, Func<ulong, int, bool> acknowledge)
        {
            if (!MatchesNativeRelease(lease, generation, ticket) || m_RetiringTextures == null || m_AckAttempted)
                return false;
            foreach (var texture in m_RetiringTextures)
                if (texture != null) return false;
            m_AckAttempted = true;
            if (!acknowledge(generation, ticket)) return false;
#if UNITY_EDITOR_WIN
            UnityEditor.SessionState.EraseString(NativeLeaseTexturesKey);
#endif
            m_NativeGeneration = m_Lease = 0;
            m_ReleaseTicket = 0;
            m_RetiringTextures = null;
            m_AckAttempted = m_PendingRelease = false;
            return true;
        }

        bool MatchesNativeLease(ulong lease, ulong generation) => lease != 0 && lease == m_Lease &&
            generation != 0 && generation == m_NativeGeneration;

        bool MatchesNativeRelease(ulong lease, ulong generation, int ticket) => MatchesNativeLease(lease, generation) &&
            ticket > 0 && ticket == m_ReleaseTicket;

        internal void Retire(ulong lease)
        {
            if (lease == 0 || lease != m_Lease || m_NativeGeneration != 0)
                throw new InvalidOperationException("Stale or Native-owned RR retirement");
            m_Lease = 0;
            if (m_PendingRelease)
                Release();
        }

        // Mode change/device reset: invalidate immediately, defer destruction if still in use.
        internal void Invalidate()
        {
            if (m_Lease != 0)
                m_PendingRelease = true;
            else
                Release();
        }

        void Release()
        {
            for (int i = 1; i < Count; ++i)
            {
                m_Textures[i]?.Release();
                m_Textures[i] = null;
                m_Pointers[i] = IntPtr.Zero;
            }
            m_Layout = default;
            m_Generation = 0;
            m_PendingRelease = false;
        }

        public void Dispose()
        {
            m_Disposed = true;
            Invalidate();
        }
    }
}
