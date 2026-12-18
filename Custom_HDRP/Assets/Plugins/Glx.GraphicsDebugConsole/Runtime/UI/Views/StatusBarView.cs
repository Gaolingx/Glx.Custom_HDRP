using TMPro;
using UnityEngine;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class StatusBarView : MonoBehaviour
    {
        [SerializeField] private TMP_Text statusText;
        [SerializeField] private TMP_Text busyIndicatorText;

        public void Render(DebugStateSnapshot state)
        {
            if (statusText != null)
            {
                if (state == null)
                    statusText.text = "Idle · 就绪";
                else if (state.Busy)
                    statusText.text = "Busy · " + (string.IsNullOrEmpty(state.BusyReason) ? state.State.ToString() : state.BusyReason);
                else
                    statusText.text = "Idle · 就绪";
            }
            if (busyIndicatorText != null)
                busyIndicatorText.text = state == null ? string.Empty : state.State.ToString();
        }
    }
}
