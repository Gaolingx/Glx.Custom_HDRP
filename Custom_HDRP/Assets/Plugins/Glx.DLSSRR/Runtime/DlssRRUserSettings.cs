using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    // Explicit runtime opt-in shared by Editor and Player. Capability never turns this on.
    public static class DlssRRUserSettings
    {
        public const string RayReconstructionPreferenceKey = "Glx.DLSSRR.UserOption.RayReconstruction";

        public static bool HasSavedRayReconstructionChoice =>
            PlayerPrefs.HasKey(RayReconstructionPreferenceKey);

        public static bool RayReconstructionEnabled =>
            PlayerPrefs.GetInt(RayReconstructionPreferenceKey, 0) != 0;

        public static bool SetRayReconstructionEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(RayReconstructionPreferenceKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
            if (!(DlssRRServiceRegistry.Service is DLSSRRRuntimeService service))
                return true;
            if (service.TrySetUserMode(enabled ? DlssRRRequestedMode.RayReconstruction : DlssRRRequestedMode.Off, out var reason))
                return true;
            Debug.LogWarning($"[Glx.DLSSRR] User option saved, but runtime mode stayed unchanged: {reason}");
            return false;
        }

        public static void ClearSavedChoice()
        {
            PlayerPrefs.DeleteKey(RayReconstructionPreferenceKey);
            PlayerPrefs.Save();
        }

        internal static void ApplySavedChoice(DLSSRRRuntimeService service)
        {
            if (!HasSavedRayReconstructionChoice)
                return;
            var mode = RayReconstructionEnabled ? DlssRRRequestedMode.RayReconstruction : DlssRRRequestedMode.Off;
            service.TrySetUserMode(mode, out _);
        }
    }
}
