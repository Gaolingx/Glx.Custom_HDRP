using System;

namespace Glx.GraphicsDebug.Core
{
    public sealed class VolumeSnapshot
    {
        public static readonly VolumeSnapshot Empty = new VolumeSnapshot { Volumes = Array.Empty<VolumeItemViewState>() };

        public System.Collections.Generic.IReadOnlyList<VolumeItemViewState> Volumes;
    }

    public sealed class VolumeItemViewState
    {
        public int InstanceId;
        public string Name;
        public string HierarchyPath;
        public bool GameObjectActive;
        public bool Enabled;
        public bool IsGlobal;
        public float Weight;
        public float Priority;
        public float BlendDistance;
        public string ProfileName;
        public bool UsesRuntimeProfile;
        public bool Modified;
        public System.Collections.Generic.IReadOnlyList<RpFieldViewState> PropertyFields;
        public System.Collections.Generic.IReadOnlyList<VolumeFeatureViewState> Features;
    }

    public sealed class VolumeFeatureViewState
    {
        public string TypeName;
        public string DisplayName;
        public bool Active;
        public bool Modified;
        public System.Collections.Generic.IReadOnlyList<RpFieldViewState> Fields;
    }
}
