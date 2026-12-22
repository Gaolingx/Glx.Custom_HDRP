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

    // Main thread, one persistent set per view/in-flight slot. A busy set cannot be reused,
    // even at unchanged dimensions. The owner must retire it after GPU completion AND present.
    internal sealed class RRGuideResources : IDisposable
    {
        const int Count = (int)Slot.FallbackColor + 1;
        readonly RTHandle[] m_Textures = new RTHandle[Count];
        readonly IntPtr[] m_Pointers = new IntPtr[Count];
        RRInputCapture m_Layout;
        static ulong s_Generation;
        ulong m_Generation, m_Serial, m_Lease;
        bool m_Disposed, m_PendingRelease;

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
            var rt = new RenderTexture(desc) { name = "RR " + slot, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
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

        internal void Retire(ulong lease)
        {
            if (lease == 0 || lease != m_Lease)
                throw new InvalidOperationException("Stale RR retirement");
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
