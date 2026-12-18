using UnityEngine;

namespace Glx.GraphicsDebug.UI
{
    public enum LayoutMode
    {
        LandscapeDrawer,
        PortraitSheet
    }

    public struct LayoutPlan
    {
        public LayoutMode Mode;
        public bool Compact;
        public Vector2 SafeAnchorMin;
        public Vector2 SafeAnchorMax;
        public Vector2 PanelAnchorMin;
        public Vector2 PanelAnchorMax;
        public Vector2 PanelPivot;
        public Vector2 PanelAnchoredPosition;
        public Vector2 PanelSize;
        public float PanelMargin;
        public float MinTouch;
        public bool BottomSheet;
        public float TextScale;

        public bool IsPortrait
        {
            get { return Mode == LayoutMode.PortraitSheet; }
        }
    }
}
