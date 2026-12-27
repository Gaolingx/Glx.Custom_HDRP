using Glx.DLSSRR.Contracts;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    public static class DlssSRUserSettings
    {
        public const string PreferenceKey = "Glx.DLSSSR.UserOption.SuperResolution";

        public static bool Requested => PlayerPrefs.GetInt(PreferenceKey, 0) == 1;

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
