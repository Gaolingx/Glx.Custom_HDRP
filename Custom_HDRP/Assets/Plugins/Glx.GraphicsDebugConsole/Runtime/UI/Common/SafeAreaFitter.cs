using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    [ExecuteAlways]
    [RequireComponent(typeof(RectTransform))]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        [SerializeField] private RectTransform target;
        private RectTransform _rectTransform;
        private Vector2 _lastScreenSize;
        private Rect _lastSafeArea;
        private bool _initialized;

        private void Awake()
        {
            EnsureReferences();
            Apply();
        }

        private void OnEnable()
        {
            EnsureReferences();
            Apply();
        }

        private void Update()
        {
            Vector2 screenSize = new Vector2(Screen.width, Screen.height);
            Rect safeArea = Screen.safeArea;
            if (!_initialized || screenSize != _lastScreenSize || safeArea != _lastSafeArea)
            {
                Apply();
            }
        }

        private void OnRectTransformDimensionsChange()
        {
            if (isActiveAndEnabled)
            {
                Apply();
            }
        }

        public void Apply()
        {
            EnsureReferences();
            if (_rectTransform == null || target == null)
            {
                return;
            }

            float width = Screen.width;
            float height = Screen.height;
            Rect safeArea = Screen.safeArea;
            if (width <= 0f || height <= 0f || safeArea.width <= 0f || safeArea.height <= 0f)
            {
                safeArea = new Rect(0f, 0f, Mathf.Max(0f, width), Mathf.Max(0f, height));
            }

            target.anchorMin = new Vector2(safeArea.xMin / Mathf.Max(1f, width), safeArea.yMin / Mathf.Max(1f, height));
            target.anchorMax = new Vector2(safeArea.xMax / Mathf.Max(1f, width), safeArea.yMax / Mathf.Max(1f, height));
            target.offsetMin = Vector2.zero;
            target.offsetMax = Vector2.zero;
            _lastScreenSize = new Vector2(width, height);
            _lastSafeArea = safeArea;
            _initialized = true;
        }

        private void EnsureReferences()
        {
            if (_rectTransform == null)
            {
                _rectTransform = GetComponent<RectTransform>();
            }
            if (target == null)
            {
                target = _rectTransform;
            }
        }
    }
}
