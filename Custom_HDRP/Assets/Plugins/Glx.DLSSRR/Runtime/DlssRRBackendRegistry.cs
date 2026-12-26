using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;

namespace Glx.DLSSRR.Runtime
{
    public delegate bool DlssRRBackendProvider(DlssRRConfiguration configuration, out IDlssRRBackend backend, out string reason);

    // Runtime hosts register a backend provider here before or after bootstrap. No provider means Classic fallback.
    public static class DlssRRBackendRegistry
    {
        static readonly List<DlssRRBackendProvider> s_Providers = new List<DlssRRBackendProvider>();

        public static void RegisterProvider(DlssRRBackendProvider provider)
        {
            if (provider != null && !s_Providers.Contains(provider))
                s_Providers.Add(provider);
        }

        public static void UnregisterProvider(DlssRRBackendProvider provider)
        {
            if (provider != null)
                s_Providers.Remove(provider);
        }

        internal static void ClearProviders() => s_Providers.Clear();

        internal static bool TryCreate(DlssRRConfiguration configuration, out IDlssRRBackend backend, out string reason)
        {
            backend = null;
            reason = "No RR runtime backend provider is registered.";
            var providers = s_Providers.ToArray();
            for (int i = 0; i < providers.Length; ++i)
            {
                try
                {
                    if (providers[i](configuration, out var candidate, out var detail) && candidate != null)
                    {
                        backend = candidate;
                        reason = string.Empty;
                        return true;
                    }
                    if (!string.IsNullOrWhiteSpace(detail))
                        reason = detail;
                }
                catch (Exception ex)
                {
                    reason = ex.GetType().Name + ": " + ex.Message;
                }
            }
            return false;
        }
    }
}
