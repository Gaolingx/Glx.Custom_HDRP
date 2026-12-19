using TMPro;
using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public sealed class TransitionOverlayView : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private TMP_Text reasonText;
        [SerializeField] private string defaultReason = "Applying pipeline…";
        private string _lastReason;

        public bool IsVisible
        {
            get { return group != null && group.blocksRaycasts; }
        }

        private void Awake()
        {
            if (group == null)
            {
                group = GetComponent<CanvasGroup>();
            }
            if (group != null && !group.blocksRaycasts)
                Hide();
        }

        private void OnEnable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            DebugLocalization.LanguageChanged += HandleLanguageChanged;
        }

        private void OnDisable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
        }

        private void HandleLanguageChanged()
        {
            if (reasonText != null && IsVisible)
                reasonText.text = StatusBarView.LocalizeReason(_lastReason, StatusBarView.LocalizeReason(defaultReason, defaultReason));
        }

        public void Show(string reason)
        {
            _lastReason = reason;
            string display = StatusBarView.LocalizeReason(reason, StatusBarView.LocalizeReason(defaultReason, defaultReason));
            if (reasonText != null)
            {
                reasonText.text = display;
            }
            SetVisible(true);
        }

        public void Hide()
        {
            SetVisible(false);
        }

        private void SetVisible(bool visible)
        {
            if (group == null)
            {
                return;
            }
            group.alpha = visible ? 1f : 0f;
            group.interactable = visible;
            group.blocksRaycasts = visible;
            gameObject.SetActive(visible);
        }
    }
}
