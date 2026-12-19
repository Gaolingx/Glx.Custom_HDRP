using TMPro;
using UnityEngine;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class InspectorReadOnlyFieldView : InspectorFieldView
    {
        [SerializeField] private TMP_Text labelText;
        [SerializeField] private TMP_Text valueText;
        [SerializeField] private TMP_Text reasonText;

        public override void Bind(RpFieldViewState state, ICommandBus commands)
        {
            FieldId = state != null && state.Descriptor != null ? state.Descriptor.Id : null;
        }

        public override void Refresh(RpFieldViewState state, bool busy)
        {
            if (state == null || state.Descriptor == null)
                return;
            if (labelText != null)
                labelText.text = state.Descriptor.Label;
            if (valueText != null)
                valueText.text = RpValueFormatter.Format(state.Descriptor, state.Value);
            if (reasonText != null)
            {
                string reason = RpValueFormatter.LocalizeAvailability(state.Availability);
                reasonText.text = string.IsNullOrEmpty(reason) ? DebugLocalization.T("只读", "Read-only") : reason;
                reasonText.gameObject.SetActive(true);
            }
        }
    }
}
