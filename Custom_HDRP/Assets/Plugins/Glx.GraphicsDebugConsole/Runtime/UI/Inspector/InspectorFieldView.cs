using Glx.GraphicsDebug.Core;
using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public abstract class InspectorFieldView : MonoBehaviour
    {
        public string FieldId { get; protected set; }

        public abstract void Bind(RpFieldViewState state, ICommandBus commands);

        public abstract void Refresh(RpFieldViewState state, bool busy);

        public virtual void Unbind()
        {
            FieldId = null;
        }

        protected static object DisplayedValue(RpFieldViewState state)
        {
            if (state == null)
                return null;
            return state.IsDirty && state.PendingValue != null ? state.PendingValue : state.Value;
        }

        protected static string DisplayLabel(RpFieldViewState state)
        {
            if (state == null || state.Descriptor == null)
                return string.Empty;
            if (!state.ShowOverrideState)
                return state.Descriptor.Label;
            return (state.OverrideState ? "● " : "○ ") + state.Descriptor.Label;
        }

        protected static string BuildCommandKey(RpFieldViewState state)
        {
            if (state == null || state.Descriptor == null)
                return string.Empty;
            string prefix = state.Descriptor.CommandKeyPrefix ?? "rp:";
            return prefix + state.Descriptor.Id;
        }
    }
}
