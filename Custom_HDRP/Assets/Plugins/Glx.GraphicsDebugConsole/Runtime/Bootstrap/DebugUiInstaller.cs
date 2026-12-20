using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.Runtime.Scheduling;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Runtime.Bootstrap
{
    public static class DebugUiInstaller
    {
        private const int VolumeTabIndex = 3;
        private const int ToolsTabIndex = 4;

        public static DebugConsoleFacade Install(DebugConsoleBootstrap bootstrap, FeatureCoverageAsset coverage = null)
        {
            return Install(bootstrap, null, coverage, true);
        }

        public static DebugConsoleFacade Install(DebugConsoleBootstrap bootstrap, DebugConsoleScheduler scheduler, FeatureCoverageAsset coverage, bool install)
        {
            if (bootstrap == null)
                return null;
            if (scheduler == null)
                scheduler = bootstrap.GetComponent<DebugConsoleScheduler>();
            if (scheduler == null)
                scheduler = bootstrap.gameObject.AddComponent<DebugConsoleScheduler>();
            var facade = new DebugConsoleFacade(scheduler, coverage);
            EnsureEventSystem(bootstrap.gameObject);
            WireUi(bootstrap, facade);
            if (install)
                facade.Install();
            return facade;
        }

        private static void EnsureEventSystem(GameObject root)
        {
            if (EventSystem.current != null)
                return;
            EventSystem existing = root.GetComponentInChildren<EventSystem>(true);
            if (existing == null)
                existing = UnityEngine.Object.FindObjectOfType<EventSystem>();
            if (existing != null)
            {
                existing.gameObject.SetActive(true);
                return;
            }
            var eventSystemObject = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            eventSystemObject.transform.SetParent(root.transform, false);
        }

        private static void WireUi(DebugConsoleBootstrap bootstrap, DebugConsoleFacade facade)
        {
            Transform root = bootstrap.transform;
            DebugPanelView panel = bootstrap.GetComponentInChildren<DebugPanelView>(true);
            FloatingBallView ball = bootstrap.GetComponentInChildren<FloatingBallView>(true);
            RectTransform safeRoot = root.Find("SafeRoot") as RectTransform;
            if (safeRoot == null && panel != null)
                safeRoot = panel.transform.parent as RectTransform;
            RectTransform panelRect = panel != null ? panel.transform as RectTransform : null;
            CanvasScaler scaler = bootstrap.GetComponentInChildren<CanvasScaler>(true);
            ResponsiveLayoutController controller = bootstrap.GetComponentInChildren<ResponsiveLayoutController>(true);
            UiViewportWatcher watcher = bootstrap.GetComponentInChildren<UiViewportWatcher>(true);
            if (controller != null && safeRoot != null && panelRect != null && ball != null)
                controller.SetReferences(safeRoot, panelRect, ball, scaler);
            if (watcher != null && controller != null)
                watcher.SetController(controller);

            TransitionOverlayView transition = bootstrap.GetComponentInChildren<TransitionOverlayView>(true);
            ToastView toast = bootstrap.GetComponentInChildren<ToastView>(true);
            ConfirmDialogView confirmDialog = bootstrap.GetComponentInChildren<ConfirmDialogView>(true);
            PerfHudView perfHud = bootstrap.GetComponentInChildren<PerfHudView>(true);
            StatusBarView statusBar = bootstrap.GetComponentInChildren<StatusBarView>(true);
            QualityPageView qualityPage = bootstrap.GetComponentInChildren<QualityPageView>(true);
            DisplayPageView displayPage = bootstrap.GetComponentInChildren<DisplayPageView>(true);
            PipelinePageView pipelinePage = bootstrap.GetComponentInChildren<PipelinePageView>(true);
            VolumePageView volumePage = bootstrap.GetComponentInChildren<VolumePageView>(true);
            ToolsPageView toolsPage = bootstrap.GetComponentInChildren<ToolsPageView>(true);
            CameraToolsService cameraTools = bootstrap.GetComponent<CameraToolsService>();
            if (cameraTools == null)
                cameraTools = bootstrap.gameObject.AddComponent<CameraToolsService>();
            if (facade == null)
                return;

            if (qualityPage != null)
                qualityPage.Bind(facade.States, facade.Commands);
            if (displayPage != null)
                displayPage.Bind(facade.States, facade.Commands);
            if (pipelinePage != null)
                pipelinePage.Bind(facade.States, facade.Commands);
            if (volumePage != null)
                volumePage.Bind(facade.States, facade.Commands);
            if (toolsPage != null)
            {
                toolsPage.ConfigureOverlays(confirmDialog, perfHud, toast);
                toolsPage.ConfigureLayoutController(controller);
                toolsPage.ConfigureCameraTools(cameraTools);
                toolsPage.Bind(facade.States, facade.Commands);
            }

            facade.Changed += state =>
            {
                if (transition != null)
                {
                    if (state != null && state.Busy)
                        transition.Show(state.BusyReason);
                    else
                        transition.Hide();
                }
                if (statusBar != null)
                    statusBar.Render(state);
                if (perfHud != null)
                    perfHud.Render(state);
                if (panel != null && state != null && state.Presets != null)
                {
                    for (int i = 0; i < state.Presets.Count; i++)
                    {
                        QualityPresetInfo preset = state.Presets[i];
                        if (preset != null && preset.IsActive)
                        {
                            panel.SetPresetChip(preset.QualityName);
                            break;
                        }
                    }
                }
            };
            facade.Warning += message =>
            {
                if (toast != null)
                    toast.Show(message);
            };

            if (panel != null)
            {
                panel.LayoutApplied += plan =>
                {
                    ApplyLayoutPlanToRows(plan, displayPage, pipelinePage, volumePage);
                };
                panel.TabChanged += _ => UpdateStreamingState(panel, facade);
                panel.ExpandedChanged += _ => UpdateStreamingState(panel, facade);
            }
            if (controller != null && controller.HasPlan)
                ApplyLayoutPlanToRows(controller.CurrentPlan, displayPage, pipelinePage, volumePage);
            if (facade.States.Current != null)
            {
                if (statusBar != null)
                    statusBar.Render(facade.States.Current);
                if (perfHud != null)
                    perfHud.Render(facade.States.Current);
            }
        }

        private static void ApplyLayoutPlanToRows(LayoutPlan plan, DisplayPageView displayPage, PipelinePageView pipelinePage, VolumePageView volumePage)
        {
            if (displayPage != null)
            {
                displayPage.SetMinTouch(plan.MinTouch);
                displayPage.SetCompact(plan.Compact);
            }
            if (pipelinePage != null)
            {
                pipelinePage.SetMinTouch(plan.MinTouch);
                pipelinePage.SetCompact(plan.Compact);
            }
            if (volumePage != null)
            {
                volumePage.SetMinTouch(plan.MinTouch);
                volumePage.SetCompact(plan.Compact);
            }
        }

        private static void UpdateStreamingState(DebugPanelView panel, DebugConsoleFacade facade)
        {
            if (panel == null || facade == null)
                return;
            bool expanded = panel.IsExpanded;
            bool volumeVisible = expanded && panel.ActiveTab == VolumeTabIndex;
            bool toolsVisible = expanded && panel.ActiveTab == ToolsTabIndex;
            facade.Commands.Send(new DebugCommand(CommandKind.SetPanelExpanded, CommandPhase.Immediate, "panel", expanded));
            facade.Commands.Send(new DebugCommand(CommandKind.SetVolumeScanning, CommandPhase.Immediate, "volumescan", volumeVisible));
            facade.Commands.Send(new DebugCommand(CommandKind.SetPerfSampling, CommandPhase.Immediate, "perfsampling", toolsVisible));
        }
    }
}
