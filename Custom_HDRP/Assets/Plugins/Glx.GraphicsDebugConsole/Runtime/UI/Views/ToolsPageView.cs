using System;
using System.Collections.Generic;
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
        [SerializeField] private TMP_Dropdown cameraDropdown;
        [SerializeField] private Button holdCameraButton;
        [SerializeField] private TMP_Text holdCameraLabel;
        [SerializeField] private Button screenshotButton;
        [SerializeField] private Button lodBiasToggleButton;
        [SerializeField] private TMP_Text lodBiasToggleLabel;
        [SerializeField] private Button lodCrossFadeToggleButton;
        [SerializeField] private TMP_Text lodCrossFadeToggleLabel;
        [SerializeField] private TMP_Dropdown mipLevelLimitDropdown;
        [SerializeField] private ResponsiveLayoutController layoutController;
        [SerializeField] private ConfirmDialogView confirmDialog;
        [SerializeField] private PerfHudView perfHud;
        [SerializeField] private ToastView toast;
        private IStateSource _states;
        private ICommandBus _commands;
        private DebugStateSnapshot _lastState;
        private string _sysInfoCopy = string.Empty;
        private bool _hudVisible;
        private bool _holdCamera;
        private bool _lodBiasOverride;
        private bool _lodCrossFade;
        private bool _updatingMipLevelLimit;
        private float _cameraRefreshAt;
        private Camera[] _cameras = Array.Empty<Camera>();
        private CameraToolsService _cameraTools;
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

        public void ConfigureCameraTools(CameraToolsService service)
        {
            if (_cameraTools != null)
                _cameraTools.CaptureCompleted -= HandleCaptureCompleted;
            _cameraTools = service;
            if (_cameraTools != null)
                _cameraTools.CaptureCompleted += HandleCaptureCompleted;
            RefreshCameras();
        }

        private void Awake()
        {
            Wire();
            EnsureMipLevelLimitOptions();
        }

        private void OnEnable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            DebugLocalization.LanguageChanged += HandleLanguageChanged;
            UpdateHudButtonLabel();
            UpdateHoldCameraLabel();
            UpdateLodBiasButtonLabel();
            UpdateLodCrossFadeButtonLabel();
            EnsureMipLevelLimitOptions();
            RefreshCameras();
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
            if (_cameraTools != null)
                _cameraTools.CaptureCompleted -= HandleCaptureCompleted;
        }

        private void Update()
        {
            if (Time.unscaledTime >= _cameraRefreshAt)
                RefreshCameras();
        }

        private void HandleLanguageChanged()
        {
            UpdateHudButtonLabel();
            UpdateLodBiasButtonLabel();
            UpdateLodCrossFadeButtonLabel();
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
            if (cameraDropdown != null)
                cameraDropdown.onValueChanged.AddListener(HandleCameraSelectionChanged);
            if (holdCameraButton != null)
                holdCameraButton.onClick.AddListener(ToggleHoldCamera);
            if (screenshotButton != null)
                screenshotButton.onClick.AddListener(CaptureScreenshot);
            if (lodBiasToggleButton != null)
                lodBiasToggleButton.onClick.AddListener(ToggleLodBias);
            if (lodCrossFadeToggleButton != null)
                lodCrossFadeToggleButton.onClick.AddListener(ToggleLodCrossFade);
            if (mipLevelLimitDropdown != null)
                mipLevelLimitDropdown.onValueChanged.AddListener(HandleMipLevelLimitChanged);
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
            if (state.RenderOptions != null)
            {
                _lodBiasOverride = state.RenderOptions.GlobalMaterialMipBiasOverride;
                _lodCrossFade = state.RenderOptions.LodCrossFade;
                UpdateLodBiasButtonLabel();
                UpdateLodCrossFadeButtonLabel();
                UpdateMipLevelLimitDropdown(state.RenderOptions.TextureMipmapLimit);
            }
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

        private void RefreshCameras()
        {
            _cameraRefreshAt = Time.unscaledTime + 1f;
            Camera selected = GetSelectedCamera();
            _cameras = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            if (cameraDropdown == null)
                return;

            cameraDropdown.ClearOptions();
            var options = new System.Collections.Generic.List<TMP_Dropdown.OptionData>(_cameras.Length);
            int selectedIndex = -1;
            for (int i = 0; i < _cameras.Length; i++)
            {
                Camera camera = _cameras[i];
                options.Add(new TMP_Dropdown.OptionData(camera.name + " [" + camera.GetInstanceID() + "]"));
                if (camera == selected)
                    selectedIndex = i;
            }

            cameraDropdown.AddOptions(options);
            if (selectedIndex < 0 && _cameras.Length > 0)
                selectedIndex = 0;
            cameraDropdown.SetValueWithoutNotify(selectedIndex < 0 ? 0 : selectedIndex);
            cameraDropdown.interactable = _cameras.Length > 0;
            cameraDropdown.RefreshShownValue();

            if (_holdCamera && selectedIndex < 0)
            {
                _holdCamera = false;
                if (_cameraTools != null)
                    _cameraTools.SetHold(null, false);
                UpdateHoldCameraLabel();
            }
        }

        private Camera GetSelectedCamera()
        {
            if (cameraDropdown == null || _cameras == null || _cameras.Length == 0)
                return null;
            int index = cameraDropdown.value;
            return index >= 0 && index < _cameras.Length ? _cameras[index] : null;
        }

        private void HandleCameraSelectionChanged(int index)
        {
            if (_holdCamera && _cameraTools != null)
                _cameraTools.SetHold(GetSelectedCamera(), true);
        }

        private void ToggleHoldCamera()
        {
            Camera camera = GetSelectedCamera();
            if (camera == null || _cameraTools == null)
            {
                if (toast != null)
                    toast.Show(DebugLocalization.T("没有可用相机", "No camera available"));
                return;
            }

            _holdCamera = !_holdCamera;
            _cameraTools.SetHold(camera, _holdCamera);
            UpdateHoldCameraLabel();
        }

        private void UpdateHoldCameraLabel()
        {
            if (holdCameraLabel != null)
                holdCameraLabel.text = _holdCamera
                    ? DebugLocalization.T("Hold Camera: 开", "Hold Camera: On")
                    : DebugLocalization.T("Hold Camera: 关", "Hold Camera: Off");
        }

        private void ToggleLodBias()
        {
            _lodBiasOverride = !_lodBiasOverride;
            UpdateLodBiasButtonLabel();
            Send(CommandKind.SetGlobalMaterialMipBiasOverride, CommandPhase.Immediate, "mipbias", _lodBiasOverride);
        }

        private void UpdateLodBiasButtonLabel()
        {
            if (lodBiasToggleLabel != null)
                lodBiasToggleLabel.text = _lodBiasOverride
                    ? DebugLocalization.T("LOD Bias: 开", "LOD Bias: On")
                    : DebugLocalization.T("LOD Bias: 关", "LOD Bias: Off");
        }

        private void ToggleLodCrossFade()
        {
            _lodCrossFade = !_lodCrossFade;
            UpdateLodCrossFadeButtonLabel();
            Send(CommandKind.SetLodCrossFade, CommandPhase.Immediate, "crossfade", _lodCrossFade);
        }

        private void UpdateLodCrossFadeButtonLabel()
        {
            if (lodCrossFadeToggleLabel != null)
                lodCrossFadeToggleLabel.text = _lodCrossFade
                    ? DebugLocalization.T("LOD Crossfade: 开", "LOD Crossfade: On")
                    : DebugLocalization.T("LOD Crossfade: 关", "LOD Crossfade: Off");
        }

        private void EnsureMipLevelLimitOptions()
        {
            if (mipLevelLimitDropdown == null)
                return;
            int expectedCount = RenderOptionsSnapshot.MaxTextureMipmapLimit + 1;
            if (mipLevelLimitDropdown.options.Count == expectedCount)
                return;
            mipLevelLimitDropdown.ClearOptions();
            var options = new List<TMP_Dropdown.OptionData>(expectedCount);
            for (int i = 0; i < expectedCount; i++)
                options.Add(new TMP_Dropdown.OptionData(FormatMipLevelLimit(i)));
            mipLevelLimitDropdown.AddOptions(options);
            mipLevelLimitDropdown.RefreshShownValue();
        }

        private static string FormatMipLevelLimit(int limit)
        {
            if (limit <= 0)
                return "0 (1x)";
            return limit.ToString(CultureInfo.InvariantCulture) + " (1/" + (1 << limit).ToString(CultureInfo.InvariantCulture) + ")";
        }

        private void UpdateMipLevelLimitDropdown(int limit)
        {
            if (mipLevelLimitDropdown == null)
                return;
            EnsureMipLevelLimitOptions();
            int clamped = Mathf.Clamp(limit, 0, RenderOptionsSnapshot.MaxTextureMipmapLimit);
            _updatingMipLevelLimit = true;
            mipLevelLimitDropdown.SetValueWithoutNotify(clamped);
            mipLevelLimitDropdown.RefreshShownValue();
            _updatingMipLevelLimit = false;
        }

        private void HandleMipLevelLimitChanged(int index)
        {
            if (_updatingMipLevelLimit || mipLevelLimitDropdown == null)
                return;
            int clamped = Mathf.Clamp(index, 0, RenderOptionsSnapshot.MaxTextureMipmapLimit);
            Send(CommandKind.SetTextureMipmapLimit, CommandPhase.Immediate, "miplimit", clamped);
        }

        private void CaptureScreenshot()
        {
            Camera camera = GetSelectedCamera();
            if (camera == null || _cameraTools == null || !_cameraTools.Capture(camera))
            {
                if (toast != null)
                    toast.Show(DebugLocalization.T("截图失败：相机不可用或正在截图", "Screenshot failed: camera unavailable or capture in progress"));
            }
        }

        private void HandleCaptureCompleted(bool success, string message)
        {
            if (toast == null)
                return;
            toast.Show(success
                ? DebugLocalization.T("截图已保存：", "Screenshot saved: ") + message
                : DebugLocalization.T("截图失败：", "Screenshot failed: ") + message);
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
                   "Main Thread: " + main + " ms · Render Thread: " + renderThread + " ms\n" +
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
