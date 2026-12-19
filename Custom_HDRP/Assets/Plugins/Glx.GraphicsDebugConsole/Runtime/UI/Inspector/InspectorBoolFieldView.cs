using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class InspectorBoolFieldView : InspectorFieldView
    {
        [SerializeField] private TMP_Text labelText;
        [SerializeField] private TMP_Text valueText;
        [SerializeField] private Button toggleButton;
        [SerializeField] private TMP_Text dirtyDot;
        [SerializeField] private TMP_Text reasonText;
        private ICommandBus _commands;
        private RpFieldDescriptor _descriptor;
        private string _commandKey;
        private bool _displayedValue;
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
            object displayed = DisplayedValue(state);
            _displayedValue = displayed is bool && (bool)displayed;
            if (labelText != null)
                labelText.text = DisplayLabel(state);
            if (valueText != null)
                valueText.text = _displayedValue ? "■" : "□";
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
            if (toggleButton != null)
                toggleButton.interactable = available;
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (toggleButton != null)
                toggleButton.onClick.AddListener(HandleToggle);
            _wired = true;
        }

        private void HandleToggle()
        {
            if (_commands == null || _descriptor == null || string.IsNullOrEmpty(_commandKey))
                return;
            _commands.Send(new DebugCommand(_descriptor.EditCommand, _descriptor.EditPhase, _commandKey, !_displayedValue));
        }
    }
}
