using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public struct ViewportMetrics
    {
        public Vector2 ScreenSize;
        public Rect SafeArea;
        public float Dpi;
        public float ScaleFactor;
        public float TextScale;

        public ViewportMetrics(Vector2 screenSize, Rect safeArea, float dpi, float scaleFactor, float textScale)
        {
            ScreenSize = screenSize;
            SafeArea = safeArea;
            Dpi = dpi;
            ScaleFactor = scaleFactor;
            TextScale = textScale;
        }
    }

    public struct UiMetricValues
    {
        public float SafeWidth;
        public float SafeHeight;
        public float Aspect;
        public float DpiScale;
        public float MinTouch;
        public float TextScale;
        public Rect SafeArea;
        public Vector2 ScreenSize;
    }

    public static class UiMetrics
    {
        public static UiMetricValues Calculate(ViewportMetrics input)
        {
            float screenWidth = PositiveFinite(input.ScreenSize.x) ? input.ScreenSize.x : 0f;
            float screenHeight = PositiveFinite(input.ScreenSize.y) ? input.ScreenSize.y : 0f;
            Rect safeArea = input.SafeArea;
            bool validViewport = PositiveFinite(input.ScreenSize.x)
                && PositiveFinite(input.ScreenSize.y)
                && Finite(safeArea.x)
                && Finite(safeArea.y)
                && PositiveFinite(safeArea.width)
                && PositiveFinite(safeArea.height);
            if (!validViewport)
            {
                safeArea = new Rect(0f, 0f, screenWidth, screenHeight);
            }

            float scaleFactor = PositiveFinite(input.ScaleFactor) ? input.ScaleFactor : 1f;
            float safeWidth = safeArea.width / scaleFactor;
            float safeHeight = safeArea.height / scaleFactor;
            float aspect = screenHeight > 0f ? screenWidth / screenHeight : 1f;
            bool validDpi = PositiveFinite(input.Dpi);
            float dpiScale = validDpi ? input.Dpi / 160f : 1f;
            float minTouch = validViewport && validDpi
                ? Mathf.Clamp(UiConstants.TouchTargetDp * dpiScale / scaleFactor, UiConstants.MinTouchLowerBound, UiConstants.MinTouchUpperBound)
                : UiConstants.MinTouchLowerBound;
            float textScale = Mathf.Clamp(PositiveFinite(input.TextScale) ? input.TextScale : 1f, UiConstants.TextScaleMin, UiConstants.TextScaleMax);

            return new UiMetricValues
            {
                SafeWidth = PositiveFinite(safeWidth) ? safeWidth : 0f,
                SafeHeight = PositiveFinite(safeHeight) ? safeHeight : 0f,
                Aspect = PositiveFinite(aspect) ? aspect : 1f,
                DpiScale = dpiScale,
                MinTouch = minTouch,
                TextScale = textScale,
                SafeArea = safeArea,
                ScreenSize = new Vector2(screenWidth, screenHeight)
            };
        }

        public static float CalculateMinTouch(float dpi, float scaleFactor)
        {
            if (!PositiveFinite(dpi))
            {
                return UiConstants.MinTouchLowerBound;
            }

            float safeScale = PositiveFinite(scaleFactor) && scaleFactor > 0f ? scaleFactor : 1f;
            float dpiScale = dpi / 160f;
            return Mathf.Clamp(UiConstants.TouchTargetDp * dpiScale / safeScale, UiConstants.MinTouchLowerBound, UiConstants.MinTouchUpperBound);
        }

        public static float ClampTextScale(float textScale)
        {
            return Mathf.Clamp(PositiveFinite(textScale) ? textScale : 1f, UiConstants.TextScaleMin, UiConstants.TextScaleMax);
        }

        public static bool Approximately(ViewportMetrics left, ViewportMetrics right)
        {
            return left.ScreenSize == right.ScreenSize && left.SafeArea == right.SafeArea && left.Dpi == right.Dpi && left.ScaleFactor == right.ScaleFactor && left.TextScale == right.TextScale;
        }

        private static bool PositiveFinite(float value)
        {
            return value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
