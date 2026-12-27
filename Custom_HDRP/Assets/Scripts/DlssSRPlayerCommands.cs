using Glx.DLSSRR.Runtime;
using IngameDebugConsole;
using UnityEngine;

static class DlssSRPlayerCommands
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register()
    {
        DebugLogConsole.AddCommand("dlss-sr-request", "Show saved Streamline DLSS-SR request and provider registration", DlssSRUserSettings.LogRequestStatus);
        DebugLogConsole.AddCommand<bool>("dlss-sr-request", "Save the Streamline DLSS-SR request (true or false)", SetRequest);
    }

    static void SetRequest(bool requested)
    {
        DlssSRUserSettings.SetRequested(requested);
        DlssSRUserSettings.LogRequestStatus();
    }
}
