using System.Globalization;
using TMPro;
using UnityEngine;
using Glx.GraphicsDebug.Core;

namespace Glx.GraphicsDebug.UI
{
    public sealed class PerfHudView : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private TMP_Text itemsText;
        private bool _visible;

        public bool IsVisible
        {
            get { return _visible; }
        }

        public void SetVisible(bool visible)
        {
            _visible = visible;
            if (group == null)
                group = GetComponent<CanvasGroup>();
            if (group != null)
            {
                group.alpha = visible ? 1f : 0f;
                group.interactable = false;
                group.blocksRaycasts = false;
            }
            gameObject.SetActive(visible);
        }

        public void Render(DebugStateSnapshot state)
        {
            if (!_visible || itemsText == null)
                return;
            if (state == null || state.Perf == null)
            {
                itemsText.text = "FPS N/A · DC - · Batches - · Tris - · Mem -";
                return;
            }
            PerfSnapshot perf = state.Perf;
            int memoryMb = state.SysInfo != null ? (int)state.SysInfo.SystemMemoryMb : -1;
            itemsText.text = "FPS " + FormatFloat(perf.Fps) + " (" + FormatFloat(perf.FrameMs) + "ms)" +
                             " · DC " + FormatInt(perf.DrawCalls) +
                             " · Batches " + FormatInt(perf.Batches) +
                             " · Tris " + FormatCount(perf.Triangles) +
                             " · Mem " + (memoryMb < 0 ? "N/A" : memoryMb + "MB");
        }

        private static string FormatFloat(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return "N/A";
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string FormatInt(int value)
        {
            return value < 0 ? "N/A" : value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatCount(int value)
        {
            if (value < 0)
                return "N/A";
            if (value >= 1000000)
                return (value / 1000000f).ToString("0.0", CultureInfo.InvariantCulture) + "M";
            if (value >= 1000)
                return (value / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + "K";
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
