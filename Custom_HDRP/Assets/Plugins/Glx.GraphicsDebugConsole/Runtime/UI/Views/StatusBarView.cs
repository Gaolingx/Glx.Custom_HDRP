using TMPro;
using UnityEngine;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class StatusBarView : MonoBehaviour
    {
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private TMP_Text busyIndicatorText;
        private DebugStateSnapshot _lastState;

        private void OnEnable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            DebugLocalization.LanguageChanged += HandleLanguageChanged;
            if (_lastState != null)
                Render(_lastState);
        }

        private void OnDisable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged()
        {
            if (_lastState != null)
                Render(_lastState);
        }

        public void Render(DebugStateSnapshot state)
        {
            _lastState = state;
            if (statusText != null)
            {
                if (state == null)
                    statusText.text = DebugLocalization.T("Idle · 就绪", "Idle · Ready");
                else if (state.Busy)
                    statusText.text = DebugLocalization.T("Busy · ", "Busy · ") + LocalizeReason(state.BusyReason, state.State.ToString());
                else
                    statusText.text = DebugLocalization.T("Idle · 就绪", "Idle · Ready");
            }
            if (busyIndicatorText != null)
                busyIndicatorText.text = state == null ? string.Empty : state.State.ToString();
        }

        public static string LocalizeReason(string reason, string fallback)
        {
            if (string.IsNullOrEmpty(reason))
                return fallback;
            if (reason == "Applying pipeline..." || reason == "Applying pipeline…")
                return DebugLocalization.T("正在应用管线…", "Applying pipeline…");
            if (reason == "Applying display...")
                return DebugLocalization.T("正在应用显示…", "Applying display…");
            return reason;
        }
    }
}
