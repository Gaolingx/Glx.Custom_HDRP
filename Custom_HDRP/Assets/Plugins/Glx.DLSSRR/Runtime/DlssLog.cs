using System.Collections.Generic;
using UnityEngine;

namespace Glx.DLSSRR.Runtime
{
    public static class DlssLog
    {
        public static string Tag(bool sr) => sr ? "[Glx.DLSSRR][SR] " : "[Glx.DLSSRR][RR] ";
        public static string HostLabel(bool sr) => (Application.isEditor ? "Editor " : "Player ") + (sr ? "SR" : "RR");

        public static void Info(bool sr, string message) => Debug.Log(Tag(sr) + message);
        public static void Warn(bool sr, string message) => Debug.LogWarning(Tag(sr) + message);
        public static void Error(bool sr, string message) => Debug.LogError(Tag(sr) + message);

        const string HostDirectoryPrefsKey = "Glx.DLSSRR.LogHostDirectory";

        public static bool HostDirectoryLogging
        {
            get => PlayerPrefs.GetInt(HostDirectoryPrefsKey, 0) != 0;
            set
            {
                PlayerPrefs.SetInt(HostDirectoryPrefsKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }
    }

    public sealed class DlssLogGate
    {
        readonly Dictionary<string, string> m_Signatures = new Dictionary<string, string>();
        readonly object m_Sync = new object();

        public bool ShouldLog(string scope, string signature)
        {
            lock (m_Sync)
            {
                signature ??= string.Empty;
                if (m_Signatures.TryGetValue(scope, out var current) && current == signature)
                    return false;
                m_Signatures[scope] = signature;
                return true;
            }
        }

        public bool Clear(string scope)
        {
            lock (m_Sync) return m_Signatures.Remove(scope);
        }

        public void ClearAll()
        {
            lock (m_Sync) m_Signatures.Clear();
        }

        public bool WarnScoped(bool sr, string scope, string signature, string message)
        {
            if (!ShouldLog(scope, signature)) return false;
            DlssLog.Warn(sr, message);
            return true;
        }

        public bool InfoScoped(bool sr, string scope, string signature, string message)
        {
            if (!ShouldLog(scope, signature)) return false;
            DlssLog.Info(sr, message);
            return true;
        }
    }
}
