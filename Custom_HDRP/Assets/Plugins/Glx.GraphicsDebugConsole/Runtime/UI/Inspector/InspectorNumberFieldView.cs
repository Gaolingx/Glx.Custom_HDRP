using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class InspectorNumberFieldView : InspectorFieldView
    {
        [SerializeField] private TMP_Text labelText;
        [SerializeField] private TMP_Text valueText;
        [SerializeField] private Button minusButton;
        [SerializeField] private Button plusButton;
        [SerializeField] private TMP_Text dirtyDot;
        [SerializeField] private TMP_Text reasonText;
        private ICommandBus _commands;
        private RpFieldDescriptor _descriptor;
        private object _displayedValue;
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
            _displayedValue = DisplayedValue(state);
            if (labelText != null)
                labelText.text = state.Descriptor.Label;
            if (valueText != null)
                valueText.text = RpValueFormatter.Format(state.Descriptor, _displayedValue);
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
            if (minusButton != null)
                minusButton.interactable = available;
            if (plusButton != null)
                plusButton.interactable = available;
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (minusButton != null)
                minusButton.onClick.AddListener(() => Step(-1));
            if (plusButton != null)
                plusButton.onClick.AddListener(() => Step(1));
            _wired = true;
        }

        private void Step(int direction)
        {
            if (_commands == null || _descriptor == null || string.IsNullOrEmpty(FieldId))
                return;
            object next;
            switch (_descriptor.Kind)
            {
                case RpValueKind.Enum:
                {
                    int count = _descriptor.EnumNames != null ? _descriptor.EnumNames.Length : 0;
                    int current = RpValueFormatter.ToInt(_displayedValue);
                    int value = count > 0 ? ((current + direction) % count + count) % count : current + direction;
                    if (direction > 0 && current == count - 1)
                        value = 0;
                    else if (direction < 0 && current == 0 && count > 0)
                        value = count - 1;
                    next = value;
                    break;
                }
                case RpValueKind.Float:
                case RpValueKind.FloatScalable:
                {
                    double step = _descriptor.Step > 0 ? _descriptor.Step : 0.01;
                    double value = RpValueFormatter.ToFloat(_displayedValue) + direction * step;
                    if (_descriptor.Max > _descriptor.Min)
                        value = Math.Max(_descriptor.Min, Math.Min(_descriptor.Max, value));
                    next = (float)value;
                    break;
                }
                default:
                {
                    double step = _descriptor.Step > 0 ? _descriptor.Step : 1;
                    double value = RpValueFormatter.ToInt(_displayedValue) + direction * step;
                    if (_descriptor.Max > _descriptor.Min)
                        value = Math.Max(_descriptor.Min, Math.Min(_descriptor.Max, value));
                    next = (int)Math.Round(value);
                    break;
                }
            }
            _commands.Send(new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:" + FieldId, next));
        }
    }
}
