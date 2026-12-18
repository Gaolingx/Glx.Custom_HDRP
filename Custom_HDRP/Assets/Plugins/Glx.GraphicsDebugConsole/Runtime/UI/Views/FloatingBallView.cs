using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Glx.GraphicsDebug.UI
{
    [RequireComponent(typeof(RectTransform))]
    public sealed class FloatingBallView : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        [SerializeField] private RectTransform safeRoot;
        [SerializeField] private RectTransform hitArea;
        [SerializeField] private Canvas rootCanvas;
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField] private float snapDuration = 0.15f;
        [SerializeField] private bool allowLeftSnap = true;
        private RectTransform _rectTransform;
        private Vector2 _pointerDownPosition;
        private Vector2 _dragOffset;
        private Vector2 _snapStart;
        private Vector2 _snapTarget;
        private float _snapTime;
        private float _ballSize;
        private float _minTouch;
        private float _margin;
        private bool _pointerDown;
        private bool _dragging;
        private bool _wasDragged;
        private bool _snapping;
        private bool _expanded;
        private BallEdge _edge = BallEdge.Right;

        public event Action Clicked;

        public bool IsDragging
        {
            get { return _dragging; }
        }

        public bool IsGestureActive
        {
            get { return _pointerDown || _dragging || _snapping; }
        }

        public bool IsExpanded
        {
            get { return _expanded; }
        }

        public BallEdge Edge
        {
            get { return _edge; }
        }

        public void SetReferences(RectTransform safeRootTransform, Canvas canvas, CanvasGroup group, RectTransform touchArea)
        {
            safeRoot = safeRootTransform;
            rootCanvas = canvas;
            canvasGroup = group;
            hitArea = touchArea;
        }

        public void ApplyLayout(LayoutPlan plan)
        {
            EnsureReferences();
            _minTouch = plan.MinTouch;
            _ballSize = Mathf.Max(UiConstants.DefaultBallSize, _minTouch);
            _margin = plan.Compact ? UiConstants.CompactBallMargin : UiConstants.DefaultBallMargin;
            _rectTransform.sizeDelta = new Vector2(_ballSize, _ballSize);
            if (hitArea != null)
            {
                hitArea.sizeDelta = new Vector2(Mathf.Max(_minTouch, _ballSize), Mathf.Max(_minTouch, _ballSize));
            }
            ClampToSafeArea(true, _edge == BallEdge.Right);
        }

        public void SetExpanded(bool expanded)
        {
            _expanded = expanded;
            if (expanded)
            {
                CancelGesture();
            }
            if (canvasGroup != null)
            {
                canvasGroup.alpha = expanded ? 0f : 1f;
                canvasGroup.interactable = !expanded;
                canvasGroup.blocksRaycasts = !expanded;
            }
        }

        public void CancelGesture()
        {
            _pointerDown = false;
            _dragging = false;
            _wasDragged = false;
            _snapping = false;
            ClampToSafeArea(true, _edge == BallEdge.Right);
        }

        private void Awake()
        {
            EnsureReferences();
        }

        private void OnEnable()
        {
            EnsureReferences();
        }

        private void Update()
        {
            if (!_snapping || _rectTransform == null)
            {
                return;
            }
            _snapTime += Time.unscaledDeltaTime;
            float t = snapDuration <= 0f ? 1f : _snapTime / snapDuration;
            _rectTransform.anchoredPosition = UiTween.Move(_snapStart, _snapTarget, t);
            if (t >= 1f)
            {
                _rectTransform.anchoredPosition = _snapTarget;
                _snapping = false;
            }
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_expanded)
            {
                return;
            }
            EnsureReferences();
            _pointerDown = true;
            _dragging = false;
            _wasDragged = false;
            _snapping = false;
            _pointerDownPosition = eventData.position;
            if (TryScreenToSafeLocal(eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
            {
                _dragOffset = _rectTransform.anchoredPosition - localPoint;
            }
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!_pointerDown || _expanded)
            {
                return;
            }
            if (Vector2.Distance(_pointerDownPosition, eventData.position) > UiConstants.DragThreshold * EffectiveCanvasScale())
            {
                _dragging = true;
                _wasDragged = true;
            }
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_pointerDown || _expanded)
            {
                return;
            }
            if (!_dragging && Vector2.Distance(_pointerDownPosition, eventData.position) > UiConstants.DragThreshold * EffectiveCanvasScale())
            {
                _dragging = true;
                _wasDragged = true;
            }
            if (!_dragging || !TryScreenToSafeLocal(eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
            {
                return;
            }
            _rectTransform.anchoredPosition = ClampPosition(localPoint + _dragOffset);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_pointerDown)
            {
                return;
            }
            _pointerDown = false;
            if (_dragging)
            {
                _dragging = false;
                StartSnap();
            }
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_expanded || _dragging || _snapping || _wasDragged)
            {
                _wasDragged = false;
                return;
            }
            Clicked?.Invoke();
        }

        private void StartSnap()
        {
            if (safeRoot == null)
            {
                return;
            }
            float halfWidth = _rectTransform.rect.width * 0.5f;
            float rightDistance = Mathf.Abs((safeRoot.rect.width * 0.5f - _margin - halfWidth) - _rectTransform.anchoredPosition.x);
            float leftDistance = Mathf.Abs((-safeRoot.rect.width * 0.5f + _margin + halfWidth) - _rectTransform.anchoredPosition.x);
            _edge = allowLeftSnap && leftDistance < rightDistance ? BallEdge.Left : BallEdge.Right;
            _snapStart = _rectTransform.anchoredPosition;
            _snapTarget = ClampPosition(new Vector2(_edge == BallEdge.Right ? safeRoot.rect.width * 0.5f - _margin - halfWidth : -safeRoot.rect.width * 0.5f + _margin + halfWidth, _rectTransform.anchoredPosition.y));
            _snapTime = 0f;
            _snapping = true;
        }

        private void ClampToSafeArea(bool snapToEdge, bool rightEdge)
        {
            _edge = rightEdge ? BallEdge.Right : BallEdge.Left;
            if (snapToEdge)
            {
                _snapping = false;
            }
            if (_rectTransform == null || safeRoot == null)
            {
                return;
            }
            Rect safeRect = safeRoot.rect;
            if (!IsUsableSize(safeRect.width) || !IsUsableSize(safeRect.height))
            {
                return;
            }
            float halfWidth = _rectTransform.rect.width * 0.5f;
            float halfHeight = _rectTransform.rect.height * 0.5f;
            float x = rightEdge ? safeRect.width * 0.5f - _margin - halfWidth : -safeRect.width * 0.5f + _margin + halfWidth;
            float bottom = -safeRect.height * 0.5f + _margin + halfHeight;
            float top = safeRect.height * 0.5f - _margin - halfHeight;
            if (bottom > top)
            {
                bottom = top;
            }
            float currentY = _rectTransform.anchoredPosition.y;
            if (float.IsNaN(currentY) || float.IsInfinity(currentY))
            {
                currentY = -safeRect.height * 0.5f + UiConstants.DefaultBallYRatio * safeRect.height;
            }
            Vector2 target = new Vector2(x, Mathf.Clamp(currentY, bottom, top));
            _rectTransform.anchoredPosition = target;
        }

        private Vector2 ClampPosition(Vector2 position)
        {
            if (safeRoot == null)
            {
                return position;
            }
            Rect safeRect = safeRoot.rect;
            if (!IsUsableSize(safeRect.width) || !IsUsableSize(safeRect.height))
            {
                return position;
            }
            float halfWidth = _rectTransform.rect.width * 0.5f;
            float halfHeight = _rectTransform.rect.height * 0.5f;
            float minX = -safeRect.width * 0.5f + _margin + halfWidth;
            float maxX = safeRect.width * 0.5f - _margin - halfWidth;
            float minY = -safeRect.height * 0.5f + _margin + halfHeight;
            float maxY = safeRect.height * 0.5f - _margin - halfHeight;
            float x = minX <= maxX ? Mathf.Clamp(position.x, minX, maxX) : position.x;
            float y = minY <= maxY ? Mathf.Clamp(position.y, minY, maxY) : position.y;
            return new Vector2(x, y);
        }

        private static bool IsUsableSize(float value)
        {
            return value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private bool TryScreenToSafeLocal(Vector2 screenPosition, Camera eventCamera, out Vector2 localPoint)
        {
            if (safeRoot != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(safeRoot, screenPosition, eventCamera, out localPoint))
            {
                return true;
            }
            localPoint = Vector2.zero;
            return false;
        }

        private float EffectiveCanvasScale()
        {
            return rootCanvas != null ? Mathf.Max(0.01f, rootCanvas.scaleFactor) : 1f;
        }

        private void EnsureReferences()
        {
            if (_rectTransform == null)
            {
                _rectTransform = GetComponent<RectTransform>();
            }
            if (canvasGroup == null)
            {
                canvasGroup = GetComponent<CanvasGroup>();
            }
            if (rootCanvas == null)
            {
                rootCanvas = GetComponentInParent<Canvas>();
            }
        }
    }

    public enum BallEdge
    {
        Left,
        Right
    }
}
