using Glx.DLSSRR.Runtime;
using UnityEditor;

namespace Glx.DLSSRR.Editor
{
    static class DlssSRUserSettingsMenu
    {
        const string RequestMenu = "Tools/DLSS-SR/Request Streamline Super Resolution";

        [MenuItem(RequestMenu)]
        static void ToggleRequest()
        {
            DlssSRUserSettings.SetRequested(!DlssSRUserSettings.Requested);
            DlssSRUserSettings.LogRequestStatus();
        }

        [MenuItem(RequestMenu, true)]
        static bool ValidateRequest()
        {
            Menu.SetChecked(RequestMenu, DlssSRUserSettings.Requested);
            return true;
        }
    }
}
