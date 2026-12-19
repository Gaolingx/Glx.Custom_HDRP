using UnityEngine;
using UnityEngine.EventSystems;

namespace Glx.GraphicsDebug.UI
{
    public sealed class DebugPanelDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [SerializeField] private ResponsiveLayoutController controller;
        [SerializeField] private Canvas rootCanvas;
        private bool _dragging;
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
            if (uiDelta.x == 0f && uiDelta.y == 0f)
                return;
            controller.SetPanelOffset(controller.PanelPositionOffset + uiDelta);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _dragging = false;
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
