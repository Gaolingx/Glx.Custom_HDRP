using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    public static class DlssSRUserSettings
    {
        public const string DiagnosticPresetKey = "Glx.DLSSSR.Diagnostic.Preset";

        public static SrPreset RequestedDiagnosticPreset
        {
            get
            {
                var preset = (SrPreset)PlayerPrefs.GetInt(DiagnosticPresetKey, 0);
                return IsDiagnosticPreset(preset) ? preset : SrPreset.Default;
            }
        }

        public static bool TrySetDiagnosticPreset(SrPreset preset)
        {
            if (!IsDiagnosticPreset(preset))
                return false;
            PlayerPrefs.SetInt(DiagnosticPresetKey, (int)preset);
            PlayerPrefs.Save();
            return true;
        }

        static bool IsDiagnosticPreset(SrPreset preset) =>
            preset == SrPreset.Default || (preset >= SrPreset.K && preset <= SrPreset.M);

        public static void LogStatus()
        {
            string provider = DlssSRServiceRegistry.Service == null ? "not registered" : "registered";
            Debug.Log($"[Glx.DLSSRR][SR] Streamline DLSS-SR follows the active HDRP pipeline asset enableDLSS; provider: {provider}.");
        }
    }
}
