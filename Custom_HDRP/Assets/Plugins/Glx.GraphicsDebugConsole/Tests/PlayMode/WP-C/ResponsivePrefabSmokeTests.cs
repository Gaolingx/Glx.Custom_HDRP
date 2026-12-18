using NUnit.Framework;
using UnityEngine;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Tests.PlayMode.WP_C
{
    public sealed class ResponsivePrefabSmokeTests
    {
        [Test]
        public void ResponsiveSolverCanRunInPlayerAssembly()
        {
            LayoutPlan plan = ResponsiveLayoutSolver.Solve(new ViewportMetrics(
                new Vector2(1920f, 1080f),
                new Rect(0f, 0f, 1920f, 1080f),
                0f,
                1f,
                1f));

            Assert.That(plan.Mode, Is.EqualTo(LayoutMode.LandscapeDrawer));
        }
    }
}
