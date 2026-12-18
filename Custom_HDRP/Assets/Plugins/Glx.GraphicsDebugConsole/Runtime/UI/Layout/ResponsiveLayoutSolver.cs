using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public static class ResponsiveLayoutSolver
    {
        public static LayoutPlan Solve(ViewportMetrics input)
        {
            UiMetricValues metrics = UiMetrics.Calculate(input);
            float screenWidth = metrics.ScreenSize.x;
            float screenHeight = metrics.ScreenSize.y;
            Rect safeArea = metrics.SafeArea;
            Vector2 safeAnchorMin = screenWidth > 0f && screenHeight > 0f
                ? new Vector2(safeArea.xMin / screenWidth, safeArea.yMin / screenHeight)
                : Vector2.zero;
            Vector2 safeAnchorMax = screenWidth > 0f && screenHeight > 0f
                ? new Vector2(safeArea.xMax / screenWidth, safeArea.yMax / screenHeight)
                : Vector2.one;

            if (metrics.Aspect >= UiConstants.LandscapeAspectBreakpoint)
            {
                float panelWidth = Mathf.Min(UiConstants.LandscapePanelWidth, UiConstants.LandscapePanelWidthRatio * metrics.SafeWidth);
                float panelHeight = Mathf.Min(UiConstants.LandscapePanelHeightRatio * metrics.SafeHeight, metrics.SafeHeight - UiConstants.LandscapePanelMargin * 2f);
                panelWidth = Mathf.Max(0f, panelWidth);
                panelHeight = Mathf.Max(0f, panelHeight);
                return new LayoutPlan
                {
                    Mode = LayoutMode.LandscapeDrawer,
                    Compact = panelWidth < UiConstants.CompactPanelWidth || metrics.SafeHeight < UiConstants.CompactSafeHeight || metrics.SafeWidth < UiConstants.CompactSafeWidth,
                    SafeAnchorMin = safeAnchorMin,
                    SafeAnchorMax = safeAnchorMax,
                    PanelAnchorMin = new Vector2(1f, 0.5f),
                    PanelAnchorMax = new Vector2(1f, 0.5f),
                    PanelPivot = new Vector2(1f, 0.5f),
                    PanelAnchoredPosition = new Vector2(-UiConstants.LandscapePanelMargin, 0f),
                    PanelSize = new Vector2(panelWidth, panelHeight),
                    PanelMargin = UiConstants.LandscapePanelMargin,
                    MinTouch = metrics.MinTouch,
                    BottomSheet = false,
                    TextScale = metrics.TextScale
                };
            }

            float portraitWidth = Mathf.Max(0f, metrics.SafeWidth - UiConstants.PortraitPanelHorizontalMargin * 2f);
            float portraitHeight = Mathf.Clamp(
                UiConstants.PortraitPanelHeightRatio * metrics.SafeHeight,
                UiConstants.PortraitPanelMinHeightRatio * metrics.SafeHeight,
                UiConstants.PortraitPanelMaxHeightRatio * metrics.SafeHeight);
            portraitHeight = Mathf.Min(portraitHeight, Mathf.Max(0f, metrics.SafeHeight - UiConstants.PortraitPanelMargin));
            return new LayoutPlan
            {
                Mode = LayoutMode.PortraitSheet,
                Compact = portraitWidth < UiConstants.CompactPanelWidth || metrics.SafeHeight < UiConstants.CompactSafeHeight || metrics.SafeWidth < UiConstants.CompactSafeWidth,
                SafeAnchorMin = safeAnchorMin,
                SafeAnchorMax = safeAnchorMax,
                PanelAnchorMin = new Vector2(0.5f, 0f),
                PanelAnchorMax = new Vector2(0.5f, 0f),
                PanelPivot = new Vector2(0.5f, 0f),
                PanelAnchoredPosition = new Vector2(0f, UiConstants.PortraitPanelMargin),
                PanelSize = new Vector2(portraitWidth, portraitHeight),
                PanelMargin = UiConstants.PortraitPanelMargin,
                MinTouch = metrics.MinTouch,
                BottomSheet = true,
                TextScale = metrics.TextScale
            };
        }
    }
}
