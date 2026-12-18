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
    }
}
