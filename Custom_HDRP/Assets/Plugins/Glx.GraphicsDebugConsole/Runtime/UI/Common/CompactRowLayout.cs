using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    public sealed class CompactRowLayout : MonoBehaviour, ILayoutGroup
    {
        [SerializeField] private LayoutElement labelElement;
        [SerializeField] private RectTransform labelRect;
        [SerializeField] private RectTransform controlsRect;
        [SerializeField] private float labelCompactHeight = 24f;
        [SerializeField] private float rowSpacing = 4f;
        private bool _configured;
        private bool _compact;
        private float _minTouch = UiConstants.DefaultFieldHeight;
        private float _labelFixedWidth;
        private float _labelFlexibleWidth;
        private LayoutElement _rowElement;

        public bool IsCompact
        {
            get { return _compact; }
        }

        public float CurrentHeight
        {
            get { return _compact ? _minTouch + labelCompactHeight + rowSpacing : _minTouch; }
        }

        public void SetLayout(bool compact, float minTouch)
        {
            EnsureConfigured();
            _compact = compact;
            _minTouch = Mathf.Max(UiConstants.DefaultFieldHeight, minTouch);
            if (_rowElement != null)
            {
                float height = CurrentHeight;
                _rowElement.minHeight = height;
                _rowElement.preferredHeight = height;
            }
            if (isActiveAndEnabled)
                LayoutRebuilder.MarkLayoutForRebuild((RectTransform)transform);
        }

        public void CalculateLayoutInputHorizontal()
        {
        }

        public void CalculateLayoutInputVertical()
        {
        }

        public void SetLayoutHorizontal()
        {
            EnsureConfigured();
            RectTransform rect = (RectTransform)transform;
            float width = rect.rect.width;
            if (width <= 0f)
                return;
            if (_compact)
            {
                SetWidth(labelRect, width, 0f);
                SetWidth(controlsRect, width, 0f);
                return;
            }
            float usable = Mathf.Max(0f, width - rowSpacing);
            float labelWidth;
            if (_labelFixedWidth > 0f)
            {
                labelWidth = Mathf.Min(_labelFixedWidth, usable);
            }
            else
            {
                float flexible = _labelFlexibleWidth > 0f ? _labelFlexibleWidth : 1f;
                labelWidth = usable * (flexible / (flexible + 1f));
            }
            float controlsWidth = Mathf.Max(0f, usable - labelWidth);
            SetWidth(labelRect, labelWidth, 0f);
            SetWidth(controlsRect, controlsWidth, labelWidth + rowSpacing);
        }

        public void SetLayoutVertical()
        {
            EnsureConfigured();
            RectTransform rect = (RectTransform)transform;
            float width = rect.rect.width;
            float height = rect.rect.height;
            if (height <= 0f)
                return;
            if (_compact)
            {
                float labelHeight = Mathf.Min(labelCompactHeight, height);
                float controlsHeight = Mathf.Max(0f, height - labelHeight - rowSpacing);
                SetRect(labelRect, width, labelHeight, 0f, 0f);
                SetRect(controlsRect, width, controlsHeight, 0f, -(labelHeight + rowSpacing));
            }
            else
            {
                float usable = Mathf.Max(0f, width - rowSpacing);
                float labelWidth;
                if (_labelFixedWidth > 0f)
                {
                    labelWidth = Mathf.Min(_labelFixedWidth, usable);
                }
                else
                {
                    float flexible = _labelFlexibleWidth > 0f ? _labelFlexibleWidth : 1f;
                    labelWidth = usable * (flexible / (flexible + 1f));
                }
                float controlsWidth = Mathf.Max(0f, usable - labelWidth);
                SetRect(labelRect, labelWidth, height, 0f, 0f);
                SetRect(controlsRect, controlsWidth, height, labelWidth + rowSpacing, 0f);
            }
        }

        private static void SetWidth(RectTransform rect, float width, float x)
        {
            if (rect == null)
                return;
            Vector2 size = rect.sizeDelta;
            size.x = width;
            rect.sizeDelta = size;
            Vector2 position = rect.anchoredPosition;
            position.x = x;
            rect.anchoredPosition = position;
        }

        private static void SetRect(RectTransform rect, float width, float height, float x, float y)
        {
            if (rect == null)
                return;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
        }

        private void EnsureConfigured()
        {
            if (_configured)
                return;
            _configured = true;
            _rowElement = GetComponent<LayoutElement>();
            if (labelRect == null && transform.childCount > 0)
                labelRect = transform.GetChild(0) as RectTransform;
            if (controlsRect == null && transform.childCount > 1)
                controlsRect = transform.GetChild(1) as RectTransform;
            if (labelElement != null)
            {
                _labelFixedWidth = labelElement.preferredWidth > 0f
                    ? labelElement.preferredWidth
                    : labelElement.minWidth;
                _labelFlexibleWidth = labelElement.flexibleWidth;
            }
            if (labelRect != null)
            {
                labelRect.anchorMin = new Vector2(0f, 1f);
                labelRect.anchorMax = new Vector2(0f, 1f);
                labelRect.pivot = new Vector2(0f, 1f);
            }
            if (controlsRect != null)
            {
                controlsRect.anchorMin = new Vector2(0f, 1f);
                controlsRect.anchorMax = new Vector2(0f, 1f);
                controlsRect.pivot = new Vector2(0f, 1f);
            }
        }
    }
}
