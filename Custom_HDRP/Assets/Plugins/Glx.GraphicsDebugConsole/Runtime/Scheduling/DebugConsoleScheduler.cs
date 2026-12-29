using System;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;
using Glx.GraphicsDebug.Runtime.Catalog;
using UnityEngine;

namespace Glx.GraphicsDebug.Runtime.Scheduling
{
    public sealed class DebugConsoleScheduler : MonoBehaviour, IImmediateCommandHandler, IStateInvalidationSink
    {
        private DebugSchedulerCore _core;
        private QualitySettingsBackend _quality;
        private DisplayBackend _display;
        private HdrpPipelineBackend _pipeline;
        private VolumeBackend _volumes;
        private RenderDebugBackend _renderDebug;
        private DebugStateBuilder _stateBuilder;
        private PerfSampler _perfSampler;
        private SystemInfoProvider _systemInfoProvider;
        private LogExportService _logExportService;
        private QuitService _quitService;
        private RuntimeSessionBaseline _baseline;
        private bool _installed;
        private bool _stateDirty;
        private bool _hudVisible;
        private bool _perfSamplingRequested;
        private bool _panelExpanded;
        private bool _hasPublished;
        private SchedulerState _lastPublishedState;
        private bool _lastPublishedBusy;
        private string _exportStatus = string.Empty;

        public SchedulerState State => _core != null ? _core.State : SchedulerState.Suspended;
        public DebugStateSnapshot CurrentState { get; private set; }
        public bool IsBusy => _core != null && _core.IsBusy;
        public int PendingCommandCount => _core != null ? _core.PendingCommandCount : 0;
        public event Action<DebugStateSnapshot> StateChanged;
        public event Action<string> Warning;

        public void Install(FeatureCoverageAsset coverage = null)
        {
            if (_installed)
                return;

            _quality = new QualitySettingsBackend(message => Warn(message));
            _display = new DisplayBackend(() => Time.frameCount, message => Warn(message));
            _pipeline = new HdrpPipelineBackend(coverage, message => Warn(message), _quality);
            _volumes = new VolumeBackend(message => Warn(message));
            _volumes.ScanningEnabled = false;
            _renderDebug = new RenderDebugBackend(message => Warn(message));
            _systemInfoProvider = new SystemInfoProvider();
            _perfSampler = new PerfSampler();
            _logExportService = new LogExportService(_systemInfoProvider);
            _quitService = new QuitService();
            _baseline = new RuntimeSessionBaseline(
                QualitySettings.GetQualityLevel(),
                Application.targetFrameRate,
                QualitySettings.vSyncCount);
            _stateBuilder = new DebugStateBuilder(
                _quality,
                _display,
                _pipeline,
                coverage,
                _perfSampler,
                _systemInfoProvider,
                () => _exportStatus,
                _volumes,
                _renderDebug);
            _core = new DebugSchedulerCore(
                this,
                _display,
                _pipeline,
                new DebugSchedulerConfig
                {
                    DisplaySettleFrames = DisplayBackend.SettleFrames,
                    TimeoutFrames = HdrpPipelineBackend.DefaultTimeoutFrames,
                    StateRefreshInterval = 0.25f
                },
                null,
                this);
            _pipeline.CaptureSessionBaseline();
            _renderDebug.CaptureBaseline();
            _installed = true;
            _stateDirty = true;
            UpdatePeriodicRefresh();
            PublishState(true);
        }

        public void Enqueue(in DebugCommand command)
        {
            if (!_installed || _core == null)
                return;
            _core.Send(command);
        }

        private void LateUpdate()
        {
            Tick(Time.frameCount, Time.realtimeSinceStartup);
        }

        public void Tick(int frame)
        {
            Tick(frame, Time.realtimeSinceStartup);
        }

        public void Tick(int frame, float now)
        {
            if (!_installed || _core == null)
                return;

            _pipeline.SetCurrentFrame(frame);
            if (_perfSampler != null && _perfSampler.IsVisible)
                _perfSampler.Sample(Time.unscaledDeltaTime);
            _core.Tick(frame, now);
            if (_display != null && _display.IsSettling)
                _display.PollResolutionSettle();
            PublishState(false);
        }

        public void Shutdown()
        {
            if (!_installed)
                return;

            if (_core != null)
            {
                _core.Suspend();
                _core.ClearPendingCommands();
            }
            if (_pipeline != null)
                _pipeline.RestoreAll(Time.frameCount);
            if (_volumes != null)
                _volumes.RestoreAll();
            if (_baseline.IsValid)
            {
                _baseline.Restore(
                    RestoreQualityIndex,
                    value => { Application.targetFrameRate = value; },
                    value => { QualitySettings.vSyncCount = value; });
            }
            if (_renderDebug != null)
                _renderDebug.RestoreBaseline();
            if (_perfSampler != null)
                _perfSampler.Dispose();
            if (_logExportService != null)
                _logExportService.Dispose();

            _core = null;
            _quality = null;
            _display = null;
            _pipeline = null;
            _volumes = null;
            _renderDebug = null;
            _stateBuilder = null;
            _perfSampler = null;
            _systemInfoProvider = null;
            _logExportService = null;
            _quitService = null;
            _baseline = default(RuntimeSessionBaseline);
            _installed = false;
            _stateDirty = false;
            _hudVisible = false;
            _perfSamplingRequested = false;
            _panelExpanded = false;
            _hasPublished = false;
            _lastPublishedState = SchedulerState.Idle;
            _lastPublishedBusy = false;
            _exportStatus = string.Empty;
            CurrentState = null;
        }

