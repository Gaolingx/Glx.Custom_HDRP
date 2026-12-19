using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    public sealed class ResponsiveLayoutController : MonoBehaviour
    {
        [SerializeField] private RectTransform safeRoot;
        [SerializeField] private RectTransform debugPanel;
        [SerializeField] private DebugPanelView debugPanelView;
        [SerializeField] private FloatingBallView floatingBall;
        [SerializeField] private CanvasScaler canvasScaler;
        [SerializeField] private ConfirmDialogView confirmDialog;
        [SerializeField] private RectTransform toastLayer;
        [SerializeField, Range(UiConstants.TextScaleMin, UiConstants.TextScaleMax)] private float textScale = 1f;
        private Canvas _canvas;
        private LayoutPlan _lastPlan;
        private bool _hasPlan;
        private int _applyCount;

        public LayoutPlan CurrentPlan
        {
            get { return _lastPlan; }
        }

        public bool HasPlan
        {
            get { return _hasPlan; }
        }

        public int ApplyCount
        {
            get { return _applyCount; }
        }

        public void SetReferences(RectTransform safeRootTransform, RectTransform panel, FloatingBallView ball, CanvasScaler scaler)
        {
            safeRoot = safeRootTransform;
            debugPanel = panel;
            debugPanelView = panel != null ? panel.GetComponent<DebugPanelView>() : null;
            floatingBall = ball;
            canvasScaler = scaler;
            _canvas = null;
        }

        public void SetTextScale(float value)
        {
            textScale = UiMetrics.ClampTextScale(value);
        }

        public LayoutPlan CalculateCurrentPlan()
        {
            return ResponsiveLayoutSolver.Solve(ReadMetrics());
        }

        public void ApplyCurrentPlan()
        {
            Apply(CalculateCurrentPlan());
        }

        public void Apply(LayoutPlan plan)
        {
            _lastPlan = plan;
            _hasPlan = true;
            _applyCount++;
            if (safeRoot != null)
            {
                safeRoot.anchorMin = plan.SafeAnchorMin;
                safeRoot.anchorMax = plan.SafeAnchorMax;
                safeRoot.offsetMin = Vector2.zero;
                safeRoot.offsetMax = Vector2.zero;
            }
            if (debugPanel != null)
            {
                debugPanel.anchorMin = plan.PanelAnchorMin;
                debugPanel.anchorMax = plan.PanelAnchorMax;
                debugPanel.pivot = plan.PanelPivot;
                debugPanel.sizeDelta = plan.PanelSize;
                debugPanel.anchoredPosition = plan.PanelAnchoredPosition;
            }
            if (debugPanelView == null && debugPanel != null)
            {
                debugPanelView = debugPanel.GetComponent<DebugPanelView>();
            }
            if (debugPanelView != null)
            {
                debugPanelView.ApplyLayout(plan);
            }
            if (floatingBall != null)
            {
                floatingBall.CancelGesture();
                floatingBall.ApplyLayout(plan);
            }
            float safeWidth = (plan.SafeAnchorMax.x - plan.SafeAnchorMin.x) * CanvasWidth();
            if (confirmDialog != null)
            {
                confirmDialog.SetAvailableWidth(safeWidth);
            }
            if (toastLayer != null && safeWidth > 0f)
            {
                float width = Mathf.Min(UiConstants.DefaultToastWidth, 0.86f * safeWidth);
                toastLayer.sizeDelta = new Vector2(Mathf.Max(0f, width), UiConstants.DefaultToastHeight);
            }
        }

        private float CanvasWidth()
        {
            if (safeRoot == null)
                return 0f;
            RectTransform parent = safeRoot.parent as RectTransform;
            return parent != null ? parent.rect.width : 0f;
        }

        private float CanvasScaleFactor()
        {
            if (canvasScaler == null)
                return 1f;
            if (_canvas == null)
                _canvas = canvasScaler.GetComponent<Canvas>();
            float scale = _canvas != null ? _canvas.scaleFactor : canvasScaler.scaleFactor;
            return scale > 0f && !float.IsNaN(scale) && !float.IsInfinity(scale) ? scale : 1f;
        }

        public ViewportMetrics ReadMetrics()
        {
            return new ViewportMetrics(
                new Vector2(Screen.width, Screen.height),
                Screen.safeArea,
                Screen.dpi,
                CanvasScaleFactor(),
                textScale);
        }
    }
}
