using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    // Machine-local RR gate. Checked (default) follows the active HDRP pipeline asset;
    // unchecked disables RR globally without touching Volume overrides.
    public static class DlssRRUserSettings
    {
        public const string FollowPipelineAssetPreferenceKey = "Glx.DLSSRR.FollowPipelineAsset";

        public static bool FollowPipelineAsset =>
            PlayerPrefs.GetInt(FollowPipelineAssetPreferenceKey, 1) != 0;

        public static bool ResolveRayReconstructionRequested(bool pipelineAllowsRayReconstruction) =>
            FollowPipelineAsset && pipelineAllowsRayReconstruction;

        public static bool SetFollowPipelineAsset(bool follow)
        {
            PlayerPrefs.SetInt(FollowPipelineAssetPreferenceKey, follow ? 1 : 0);
            PlayerPrefs.Save();
            if (!(DlssRRServiceRegistry.Service is DLSSRRRuntimeService service))
                return true;
            if (follow)
            {
                if (service.TryClearUserOverride(out var reason))
                    return true;
                Debug.LogWarning($"[Glx.DLSSRR][RR] Follow Pipeline Asset saved, but runtime mode stayed unchanged: {reason}");
                return false;
            }
            if (service.TrySetUserMode(DlssRRRequestedMode.Off, out var offReason))
                return true;
            Debug.LogWarning($"[Glx.DLSSRR][RR] Global RR disable saved, but runtime mode stayed unchanged: {offReason}");
            return false;
        }

        public static void ResetToDefault()
        {
            PlayerPrefs.DeleteKey(FollowPipelineAssetPreferenceKey);
            PlayerPrefs.Save();
        }

        internal static void ApplySavedChoice(DLSSRRRuntimeService service)
        {
            if (FollowPipelineAsset)
                return;
            service.TrySetUserMode(DlssRRRequestedMode.Off, out _);
        }
    }
}
