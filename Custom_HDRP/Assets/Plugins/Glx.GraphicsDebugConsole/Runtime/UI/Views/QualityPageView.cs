using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class QualityPageView : MonoBehaviour
    {
        [SerializeField] private TMP_Text currentPresetText;
        [SerializeField] private TMP_Text currentAssetText;
        [SerializeField] private TMP_Text activePipelineText;
        [SerializeField] private TMP_Text profileText;
        [SerializeField] private RectTransform presetList;
        [SerializeField] private PresetRowView presetRowTemplate;
        private readonly List<PresetRowView> _rows = new List<PresetRowView>();
        private readonly List<string> _rowKeys = new List<string>();
        private IStateSource _states;
        private ICommandBus _commands;
        private DebugStateSnapshot _lastState;

        public void Bind(IStateSource states, ICommandBus commands)
        {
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

        private void OnEnable()
        {
            DebugLocalization.LanguageChanged -= HandleLanguageChanged;
            DebugLocalization.LanguageChanged += HandleLanguageChanged;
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
            if (_lastState != null)
                HandleStateChanged(_lastState);
        }

        private void HandleStateChanged(DebugStateSnapshot state)
        {
            if (state == null)
                return;
            _lastState = state;
            RenderSummary(state);
            RenderPresets(state);
        }

        private void RenderSummary(DebugStateSnapshot state)
        {
            IReadOnlyList<QualityPresetInfo> presets = state.Presets;
            QualityPresetInfo active = null;
            if (presets != null)
            {
                for (int i = 0; i < presets.Count; i++)
                {
                    if (presets[i] != null && presets[i].IsActive)
                    {
                        active = presets[i];
                        break;
                    }
                }
            }

            if (currentPresetText != null)
            {
                currentPresetText.text = active != null
                    ? DebugLocalization.T("当前预设: ", "Current Preset: ") + active.QualityName + " [" + active.Type + "]"
                    : DebugLocalization.T("当前预设: N/A", "Current Preset: N/A");
            }
            if (currentAssetText != null)
                currentAssetText.text = DebugLocalization.T("绑定资产: ", "Bound Asset: ") + (active != null ? active.RpAssetName : "N/A");
            if (activePipelineText != null)
            {
                string pipeline = state.SysInfo != null && !string.IsNullOrEmpty(state.SysInfo.Pipeline)
                    ? state.SysInfo.Pipeline
                    : (state.Pipeline != null && !string.IsNullOrEmpty(state.Pipeline.AssetName) ? state.Pipeline.AssetName : "N/A");
                activePipelineText.text = DebugLocalization.T("生效管线: ", "Active Pipeline: ") + pipeline;
            }
            if (profileText != null && state.Display != null)
            {
                profileText.text = DebugLocalization.T("目标帧率 ", "Target FPS ") + state.Display.TargetFrameRate + " · VSync " + state.Display.VSyncCount +
                                   " · " + state.Display.Width + "x" + state.Display.Height;
            }
        }

        private void RenderPresets(DebugStateSnapshot state)
        {
            if (presetList == null || presetRowTemplate == null)
                return;
            IReadOnlyList<QualityPresetInfo> presets = state.Presets;
            int count = presets != null ? presets.Count : 0;
            bool rebuild = _rows.Count != count;
            if (!rebuild)
            {
                for (int i = 0; i < count; i++)
                {
                    string key = BuildKey(presets[i], i);
                    if (!string.Equals(key, _rowKeys[i], System.StringComparison.Ordinal))
                    {
                        rebuild = true;
                        break;
                    }
                }
            }

            if (rebuild)
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    if (_rows[i] != null)
                        Destroy(_rows[i].gameObject);
                }
                _rows.Clear();
                _rowKeys.Clear();
                for (int i = 0; i < count; i++)
                {
                    PresetRowView row = Instantiate(presetRowTemplate, presetList);
                    row.gameObject.name = "PresetRow" + i;
                    row.gameObject.SetActive(true);
                    _rows.Add(row);
                    _rowKeys.Add(BuildKey(presets[i], i));
                }
            }

            for (int i = 0; i < _rows.Count && i < count; i++)
            {
                QualityPresetInfo preset = presets[i];
                int index = preset != null ? preset.QualityIndex : i;
                _rows[i].Render(preset, () => SendSwitch(index));
            }
        }

        private void SendSwitch(int qualityIndex)
        {
            if (_commands == null)
                return;
            _commands.Send(new DebugCommand(CommandKind.SwitchQualityPreset, CommandPhase.Pipeline, "preset", qualityIndex));
        }

        private static string BuildKey(QualityPresetInfo preset, int index)
        {
            if (preset == null)
                return "null:" + index;
            return preset.QualityIndex + "|" + preset.QualityName + "|" + preset.RpAssetName + "|" + preset.IsActive;
        }
    }
}
