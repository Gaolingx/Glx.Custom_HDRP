using System;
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
            if (m_Texture == null)
                throw new ArgumentException("An owned RenderTexture is required.", nameof(handle));
        }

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

    // Player-side Streamline SR host provider glue. Registration stays closed until both the
    // Player host admission record (SR-HOST-P) and the B2 evaluate/SR App ID gates are signed.
    internal static class DlssSRPlayerHost
    {
        internal const string AdmissionRecord = "SR-HOST-P";
        internal const bool HostAdmissionSigned = false;
        internal const string PendingReason =
            "Streamline SR Player host admission (SR-HOST-P) is not signed; no provider is registered.";

        internal static bool TryProvide(out ISrExecutionBackend backend, out DlssSRRuntimeService service, out string reason)
        {
            backend = null;
            service = null;
            if (!HostAdmissionSigned)
            {
                reason = PendingReason;
                return false;
            }
            reason = "Streamline SR Player host provider is not available in this build.";
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Initialize()
        {
            // Never registers a provider while HostAdmissionSigned is false.
            TryProvide(out _, out _, out _);
        }
    }
}
