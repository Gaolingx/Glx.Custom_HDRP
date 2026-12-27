using Glx.DLSSRR.Contracts;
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
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        DebugLogConsole.AddCommand("dlss-sr-preset", "Show the requested diagnostic SR preset", LogPreset);
        DebugLogConsole.AddCommand<string>("dlss-sr-preset", "Request a diagnostic SR preset (Default, K, L, M)", SetPreset);
#endif
    }

#if DEVELOPMENT_BUILD || UNITY_EDITOR
    static void LogPreset() => Debug.Log($"DLSS-SR diagnostic preset requested: {DlssSRUserSettings.RequestedDiagnosticPreset}. This is not the applied preset.");

    static void SetPreset(string value)
    {
        var preset = value.ToUpperInvariant() switch
        {
            "DEFAULT" => SrPreset.Default,
            "K" => SrPreset.K,
            "L" => SrPreset.L,
            "M" => SrPreset.M,
            _ => (SrPreset)uint.MaxValue
        };
        if (DlssSRUserSettings.TrySetDiagnosticPreset(preset))
            LogPreset();
        else
            Debug.LogWarning("DLSS-SR diagnostic preset must be Default, K, L or M.");
    }
#endif

    static void SetRequest(bool requested)
    {
        DlssSRUserSettings.SetRequested(requested);
        DlssSRUserSettings.LogRequestStatus();
    }
}
