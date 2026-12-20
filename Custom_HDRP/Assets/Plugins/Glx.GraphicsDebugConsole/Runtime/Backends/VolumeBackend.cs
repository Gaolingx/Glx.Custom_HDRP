using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using Glx.GraphicsDebug.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Glx.GraphicsDebug.Runtime.Backends
{
    public sealed class VolumeBackend
    {
        private const string VolumePrefix = "vol:";

        private enum FieldTarget
        {
            VolumeProperty,
            ComponentActive,
            Parameter
        }

        private struct ParsedField
        {
            public int VolumeId;
            public FieldTarget Target;
            public string PropertyName;
            public string TypeName;
            public string ParameterPath;
        }

        private sealed class OriginalState
        {
            public Volume Volume;
            public bool Enabled;
            public bool IsGlobal;
            public float Priority;
            public float Weight;
            public float BlendDistance;
            public VolumeProfile InternalProfileBefore;
            public VolumeProfile RuntimeProfile;
        }

        private sealed class ParameterField
        {
            public string Path;
            public VolumeParameter Parameter;
        }

        private sealed class ParameterMeta
        {
            public RpValueKind Kind;
            public bool Editable;
            public Array EnumValues;
            public string[] EnumNames;
            public PropertyInfo ValueProperty;
            public FieldInfo MinField;
            public FieldInfo MaxField;
        }

        private readonly Dictionary<int, OriginalState> _modified = new Dictionary<int, OriginalState>();
        private readonly Dictionary<string, RpFieldDescriptor> _descriptorCache = new Dictionary<string, RpFieldDescriptor>(StringComparer.Ordinal);
        private readonly Dictionary<Type, ParameterMeta> _metaCache = new Dictionary<Type, ParameterMeta>();
        private readonly Action<string> _log;
        private readonly Func<IList<Volume>> _volumeProvider;

        public VolumeBackend(Action<string> log = null, Func<IList<Volume>> volumeProvider = null)
        {
            _log = log;
            _volumeProvider = volumeProvider;
            ScanningEnabled = true;
        }

        public bool ScanningEnabled { get; set; }

        public int ModifiedVolumeCount
        {
            get { return _modified.Count; }
        }

        public VolumeSnapshot BuildSnapshot()
        {
            if (!ScanningEnabled)
                return VolumeSnapshot.Empty;

            IList<Volume> source = CollectVolumes();
            var volumes = new List<Volume>(source != null ? source.Count : 0);
            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    Volume volume = source[i];
                    if (volume != null && volume.gameObject != null)
                        volumes.Add(volume);
                }
            }
            volumes.Sort(CompareVolumes);

            var items = new List<VolumeItemViewState>(volumes.Count);
            for (int i = 0; i < volumes.Count; i++)
                items.Add(BuildVolumeState(volumes[i]));
            return new VolumeSnapshot { Volumes = items };
        }

        public bool ApplyEdit(string fieldKey, object payload)
        {
            ParsedField parsed;
            if (!TryParseFieldId(fieldKey, out parsed))
                return Reject("Unknown volume field: " + fieldKey);
            Volume volume = FindVolume(parsed.VolumeId);
            if (volume == null)
                return Reject("Volume no longer exists: " + parsed.VolumeId);

            switch (parsed.Target)
            {
                case FieldTarget.VolumeProperty:
                    return ApplyProperty(volume, parsed.PropertyName, payload);
                case FieldTarget.ComponentActive:
                    return ApplyComponentActive(volume, parsed.TypeName, payload);
                case FieldTarget.Parameter:
                    return ApplyParameter(volume, parsed.TypeName, parsed.ParameterPath, payload);
                default:
                    return Reject("Unsupported volume field target: " + fieldKey);
            }
        }

        public void RestoreAll()
        {
            if (_modified.Count == 0)
                return;
            var states = new List<OriginalState>(_modified.Values);
            _modified.Clear();
            for (int i = 0; i < states.Count; i++)
            {
                OriginalState state = states[i];
                Volume volume = state.Volume;
                if (volume != null)
                {
                    if (state.RuntimeProfile != null && volume.HasInstantiatedProfile() && ReferenceEquals(volume.profile, state.RuntimeProfile))
                        volume.profile = state.InternalProfileBefore;
                    TrySetEnabled(volume, state.Enabled);
                    volume.isGlobal = state.IsGlobal;
                    volume.priority = state.Priority;
                    volume.weight = state.Weight;
                    volume.blendDistance = state.BlendDistance;
                }
                if (state.RuntimeProfile != null)
                    DestroyObject(state.RuntimeProfile);
            }
        }

        private IList<Volume> CollectVolumes()
        {
            if (_volumeProvider != null)
                return _volumeProvider();
            return UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        }

        private static int CompareVolumes(Volume left, Volume right)
        {
            string leftPath = BuildHierarchyPath(left.transform);
            string rightPath = BuildHierarchyPath(right.transform);
            int result = string.CompareOrdinal(leftPath, rightPath);
            if (result != 0)
                return result;
            return left.GetInstanceID().CompareTo(right.GetInstanceID());
        }

        private Volume FindVolume(int instanceId)
        {
            IList<Volume> volumes = CollectVolumes();
            if (volumes == null)
                return null;
            for (int i = 0; i < volumes.Count; i++)
            {
                Volume volume = volumes[i];
                if (volume != null && volume.GetInstanceID() == instanceId)
                    return volume;
            }
            return null;
        }

        private VolumeItemViewState BuildVolumeState(Volume volume)
        {
            int volumeId = volume.GetInstanceID();
            OriginalState original;
            _modified.TryGetValue(volumeId, out original);
            bool hasInternal = volume.HasInstantiatedProfile();
            VolumeProfile shared = volume.sharedProfile;
            VolumeProfile activeProfile = hasInternal ? volume.profile : shared;
            VolumeProfile baseline = original != null && original.InternalProfileBefore != null
                ? original.InternalProfileBefore
                : shared;
            bool compareProfile = activeProfile != null && baseline != null && !ReferenceEquals(activeProfile, baseline);

            var item = new VolumeItemViewState
            {
                InstanceId = volumeId,
                Name = volume.gameObject.name,
                HierarchyPath = BuildHierarchyPath(volume.transform),
                GameObjectActive = volume.gameObject.activeInHierarchy,
                Enabled = volume.enabled,
                IsGlobal = volume.isGlobal,
                Weight = volume.weight,
                Priority = volume.priority,
                BlendDistance = volume.blendDistance,
                ProfileName = activeProfile != null ? activeProfile.name : string.Empty,
                UsesRuntimeProfile = hasInternal,
                PropertyFields = BuildPropertyFields(volume, original),
                Features = BuildFeatures(volumeId, activeProfile, baseline, compareProfile)
            };

            bool modified = false;
            if (item.PropertyFields != null)
            {
                for (int i = 0; i < item.PropertyFields.Count; i++)
                {
                    if (item.PropertyFields[i] != null && item.PropertyFields[i].IsDirty)
                    {
                        modified = true;
                        break;
                    }
                }
            }
            if (!modified && item.Features != null)
            {
                for (int i = 0; i < item.Features.Count; i++)
                {
                    if (item.Features[i] != null && item.Features[i].Modified)
                    {
                        modified = true;
                        break;
                    }
                }
            }
            item.Modified = modified;
            return item;
        }

        private List<RpFieldViewState> BuildPropertyFields(Volume volume, OriginalState original)
        {
            int id = volume.GetInstanceID();
            var fields = new List<RpFieldViewState>(5);
            fields.Add(PropertyState(
                PropertyFieldId(id, "enabled"), "Enabled", RpValueKind.Bool, true, volume.enabled, 0, 1, 1,
                original != null && original.Enabled != volume.enabled));
            fields.Add(PropertyState(
                PropertyFieldId(id, "isGlobal"), "Global", RpValueKind.Bool, true, volume.isGlobal, 0, 1, 1,
                original != null && original.IsGlobal != volume.isGlobal));
            fields.Add(PropertyState(
                PropertyFieldId(id, "weight"), "Weight", RpValueKind.Float, false, volume.weight, 0, 1, 0.05,
                original != null && !Mathf.Approximately(original.Weight, volume.weight)));
            fields.Add(PropertyState(
                PropertyFieldId(id, "priority"), "Priority", RpValueKind.Float, false, volume.priority, -10000, 10000, 1,
                original != null && !Mathf.Approximately(original.Priority, volume.priority)));
            fields.Add(PropertyState(
                PropertyFieldId(id, "blendDistance"), "Blend Distance", RpValueKind.Float, false, volume.blendDistance, 0, 10000, 0.1,
                original != null && !Mathf.Approximately(original.BlendDistance, volume.blendDistance)));
            return fields;
        }

        private RpFieldViewState PropertyState(string fieldId, string label, RpValueKind kind, bool isBool, object value, double min, double max, double step, bool dirty)
        {
            RpFieldDescriptor descriptor;
            if (!_descriptorCache.TryGetValue(fieldId, out descriptor))
            {
                descriptor = new RpFieldDescriptor
                {
                    Id = fieldId,
                    GroupId = "Volume",
                    Label = label,
                    Tooltip = fieldId,
                    Kind = kind,
                    RebuildRequired = false,
                    Editable = true,
                    Min = min,
                    Max = max,
                    Step = step,
                    EditCommand = CommandKind.EditVolumeField,
                    EditPhase = CommandPhase.Immediate,
                    CommandKeyPrefix = string.Empty
                };
                _descriptorCache[fieldId] = descriptor;
            }
            return new RpFieldViewState
            {
                Descriptor = descriptor,
                Value = value,
                PendingValue = null,
                IsDirty = dirty,
                Availability = RpFieldAvailability.Available,
                AvailabilityReason = null
            };
        }

        private List<VolumeFeatureViewState> BuildFeatures(int volumeId, VolumeProfile activeProfile, VolumeProfile baseline, bool compareProfile)
        {
            var features = new List<VolumeFeatureViewState>();
            if (activeProfile == null || activeProfile.components == null)
                return features;

            for (int i = 0; i < activeProfile.components.Count; i++)
            {
                VolumeComponent component = activeProfile.components[i];
                if (component == null)
                    continue;
                Type componentType = component.GetType();
                string typeName = componentType.FullName ?? componentType.Name;
                VolumeComponent baselineComponent = compareProfile ? FindComponent(baseline, typeName) : null;
                bool activeDirty = compareProfile && (baselineComponent == null || component.active != baselineComponent.active);
                var fields = new List<RpFieldViewState>();
                fields.Add(new RpFieldViewState
                {
                    Descriptor = ActiveDescriptor(ComponentActiveFieldId(volumeId, typeName)),
                    Value = component.active,
                    PendingValue = null,
                    IsDirty = activeDirty,
                    Availability = RpFieldAvailability.Available,
                    AvailabilityReason = null
                });

                var parameters = new List<ParameterField>();
                CollectParameters(component, string.Empty, parameters, 0);
                bool featureModified = activeDirty;
                for (int p = 0; p < parameters.Count; p++)
                {
                    ParameterField parameterField = parameters[p];
                    VolumeParameter parameter = parameterField.Parameter;
                    ParameterMeta meta = ResolveMeta(parameter);
                    string fieldId = ParameterFieldId(volumeId, typeName, parameterField.Path);
                    object value = meta.Editable ? ReadValue(parameter, meta) : ReadUnsupportedValue(parameter, meta);
                    bool dirty = false;
                    if (compareProfile)
                    {
                        VolumeParameter baselineParameter = baselineComponent != null ? ResolveParameter(baselineComponent, parameterField.Path) : null;
                        dirty = baselineParameter == null || !ParameterValuesEqual(parameter, baselineParameter, meta);
                    }
                    featureModified |= dirty;
                    fields.Add(new RpFieldViewState
                    {
                        Descriptor = ParameterDescriptor(fieldId, meta, parameter, parameterField.Path),
                        Value = value,
                        PendingValue = null,
                        IsDirty = dirty,
                        Availability = meta.Editable ? RpFieldAvailability.Available : RpFieldAvailability.ReadOnly,
                        AvailabilityReason = meta.Editable ? null : "Read-only",
                        OverrideState = parameter.overrideState,
                        ShowOverrideState = true
                    });
                }

                features.Add(new VolumeFeatureViewState
                {
                    TypeName = typeName,
                    DisplayName = ResolveDisplayName(component),
                    Active = component.active,
                    Modified = featureModified,
                    Fields = fields
                });
            }
            return features;
        }

        private RpFieldDescriptor ActiveDescriptor(string fieldId)
        {
            RpFieldDescriptor descriptor;
            if (!_descriptorCache.TryGetValue(fieldId, out descriptor))
            {
                descriptor = new RpFieldDescriptor
                {
                    Id = fieldId,
                    GroupId = "Volume",
                    Label = "Active",
                    Tooltip = fieldId,
                    Kind = RpValueKind.Bool,
                    RebuildRequired = false,
                    Editable = true,
                    Min = 0,
                    Max = 1,
                    Step = 1,
                    EditCommand = CommandKind.EditVolumeField,
                    EditPhase = CommandPhase.Immediate,
                    CommandKeyPrefix = string.Empty
                };
                _descriptorCache[fieldId] = descriptor;
            }
            return descriptor;
        }

        private RpFieldDescriptor ParameterDescriptor(string fieldId, ParameterMeta meta, VolumeParameter parameter, string path)
        {
            RpFieldDescriptor descriptor;
            if (_descriptorCache.TryGetValue(fieldId, out descriptor))
                return descriptor;

            double min = 0;
            double max = 0;
            if (meta.Editable && meta.MinField != null && meta.MaxField != null)
            {
                try
                {
                    min = Convert.ToDouble(meta.MinField.GetValue(parameter), CultureInfo.InvariantCulture);
                    max = Convert.ToDouble(meta.MaxField.GetValue(parameter), CultureInfo.InvariantCulture);
                    if (max <= min)
                    {
                        min = 0;
                        max = 0;
                    }
                }
                catch
                {
                    min = 0;
                    max = 0;
                }
            }

            descriptor = new RpFieldDescriptor
            {
                Id = fieldId,
                GroupId = "Volume",
                Label = PrettyName(path),
                Tooltip = fieldId,
                Kind = meta.Editable ? meta.Kind : RpValueKind.Float,
                RebuildRequired = false,
                Editable = meta.Editable,
                Min = min,
                Max = max,
                Step = meta.Kind == RpValueKind.Float ? 0.01 : 1,
                EnumNames = meta.Editable ? meta.EnumNames : null,
                EditCommand = CommandKind.EditVolumeField,
                EditPhase = CommandPhase.Immediate,
                CommandKeyPrefix = string.Empty
            };
            _descriptorCache[fieldId] = descriptor;
            return descriptor;
        }

        private bool ApplyProperty(Volume volume, string propertyName, object payload)
        {
            switch (propertyName)
            {
                case "enabled":
                {
                    bool value;
                    if (!TryConvertBool(payload, out value))
                        return Reject("Invalid boolean for volume.enabled.");
                    EnsureOriginal(volume);
                    TrySetEnabled(volume, value);
                    return true;
                }
                case "isGlobal":
                {
                    bool value;
                    if (!TryConvertBool(payload, out value))
                        return Reject("Invalid boolean for volume.isGlobal.");
                    EnsureOriginal(volume);
                    volume.isGlobal = value;
                    return true;
                }
                case "weight":
                {
                    float value;
                    if (!TryConvertFloat(payload, out value))
                        return Reject("Invalid number for volume.weight.");
                    EnsureOriginal(volume);
                    volume.weight = Mathf.Clamp01(value);
                    return true;
                }
                case "priority":
                {
                    float value;
                    if (!TryConvertFloat(payload, out value))
                        return Reject("Invalid number for volume.priority.");
                    EnsureOriginal(volume);
                    volume.priority = Mathf.Clamp(value, -10000f, 10000f);
                    return true;
                }
                case "blendDistance":
                {
                    float value;
                    if (!TryConvertFloat(payload, out value))
                        return Reject("Invalid number for volume.blendDistance.");
                    EnsureOriginal(volume);
                    volume.blendDistance = Mathf.Clamp(value, 0f, 10000f);
                    return true;
                }
                default:
                    return Reject("Unknown volume property: " + propertyName);
            }
        }

        private bool ApplyComponentActive(Volume volume, string typeName, object payload)
        {
            bool value;
            if (!TryConvertBool(payload, out value))
                return Reject("Invalid boolean for component active state.");
            VolumeProfile source = GetActiveProfile(volume);
            if (source == null || FindComponent(source, typeName) == null)
                return Reject("Volume profile component not found: " + typeName);
            VolumeProfile profile = GetEditableProfile(volume);
            if (profile == null)
                return Reject("Volume has no profile to edit.");
            VolumeComponent component = FindComponent(profile, typeName);
            if (component == null)
                return Reject("Volume profile component not found: " + typeName);
            component.active = value;
            return true;
        }

        private bool ApplyParameter(Volume volume, string typeName, string parameterPath, object payload)
        {
            VolumeProfile source = GetActiveProfile(volume);
            if (source == null)
                return Reject("Volume has no profile to edit.");
            VolumeComponent sourceComponent = FindComponent(source, typeName);
            if (sourceComponent == null)
                return Reject("Volume profile component not found: " + typeName);
            VolumeParameter sourceParameter = ResolveParameter(sourceComponent, parameterPath);
            if (sourceParameter == null)
                return Reject("Volume profile parameter not found: " + parameterPath);
            ParameterMeta meta = ResolveMeta(sourceParameter);
            if (!meta.Editable)
                return Reject("Volume profile parameter is read-only: " + parameterPath);
            object normalized;
            if (!TryNormalizeValue(sourceParameter, meta, payload, out normalized))
                return Reject("Invalid value for volume parameter: " + parameterPath);
            VolumeProfile profile = GetEditableProfile(volume);
            if (profile == null)
                return Reject("Volume has no profile to edit.");
            VolumeComponent component = FindComponent(profile, typeName);
            if (component == null)
                return Reject("Volume profile component not found: " + typeName);
            VolumeParameter parameter = ResolveParameter(component, parameterPath);
            if (parameter == null)
                return Reject("Volume profile parameter not found: " + parameterPath);
            if (!WriteValue(parameter, ResolveMeta(parameter), normalized))
                return Reject("Invalid value for volume parameter: " + parameterPath);
            return true;
        }

        private static VolumeProfile GetActiveProfile(Volume volume)
        {
            if (volume == null)
                return null;
            return volume.HasInstantiatedProfile() ? volume.profile : volume.sharedProfile;
        }

        private VolumeProfile GetEditableProfile(Volume volume)
        {
            OriginalState original = EnsureOriginal(volume);
            return EnsureRuntimeProfile(volume, original);
        }

        private OriginalState EnsureOriginal(Volume volume)
        {
            int volumeId = volume.GetInstanceID();
            OriginalState state;
            if (_modified.TryGetValue(volumeId, out state) && state.Volume == volume)
                return state;
            state = new OriginalState
            {
                Volume = volume,
                Enabled = volume.enabled,
                IsGlobal = volume.isGlobal,
                Priority = volume.priority,
                Weight = volume.weight,
                BlendDistance = volume.blendDistance,
                InternalProfileBefore = volume.HasInstantiatedProfile() ? volume.profile : null
            };
            _modified[volumeId] = state;
            return state;
        }

        private static VolumeProfile EnsureRuntimeProfile(Volume volume, OriginalState original)
        {
            if (original.RuntimeProfile != null)
                return original.RuntimeProfile;
            VolumeProfile source = volume.HasInstantiatedProfile() ? volume.profile : volume.sharedProfile;
            if (source == null)
                return null;
            VolumeProfile clone = CloneProfile(source);
            original.RuntimeProfile = clone;
            volume.profile = clone;
            return clone;
        }

        private static VolumeProfile CloneProfile(VolumeProfile source)
        {
            VolumeProfile clone = ScriptableObject.CreateInstance<VolumeProfile>();
            clone.name = source.name;
            if (source.components == null)
                return clone;
            for (int i = 0; i < source.components.Count; i++)
            {
                VolumeComponent component = source.components[i];
                if (component == null)
                    continue;
                VolumeComponent copy = UnityEngine.Object.Instantiate(component);
                copy.name = component.name;
                clone.components.Add(copy);
            }
            return clone;
        }

        private static VolumeComponent FindComponent(VolumeProfile profile, string typeName)
        {
            if (profile == null || profile.components == null || string.IsNullOrEmpty(typeName))
                return null;
            for (int i = 0; i < profile.components.Count; i++)
            {
                VolumeComponent component = profile.components[i];
                if (component == null)
                    continue;
                Type type = component.GetType();
                string fullName = type.FullName ?? type.Name;
                if (string.Equals(fullName, typeName, StringComparison.Ordinal) || string.Equals(type.Name, typeName, StringComparison.Ordinal))
                    return component;
            }
            return null;
        }

        private static void CollectParameters(object target, string prefix, List<ParameterField> result, int depth)
        {
            if (target == null || depth > 4)
                return;
            FieldInfo[] fields = target.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Array.Sort(fields, CompareMetadataToken);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (field.Name == "parameterList" || field.Name == "m_ParameterReadOnlyCollection")
                    continue;
                if (field.FieldType.IsSubclassOf(typeof(VolumeParameter)))
                {
                    if (IsObsolete(field))
                        continue;
                    VolumeParameter parameter = null;
                    try
                    {
                        parameter = field.GetValue(target) as VolumeParameter;
                    }
                    catch
                    {
                        parameter = null;
                    }
                    if (parameter != null)
                        result.Add(new ParameterField { Path = prefix + field.Name, Parameter = parameter });
                }
                else if (!field.FieldType.IsArray && field.FieldType.IsClass &&
                         field.FieldType != typeof(string) &&
                         !typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType))
                {
                    object nested = null;
                    try
                    {
                        nested = field.GetValue(target);
                    }
                    catch
                    {
                        nested = null;
                    }
                    if (nested != null)
                        CollectParameters(nested, prefix + field.Name + ".", result, depth + 1);
                }
            }
        }

        private static int CompareMetadataToken(FieldInfo left, FieldInfo right)
        {
            return left.MetadataToken.CompareTo(right.MetadataToken);
        }

        private static bool IsObsolete(FieldInfo field)
        {
            if (field.Name.StartsWith("m_Obsolete", StringComparison.OrdinalIgnoreCase))
                return true;
            object[] attributes = field.GetCustomAttributes(typeof(ObsoleteAttribute), true);
            return attributes != null && attributes.Length > 0;
        }

        private static VolumeParameter ResolveParameter(VolumeComponent component, string path)
        {
            if (component == null || string.IsNullOrEmpty(path))
                return null;
            string[] segments = path.Split('.');
            object current = component;
            for (int i = 0; i < segments.Length; i++)
            {
                if (current == null)
                    return null;
                FieldInfo field = FindField(current.GetType(), segments[i]);
                if (field == null)
                    return null;
                try
                {
                    current = field.GetValue(current);
                }
                catch
                {
                    return null;
                }
            }
            return current as VolumeParameter;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            Type current = type;
            while (current != null)
            {
                FieldInfo field = current.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (field != null)
                    return field;
                current = current.BaseType;
            }
            return null;
        }

        private ParameterMeta ResolveMeta(VolumeParameter parameter)
        {
            Type runtimeType = parameter.GetType();
            ParameterMeta meta;
            if (_metaCache.TryGetValue(runtimeType, out meta))
                return meta;

            meta = new ParameterMeta { Editable = false };
            Type valueType = GetParameterValueType(runtimeType);
            meta.ValueProperty = FindValueProperty(runtimeType);
            if (valueType == typeof(bool))
            {
                meta.Kind = RpValueKind.Bool;
                meta.Editable = true;
            }
            else if (valueType == typeof(int))
            {
                meta.Kind = RpValueKind.Int;
                meta.Editable = true;
            }
            else if (valueType == typeof(float))
            {
                meta.Kind = RpValueKind.Float;
                meta.Editable = true;
            }
            else if (valueType == typeof(Vector2))
            {
                meta.Kind = RpValueKind.Vector2;
                meta.Editable = true;
            }
            else if (valueType == typeof(Vector3))
            {
                meta.Kind = RpValueKind.Vector3;
                meta.Editable = true;
            }
            else if (valueType == typeof(Vector4))
            {
                meta.Kind = RpValueKind.Vector4;
                meta.Editable = true;
            }
            else if (valueType == typeof(Color))
            {
                meta.Kind = RpValueKind.Color;
                meta.Editable = true;
            }
            else if (valueType != null && valueType.IsEnum)
            {
                meta.Kind = RpValueKind.Enum;
                meta.EnumValues = Enum.GetValues(valueType);
                meta.EnumNames = Enum.GetNames(valueType);
                meta.Editable = meta.ValueProperty != null;
            }
            if (meta.Editable)
            {
                meta.MinField = runtimeType.GetField("min", BindingFlags.Public | BindingFlags.Instance);
                meta.MaxField = runtimeType.GetField("max", BindingFlags.Public | BindingFlags.Instance);
                if (meta.MinField == null || meta.MaxField == null)
                {
                    meta.MinField = null;
                    meta.MaxField = null;
                }
            }
            _metaCache[runtimeType] = meta;
            return meta;
        }

        private static Type GetParameterValueType(Type parameterType)
        {
            Type current = parameterType;
            while (current != null)
            {
                if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(VolumeParameter<>))
                    return current.GetGenericArguments()[0];
                current = current.BaseType;
            }
            return null;
        }

        private static PropertyInfo FindValueProperty(Type type)
        {
            Type current = type;
            while (current != null)
            {
                PropertyInfo property = current.GetProperty("value", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (property != null)
                    return property;
                current = current.BaseType;
            }
            return type.GetProperty("value", BindingFlags.Public | BindingFlags.Instance);
        }

        private static object ReadValue(VolumeParameter parameter, ParameterMeta meta)
        {
            try
            {
                switch (meta.Kind)
                {
                    case RpValueKind.Bool:
                        return ((VolumeParameter<bool>)parameter).value;
                    case RpValueKind.Int:
                        return ((VolumeParameter<int>)parameter).value;
                    case RpValueKind.Float:
                        return ((VolumeParameter<float>)parameter).value;
                    case RpValueKind.Vector2:
                    {
                        Vector2 value = ((VolumeParameter<Vector2>)parameter).value;
                        return new RpVectorValue(value.x, value.y);
                    }
                    case RpValueKind.Vector3:
                    {
                        Vector3 value = ((VolumeParameter<Vector3>)parameter).value;
                        return new RpVectorValue(value.x, value.y, value.z);
                    }
                    case RpValueKind.Vector4:
                    {
                        Vector4 value = ((VolumeParameter<Vector4>)parameter).value;
                        return new RpVectorValue(value.x, value.y, value.z, value.w);
                    }
                    case RpValueKind.Color:
                    {
                        Color value = ((VolumeParameter<Color>)parameter).value;
                        return new RpVectorValue(value.r, value.g, value.b, value.a);
                    }
                    case RpValueKind.Enum:
                    {
                        if (meta.ValueProperty == null || meta.EnumValues == null)
                            return 0;
                        object raw = meta.ValueProperty.GetValue(parameter);
                        int index = Array.IndexOf(meta.EnumValues, raw);
                        return index < 0 ? 0 : index;
                    }
                }
            }
            catch
            {
                return null;
            }
            return null;
        }

        private static object ReadUnsupportedValue(VolumeParameter parameter, ParameterMeta meta)
        {
            object raw = null;
            try
            {
                if (meta.ValueProperty != null)
                    raw = meta.ValueProperty.GetValue(parameter);
            }
            catch
            {
                raw = null;
            }
            return FormatUnsupported(raw);
        }

        private static bool TryNormalizeValue(VolumeParameter parameter, ParameterMeta meta, object payload, out object normalized)
        {
            normalized = null;
            try
            {
                switch (meta.Kind)
                {
                    case RpValueKind.Bool:
                    {
                        bool value;
                        if (!TryConvertBool(payload, out value))
                            return false;
                        normalized = value;
                        break;
                    }
                    case RpValueKind.Int:
                    {
                        int value;
                        if (!TryConvertInt(payload, out value))
                            return false;
                        normalized = ClampInt(parameter, meta, value);
                        break;
                    }
                    case RpValueKind.Float:
                    {
                        float value;
                        if (!TryConvertFloat(payload, out value))
                            return false;
                        normalized = ClampFloat(parameter, meta, value);
                        break;
                    }
                    case RpValueKind.Vector2:
                    case RpValueKind.Vector3:
                    case RpValueKind.Vector4:
                    case RpValueKind.Color:
                    {
                        if (!(payload is RpVectorValue))
                            return false;
                        RpVectorValue value = (RpVectorValue)payload;
                        if (value.Dimensions != RpVectorValue.ComponentCount(meta.Kind) || !value.IsFinite)
                            return false;
                        normalized = value;
                        break;
                    }
                    case RpValueKind.Enum:
                    {
                        int index;
                        if (!TryConvertInt(payload, out index))
                            return false;
                        if (meta.EnumValues == null || meta.EnumValues.Length == 0 || meta.ValueProperty == null)
                            return false;
                        index = Mathf.Clamp(index, 0, meta.EnumValues.Length - 1);
                        normalized = meta.EnumValues.GetValue(index);
                        break;
                    }
                    default:
                        return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool WriteValue(VolumeParameter parameter, ParameterMeta meta, object normalized)
        {
            try
            {
                switch (meta.Kind)
                {
                    case RpValueKind.Bool:
                        ((VolumeParameter<bool>)parameter).value = (bool)normalized;
                        break;
                    case RpValueKind.Int:
                        ((VolumeParameter<int>)parameter).value = (int)normalized;
                        break;
                    case RpValueKind.Float:
                        ((VolumeParameter<float>)parameter).value = (float)normalized;
                        break;
                    case RpValueKind.Vector2:
                    {
                        RpVectorValue value = (RpVectorValue)normalized;
                        ((VolumeParameter<Vector2>)parameter).value = new Vector2(value.X, value.Y);
                        break;
                    }
                    case RpValueKind.Vector3:
                    {
                        RpVectorValue value = (RpVectorValue)normalized;
                        ((VolumeParameter<Vector3>)parameter).value = new Vector3(value.X, value.Y, value.Z);
                        break;
                    }
                    case RpValueKind.Vector4:
                    {
                        RpVectorValue value = (RpVectorValue)normalized;
                        ((VolumeParameter<Vector4>)parameter).value = new Vector4(value.X, value.Y, value.Z, value.W);
                        break;
                    }
                    case RpValueKind.Color:
                    {
                        RpVectorValue value = (RpVectorValue)normalized;
                        ((VolumeParameter<Color>)parameter).value = new Color(value.X, value.Y, value.Z, value.W);
                        break;
                    }
                    case RpValueKind.Enum:
                        meta.ValueProperty.SetValue(parameter, normalized);
                        break;
                    default:
                        return false;
                }
            }
            catch
            {
                return false;
            }
            parameter.overrideState = true;
            return true;
        }

        private static int ClampInt(VolumeParameter parameter, ParameterMeta meta, int value)
        {
            if (meta.MinField == null || meta.MaxField == null)
                return value;
            int min = Convert.ToInt32(meta.MinField.GetValue(parameter), CultureInfo.InvariantCulture);
            int max = Convert.ToInt32(meta.MaxField.GetValue(parameter), CultureInfo.InvariantCulture);
            return Mathf.Clamp(value, min, max);
        }

        private static float ClampFloat(VolumeParameter parameter, ParameterMeta meta, float value)
        {
            if (meta.MinField == null || meta.MaxField == null)
                return value;
            float min = Convert.ToSingle(meta.MinField.GetValue(parameter), CultureInfo.InvariantCulture);
            float max = Convert.ToSingle(meta.MaxField.GetValue(parameter), CultureInfo.InvariantCulture);
            return Mathf.Clamp(value, min, max);
        }

        private static bool ParameterValuesEqual(VolumeParameter left, VolumeParameter right, ParameterMeta meta)
        {
            if (left == null || right == null)
                return ReferenceEquals(left, right);
            if (left.overrideState != right.overrideState)
                return false;
            if (!meta.Editable)
                return string.Equals(ReadUnsupportedValue(left, meta) as string, ReadUnsupportedValue(right, meta) as string, StringComparison.Ordinal);
            object leftValue = ReadValue(left, meta);
            object rightValue = ReadValue(right, meta);
            return object.Equals(leftValue, rightValue);
        }

        private static string FormatUnsupported(object value)
        {
            if (value == null)
                return "N/A";
            if (value is Color)
            {
                Color color = (Color)value;
                return string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###}, {3:0.###})", color.r, color.g, color.b, color.a);
            }
            if (value is Vector4)
            {
                Vector4 v = (Vector4)value;
                return string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###}, {3:0.###})", v.x, v.y, v.z, v.w);
            }
            if (value is Vector3)
            {
                Vector3 v = (Vector3)value;
                return string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", v.x, v.y, v.z);
            }
            if (value is Vector2)
            {
                Vector2 v = (Vector2)value;
                return string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###})", v.x, v.y);
            }
            if (value is UnityEngine.Object)
            {
                UnityEngine.Object obj = (UnityEngine.Object)value;
                return obj != null ? obj.name : "None";
            }
            IFormattable formattable = value as IFormattable;
            if (formattable != null)
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            return value.ToString();
        }

        private static string ResolveDisplayName(VolumeComponent component)
        {
            if (component == null)
                return string.Empty;
            if (!string.IsNullOrEmpty(component.displayName))
                return component.displayName;
            return PrettyName(component.GetType().Name);
        }

        public static string PrettyName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return string.Empty;
            if (name.StartsWith("m_", StringComparison.Ordinal) && name.Length > 2)
                name = name.Substring(2);
            var builder = new StringBuilder(name.Length + 8);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (i > 0 && char.IsUpper(c))
                {
                    char previous = name[i - 1];
                    char next = i + 1 < name.Length ? name[i + 1] : '\0';
                    if (char.IsLower(previous) || (char.IsUpper(previous) && next != '\0' && char.IsLower(next)))
                        builder.Append(' ');
                }
                builder.Append(i == 0 ? char.ToUpperInvariant(c) : c);
            }
            return builder.ToString();
        }

        public static string BuildHierarchyPath(Transform transform)
        {
            if (transform == null)
                return string.Empty;
            var parts = new List<string>(4);
            Transform current = transform;
            while (current != null)
            {
                parts.Add(current.name);
                current = current.parent;
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private static string PropertyFieldId(int volumeId, string propertyName)
        {
            return VolumePrefix + volumeId.ToString(CultureInfo.InvariantCulture) + ":prop:" + propertyName;
        }

        private static string ComponentActiveFieldId(int volumeId, string typeName)
        {
            return VolumePrefix + volumeId.ToString(CultureInfo.InvariantCulture) + ":comp:" + typeName + ":active";
        }

        private static string ParameterFieldId(int volumeId, string typeName, string parameterPath)
        {
            return VolumePrefix + volumeId.ToString(CultureInfo.InvariantCulture) + ":comp:" + typeName + ":param:" + parameterPath;
        }

        public static bool TryParseFieldId(string key, out int volumeId, out string targetKind, out string typeName, out string member)
        {
            volumeId = 0;
            targetKind = null;
            typeName = null;
            member = null;
            if (string.IsNullOrEmpty(key))
                return false;
            string body = key;
            if (body.StartsWith("rp:", StringComparison.Ordinal))
                body = body.Substring(3);
            string[] parts = body.Split(new[] { ':' }, 5);
            if (parts.Length < 4 || !string.Equals(parts[0], "vol", StringComparison.Ordinal))
                return false;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out volumeId))
                return false;
            targetKind = parts[2];
            if (string.Equals(parts[2], "prop", StringComparison.Ordinal))
            {
                member = parts[3];
                return true;
            }
            if (string.Equals(parts[2], "comp", StringComparison.Ordinal) && parts.Length == 5)
            {
                typeName = parts[3];
                string tail = parts[4];
                if (string.Equals(tail, "active", StringComparison.Ordinal))
                {
                    member = "active";
                    return true;
                }
                if (tail.StartsWith("param:", StringComparison.Ordinal))
                {
                    member = tail.Substring(6);
                    return true;
                }
            }
            return false;
        }

        private static bool TryParseFieldId(string key, out ParsedField parsed)
        {
            parsed = default(ParsedField);
            if (string.IsNullOrEmpty(key))
                return false;
            string body = key.StartsWith("rp:", StringComparison.Ordinal) ? key.Substring(3) : key;
            string[] parts = body.Split(new[] { ':' }, 5);
            if (parts.Length < 4 || !string.Equals(parts[0], "vol", StringComparison.Ordinal))
                return false;
            int volumeId;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out volumeId))
                return false;
            parsed.VolumeId = volumeId;
            if (string.Equals(parts[2], "prop", StringComparison.Ordinal) && parts.Length == 4)
            {
                parsed.Target = FieldTarget.VolumeProperty;
                parsed.PropertyName = parts[3];
                return true;
            }
            if (!string.Equals(parts[2], "comp", StringComparison.Ordinal) || parts.Length != 5)
                return false;
            parsed.TypeName = parts[3];
            if (string.Equals(parts[4], "active", StringComparison.Ordinal))
            {
                parsed.Target = FieldTarget.ComponentActive;
                return true;
            }
            if (parts[4].StartsWith("param:", StringComparison.Ordinal))
            {
                parsed.Target = FieldTarget.Parameter;
                parsed.ParameterPath = parts[4].Substring(6);
                return !string.IsNullOrEmpty(parsed.ParameterPath);
            }
            return false;
        }

        private static bool TryConvertBool(object payload, out bool result)
        {
            result = false;
            if (payload == null)
                return false;
            if (payload is bool)
            {
                result = (bool)payload;
                return true;
            }
            try
            {
                result = Convert.ToBoolean(payload, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryConvertInt(object payload, out int result)
        {
            result = 0;
            if (payload == null)
                return false;
            if (payload is int)
            {
                result = (int)payload;
                return true;
            }
            try
            {
                result = Convert.ToInt32(payload, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryConvertFloat(object payload, out float result)
        {
            result = 0f;
            if (payload == null)
                return false;
            if (payload is float)
            {
                result = (float)payload;
                return float.IsNaN(result) == false && float.IsInfinity(result) == false;
            }
            try
            {
                result = Convert.ToSingle(payload, CultureInfo.InvariantCulture);
                return !float.IsNaN(result) && !float.IsInfinity(result);
            }
            catch
            {
                return false;
            }
        }

        private static void TrySetEnabled(Volume volume, bool enabled)
        {
            try
            {
                volume.enabled = enabled;
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogWarning("[GraphicsDebugConsole] Volume enabled restore failed: " + exception.Message);
            }
        }

        private static void DestroyObject(UnityEngine.Object target)
        {
            if (target == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(target);
            else
                UnityEngine.Object.DestroyImmediate(target);
        }

        private bool Reject(string message)
        {
            if (_log != null)
                _log("[GraphicsDebugConsole] " + message);
            return false;
        }
    }
}
