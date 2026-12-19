using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public static class ResponsiveLayoutSolver
    {
        public static LayoutPlan Solve(ViewportMetrics input)
        {
            return Solve(input, null, Vector2.zero);
        }

        public static LayoutPlan Solve(ViewportMetrics input, Vector2? panelSizeOverride)
        {
            return Solve(input, panelSizeOverride, Vector2.zero);
        }

        public static LayoutPlan Solve(ViewportMetrics input, Vector2? panelSizeOverride, Vector2 panelPositionOffset)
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
            Vector2? requested = panelSizeOverride.HasValue && IsValidOverride(panelSizeOverride.Value)
                ? panelSizeOverride
                : (Vector2?)null;

            if (metrics.Aspect >= UiConstants.LandscapeAspectBreakpoint)
            {
                float margin = UiConstants.LandscapePanelMargin;
                Vector2 panelSize;
                if (requested.HasValue)
                {
                    panelSize = ClampPanelSize(
                        requested.Value,
                        new Vector2(UiConstants.PanelMinWidth, UiConstants.PanelMinHeight),
                        new Vector2(Mathf.Max(0f, metrics.SafeWidth - margin * 2f), Mathf.Max(0f, metrics.SafeHeight - margin * 2f)));
                }
                else
                {
                    float panelWidth = Mathf.Max(0f, Mathf.Min(UiConstants.LandscapePanelWidth, UiConstants.LandscapePanelWidthRatio * metrics.SafeWidth));
                    float panelHeight = Mathf.Max(0f, Mathf.Min(UiConstants.LandscapePanelHeightRatio * metrics.SafeHeight, metrics.SafeHeight - margin * 2f));
                    panelSize = new Vector2(panelWidth, panelHeight);
                }
                LayoutPlan plan = new LayoutPlan
                {
                    Mode = LayoutMode.LandscapeDrawer,
                    Compact = panelSize.x < UiConstants.CompactPanelWidth || metrics.SafeHeight < UiConstants.CompactSafeHeight || metrics.SafeWidth < UiConstants.CompactSafeWidth,
                    SafeAnchorMin = safeAnchorMin,
                    SafeAnchorMax = safeAnchorMax,
                    PanelAnchorMin = new Vector2(1f, 0.5f),
                    PanelAnchorMax = new Vector2(1f, 0.5f),
                    PanelPivot = new Vector2(1f, 0.5f),
                    PanelAnchoredPosition = new Vector2(-margin, 0f),
                    PanelSize = panelSize,
                    PanelMargin = margin,
                    MinTouch = metrics.MinTouch,
                    BottomSheet = false,
                    TextScale = metrics.TextScale
                };
                return ApplyPositionOffset(plan, metrics.SafeWidth, metrics.SafeHeight, panelPositionOffset);
            }

            float portraitWidth;
            float portraitHeight;
            if (requested.HasValue)
            {
                float margin = UiConstants.PortraitPanelMargin;
                Vector2 clamped = ClampPanelSize(
                    requested.Value,
                    new Vector2(UiConstants.PanelMinWidth, UiConstants.PanelMinHeight),
                    new Vector2(
                        Mathf.Max(0f, metrics.SafeWidth - UiConstants.PortraitPanelHorizontalMargin * 2f),
                        Mathf.Max(0f, metrics.SafeHeight - margin * 2f)));
                portraitWidth = clamped.x;
                portraitHeight = clamped.y;
            }
            else
            {
                portraitWidth = Mathf.Max(0f, metrics.SafeWidth - UiConstants.PortraitPanelHorizontalMargin * 2f);
                portraitHeight = Mathf.Clamp(
                    UiConstants.PortraitPanelHeightRatio * metrics.SafeHeight,
                    UiConstants.PortraitPanelMinHeightRatio * metrics.SafeHeight,
                    UiConstants.PortraitPanelMaxHeightRatio * metrics.SafeHeight);
                portraitHeight = Mathf.Min(portraitHeight, Mathf.Max(0f, metrics.SafeHeight - UiConstants.PortraitPanelMargin));
            }
            LayoutPlan portraitPlan = new LayoutPlan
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
            return ApplyPositionOffset(portraitPlan, metrics.SafeWidth, metrics.SafeHeight, panelPositionOffset);
        }

        public static Vector2 ClampPanelSize(Vector2 requested, Vector2 minSize, Vector2 maxSize)
        {
            float maxWidth = Mathf.Max(0f, maxSize.x);
            float maxHeight = Mathf.Max(0f, maxSize.y);
            float width = Mathf.Min(Mathf.Max(requested.x, minSize.x), maxWidth);
            float height = Mathf.Min(Mathf.Max(requested.y, minSize.y), maxHeight);
            return new Vector2(Mathf.Max(0f, width), Mathf.Max(0f, height));
        }

        public static Vector2 ClampPanelAnchoredPosition(Vector2 anchoredPosition, LayoutPlan plan, float safeWidth, float safeHeight)
        {
            float margin = plan.PanelMargin;
            float width = plan.PanelSize.x;
            float height = plan.PanelSize.y;
            float pivotX = plan.PanelPivot.x;
            float pivotY = plan.PanelPivot.y;
            float anchorX = plan.PanelAnchorMin.x * safeWidth;
            float anchorY = plan.PanelAnchorMin.y * safeHeight;
            float minPivotX = margin + pivotX * width;
            float maxPivotX = safeWidth - margin - (1f - pivotX) * width;
            float minPivotY = margin + pivotY * height;
            float maxPivotY = safeHeight - margin - (1f - pivotY) * height;
            float pivotPositionX = ClampPivot(anchorX + anchoredPosition.x, minPivotX, maxPivotX);
            float pivotPositionY = ClampPivot(anchorY + anchoredPosition.y, minPivotY, maxPivotY);
            return new Vector2(pivotPositionX - anchorX, pivotPositionY - anchorY);
        }

        private static LayoutPlan ApplyPositionOffset(LayoutPlan plan, float safeWidth, float safeHeight, Vector2 offset)
        {
            if (safeWidth <= 0f || safeHeight <= 0f)
                return plan;
            Vector2 safeOffset = IsFinite(offset) ? offset : Vector2.zero;
            plan.PanelAnchoredPosition = ClampPanelAnchoredPosition(
                plan.PanelAnchoredPosition + safeOffset,
                plan,
                safeWidth,
                safeHeight);
            return plan;
        }

        private static float ClampPivot(float value, float min, float max)
        {
            if (max < min)
                return (min + max) * 0.5f;
            return Mathf.Clamp(value, min, max);
        }

        private static bool IsValidOverride(Vector2 value)
        {
            return value.x > 0f && value.y > 0f && IsFinite(value);
        }

        private static bool IsFinite(Vector2 value)
        {
            return !float.IsNaN(value.x) && !float.IsNaN(value.y)
                && !float.IsInfinity(value.x) && !float.IsInfinity(value.y);
        }
    }
}
