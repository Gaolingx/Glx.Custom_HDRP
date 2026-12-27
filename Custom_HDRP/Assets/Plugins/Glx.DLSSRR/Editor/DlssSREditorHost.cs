using Glx.DLSSRR.Runtime;
using UnityEditor;

namespace Glx.DLSSRR.Editor
{
    // Editor-side Streamline SR host provider glue. Registration stays closed until both the
    // Editor host admission record (SR-HOST-E) and the B2 evaluate/SR App ID gates are signed.
    internal static class DlssSREditorHost
    {
        internal const string AdmissionRecord = "SR-HOST-E";
        internal const bool HostAdmissionSigned = false;
        internal const string PendingReason =
            "Streamline SR Editor host admission (SR-HOST-E) is not signed; no provider is registered.";

        internal static bool TryProvide(out ISrExecutionBackend backend, out DlssSRRuntimeService service, out string reason)
        {
            backend = null;
            service = null;
            if (!HostAdmissionSigned)
            {
                reason = PendingReason;
                return false;
            }
            reason = "Streamline SR Editor host provider is not available in this build.";
            return false;
        }

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            // Never registers a provider while HostAdmissionSigned is false.
            TryProvide(out _, out _, out _);
        }
    }
}
