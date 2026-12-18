using UnityEngine;
using TMPro;

namespace Glx.GraphicsDebug.UI
{
    public sealed class ToastView : MonoBehaviour
    {
        [SerializeField] private ToastItem[] items = new ToastItem[2];
        [SerializeField] private float duration = UiConstants.DefaultToastDuration;
        private readonly string[] _pending = new string[8];
        private int _pendingHead;
        private int _pendingCount;

        private void Awake()
        {
            if (items == null || items.Length == 0)
            {
                items = GetComponentsInChildren<ToastItem>(true);
            }
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] != null)
                {
                    items[i].Hide();
                }
            }
        }

        private void Update()
        {
            if (items == null)
            {
                return;
            }
            for (int i = 0; i < items.Length; i++)
            {
                ToastItem item = items[i];
                if (item == null || !item.IsVisible)
                {
                    continue;
                }
                item.Remaining -= Time.unscaledDeltaTime;
                if (item.Remaining <= 0f)
                {
                    item.Hide();
                    if (TryDequeue(out string message))
                    {
                        item.Show(message, duration);
                    }
                }
            }
        }

        public void Show(string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }
            if (items != null)
            {
                for (int i = 0; i < items.Length; i++)
                {
                    if (items[i] != null && !items[i].IsVisible)
                    {
                        items[i].Show(message, duration);
                        return;
                    }
                }
            }
            if (_pendingCount < _pending.Length)
            {
                _pending[(_pendingHead + _pendingCount) % _pending.Length] = message;
                _pendingCount++;
            }
        }

        private bool TryDequeue(out string message)
        {
            if (_pendingCount == 0)
            {
                message = null;
                return false;
            }
            message = _pending[_pendingHead];
            _pending[_pendingHead] = null;
            _pendingHead = (_pendingHead + 1) % _pending.Length;
            _pendingCount--;
            return true;
        }
    }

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
