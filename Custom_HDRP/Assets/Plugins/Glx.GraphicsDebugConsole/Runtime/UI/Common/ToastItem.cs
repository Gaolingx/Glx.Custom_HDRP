using TMPro;
using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public sealed class ToastItem : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private TMP_Text messageText;
        private float _remaining;

        public bool IsVisible
        {
            get { return group != null && group.alpha > 0f; }
        }

        public float Remaining
        {
            get { return _remaining; }
            set { _remaining = value; }
        }

        public void Show(string message, float displayDuration)
        {
            if (messageText != null)
            {
                messageText.text = message;
            }
            _remaining = displayDuration;
            if (group != null)
            {
                group.alpha = 1f;
                group.interactable = false;
                group.blocksRaycasts = false;
            }
            gameObject.SetActive(true);
        }

        public void Hide()
        {
            _remaining = 0f;
            if (group != null)
            {
                group.alpha = 0f;
            }
            gameObject.SetActive(false);
        }
    }
}
