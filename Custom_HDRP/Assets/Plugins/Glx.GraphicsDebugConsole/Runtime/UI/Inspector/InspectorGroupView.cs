using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    public sealed class InspectorGroupView : MonoBehaviour
    {
        [SerializeField] private Button headerButton;
        [SerializeField] private TMP_Text arrowText;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text countText;
        [SerializeField] private TMP_Text dirtyDot;
        private Action _clicked;
        private bool _wired;

        private void Awake()
        {
            Wire();
        }

        private void OnEnable()
        {
            Wire();
        }

        public void Render(string title, int count, bool anyDirty, bool expanded, Action onClicked)
        {
            Wire();
            _clicked = onClicked;
            if (arrowText != null)
                arrowText.text = expanded ? "▼" : "▶";
            if (titleText != null)
                titleText.text = title;
            if (countText != null)
                countText.text = "(" + count + ")";
            if (dirtyDot != null)
            {
                dirtyDot.text = "●";
                dirtyDot.gameObject.SetActive(anyDirty);
            }
        }

        public void SetExpanded(bool expanded)
        {
            if (arrowText != null)
                arrowText.text = expanded ? "▼" : "▶";
        }

        public float MeasureTitleWidth(string title)
        {
            if (titleText == null || string.IsNullOrEmpty(title))
                return 0f;
            return titleText.GetPreferredValues(title).x;
        }

        public void SetTitleColumnWidth(float width)
        {
            GroupHeaderLayout layout = GetComponent<GroupHeaderLayout>();
            if (layout != null)
                layout.SetTitleColumnWidth(width);
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (headerButton == null)
                headerButton = GetComponent<Button>();
            if (headerButton != null)
                headerButton.onClick.AddListener(HandleClick);
            _wired = true;
        }

        private void HandleClick()
        {
            Action callback = _clicked;
            callback?.Invoke();
        }
    }
}
