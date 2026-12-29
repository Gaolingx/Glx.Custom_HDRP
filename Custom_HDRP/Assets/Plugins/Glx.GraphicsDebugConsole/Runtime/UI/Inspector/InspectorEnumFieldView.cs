using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class InspectorEnumFieldView : InspectorFieldView
    {
        [SerializeField] private TMP_Text labelText;
        [SerializeField] private TMP_Dropdown dropdown;
        [SerializeField] private TMP_Text dirtyDot;
        [SerializeField] private TMP_Text reasonText;
        private ICommandBus _commands;
        private RpFieldDescriptor _descriptor;
        private string _commandKey;
        private string[] _optionNames;
        private bool _updating;
        private bool _wired;

        private void Awake()
        {
            Wire();
        }

        private void OnEnable()
        {
            Wire();
        }

        public override void Bind(RpFieldViewState state, ICommandBus commands)
        {
            Wire();
            FieldId = state != null && state.Descriptor != null ? state.Descriptor.Id : null;
            _commands = commands;
        }

        public override void Refresh(RpFieldViewState state, bool busy)
        {
            if (state == null || state.Descriptor == null)
                return;
            Wire();
            _descriptor = state.Descriptor;
            _commandKey = BuildCommandKey(state);
            if (labelText != null)
                labelText.text = DisplayLabel(state);
            SyncOptions(state.Descriptor);
            object displayed = DisplayedValue(state);
            int selected = state.Descriptor.GetOptionForValue(displayed);
            int count = dropdown != null ? dropdown.options.Count : 0;
            if (count > 0)
                selected = Mathf.Clamp(selected, 0, count - 1);
            if (dropdown != null)
            {
                _updating = true;
                dropdown.SetValueWithoutNotify(selected);
                dropdown.RefreshShownValue();
                _updating = false;
            }
            if (dirtyDot != null)
            {
                dirtyDot.text = "●";
                dirtyDot.gameObject.SetActive(state.IsDirty);
            }
            string reason = RpValueFormatter.LocalizeAvailability(state.Availability);
            if (reasonText != null)
            {
                reasonText.text = reason;
                reasonText.gameObject.SetActive(!string.IsNullOrEmpty(reason));
            }
            bool available = state.Availability == RpFieldAvailability.Available && state.Descriptor.Editable && !busy;
            if (dropdown != null)
                dropdown.interactable = available;
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (dropdown != null)
                dropdown.onValueChanged.AddListener(HandleValueChanged);
            _wired = true;
        }

        private void SyncOptions(RpFieldDescriptor descriptor)
        {
            if (dropdown == null)
                return;
            string[] names = descriptor.EnumNames ?? new string[0];
            if (_optionNames != null && _optionNames.Length == names.Length)
            {
                bool same = true;
                for (int i = 0; i < names.Length; i++)
                {
                    if (!string.Equals(_optionNames[i], names[i], System.StringComparison.Ordinal))
                    {
                        same = false;
                        break;
                    }
                }
                if (same)
                    return;
            }
            _optionNames = names;
            dropdown.options.Clear();
            for (int i = 0; i < names.Length; i++)
                dropdown.options.Add(new TMP_Dropdown.OptionData(string.IsNullOrEmpty(names[i]) ? i.ToString() : names[i]));
            dropdown.RefreshShownValue();
        }

        private void HandleValueChanged(int index)
        {
            if (_updating || _commands == null || _descriptor == null || string.IsNullOrEmpty(FieldId))
                return;
            if (_descriptor.EnumNames != null && (index < 0 || index >= _descriptor.EnumNames.Length))
                return;
            _commands.Send(new DebugCommand(_descriptor.EditCommand, _descriptor.EditPhase, _commandKey, _descriptor.GetValueForOption(index)));
        }
    }
}
