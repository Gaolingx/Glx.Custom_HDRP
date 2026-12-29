using System;
using System.Collections.Generic;

namespace Glx.GraphicsDebug.Core
{
    public enum SchedulerState
    {
        Idle,
        PendingPipeline,
        Rebuilding,
        Verifying,
        Suspended
    }

    public enum RpValueKind
    {
        Bool,
        Int,
        Float,
        Enum,
        IntScalable,
        FloatScalable,
        BoolScalable,
        Vector2,
        Vector3,
        Vector4,
        Color
    }

    [Serializable]
    public struct RpVectorValue : IEquatable<RpVectorValue>
    {
        public int Dimensions;
        public float X;
        public float Y;
        public float Z;
        public float W;

        public RpVectorValue(float x, float y) : this(x, y, 0f, 0f)
        {
            Dimensions = 2;
        }

        public RpVectorValue(float x, float y, float z) : this(x, y, z, 0f)
        {
            Dimensions = 3;
        }

        public RpVectorValue(float x, float y, float z, float w)
        {
            Dimensions = 4;
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public bool Equals(RpVectorValue other)
        {
            return Dimensions == other.Dimensions && X.Equals(other.X) && Y.Equals(other.Y) &&
                   Z.Equals(other.Z) && W.Equals(other.W);
        }

        public override bool Equals(object obj) { return obj is RpVectorValue && Equals((RpVectorValue)obj); }
        public override int GetHashCode() { return ((((Dimensions * 397) ^ X.GetHashCode()) * 397 ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode()) * 397 ^ W.GetHashCode(); }

        public static int ComponentCount(RpValueKind kind)
        {
            switch (kind)
            {
                case RpValueKind.Vector2: return 2;
                case RpValueKind.Vector3: return 3;
                case RpValueKind.Vector4:
                case RpValueKind.Color: return 4;
                default: return 0;
            }
        }

        public bool IsFinite
        {
            get
            {
                return !float.IsNaN(X) && !float.IsInfinity(X) && !float.IsNaN(Y) && !float.IsInfinity(Y) &&
                       !float.IsNaN(Z) && !float.IsInfinity(Z) && !float.IsNaN(W) && !float.IsInfinity(W);
            }
        }
    }

    public enum RpFieldAvailability
    {
        Available,
        DisabledByBuildCoverage,
        NotSupportedOnPipeline,
        ReadOnly
    }

    public sealed class RpFieldDescriptor
    {
        public string Id;
        public string GroupId;
        public string Label;
        public string Tooltip;
        public RpValueKind Kind;
        public bool RebuildRequired;
        public bool Editable = true;
        public string FeatureGate;
        public double Min;
        public double Max;
        public double Step;
        public string[] EnumNames;
        public int[] EnumValues;
        public CommandKind EditCommand = CommandKind.EditRpField;
        public CommandPhase EditPhase = CommandPhase.Pipeline;
        public string CommandKeyPrefix = "rp:";

        public int GetValueForOption(int optionIndex)
        {
            if (EnumValues != null)
                return EnumValues.Length == 0 ? 0 : EnumValues[System.Math.Max(0, System.Math.Min(EnumValues.Length - 1, optionIndex))];
            return optionIndex;
        }

        public int GetOptionForValue(object value)
        {
            int intValue = value == null ? 0 : System.Convert.ToInt32(value);
            if (EnumValues == null)
                return intValue;
            for (int i = 0; i < EnumValues.Length; i++)
            {
                if (EnumValues[i] == intValue)
                    return i;
            }
            return 0;
        }
    }

    public sealed class RpFieldEdit
    {
        public string FieldId;
        public object Value;
        public RpFieldAvailability Availability;

        public RpFieldEdit()
        {
        }

        public RpFieldEdit(string fieldId, object value)
        {
            FieldId = fieldId;
            Value = value;
            Availability = RpFieldAvailability.Available;
        }
    }

    public sealed class RpFieldViewState
    {
        public RpFieldDescriptor Descriptor;
        public object Value;
        public object PendingValue;
        public bool IsDirty;
        public RpFieldAvailability Availability;
        public string AvailabilityReason;
        public bool OverrideState;
        public bool ShowOverrideState;
    }

    public sealed class DisplaySnapshot : IEquatable<DisplaySnapshot>
    {
        public int TargetFrameRate;
        public int VSyncCount;
        public int Width;
        public int Height;
        public FullScreenModeValue FullScreenMode;
        public int RefreshRate;
        public IReadOnlyList<ResolutionValue> QuickResolutions;

        public static bool AreEqual(DisplaySnapshot left, DisplaySnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return left.TargetFrameRate == right.TargetFrameRate &&
                   left.VSyncCount == right.VSyncCount &&
                   left.Width == right.Width &&
                   left.Height == right.Height &&
                   left.FullScreenMode == right.FullScreenMode &&
                   left.RefreshRate == right.RefreshRate &&
                   ResolutionListsEqual(left.QuickResolutions, right.QuickResolutions);
        }

        public bool Equals(DisplaySnapshot other) { return AreEqual(this, other); }
        public override bool Equals(object obj) { return AreEqual(this, obj as DisplaySnapshot); }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 397 + TargetFrameRate;
                hash = hash * 397 + VSyncCount;
                hash = hash * 397 + Width;
                hash = hash * 397 + Height;
                hash = hash * 397 + (int)FullScreenMode;
                hash = hash * 397 + RefreshRate;
                hash = hash * 397 + (QuickResolutions == null ? 0 : 1);
                if (QuickResolutions != null)
                {
                    hash = hash * 397 + QuickResolutions.Count;
                    for (int i = 0; i < QuickResolutions.Count; ++i)
                    {
                        hash = hash * 397 + QuickResolutions[i].GetHashCode();
                    }
                }
                return hash;
            }
        }

