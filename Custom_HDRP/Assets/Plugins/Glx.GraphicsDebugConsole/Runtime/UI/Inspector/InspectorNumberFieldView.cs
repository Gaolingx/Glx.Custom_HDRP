using System;
using System.Globalization;
using TMPro;
using UnityEngine;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class InspectorNumberFieldView : InspectorFieldView
    {
        [SerializeField] private TMP_Text labelText;
        [SerializeField] private TMP_InputField inputField;
        [SerializeField] private TMP_Text dirtyDot;
        [SerializeField] private TMP_Text reasonText;
        [SerializeField] private TMP_Text validationText;
        private ICommandBus _commands;
        private RpFieldDescriptor _descriptor;
        private string _commandKey;
        private object _displayedValue;
        private RpValueKind _contentKind = RpValueKind.Int;
        private string _pendingSubmitFieldId;
        private string _pendingSubmitText;
        private object _pendingSubmitValue;
        private string _validationMessage;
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
            _pendingSubmitFieldId = null;
            _pendingSubmitText = null;
            _pendingSubmitValue = null;
            SetValidation(null);
        }

        public override void Refresh(RpFieldViewState state, bool busy)
        {
            if (state == null || state.Descriptor == null)
                return;
            Wire();
            _descriptor = state.Descriptor;
            _commandKey = BuildCommandKey(state);
            _displayedValue = DisplayedValue(state);
            _pendingSubmitFieldId = null;
            _pendingSubmitText = null;
            _pendingSubmitValue = null;
            if (labelText != null)
            {
                string components = ComponentLabels(state.Descriptor.Kind);
                labelText.text = DisplayLabel(state) + (components != null ? " (" + components + ")" : string.Empty);
            }
            SyncContentType(state.Descriptor.Kind);
            if (inputField != null)
            {
                if (!inputField.isFocused)
                    inputField.text = RpValueFormatter.Format(state.Descriptor, _displayedValue);
                bool available = state.Availability == RpFieldAvailability.Available && state.Descriptor.Editable && !busy;
                inputField.interactable = available;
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
            SetValidation(_validationMessage);
        }

        private void Wire()
        {
            if (_wired)
                return;
            if (inputField != null)
            {
                inputField.onEndEdit.AddListener(HandleSubmit);
                inputField.onSubmit.AddListener(HandleSubmit);
            }
            _wired = true;
        }

        private void SyncContentType(RpValueKind kind)
        {
            if (inputField == null || kind == _contentKind)
                return;
            _contentKind = kind;
            bool integer = kind == RpValueKind.Int || kind == RpValueKind.Enum || kind == RpValueKind.IntScalable;
            bool vector = RpVectorValue.ComponentCount(kind) > 0;
            inputField.contentType = vector ? TMP_InputField.ContentType.Standard : integer ? TMP_InputField.ContentType.IntegerNumber : TMP_InputField.ContentType.DecimalNumber;
            inputField.characterLimit = vector ? 128 : integer ? 10 : 14;
        }

        private void HandleSubmit(string raw)
        {
            if (_commands == null || _descriptor == null || string.IsNullOrEmpty(FieldId) ||
                (inputField != null && !inputField.interactable))
                return;
            string text = raw != null ? raw.Trim() : string.Empty;
            if (string.Equals(_pendingSubmitFieldId, FieldId, StringComparison.Ordinal) &&
                string.Equals(_pendingSubmitText, text, StringComparison.Ordinal))
                return;

            bool integer = _descriptor.Kind == RpValueKind.Int || _descriptor.Kind == RpValueKind.Enum || _descriptor.Kind == RpValueKind.IntScalable;
            object next;
            if (RpVectorValue.ComponentCount(_descriptor.Kind) > 0)
            {
                RpVectorValue parsed;
                if (!RpValueFormatter.TryParseVector(_descriptor.Kind, text, out parsed))
                {
                    string components = ComponentLabels(_descriptor.Kind);
                    RejectInput(DebugLocalization.T("请输入逗号分隔的 " + components, "Enter comma-separated " + components));
                    return;
                }
                if (parsed.Equals(_displayedValue))
                {
                    AcceptInput(RpValueFormatter.Format(_descriptor, parsed));
                    return;
                }
                next = parsed;
            }
            else if (integer)
            {
                int parsed;
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    RejectInput(DebugLocalization.T("请输入有效整数", "Enter a valid integer"));
                    return;
                }
                if (!InRange(parsed))
                {
                    RejectInput(RangeMessage());
                    return;
                }
                if (parsed == RpValueFormatter.ToInt(_displayedValue))
                {
                    AcceptInput(RpValueFormatter.Format(_descriptor, parsed));
                    return;
                }
                next = parsed;
            }
            else
            {
                float parsed;
                if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ||
                    float.IsNaN(parsed) || float.IsInfinity(parsed))
                {
                    RejectInput(DebugLocalization.T("请输入有效数字", "Enter a valid number"));
                    return;
                }
                if (!InRange(parsed))
                {
                    RejectInput(RangeMessage());
                    return;
                }
                if (Math.Abs(parsed - RpValueFormatter.ToFloat(_displayedValue)) < 0.000001f)
                {
                    AcceptInput(RpValueFormatter.Format(_descriptor, parsed));
                    return;
                }
                next = parsed;
            }

            string formatted = RpValueFormatter.Format(_descriptor, next);
            if (string.Equals(_pendingSubmitFieldId, FieldId, StringComparison.Ordinal) &&
                object.Equals(_pendingSubmitValue, next))
            {
                AcceptInput(formatted);
                _pendingSubmitText = text;
                return;
            }
            AcceptInput(formatted);
            _pendingSubmitFieldId = FieldId;
            _pendingSubmitText = text;
            _pendingSubmitValue = next;
            _commands.Send(new DebugCommand(_descriptor.EditCommand, _descriptor.EditPhase, _commandKey, next));
        }

        private static string ComponentLabels(RpValueKind kind)
        {
            switch (kind)
            {
                case RpValueKind.Vector2: return "X, Y";
                case RpValueKind.Vector3: return "X, Y, Z";
                case RpValueKind.Vector4: return "X, Y, Z, W";
                case RpValueKind.Color: return "R, G, B, A";
                default: return null;
            }
        }

        private bool InRange(double value)
        {
            if (_descriptor == null || _descriptor.Max <= _descriptor.Min)
                return true;
            return value >= _descriptor.Min && value <= _descriptor.Max;
        }

        private string RangeMessage()
        {
            string min = FormatNumber(_descriptor.Min);
            string max = FormatNumber(_descriptor.Max);
            return DebugLocalization.T("超出范围 (" + min + "–" + max + ")", "Out of range (" + min + "–" + max + ")");
        }

        private static string FormatNumber(double value)
        {
            if (Math.Abs(value - Math.Round(value)) < 0.000001)
                return Math.Round(value).ToString(CultureInfo.InvariantCulture);
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private void RejectInput(string message)
        {
            SetValidation(message);
            if (inputField != null && _descriptor != null)
                inputField.text = RpValueFormatter.Format(_descriptor, _displayedValue);
        }

        private void AcceptInput(string formatted)
        {
            SetValidation(null);
            if (inputField != null)
                inputField.text = formatted;
        }

        private void SetValidation(string message)
        {
            _validationMessage = message;
            if (validationText == null)
                return;
            bool visible = !string.IsNullOrEmpty(message);
            validationText.text = visible ? message : string.Empty;
            validationText.gameObject.SetActive(visible);
        }
    }
}
