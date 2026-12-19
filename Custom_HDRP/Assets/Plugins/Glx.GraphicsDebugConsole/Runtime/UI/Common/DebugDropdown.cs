using TMPro;
using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public sealed class DebugDropdown : TMP_Dropdown
    {
        private const int PopupSortingOffset = 10;

        protected override GameObject CreateDropdownList(GameObject template)
        {
            GameObject list = base.CreateDropdownList(template);
            if (list == null)
                return null;
            Canvas listCanvas = list.GetComponent<Canvas>();
            Canvas rootCanvas = ResolveRootCanvas();
            if (listCanvas != null && rootCanvas != null)
                listCanvas.sortingOrder = rootCanvas.sortingOrder + PopupSortingOffset;
            return list;
        }

        private Canvas ResolveRootCanvas()
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            return canvas != null ? canvas.rootCanvas : null;
        }
    }
}