        private static bool ResolutionListsEqual(IReadOnlyList<ResolutionValue> left, IReadOnlyList<ResolutionValue> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; ++i)
            {
                if (!left[i].Equals(right[i])) return false;
            }
            return true;
        }
    }

    public enum FullScreenModeValue
    {
        ExclusiveFullScreen,
        FullScreenWindow,
        MaximizedWindow,
        Windowed
    }

    public readonly struct ResolutionValue : IEquatable<ResolutionValue>
    {
        public int Width { get; }
        public int Height { get; }
        public int RefreshRate { get; }

        public ResolutionValue(int width, int height, int refreshRate = 0)
        {
            Width = width;
            Height = height;
            RefreshRate = refreshRate;
        }

        public bool Equals(ResolutionValue other) { return Width == other.Width && Height == other.Height && RefreshRate == other.RefreshRate; }
        public override bool Equals(object obj) { return obj is ResolutionValue && Equals((ResolutionValue)obj); }
        public override int GetHashCode() { return ((Width * 397) ^ Height) * 397 ^ RefreshRate; }
    }

    public sealed class PipelineSnapshot
    {
        public string AssetName;
        public int AssetId;
        public bool IsHdrp;
        public IReadOnlyList<RpFieldViewState> Groups;
        public bool AnyDirty;
        public bool AnyRebuildPending;
    }

    public sealed class PerfSnapshot
    {
        public float Fps;
        public float FrameMs;
        public float MainThreadMs;
        public float RenderThreadMs;
        public int DrawCalls;
        public int Batches;
        public int SavedByBatching;
        public int SetPassCalls;
        public int Triangles;
        public int Vertices;
        public int ShadowCasters;
        public int VisibleSkinnedMeshes;
        public int AnimationsPlaying;
        public int AnimatorsPlaying;
        public int ParticleCount;
        public int ParticleEmitterCount;
        public int ScreenWidth;
        public int ScreenHeight;
        public int RenderWidth;
        public int RenderHeight;
        public long UsedMemoryBytes;
        public long ReservedMemoryBytes;
        public float CpuLoadPercent;
        public float GpuLoadPercent;
    }

    public sealed class SystemInfoSnapshot
    {
        public string DeviceName;
        public string OperatingSystem;
        public string Processor;
        public string GraphicsDevice;
        public string GraphicsApi;
        public string Pipeline;
        public string UnityVersion;
        public long SystemMemoryMb;
        public long GraphicsMemoryMb;
    }

    public sealed class RenderOptionsSnapshot
    {
        public const int MaxTextureMipmapLimit = 8;

        public bool LodCrossFade;
        public bool GlobalMaterialMipBiasOverride;
        public int TextureMipmapLimit;

        public static bool AreEqual(RenderOptionsSnapshot left, RenderOptionsSnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return left.LodCrossFade == right.LodCrossFade &&
                   left.GlobalMaterialMipBiasOverride == right.GlobalMaterialMipBiasOverride &&
                   left.TextureMipmapLimit == right.TextureMipmapLimit;
        }
    }

    public sealed class DebugStateSnapshot
    {
        public bool Busy;
        public string BusyReason;
        public SchedulerState State;
        public IReadOnlyList<QualityPresetInfo> Presets;
        public int ActiveQualityIndex;
        public DisplaySnapshot Display;
        public PipelineSnapshot Pipeline;
        public VolumeSnapshot Volumes;
        public RenderOptionsSnapshot RenderOptions;
        public PerfSnapshot Perf;
        public SystemInfoSnapshot SysInfo;
        public string ExportStatus;

        public static bool AreEqual(DebugStateSnapshot left, DebugStateSnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return left.Busy == right.Busy &&
                   string.Equals(left.BusyReason, right.BusyReason, StringComparison.Ordinal) &&
                   left.State == right.State &&
                   left.ActiveQualityIndex == right.ActiveQualityIndex &&
                   string.Equals(left.ExportStatus, right.ExportStatus, StringComparison.Ordinal) &&
                   PresetListsEqual(left.Presets, right.Presets) &&
                   DisplaySnapshot.AreEqual(left.Display, right.Display) &&
                   PipelineSnapshotsEqual(left.Pipeline, right.Pipeline) &&
                   VolumeSnapshotsEqual(left.Volumes, right.Volumes) &&
                   RenderOptionsSnapshot.AreEqual(left.RenderOptions, right.RenderOptions) &&
                   PerfSnapshotsEqual(left.Perf, right.Perf) &&
                   SystemInfoSnapshotsEqual(left.SysInfo, right.SysInfo);
        }

        public bool ValueEquals(DebugStateSnapshot other) { return AreEqual(this, other); }

        private static bool PresetListsEqual(IReadOnlyList<QualityPresetInfo> left, IReadOnlyList<QualityPresetInfo> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; ++i)
            {
                QualityPresetInfo leftPreset = left[i];
                QualityPresetInfo rightPreset = right[i];
                if (ReferenceEquals(leftPreset, rightPreset)) continue;
                if (leftPreset == null || rightPreset == null ||
                    leftPreset.Type != rightPreset.Type ||
                    leftPreset.QualityIndex != rightPreset.QualityIndex ||
                    !string.Equals(leftPreset.QualityName, rightPreset.QualityName, StringComparison.Ordinal) ||
                    !string.Equals(leftPreset.RpAssetName, rightPreset.RpAssetName, StringComparison.Ordinal) ||
                    leftPreset.RpAssetInstanceId != rightPreset.RpAssetInstanceId ||
                    leftPreset.IsActive != rightPreset.IsActive ||
                    leftPreset.UsesDefaultAsset != rightPreset.UsesDefaultAsset)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool PipelineSnapshotsEqual(PipelineSnapshot left, PipelineSnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return string.Equals(left.AssetName, right.AssetName, StringComparison.Ordinal) &&
                   left.AssetId == right.AssetId &&
                   left.IsHdrp == right.IsHdrp &&
                   left.AnyDirty == right.AnyDirty &&
                   left.AnyRebuildPending == right.AnyRebuildPending &&
                   FieldViewStateListsEqual(left.Groups, right.Groups);
        }

        private static bool FieldViewStateListsEqual(IReadOnlyList<RpFieldViewState> left, IReadOnlyList<RpFieldViewState> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; ++i)
            {
                RpFieldViewState leftField = left[i];
                RpFieldViewState rightField = right[i];
                if (ReferenceEquals(leftField, rightField)) continue;
                if (leftField == null || rightField == null ||
                    !FieldDescriptorsEqual(leftField.Descriptor, rightField.Descriptor) ||
                    !object.Equals(leftField.Value, rightField.Value) ||
                    !object.Equals(leftField.PendingValue, rightField.PendingValue) ||
                    leftField.IsDirty != rightField.IsDirty ||
                    leftField.Availability != rightField.Availability ||
                    !string.Equals(leftField.AvailabilityReason, rightField.AvailabilityReason, StringComparison.Ordinal) ||
                    leftField.OverrideState != rightField.OverrideState ||
                    leftField.ShowOverrideState != rightField.ShowOverrideState)
                {
                    return false;
                }
            }
            return true;
        }

        private static bool VolumeSnapshotsEqual(VolumeSnapshot left, VolumeSnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            IReadOnlyList<VolumeItemViewState> leftItems = left.Volumes;
            IReadOnlyList<VolumeItemViewState> rightItems = right.Volumes;
            if (ReferenceEquals(leftItems, rightItems)) return true;
            if (leftItems == null || rightItems == null || leftItems.Count != rightItems.Count) return false;
            for (int i = 0; i < leftItems.Count; ++i)
            {
                VolumeItemViewState leftItem = leftItems[i];
                VolumeItemViewState rightItem = rightItems[i];
                if (ReferenceEquals(leftItem, rightItem)) continue;
                if (leftItem == null || rightItem == null ||
                    leftItem.InstanceId != rightItem.InstanceId ||
                    !string.Equals(leftItem.Name, rightItem.Name, StringComparison.Ordinal) ||
                    !string.Equals(leftItem.HierarchyPath, rightItem.HierarchyPath, StringComparison.Ordinal) ||
                    leftItem.GameObjectActive != rightItem.GameObjectActive ||
                    leftItem.Enabled != rightItem.Enabled ||
                    leftItem.IsGlobal != rightItem.IsGlobal ||
                    !FloatEquals(leftItem.Weight, rightItem.Weight) ||
                    !FloatEquals(leftItem.Priority, rightItem.Priority) ||
                    !FloatEquals(leftItem.BlendDistance, rightItem.BlendDistance) ||
                    !string.Equals(leftItem.ProfileName, rightItem.ProfileName, StringComparison.Ordinal) ||
                    leftItem.UsesRuntimeProfile != rightItem.UsesRuntimeProfile ||
                    leftItem.Modified != rightItem.Modified ||
                    !FieldViewStateListsEqual(leftItem.PropertyFields, rightItem.PropertyFields) ||
                    !VolumeFeatureListsEqual(leftItem.Features, rightItem.Features))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool VolumeFeatureListsEqual(IReadOnlyList<VolumeFeatureViewState> left, IReadOnlyList<VolumeFeatureViewState> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; ++i)
            {
                VolumeFeatureViewState leftFeature = left[i];
                VolumeFeatureViewState rightFeature = right[i];
                if (ReferenceEquals(leftFeature, rightFeature)) continue;
                if (leftFeature == null || rightFeature == null ||
                    !string.Equals(leftFeature.TypeName, rightFeature.TypeName, StringComparison.Ordinal) ||
                    !string.Equals(leftFeature.DisplayName, rightFeature.DisplayName, StringComparison.Ordinal) ||
                    leftFeature.Active != rightFeature.Active ||
                    leftFeature.Modified != rightFeature.Modified ||
                    !FieldViewStateListsEqual(leftFeature.Fields, rightFeature.Fields))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool FieldDescriptorsEqual(RpFieldDescriptor left, RpFieldDescriptor right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return string.Equals(left.Id, right.Id, StringComparison.Ordinal) &&
                   string.Equals(left.GroupId, right.GroupId, StringComparison.Ordinal) &&
                   string.Equals(left.Label, right.Label, StringComparison.Ordinal) &&
                   string.Equals(left.Tooltip, right.Tooltip, StringComparison.Ordinal) &&
                   left.Kind == right.Kind &&
                   left.RebuildRequired == right.RebuildRequired &&
                   string.Equals(left.FeatureGate, right.FeatureGate, StringComparison.Ordinal) &&
                   left.Min == right.Min &&
                   left.Max == right.Max &&
                   left.Step == right.Step &&
                   left.EditCommand == right.EditCommand &&
                   left.EditPhase == right.EditPhase &&
                   string.Equals(left.CommandKeyPrefix, right.CommandKeyPrefix, StringComparison.Ordinal) &&
                   StringListsEqual(left.EnumNames, right.EnumNames) &&
                   IntListsEqual(left.EnumValues, right.EnumValues);
        }

        private static bool IntListsEqual(IReadOnlyList<int> left, IReadOnlyList<int> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; ++i)
            {
                if (left[i] != right[i]) return false;
            }
            return true;
        }

        private static bool StringListsEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; ++i)
            {
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static bool PerfSnapshotsEqual(PerfSnapshot left, PerfSnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return FloatEquals(left.Fps, right.Fps) &&
                   FloatEquals(left.FrameMs, right.FrameMs) &&
                   FloatEquals(left.MainThreadMs, right.MainThreadMs) &&
                   FloatEquals(left.RenderThreadMs, right.RenderThreadMs) &&
                   left.DrawCalls == right.DrawCalls &&
                   left.Batches == right.Batches &&
                   left.SavedByBatching == right.SavedByBatching &&
                   left.SetPassCalls == right.SetPassCalls &&
                   left.Triangles == right.Triangles &&
                   left.Vertices == right.Vertices &&
                   left.ShadowCasters == right.ShadowCasters &&
                   left.VisibleSkinnedMeshes == right.VisibleSkinnedMeshes &&
                   left.AnimationsPlaying == right.AnimationsPlaying &&
                   left.AnimatorsPlaying == right.AnimatorsPlaying &&
                   left.ParticleCount == right.ParticleCount &&
                   left.ParticleEmitterCount == right.ParticleEmitterCount &&
                   left.ScreenWidth == right.ScreenWidth &&
                   left.ScreenHeight == right.ScreenHeight &&
                   left.RenderWidth == right.RenderWidth &&
                   left.RenderHeight == right.RenderHeight &&
                   left.UsedMemoryBytes == right.UsedMemoryBytes &&
                   left.ReservedMemoryBytes == right.ReservedMemoryBytes &&
                   FloatEquals(left.CpuLoadPercent, right.CpuLoadPercent) &&
                   FloatEquals(left.GpuLoadPercent, right.GpuLoadPercent);
        }

        private static bool FloatEquals(float left, float right)
        {
            return (float.IsNaN(left) && float.IsNaN(right)) || left == right;
        }

        private static bool SystemInfoSnapshotsEqual(SystemInfoSnapshot left, SystemInfoSnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return string.Equals(left.DeviceName, right.DeviceName, StringComparison.Ordinal) &&
                   string.Equals(left.OperatingSystem, right.OperatingSystem, StringComparison.Ordinal) &&
                   string.Equals(left.Processor, right.Processor, StringComparison.Ordinal) &&
                   string.Equals(left.GraphicsDevice, right.GraphicsDevice, StringComparison.Ordinal) &&
                   string.Equals(left.GraphicsApi, right.GraphicsApi, StringComparison.Ordinal) &&
                   string.Equals(left.Pipeline, right.Pipeline, StringComparison.Ordinal) &&
                   string.Equals(left.UnityVersion, right.UnityVersion, StringComparison.Ordinal) &&
                   left.SystemMemoryMb == right.SystemMemoryMb &&
                   left.GraphicsMemoryMb == right.GraphicsMemoryMb;
        }
    }
}
