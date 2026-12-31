using Glx.DLSSRR.Runtime;
using UnityEditor;
using UnityEngine;

namespace Glx.DLSSRR.Editor
{
    internal static class DlssLogMenu
    {
        const string LogHostDirectoryPath = "Tools/DLSS-RR/Log Host Directory";

        [MenuItem(LogHostDirectoryPath, true)]
        static bool ValidateLogHostDirectory()
        {
            Menu.SetChecked(LogHostDirectoryPath, DlssLog.HostDirectoryLogging);
            return true;
        }

        [MenuItem(LogHostDirectoryPath)]
        static void ToggleLogHostDirectory()
        {
            DlssLog.HostDirectoryLogging = !DlssLog.HostDirectoryLogging;
            Debug.Log("[Glx.DLSSRR][Joint] Host log directory output " +
                (DlssLog.HostDirectoryLogging ? "enabled." : "disabled."));
        }
    }
}
