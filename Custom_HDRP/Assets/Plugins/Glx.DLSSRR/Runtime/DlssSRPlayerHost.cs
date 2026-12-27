using System;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.Rendering;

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

    internal static class DlssSRPlayerHost
    {
        internal static bool TryProvide(out ISrExecutionBackend backend, out DlssSRRuntimeService service, out string reason)
        {
            backend = null;
            service = null;
            reason = "No Streamline SR Player execution provider is installed (SR-HOST-P).";
            return false;
        }
    }
}
