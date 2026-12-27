using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    public static class DlssSRUserSettings
    {
        public const string PreferenceKey = "Glx.DLSSSR.UserOption.SuperResolution";
        public const string DiagnosticPresetKey = "Glx.DLSSSR.Diagnostic.Preset";

        public static bool Requested => PlayerPrefs.GetInt(PreferenceKey, 0) == 1;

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

        public static void SetRequested(bool requested)
        {
            PlayerPrefs.SetInt(PreferenceKey, requested ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void LogRequestStatus()
        {
            string provider = DlssSRServiceRegistry.Service == null ? "not registered" : "registered (admission not implied)";
            Debug.Log($"Streamline DLSS-SR requested: {(Requested ? "on" : "off")}; provider: {provider}. This is not an active rendering status.");
        }
    }
}
