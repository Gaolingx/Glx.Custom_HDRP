using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    public sealed class GroupHeaderLayout : MonoBehaviour, ILayoutGroup
    {
        [SerializeField] private RectTransform arrowRect;
        [SerializeField] private RectTransform titleRect;
        [SerializeField] private RectTransform countRect;
        [SerializeField] private RectTransform dirtyRect;
        [SerializeField] private float paddingHorizontal = 8f;
        [SerializeField] private float paddingVertical = 4f;
        [SerializeField] private float spacing = 4f;
        [SerializeField] private float arrowWidth = 24f;
        [SerializeField] private float countWidth = 60f;
        [SerializeField] private float dirtyWidth = 24f;
        private float _titleColumnWidth;

        public float TitleColumnWidth
        {
            get { return _titleColumnWidth; }
        }

        public void SetTitleColumnWidth(float width)
        {
            float value = Mathf.Max(0f, width);
            if (Mathf.Approximately(value, _titleColumnWidth))
                return;
            _titleColumnWidth = value;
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
            RectTransform rect = (RectTransform)transform;
            float width = rect.rect.width;
            float height = rect.rect.height;
            float fixedWidth = paddingHorizontal * 2f + arrowWidth + countWidth + dirtyWidth + spacing * 3f;
            float availableTitle = Mathf.Max(0f, width - fixedWidth);
            float titleWidth = _titleColumnWidth > 0f ? Mathf.Min(_titleColumnWidth, availableTitle) : availableTitle;
            float childHeight = Mathf.Max(0f, height - paddingVertical * 2f);
            float y = -paddingVertical;
            float x = paddingHorizontal;
            Place(arrowRect, x, y, arrowWidth, childHeight);
            x += arrowWidth + spacing;
            Place(titleRect, x, y, titleWidth, childHeight);
            x += titleWidth + spacing;
            Place(countRect, x, y, countWidth, childHeight);
            x += countWidth + spacing;
            Place(dirtyRect, x, y, dirtyWidth, childHeight);
        }

        public void SetLayoutVertical()
        {
            SetLayoutHorizontal();
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            if (rect == null)
                return;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
        }
    }
}
