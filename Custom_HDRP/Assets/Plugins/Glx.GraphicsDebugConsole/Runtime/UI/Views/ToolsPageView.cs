using System;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class ToolsPageView : MonoBehaviour
    {
        [SerializeField] private Button perfHudToggleButton;
        [SerializeField] private TMP_Text perfHudToggleLabel;
        [SerializeField] private TMP_Text perfText;
        [SerializeField] private Button copyButton;
        [SerializeField] private TMP_Text sysInfoText;
        [SerializeField] private Button exportButton;
        [SerializeField] private TMP_Text exportStatusText;
        [SerializeField] private Button exitButton;
        [SerializeField] private Button resetPanelSizeButton;
        [SerializeField] private ResponsiveLayoutController layoutController;
        [SerializeField] private ConfirmDialogView confirmDialog;
        [SerializeField] private PerfHudView perfHud;
        [SerializeField] private ToastView toast;
        private IStateSource _states;
        private ICommandBus _commands;
        private DebugStateSnapshot _lastState;
        private string _sysInfoCopy = string.Empty;
        private bool _hudVisible;
        private bool _wired;

        public bool IsHudVisible
        {
            get { return _hudVisible; }
        }

        public void Bind(IStateSource states, ICommandBus commands)
        {
            Wire();
            if (_states != null)
                _states.Changed -= HandleStateChanged;
            _states = states;
            _commands = commands;
            if (_states != null)
            {
                _states.Changed += HandleStateChanged;
                if (_states.Current != null)
                    HandleStateChanged(_states.Current);
            }
        }

        public void ConfigureOverlays(ConfirmDialogView dialog, PerfHudView hud, ToastView toastView)
        {
            confirmDialog = dialog;
            perfHud = hud;
            toast = toastView;
        }

        public void ConfigureLayoutController(ResponsiveLayoutController controller)
        {
            layoutController = controller;
        }

        private void Awake()
        {
            Wire();
        }

        private void OnEnable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            DebugLocalization.LanguageChanged += HandleLanguageChanged;
            UpdateHudButtonLabel();
            if (_states != null && _states.Current != null)
                HandleStateChanged(_states.Current);
        }

        private void OnDisable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
        }

        private void OnDestroy()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            if (_states != null)
                _states.Changed -= HandleStateChanged;
        }

        private void HandleLanguageChanged()
        {
            UpdateHudButtonLabel();
            if (_lastState != null)
                HandleStateChanged(_lastState);
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (perfHudToggleButton != null)
                perfHudToggleButton.onClick.AddListener(ToggleHud);
            if (copyButton != null)
                copyButton.onClick.AddListener(CopySystemInfo);
            if (exportButton != null)
                exportButton.onClick.AddListener(RequestExport);
            if (exitButton != null)
                exitButton.onClick.AddListener(RequestExit);
            if (resetPanelSizeButton != null)
                resetPanelSizeButton.onClick.AddListener(ResetPanelSize);
            _wired = true;
        }

        private void HandleStateChanged(DebugStateSnapshot state)
        {
            if (state == null)
                return;
            _lastState = state;
            if (perfText != null)
                perfText.text = BuildPerfText(state);
            string sysInfo = BuildSystemInfoText(state);
            _sysInfoCopy = sysInfo;
            if (sysInfoText != null)
                sysInfoText.text = sysInfo;
            if (exportStatusText != null)
                exportStatusText.text = FormatExportStatus(state.ExportStatus);
        }

        private void ToggleHud()
        {
            _hudVisible = !_hudVisible;
            UpdateHudButtonLabel();
            if (perfHud != null)
            {
                perfHud.SetVisible(_hudVisible);
                if (_lastState != null)
                    perfHud.Render(_lastState);
            }
            Send(CommandKind.TogglePerfHud, CommandPhase.Immediate, "perfhud", _hudVisible);
        }

        private void UpdateHudButtonLabel()
        {
            if (perfHudToggleLabel != null)
                perfHudToggleLabel.text = _hudVisible
                    ? DebugLocalization.T("性能 HUD: 开", "Perf HUD: On")
                    : DebugLocalization.T("性能 HUD: 关", "Perf HUD: Off");
        }

        private void CopySystemInfo()
        {
            if (string.IsNullOrEmpty(_sysInfoCopy))
                return;
            GUIUtility.systemCopyBuffer = _sysInfoCopy;
            if (toast != null)
                toast.Show(DebugLocalization.T("已复制系统信息", "System info copied"));
        }

        private void RequestExport()
        {
            Send(CommandKind.ExportLogs, CommandPhase.Immediate, "export", null);
        }

        private void RequestExit()
        {
            if (confirmDialog != null)
            {
                confirmDialog.Open(
                    DebugLocalization.T("退出游戏？", "Quit game?"),
                    DebugLocalization.T("将结束当前进程", "The current process will exit."),
                    () => Send(CommandKind.QuitGame, CommandPhase.Immediate, "quit", null));
            }
            else
            {
                Send(CommandKind.QuitGame, CommandPhase.Immediate, "quit", null);
            }
        }

        private void ResetPanelSize()
        {
            if (layoutController == null)
                layoutController = GetComponentInParent<ResponsiveLayoutController>();
            if (layoutController == null)
                layoutController = FindObjectOfType<ResponsiveLayoutController>();
            if (layoutController != null)
                layoutController.ResetPanelSize(true);
            if (toast != null)
                toast.Show(DebugLocalization.T("已恢复默认窗口尺寸", "Window size reset"));
        }

        private static string FormatExportStatus(string status)
        {
            if (string.IsNullOrEmpty(status))
                return DebugLocalization.T("未导出", "Not exported");
            const string exported = "Exported: ";
            if (status.StartsWith(exported, StringComparison.Ordinal))
                return DebugLocalization.T("已导出: ", "Exported: ") + status.Substring(exported.Length);
            const string failed = "Export failed: ";
            if (status.StartsWith(failed, StringComparison.Ordinal))
                return DebugLocalization.T("导出失败: ", "Export failed: ") + status.Substring(failed.Length);
            return status;
        }

        private void Send(CommandKind kind, CommandPhase phase, string key, object payload)
        {
            if (_commands == null)
                return;
            _commands.Send(new DebugCommand(kind, phase, key, payload));
        }

        private static string BuildPerfText(DebugStateSnapshot state)
        {
            PerfSnapshot perf = state.Perf;
            if (perf == null)
                return "FPS: N/A";
            string main = FormatFloat(perf.MainThreadMs);
            string renderThread = FormatFloat(perf.RenderThreadMs);
            return "FPS: " + FormatFloat(perf.Fps) + " (" + FormatFloat(perf.FrameMs) + " ms)\n" +
                   "Main Thread: " + main + " ms\n" +
                   "Render Thread: " + renderThread + " ms\n" +
                   "DC: " + FormatInt(perf.DrawCalls) + " · Batches: " + FormatInt(perf.Batches) +
                   " · Saved by Batching: " + FormatInt(perf.SavedByBatching) + " · SetPass: " + FormatInt(perf.SetPassCalls) + "\n" +
                   "Tris: " + FormatInt(perf.Triangles) + " · Verts: " + FormatInt(perf.Vertices) + " · Shadow Casters: " + FormatInt(perf.ShadowCasters) + "\n" +
                   "Skinned Meshes: " + FormatInt(perf.VisibleSkinnedMeshes) +
                   " · Animations: " + FormatInt(perf.AnimationsPlaying) +
                   " · Animators: " + FormatInt(perf.AnimatorsPlaying) + "\n" +
                   "Particles: " + FormatInt(perf.ParticleCount) + " · Emitters: " + FormatInt(perf.ParticleEmitterCount) + "\n" +
                   "Screen: " + FormatResolution(perf.ScreenWidth, perf.ScreenHeight) + " · Render: " + FormatRenderResolution(perf) + "\n" +
                   "Used Mem: " + FormatBytes(perf.UsedMemoryBytes) + " · Reserved Mem: " + FormatBytes(perf.ReservedMemoryBytes) + "\n" +
                   "CPU: " + FormatPercent(perf.CpuLoadPercent) + " · GPU: " + FormatPercent(perf.GpuLoadPercent);
        }

        private static string BuildSystemInfoText(DebugStateSnapshot state)
        {
            SystemInfoSnapshot info = state.SysInfo;
            DisplaySnapshot display = state.Display;
            var builder = new StringBuilder(320);
            if (info != null)
            {
                builder.Append("Device: ").Append(Value(info.DeviceName)).Append('\n');
                builder.Append("OS: ").Append(Value(info.OperatingSystem)).Append('\n');
                builder.Append("CPU: ").Append(Value(info.Processor)).Append('\n');
                builder.Append("GPU: ").Append(Value(info.GraphicsDevice)).Append('\n');
                builder.Append("API: ").Append(Value(info.GraphicsApi)).Append(" · Pipeline: ").Append(Value(info.Pipeline)).Append('\n');
                builder.Append("Memory: ").Append(Memory(info.SystemMemoryMb)).Append(" · GPU Mem: ").Append(Memory(info.GraphicsMemoryMb)).Append('\n');
                builder.Append("Unity: ").Append(Value(info.UnityVersion)).Append('\n');
            }
            if (display != null)
            {
                builder.Append("Display: ").Append(display.Width).Append('x').Append(display.Height)
                    .Append('@').Append(display.RefreshRate).Append(" · ").Append(display.FullScreenMode).Append('\n');
            }
            if (state.Presets != null)
            {
                for (int i = 0; i < state.Presets.Count; i++)
                {
                    QualityPresetInfo preset = state.Presets[i];
                    if (preset != null && preset.IsActive)
                    {
                        builder.Append("Quality: ").Append(Value(preset.QualityName)).Append(" (").Append(preset.QualityIndex).Append(") · ")
                            .Append(Value(preset.RpAssetName));
                        break;
                    }
                }
            }
            return builder.ToString();
        }

        private static string Value(string value)
        {
            return string.IsNullOrEmpty(value) ? "N/A" : value;
        }

        private static string Memory(long value)
        {
            return value < 0 ? "N/A" : value.ToString(CultureInfo.InvariantCulture) + "MB";
        }

        private static string FormatInt(int value)
        {
            return value < 0 ? "N/A" : value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatResolution(int width, int height)
        {
            if (width <= 0 || height <= 0)
                return "N/A";
            return width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatRenderResolution(PerfSnapshot perf)
        {
            string resolution = FormatResolution(perf.RenderWidth, perf.RenderHeight);
            if (resolution == "N/A" || perf.ScreenWidth <= 0)
                return resolution;
            float scale = perf.RenderWidth / (float)perf.ScreenWidth * 100f;
            return resolution + " (" + scale.ToString("0", CultureInfo.InvariantCulture) + "%)";
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 0)
                return "N/A";
            double value = bytes;
            if (value < 1024d)
                return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            if (value < 1024d * 1024d)
                return (value / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            if (value < 1024d * 1024d * 1024d)
                return (value / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            return (value / (1024d * 1024d * 1024d)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        }

        private static string FormatPercent(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return "N/A";
            return value.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        private static string FormatFloat(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return "N/A";
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }
    }
}
