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
        [SerializeField, Range(UiConstants.TextScaleMin, UiConstants.TextScaleMax)] private float textScale = 1f;
        private LayoutPlan _lastPlan;
        private bool _hasPlan;

        public LayoutPlan CurrentPlan
        {
            get { return _lastPlan; }
        }

        public bool HasPlan
        {
            get { return _hasPlan; }
        }

        public void SetReferences(RectTransform safeRootTransform, RectTransform panel, FloatingBallView ball, CanvasScaler scaler)
        {
            safeRoot = safeRootTransform;
            debugPanel = panel;
            debugPanelView = panel != null ? panel.GetComponent<DebugPanelView>() : null;
            floatingBall = ball;
            canvasScaler = scaler;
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
        }

        public ViewportMetrics ReadMetrics()
        {
            float scale = canvasScaler != null ? canvasScaler.scaleFactor : 1f;
            return new ViewportMetrics(
                new Vector2(Screen.width, Screen.height),
                Screen.safeArea,
                Screen.dpi,
                scale,
                textScale);
        }
    }
}
