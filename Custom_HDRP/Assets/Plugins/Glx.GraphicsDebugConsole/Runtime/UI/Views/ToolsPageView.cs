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

        private void Awake()
        {
            Wire();
        }

        private void OnEnable()
        {
            if (_states != null && _states.Current != null)
                HandleStateChanged(_states.Current);
        }

        private void OnDestroy()
        {
            if (_states != null)
                _states.Changed -= HandleStateChanged;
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
                exportStatusText.text = string.IsNullOrEmpty(state.ExportStatus) ? "未导出" : state.ExportStatus;
        }

        private void ToggleHud()
        {
            _hudVisible = !_hudVisible;
            if (perfHudToggleLabel != null)
                perfHudToggleLabel.text = _hudVisible ? "Perf HUD: On" : "Perf HUD: Off";
            if (perfHud != null)
            {
                perfHud.SetVisible(_hudVisible);
                if (_lastState != null)
                    perfHud.Render(_lastState);
            }
            Send(CommandKind.TogglePerfHud, CommandPhase.Immediate, "perfhud", _hudVisible);
        }

        private void CopySystemInfo()
        {
            if (string.IsNullOrEmpty(_sysInfoCopy))
                return;
            GUIUtility.systemCopyBuffer = _sysInfoCopy;
            if (toast != null)
                toast.Show("已复制系统信息");
        }

        private void RequestExport()
        {
            Send(CommandKind.ExportLogs, CommandPhase.Immediate, "export", null);
        }

        private void RequestExit()
        {
            if (confirmDialog != null)
            {
                confirmDialog.Open("退出游戏？", "将结束当前进程", () => Send(CommandKind.QuitGame, CommandPhase.Immediate, "quit", null));
            }
            else
            {
                Send(CommandKind.QuitGame, CommandPhase.Immediate, "quit", null);
            }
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
            return "FPS: " + FormatFloat(perf.Fps) + " (" + FormatFloat(perf.FrameMs) + " ms)\n" +
                   "Main Thread: " + main + " ms\n" +
                   "DC: " + FormatInt(perf.DrawCalls) + " · Batches: " + FormatInt(perf.Batches) + " · SetPass: " + FormatInt(perf.SetPassCalls) + "\n" +
                   "Tris: " + FormatInt(perf.Triangles) + " · Verts: " + FormatInt(perf.Vertices);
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

        private static string FormatFloat(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return "N/A";
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }
    }
}
