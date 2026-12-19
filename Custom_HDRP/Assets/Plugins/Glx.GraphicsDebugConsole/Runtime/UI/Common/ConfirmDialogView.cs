using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    public sealed class ConfirmDialogView : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private RectTransform card;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text messageText;
        [SerializeField] private Button cancelButton;
        [SerializeField] private Button confirmButton;
        [SerializeField] private float maxWidthRatio = 0.92f;
        private Action _confirmAction;
        private bool _wired;

        public bool IsOpen
        {
            get { return group != null && group.blocksRaycasts; }
        }

        public RectTransform Card
        {
            get { return card; }
        }

        public void SetAvailableWidth(float availableWidth)
        {
            if (card == null || availableWidth <= 0f)
                return;
            float maxWidth = Mathf.Max(0f, availableWidth * maxWidthRatio);
            float width = Mathf.Min(UiConstants.DefaultConfirmWidth, maxWidth);
            Vector2 size = card.sizeDelta;
            if (!Mathf.Approximately(size.x, width))
            {
                size.x = width;
                card.sizeDelta = size;
            }
        }

        private void Awake()
        {
            if (group == null)
                group = GetComponent<CanvasGroup>();
            WireButtons();
            if (group != null && !group.blocksRaycasts)
                SetVisible(false);
        }

        public void Configure(CanvasGroup canvasGroup, TMP_Text title, TMP_Text message, Button cancel, Button confirm)
        {
            group = canvasGroup;
            titleText = title;
            messageText = message;
            cancelButton = cancel;
            confirmButton = confirm;
            WireButtons();
            Close();
        }

        public void Open(string title, string message, Action onConfirm)
        {
            if (titleText != null)
            {
                titleText.text = title;
            }
            if (messageText != null)
            {
                messageText.text = message;
            }
            _confirmAction = onConfirm;
            SetVisible(true);
        }

        public void Close()
        {
            _confirmAction = null;
            SetVisible(false);
        }

        public void Confirm()
        {
            Action action = _confirmAction;
            Close();
            action?.Invoke();
        }

        public void Cancel()
        {
            Close();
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

        private void WireButtons()
        {
            if (_wired)
            {
                return;
            }
            if (cancelButton != null)
            {
                cancelButton.onClick.AddListener(Cancel);
            }
            if (confirmButton != null)
            {
                confirmButton.onClick.AddListener(Confirm);
            }
            _wired = true;
        }
    }
}
