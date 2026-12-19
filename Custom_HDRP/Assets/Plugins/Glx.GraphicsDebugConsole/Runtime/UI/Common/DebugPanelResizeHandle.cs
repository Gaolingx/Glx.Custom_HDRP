using UnityEngine;
using UnityEngine.EventSystems;

namespace Glx.GraphicsDebug.UI
{
    public sealed class DebugPanelResizeHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        [SerializeField] private ResponsiveLayoutController controller;
        [SerializeField] private Canvas rootCanvas;
        [SerializeField] private bool resizeWidth = true;
        [SerializeField] private bool resizeHeight;
        private bool _dragging;
        private Vector2 _currentSize;
        private Vector2 _currentAnchoredPosition;
        private Vector2 _pivot;
        private Vector2 _lastPointerPosition;

        public bool IsDragging
        {
            get { return _dragging; }
        }

        public void SetReferences(ResponsiveLayoutController layoutController, Canvas canvas)
        {
            controller = layoutController;
            rootCanvas = canvas;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (controller == null || eventData.button != PointerEventData.InputButton.Left)
                return;
            if (!controller.HasPlan)
                return;
            LayoutPlan plan = controller.CurrentPlan;
            if (plan.PanelSize.x <= 0f || plan.PanelSize.y <= 0f)
                return;
            _currentSize = plan.PanelSize;
            _currentAnchoredPosition = plan.PanelAnchoredPosition;
            _pivot = plan.PanelPivot;
            _lastPointerPosition = eventData.position;
            _dragging = true;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_dragging || controller == null)
                return;
            Vector2 pointer = eventData.position;
            float scale = EffectiveCanvasScale();
            Vector2 uiDelta = (pointer - _lastPointerPosition) / scale;
            _lastPointerPosition = pointer;
            Vector2 delta = Vector2.zero;
            if (resizeWidth)
                delta.x = -uiDelta.x;
            if (resizeHeight)
                delta.y = -uiDelta.y;
            if (delta.x == 0f && delta.y == 0f)
                return;
            Vector2 nextSize = new Vector2(
                Mathf.Max(1f, _currentSize.x + delta.x),
                Mathf.Max(1f, _currentSize.y + delta.y));
            // Shift the panel so the opposite edges (right for width, top for height) stay fixed.
            Vector2 anchoredPosition = _currentAnchoredPosition + new Vector2(
                (1f - _pivot.x) * (_currentSize.x - nextSize.x),
                (1f - _pivot.y) * (_currentSize.y - nextSize.y));
            controller.SetPanelLayout(nextSize, anchoredPosition);
            LayoutPlan applied = controller.CurrentPlan;
            _currentSize = applied.PanelSize;
            _currentAnchoredPosition = applied.PanelAnchoredPosition;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_dragging)
                return;
            _dragging = false;
            if (controller != null && controller.HasCustomPanelSize)
                controller.PersistPanelSize();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.clickCount >= 2 && controller != null)
                controller.ResetPanelSize(true);
        }

        private float EffectiveCanvasScale()
        {
            if (rootCanvas == null)
                rootCanvas = GetComponentInParent<Canvas>();
            float scale = rootCanvas != null ? rootCanvas.scaleFactor : 1f;
            return scale > 0f && !float.IsNaN(scale) && !float.IsInfinity(scale) ? scale : 1f;
        }
    }
}