        public void Apply(DebugCommand command)
        {
            switch (command.Kind)
            {
                case CommandKind.SetTargetFrameRate:
                    if (_display != null && command.Payload != null)
                        _display.SetTargetFrameRate(Convert.ToInt32(command.Payload));
                    break;
                case CommandKind.SetVSync:
                    if (_display != null && command.Payload != null)
                        _display.SetVSync(Convert.ToInt32(command.Payload));
                    break;
                case CommandKind.TogglePerfHud:
                    bool visible = command.Payload is bool ? (bool)command.Payload : !_hudVisible;
                    SetPerfVisible(visible);
                    break;
                case CommandKind.SetPanelExpanded:
                    _panelExpanded = command.Payload is bool && (bool)command.Payload;
                    UpdatePeriodicRefresh();
                    break;
                case CommandKind.SetPerfSampling:
                    _perfSamplingRequested = command.Payload is bool && (bool)command.Payload;
                    UpdatePerfSamplerVisibility();
                    UpdatePeriodicRefresh();
                    break;
                case CommandKind.ExportLogs:
                    ExportLogs();
                    break;
                case CommandKind.QuitGame:
                    if (_quitService != null)
                        _quitService.Quit(this);
                    break;
                case CommandKind.SetResolution:
                case CommandKind.SetFullScreenMode:
                    if (_display != null)
                        _display.Apply(new[] { command });
                    break;
                case CommandKind.EditVolumeField:
                    if (_volumes != null && command.Payload != null)
                        _volumes.ApplyEdit(command.Key, command.Payload);
                    break;
                case CommandKind.EditRpField:
                    if (_pipeline != null && command.Payload != null)
                        _pipeline.ApplyLiveField(command.Key, command.Payload);
                    break;
                case CommandKind.RestoreVolumeEdits:
                    if (_volumes != null)
                        _volumes.RestoreAll();
                    break;
                case CommandKind.SetVolumeScanning:
                    if (_volumes != null)
                        _volumes.ScanningEnabled = command.Payload is bool && (bool)command.Payload;
                    break;
                case CommandKind.SetGlobalMaterialMipBiasOverride:
                    if (_renderDebug != null && command.Payload is bool)
                        _renderDebug.SetGlobalMaterialMipBiasOverride((bool)command.Payload);
                    break;
                case CommandKind.SetLodCrossFade:
                    if (_renderDebug != null && command.Payload is bool)
                        _renderDebug.SetLodCrossFade((bool)command.Payload);
                    break;
                case CommandKind.SetTextureMipmapLimit:
                    if (_renderDebug != null && command.Payload != null)
                        _renderDebug.SetTextureMipmapLimit(Convert.ToInt32(command.Payload));
                    break;
            }
            _stateDirty = true;
        }

        public void SetPerfVisible(bool visible)
        {
            _hudVisible = visible;
            UpdatePerfSamplerVisibility();
            UpdatePeriodicRefresh();
            _stateDirty = true;
        }

        private void UpdatePerfSamplerVisibility()
        {
            if (_perfSampler != null)
                _perfSampler.SetVisible(_hudVisible || _perfSamplingRequested);
        }

        private void UpdatePeriodicRefresh()
        {
            if (_core == null)
                return;
            _core.SetPeriodicRefresh(_panelExpanded || _perfSamplingRequested || _hudVisible);
        }

        public ExportResult ExportLogs()
        {
            if (_logExportService == null)
                return ExportResult.Failed("Log export service is unavailable.");
            ExportResult result = _logExportService.Export();
            _exportStatus = result.Success ? "Exported: " + result.Path : "Export failed: " + result.Error;
            _stateDirty = true;
            return result;
        }

        public void Invalidate()
        {
            _stateDirty = true;
        }

        public void Warn(string message)
        {
            if (string.IsNullOrEmpty(message))
                return;
            string cleaned = message.StartsWith("[GraphicsDebugConsole]", StringComparison.Ordinal)
                ? message.Substring("[GraphicsDebugConsole]".Length).Trim()
                : message;
            Debug.Log("[GraphicsDebugConsole] " + cleaned);
            Warning?.Invoke(cleaned);
            _stateDirty = true;
        }

        private void PublishState(bool force)
        {
            if (_stateBuilder == null || _core == null)
                return;
            bool displaySettling = _display != null && _display.IsSettling;
            bool busy = _core.IsBusy || displaySettling;
            SchedulerState state = _core.State;
            if (!force && !_stateDirty && _hasPublished && state == _lastPublishedState && busy == _lastPublishedBusy)
                return;
            string reason = _core.IsBusy
                ? "Applying pipeline..."
                : (displaySettling ? "Applying display..." : string.Empty);
            DebugStateSnapshot next = _stateBuilder.Build(state, busy, reason);
            _hasPublished = true;
            _lastPublishedState = state;
            _lastPublishedBusy = busy;
            _stateDirty = false;
            if (force || !DebugStateSnapshot.AreEqual(CurrentState, next))
            {
                CurrentState = next;
                StateChanged?.Invoke(next);
            }
        }

        private void RestoreQualityIndex(int index)
        {
            try
            {
                QualitySettings.SetQualityLevel(index, true);
            }
            catch (Exception exception)
            {
                Debug.Log("[GraphicsDebugConsole] Quality baseline restore failed: " + exception.Message);
            }
        }

        private static void Log(string message)
        {
            Debug.Log("[GraphicsDebugConsole] " + message);
        }
    }
}
