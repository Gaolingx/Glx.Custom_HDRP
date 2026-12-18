using TMPro;
using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public sealed class TransitionOverlayView : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private TMP_Text reasonText;
        [SerializeField] private string defaultReason = "Applying pipeline…";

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

        public void Show(string reason)
        {
            if (reasonText != null)
            {
                reasonText.text = string.IsNullOrEmpty(reason) ? defaultReason : reason;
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
