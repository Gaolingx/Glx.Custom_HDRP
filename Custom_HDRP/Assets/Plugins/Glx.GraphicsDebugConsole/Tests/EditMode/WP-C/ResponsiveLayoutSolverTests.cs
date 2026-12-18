using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_C
{
    public sealed class ResponsiveLayoutSolverTests
    {
        [TestCase(1920f, 1080f, LayoutMode.LandscapeDrawer)]
        [TestCase(2560f, 1080f, LayoutMode.LandscapeDrawer)]
        [TestCase(1024f, 768f, LayoutMode.LandscapeDrawer)]
        [TestCase(1080f, 1920f, LayoutMode.PortraitSheet)]
        public void SelectsLayoutModeFromAspect(float width, float height, LayoutMode expected)
        {
            LayoutPlan plan = ResponsiveLayoutSolver.Solve(Metrics(width, height, 0f, 1f, 1f));

            Assert.That(plan.Mode, Is.EqualTo(expected));
            Assert.That(plan.BottomSheet, Is.EqualTo(expected == LayoutMode.PortraitSheet));
        }

        [Test]
        public void PortraitHeightIsClampedToSafeAreaBounds()
        {
            LayoutPlan plan = ResponsiveLayoutSolver.Solve(new ViewportMetrics(
                new Vector2(1080f, 1920f),
                new Rect(0f, 120f, 1080f, 1680f),
                440f,
                1f,
                1f));

            Assert.That(plan.PanelSize.y, Is.EqualTo(1680f * UiConstants.PortraitPanelHeightRatio).Within(0.01f));
            Assert.That(plan.PanelSize.y, Is.LessThanOrEqualTo(1680f * UiConstants.PortraitPanelMaxHeightRatio));
            Assert.That(plan.PanelSize.y, Is.GreaterThanOrEqualTo(1680f * UiConstants.PortraitPanelMinHeightRatio));
        }

        [TestCase(0f, 1f, UiConstants.MinTouchLowerBound)]
        [TestCase(96f, 1f, 44f)]
        [TestCase(440f, 1f, UiConstants.MinTouchUpperBound)]
        public void MinTouchUsesDpiAndClamp(float dpi, float scaleFactor, float expected)
        {
            Assert.That(UiMetrics.CalculateMinTouch(dpi, scaleFactor), Is.EqualTo(expected).Within(0.01f));
        }

        [Test]
        public void InvalidDpiAndViewportUseR9MinimumTouch()
        {
            Assert.That(UiMetrics.CalculateMinTouch(float.NaN, 1f), Is.EqualTo(UiConstants.MinTouchLowerBound));
            Assert.That(UiMetrics.CalculateMinTouch(-1f, 1f), Is.EqualTo(UiConstants.MinTouchLowerBound));

            UiMetricValues metrics = UiMetrics.Calculate(new ViewportMetrics(
                new Vector2(1080f, 1920f),
                new Rect(0f, 0f, 0f, 0f),
                440f,
                1f,
                1f));

            Assert.That(metrics.MinTouch, Is.EqualTo(UiConstants.MinTouchLowerBound));
        }

        [Test]
        public void TextScaleIsClampedToDesignRange()
        {
            Assert.That(UiMetrics.ClampTextScale(0.5f), Is.EqualTo(UiConstants.TextScaleMin));
            Assert.That(UiMetrics.ClampTextScale(2f), Is.EqualTo(UiConstants.TextScaleMax));
            Assert.That(UiMetrics.ClampTextScale(1.1f), Is.EqualTo(1.1f));
        }

        [Test]
        public void InvalidViewportFallsBackWithoutException()
        {
            LayoutPlan plan = ResponsiveLayoutSolver.Solve(new ViewportMetrics(
                new Vector2(float.NaN, -1f),
                new Rect(float.NaN, float.PositiveInfinity, -1f, -1f),
                float.NaN,
                0f,
                float.NaN));

            Assert.That(plan.PanelSize.x, Is.GreaterThanOrEqualTo(0f));
            Assert.That(plan.PanelSize.y, Is.GreaterThanOrEqualTo(0f));
            Assert.That(plan.TextScale, Is.EqualTo(1f));
            Assert.That(plan.MinTouch, Is.EqualTo(UiConstants.MinTouchLowerBound));
        }

        [Test]
        public void DebugPanelLayoutPlanSetsVisibleAndHiddenPositions()
        {
            GameObject panelObject = new GameObject("DebugPanelTest", typeof(RectTransform), typeof(CanvasGroup), typeof(DebugPanelView));
            try
            {
                DebugPanelView panel = panelObject.GetComponent<DebugPanelView>();
                RectTransform panelRect = panelObject.GetComponent<RectTransform>();
                panel.Configure(panelObject.GetComponent<CanvasGroup>(), null, panelRect, null, null, null);

                LayoutPlan landscape = ResponsiveLayoutSolver.Solve(Metrics(1920f, 1080f, 440f, 1f, 1f));
                panel.ApplyLayout(landscape);

                Assert.That(panel.VisiblePosition, Is.EqualTo(landscape.PanelAnchoredPosition));
                Assert.That(panel.HiddenPosition, Is.EqualTo(landscape.PanelAnchoredPosition + new Vector2(landscape.PanelSize.x, 0f)));
                Assert.That(panelRect.anchoredPosition, Is.EqualTo(panel.HiddenPosition));

                panel.ApplyLayout(new LayoutPlan
                {
                    Mode = LayoutMode.PortraitSheet,
                    PanelAnchoredPosition = new Vector2(0f, 8f),
                    PanelSize = new Vector2(600f, 900f),
                    BottomSheet = true
                });

                Assert.That(panel.VisiblePosition, Is.EqualTo(new Vector2(0f, 8f)));
                Assert.That(panel.HiddenPosition, Is.EqualTo(new Vector2(0f, -892f)));
                Assert.That(panelRect.anchoredPosition, Is.EqualTo(panel.HiddenPosition));
            }
            finally
            {
                Object.DestroyImmediate(panelObject);
            }
        }

        [Test]
        public void ReflowPreservesBallEdgeAndCurrentLegalY()
        {
            GameObject host = new GameObject("ResponsiveLayoutTest");
            GameObject safeObject = new GameObject("SafeRoot", typeof(RectTransform));
            GameObject ballObject = new GameObject("FloatingBall", typeof(RectTransform), typeof(FloatingBallView));
            try
            {
                safeObject.transform.SetParent(host.transform, false);
                ballObject.transform.SetParent(safeObject.transform, false);
                RectTransform safeRoot = safeObject.GetComponent<RectTransform>();
                safeRoot.sizeDelta = new Vector2(1000f, 800f);
                FloatingBallView ball = ballObject.GetComponent<FloatingBallView>();
                ball.SetReferences(safeRoot, null, null, null);
                ResponsiveLayoutController controller = host.AddComponent<ResponsiveLayoutController>();
                controller.SetReferences(safeRoot, null, ball, null);

                LayoutPlan firstPlan = ResponsiveLayoutSolver.Solve(Metrics(1920f, 1080f, 440f, 1f, 1f));
                controller.Apply(firstPlan);
                RectTransform ballRect = ballObject.GetComponent<RectTransform>();
                float currentY = 120f;
                ballRect.anchoredPosition = new Vector2(ballRect.anchoredPosition.x, currentY);
                BallEdge edge = ball.Edge;

                LayoutPlan secondPlan = ResponsiveLayoutSolver.Solve(Metrics(1080f, 1920f, 440f, 1f, 1f));
                controller.Apply(secondPlan);

                Assert.That(ball.Edge, Is.EqualTo(edge));
                Assert.That(ballRect.anchoredPosition.y, Is.EqualTo(currentY).Within(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ReflowCancelsActiveBallGesture()
        {
            GameObject host = new GameObject("ResponsiveLayoutTest");
            GameObject safeObject = new GameObject("SafeRoot", typeof(RectTransform));
            GameObject ballObject = new GameObject("FloatingBall", typeof(RectTransform), typeof(FloatingBallView));
            try
            {
                safeObject.transform.SetParent(host.transform, false);
                ballObject.transform.SetParent(safeObject.transform, false);
                RectTransform safeRoot = safeObject.GetComponent<RectTransform>();
                safeRoot.sizeDelta = new Vector2(1000f, 800f);
                FloatingBallView ball = ballObject.GetComponent<FloatingBallView>();
                ball.SetReferences(safeRoot, null, null, null);
                ResponsiveLayoutController controller = host.AddComponent<ResponsiveLayoutController>();
                controller.SetReferences(safeRoot, null, ball, null);
                LayoutPlan plan = ResponsiveLayoutSolver.Solve(Metrics(1920f, 1080f, 440f, 1f, 1f));
                controller.Apply(plan);

                ball.OnPointerDown(new PointerEventData(null));
                Assert.That(ball.IsGestureActive, Is.True);

                controller.Apply(plan);

                Assert.That(ball.IsGestureActive, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        private static ViewportMetrics Metrics(float width, float height, float dpi, float scaleFactor, float textScale)
        {
            return new ViewportMetrics(new Vector2(width, height), new Rect(0f, 0f, width, height), dpi, scaleFactor, textScale);
        }
    }
}
