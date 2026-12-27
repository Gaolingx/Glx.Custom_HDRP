using Glx.DLSSRR.Runtime;

namespace Glx.DLSSRR.Editor
{
    internal static class DlssSREditorHost
    {
        internal static bool TryProvide(out ISrExecutionBackend backend, out DlssSRRuntimeService service, out string reason)
        {
            backend = null;
            service = null;
            reason = "No Streamline SR Editor execution provider is installed (SR-HOST-E).";
            return false;
        }
    }
}
