using NUnit.Framework;
using UnityEngine;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_C
{
    public sealed class PanelResizeTests
    {
        [SetUp]
        public void SetUp()
        {
            PanelSizePreference.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            PanelSizePreference.Clear();
        }

        [Test]
        public void OverrideSizeAppliesWithinLandscapeSafeArea()
        {
            LayoutPlan plan = ResponsiveLayoutSolver.Solve(Metrics(1920f, 1080f), new Vector2(900f, 800f));

            Assert.That(plan.Mode, Is.EqualTo(LayoutMode.LandscapeDrawer));
            Assert.That(plan.PanelSize.x, Is.EqualTo(900f).Within(0.01f));
            Assert.That(plan.PanelSize.y, Is.EqualTo(800f).Within(0.01f));
            Assert.That(plan.PanelAnchoredPosition, Is.EqualTo(new Vector2(-UiConstants.LandscapePanelMargin, 0f)));
            Assert.That(plan.Compact, Is.False);
        }

        [Test]
        public void OverrideSizeClampsToMinimumAndLandscapeSafeArea()
        {
            LayoutPlan minimum = ResponsiveLayoutSolver.Solve(Metrics(1920f, 1080f), new Vector2(100f, 80f));
            Assert.That(minimum.PanelSize.x, Is.EqualTo(UiConstants.PanelMinWidth).Within(0.01f));
            Assert.That(minimum.PanelSize.y, Is.EqualTo(UiConstants.PanelMinHeight).Within(0.01f));

            LayoutPlan maximum = ResponsiveLayoutSolver.Solve(Metrics(1920f, 1080f), new Vector2(5000f, 5000f));
            Assert.That(maximum.PanelSize.x, Is.EqualTo(1920f - UiConstants.LandscapePanelMargin * 2f).Within(0.01f));
            Assert.That(maximum.PanelSize.y, Is.EqualTo(1080f - UiConstants.LandscapePanelMargin * 2f).Within(0.01f));
        }

        [Test]
        public void OverrideSizeClampsToPortraitSafeArea()
        {
            ViewportMetrics portrait = new ViewportMetrics(
                new Vector2(1080f, 1920f),
                new Rect(0f, 0f, 1080f, 1920f),
                0f,
                1f,
                1f);

            LayoutPlan large = ResponsiveLayoutSolver.Solve(portrait, new Vector2(4000f, 4000f));
            Assert.That(large.Mode, Is.EqualTo(LayoutMode.PortraitSheet));
            Assert.That(large.PanelSize.x, Is.EqualTo(1080f - UiConstants.PortraitPanelHorizontalMargin * 2f).Within(0.01f));
            Assert.That(large.PanelSize.y, Is.EqualTo(1920f - UiConstants.PortraitPanelMargin * 2f).Within(0.01f));

            LayoutPlan small = ResponsiveLayoutSolver.Solve(portrait, new Vector2(100f, 100f));
            Assert.That(small.PanelSize.x, Is.EqualTo(UiConstants.PanelMinWidth).Within(0.01f));
            Assert.That(small.PanelSize.y, Is.EqualTo(UiConstants.PanelMinHeight).Within(0.01f));
            Assert.That(small.PanelAnchoredPosition, Is.EqualTo(new Vector2(0f, UiConstants.PortraitPanelMargin)));
        }

        [Test]
        public void OverrideSizeRespectsInsetSafeArea()
        {
            ViewportMetrics inset = new ViewportMetrics(
                new Vector2(1920f, 1080f),
                new Rect(0f, 100f, 1920f, 880f),
                0f,
                1f,
                1f);

            LayoutPlan plan = ResponsiveLayoutSolver.Solve(inset, new Vector2(5000f, 5000f));

            Assert.That(plan.PanelSize.x, Is.EqualTo(1920f - UiConstants.LandscapePanelMargin * 2f).Within(0.01f));
            Assert.That(plan.PanelSize.y, Is.EqualTo(880f - UiConstants.LandscapePanelMargin * 2f).Within(0.01f));
            Assert.That(plan.SafeAnchorMin.y, Is.EqualTo(100f / 1080f).Within(0.001f));
            Assert.That(plan.SafeAnchorMax.y, Is.EqualTo(980f / 1080f).Within(0.001f));
        }

        [Test]
        public void NarrowOverrideTriggersCompactLayout()
        {
            LayoutPlan narrow = ResponsiveLayoutSolver.Solve(Metrics(1920f, 1080f), new Vector2(440f, 800f));
            Assert.That(narrow.Compact, Is.True, "Panel narrower than the compact breakpoint must use compact rows.");

            LayoutPlan wide = ResponsiveLayoutSolver.Solve(Metrics(1920f, 1080f), new Vector2(900f, 800f));
            Assert.That(wide.Compact, Is.False);
        }

        [Test]
        public void InvalidOverrideFallsBackToDefaultPlan()
        {
            ViewportMetrics metrics = Metrics(1920f, 1080f);
            LayoutPlan expected = ResponsiveLayoutSolver.Solve(metrics);

            LayoutPlan negative = ResponsiveLayoutSolver.Solve(metrics, new Vector2(-10f, 500f));
            LayoutPlan zero = ResponsiveLayoutSolver.Solve(metrics, new Vector2(0f, 500f));
            LayoutPlan nan = ResponsiveLayoutSolver.Solve(metrics, new Vector2(float.NaN, 500f));
            LayoutPlan infinity = ResponsiveLayoutSolver.Solve(metrics, new Vector2(500f, float.PositiveInfinity));

            Assert.That(negative.PanelSize, Is.EqualTo(expected.PanelSize));
            Assert.That(zero.PanelSize, Is.EqualTo(expected.PanelSize));
            Assert.That(nan.PanelSize, Is.EqualTo(expected.PanelSize));
            Assert.That(infinity.PanelSize, Is.EqualTo(expected.PanelSize));
        }

        [Test]
        public void PreferenceRoundTripsAndClears()
        {
            Assert.That(PanelSizePreference.TryLoad(out _), Is.False);

            PanelSizePreference.Save(new Vector2(840f, 760f));

            Assert.That(PanelSizePreference.TryLoad(out Vector2 loaded), Is.True);
            Assert.That(loaded.x, Is.EqualTo(840f).Within(0.01f));
            Assert.That(loaded.y, Is.EqualTo(760f).Within(0.01f));

            PanelSizePreference.Clear();
            Assert.That(PanelSizePreference.TryLoad(out _), Is.False);
        }

        [Test]
        public void PreferenceIgnoresInvalidSizes()
        {
            PanelSizePreference.Save(new Vector2(float.NaN, 500f));
            PanelSizePreference.Save(new Vector2(0f, 500f));

            Assert.That(PanelSizePreference.TryLoad(out _), Is.False);
        }

        [Test]
        public void PositionOffsetMovesPanelAndClampsToLandscapeSafeArea()
        {
            ViewportMetrics metrics = Metrics(1920f, 1080f);
            Vector2 size = new Vector2(900f, 800f);
            LayoutPlan basePlan = ResponsiveLayoutSolver.Solve(metrics, size);
            Assert.That(basePlan.PanelAnchoredPosition, Is.EqualTo(new Vector2(-UiConstants.LandscapePanelMargin, 0f)));

            LayoutPlan moved = ResponsiveLayoutSolver.Solve(metrics, size, new Vector2(-400f, -200f));
            Assert.That(moved.PanelAnchoredPosition.x, Is.EqualTo(-412f).Within(0.01f));
            Assert.That(moved.PanelAnchoredPosition.y, Is.EqualTo(-128f).Within(0.01f), "Panel bottom must clamp to the safe-area margin");

            LayoutPlan clamped = ResponsiveLayoutSolver.Solve(metrics, size, new Vector2(5000f, 5000f));
            Assert.That(clamped.PanelAnchoredPosition.x, Is.EqualTo(-UiConstants.LandscapePanelMargin).Within(0.01f));
            Assert.That(clamped.PanelAnchoredPosition.y, Is.EqualTo(128f).Within(0.01f));
            Assert.That(clamped.PanelSize, Is.EqualTo(moved.PanelSize), "Moving must not change panel size");
        }

        [Test]
        public void PositionOffsetClampsToPortraitSafeArea()
        {
            ViewportMetrics portrait = new ViewportMetrics(
                new Vector2(1080f, 1920f),
                new Rect(0f, 0f, 1080f, 1920f),
                0f,
                1f,
                1f);
            Vector2 size = new Vector2(800f, 1000f);

            LayoutPlan moved = ResponsiveLayoutSolver.Solve(portrait, size, new Vector2(1000f, 1000f));
            Assert.That(moved.PanelAnchoredPosition.x, Is.EqualTo(132f).Within(0.01f));
            Assert.That(moved.PanelAnchoredPosition.y, Is.EqualTo(912f).Within(0.01f));

            LayoutPlan clamped = ResponsiveLayoutSolver.Solve(portrait, size, new Vector2(-5000f, -5000f));
            Assert.That(clamped.PanelAnchoredPosition.x, Is.EqualTo(-132f).Within(0.01f));
            Assert.That(clamped.PanelAnchoredPosition.y, Is.EqualTo(UiConstants.PortraitPanelMargin).Within(0.01f));
        }

        [Test]
        public void InvalidPositionOffsetIsIgnored()
        {
            ViewportMetrics metrics = Metrics(1920f, 1080f);
            LayoutPlan expected = ResponsiveLayoutSolver.Solve(metrics, new Vector2(900f, 800f));

            LayoutPlan nan = ResponsiveLayoutSolver.Solve(metrics, new Vector2(900f, 800f), new Vector2(float.NaN, 10f));

            Assert.That(nan.PanelAnchoredPosition, Is.EqualTo(expected.PanelAnchoredPosition));
        }

        private static ViewportMetrics Metrics(float width, float height)
        {
            return new ViewportMetrics(new Vector2(width, height), new Rect(0f, 0f, width, height), 0f, 1f, 1f);
        }
    }
}
