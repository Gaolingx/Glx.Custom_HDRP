using System;
using System.Collections.Generic;
using Glx.GraphicsDebug.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    public sealed class VolumeTreeView : MonoBehaviour
    {
        [SerializeField] private RectTransform container;
        [SerializeField] private InspectorGroupView groupTemplate;
        [SerializeField] private InspectorBoolFieldView boolTemplate;
        [SerializeField] private InspectorNumberFieldView numberTemplate;
        [SerializeField] private InspectorEnumFieldView enumTemplate;
        [SerializeField] private InspectorReadOnlyFieldView readOnlyTemplate;
        private readonly Dictionary<string, InspectorGroupView> _headers = new Dictionary<string, InspectorGroupView>(StringComparer.Ordinal);
        private readonly Dictionary<string, InspectorFieldView> _fieldViews = new Dictionary<string, InspectorFieldView>(StringComparer.Ordinal);
        private readonly HashSet<int> _expandedVolumes = new HashSet<int>();
        private readonly HashSet<string> _expandedFeatures = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _seenHeaders = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _activeHeaders = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _headerTitles = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> _headerTitleWidths = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly HashSet<string> _seenFields = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _activeFields = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<GameObject> _orderedObjects = new List<GameObject>();
        private readonly List<string> _staleKeys = new List<string>();
        private VolumeSnapshot _snapshot;
        private ICommandBus _commands;
        private bool _busy;
        private float _minTouch = UiConstants.DefaultFieldHeight;
        private bool _compact;
        private bool _volumesInitialized;

        public int FieldViewCount
        {
            get { return _fieldViews.Count; }
        }

        public bool IsVolumeExpanded(int instanceId)
        {
            return _expandedVolumes.Contains(instanceId);
        }

        public bool IsFeatureExpanded(string key)
        {
            return !string.IsNullOrEmpty(key) && _expandedFeatures.Contains(key);
        }

        public void SetMinTouch(float minTouch)
        {
            float value = Mathf.Max(UiConstants.DefaultFieldHeight, minTouch);
            if (Mathf.Approximately(value, _minTouch))
                return;
            _minTouch = value;
            foreach (KeyValuePair<string, InspectorFieldView> pair in _fieldViews)
                ApplyRowMetrics(pair.Value.gameObject);
            foreach (KeyValuePair<string, InspectorGroupView> pair in _headers)
                ApplyRowHeight(pair.Value.gameObject, _minTouch);
        }

        public void SetCompact(bool compact)
        {
            if (_compact == compact)
                return;
            _compact = compact;
            foreach (KeyValuePair<string, InspectorFieldView> pair in _fieldViews)
                ApplyRowMetrics(pair.Value.gameObject);
        }

        private void OnEnable()
        {
            _headerTitleWidths.Clear();
            if (_snapshot != null)
                Render(_snapshot, _commands, _busy);
        }

        public void Render(VolumeSnapshot snapshot, ICommandBus commands, bool busy)
        {
            if (container == null)
                return;
            _commands = commands;
            _busy = busy;
            _snapshot = snapshot ?? VolumeSnapshot.Empty;
            IReadOnlyList<VolumeItemViewState> volumes = _snapshot.Volumes;
            if (!_volumesInitialized && volumes != null && volumes.Count > 0)
            {
                _volumesInitialized = true;
                for (int i = 0; i < volumes.Count; i++)
                {
                    if (volumes[i] != null)
                        _expandedVolumes.Add(volumes[i].InstanceId);
                }
            }

            _seenHeaders.Clear();
            _activeHeaders.Clear();
            _seenFields.Clear();
            _activeFields.Clear();
            _orderedObjects.Clear();

            if (volumes != null)
            {
                for (int v = 0; v < volumes.Count; v++)
                {
                    VolumeItemViewState volume = volumes[v];
                    if (volume == null)
                        continue;
                    RenderVolume(volume);
                }
            }

            CleanupStaleHeaders();
            CleanupStaleFields();
            ApplyHeaderColumnWidths();
            for (int i = 0; i < _orderedObjects.Count; i++)
            {
                if (_orderedObjects[i] != null)
                    _orderedObjects[i].transform.SetSiblingIndex(i);
            }
        }

        private void ApplyHeaderColumnWidths()
        {
            float maxTitleWidth = 0f;
            foreach (KeyValuePair<string, float> pair in _headerTitleWidths)
            {
                if (pair.Value > maxTitleWidth)
                    maxTitleWidth = pair.Value;
            }
            float columnWidth = maxTitleWidth > 0f ? Mathf.Ceil(maxTitleWidth) + 2f : 0f;
            foreach (KeyValuePair<string, InspectorGroupView> pair in _headers)
            {
                if (pair.Value != null)
                    pair.Value.SetTitleColumnWidth(columnWidth);
            }
        }

        private void RecordHeaderTitleWidth(string key, InspectorGroupView view, string title)
        {
            if (view == null)
                return;
            string existing;
            if (_headerTitles.TryGetValue(key, out existing) &&
                string.Equals(existing, title, StringComparison.Ordinal) &&
                _headerTitleWidths.ContainsKey(key))
            {
                return;
            }
            if (!view.gameObject.activeInHierarchy)
                return;
            _headerTitles[key] = title;
            _headerTitleWidths[key] = view.MeasureTitleWidth(title);
        }

        public void ToggleVolume(int instanceId)
        {
            if (!_expandedVolumes.Remove(instanceId))
                _expandedVolumes.Add(instanceId);
            if (_snapshot != null)
                Render(_snapshot, _commands, _busy);
        }

        public void ToggleFeature(string featureKey)
        {
            if (string.IsNullOrEmpty(featureKey))
                return;
            if (!_expandedFeatures.Remove(featureKey))
                _expandedFeatures.Add(featureKey);
            if (_snapshot != null)
                Render(_snapshot, _commands, _busy);
        }

        private void RenderVolume(VolumeItemViewState volume)
        {
            string volumeHeaderKey = "v:" + volume.InstanceId;
            _seenHeaders.Add(volumeHeaderKey);
            InspectorGroupView header = GetOrCreateHeader(volumeHeaderKey);
            if (header == null)
                return;
            bool expanded = _expandedVolumes.Contains(volume.InstanceId);
            int headerId = volume.InstanceId;
            string volumeTitle = BuildVolumeTitle(volume);
            RecordHeaderTitleWidth(volumeHeaderKey, header, volumeTitle);
            header.Render(
                volumeTitle,
                volume.Features != null ? volume.Features.Count : 0,
                volume.Modified,
                expanded,
                () => ToggleVolume(headerId));
            header.gameObject.SetActive(true);
            _activeHeaders.Add(volumeHeaderKey);
            _orderedObjects.Add(header.gameObject);

            if (volume.PropertyFields != null)
            {
                for (int i = 0; i < volume.PropertyFields.Count; i++)
                    RenderField(volume.PropertyFields[i], expanded);
            }

            if (volume.Features == null)
                return;
            for (int f = 0; f < volume.Features.Count; f++)
            {
                VolumeFeatureViewState feature = volume.Features[f];
                if (feature == null)
                    continue;
                string featureKey = "f:" + volume.InstanceId + ":" + feature.TypeName;
                _seenHeaders.Add(featureKey);
                InspectorGroupView featureHeader = GetOrCreateHeader(featureKey);
                bool featureVisible = expanded;
                bool featureExpanded = featureVisible && _expandedFeatures.Contains(featureKey);
                if (featureHeader != null)
                {
                    if (featureVisible)
                    {
                        string key = featureKey;
                        string featureTitle = BuildFeatureTitle(feature);
                        RecordHeaderTitleWidth(key, featureHeader, featureTitle);
                        featureHeader.Render(
                            featureTitle,
                            feature.Fields != null ? Mathf.Max(0, feature.Fields.Count - 1) : 0,
                            feature.Modified,
                            featureExpanded,
                            () => ToggleFeature(key));
                        featureHeader.gameObject.SetActive(true);
                        _activeHeaders.Add(featureKey);
                        _orderedObjects.Add(featureHeader.gameObject);
                    }
                    else if (featureHeader.gameObject.activeSelf)
                    {
                        featureHeader.gameObject.SetActive(false);
                    }
                }
                if (feature.Fields == null)
                    continue;
                for (int p = 0; p < feature.Fields.Count; p++)
                    RenderField(feature.Fields[p], featureExpanded);
            }
        }

        private void RenderField(RpFieldViewState state, bool visible)
        {
            if (state == null || state.Descriptor == null || string.IsNullOrEmpty(state.Descriptor.Id))
                return;
            string fieldId = state.Descriptor.Id;
            _seenFields.Add(fieldId);
            if (!visible)
                return;
            InspectorFieldView view;
            if (!_fieldViews.TryGetValue(fieldId, out view) || view == null)
            {
                view = CreateFieldView(state);
                if (view == null)
                    return;
                _fieldViews[fieldId] = view;
            }
            _activeFields.Add(fieldId);
            view.gameObject.SetActive(true);
            view.Bind(state, _commands);
            view.Refresh(state, _busy);
            _orderedObjects.Add(view.gameObject);
        }

        private InspectorGroupView GetOrCreateHeader(string key)
        {
            if (groupTemplate == null)
                return null;
            InspectorGroupView view;
            if (_headers.TryGetValue(key, out view) && view != null)
                return view;
            view = Instantiate(groupTemplate, container);
            view.gameObject.name = "Header_" + key;
            view.gameObject.SetActive(true);
            ApplyRowHeight(view.gameObject, _minTouch);
            _headers[key] = view;
            return view;
        }

        private InspectorFieldView CreateFieldView(RpFieldViewState state)
        {
            RpFieldDescriptor descriptor = state.Descriptor;
            bool editable = descriptor.Editable && state.Availability != RpFieldAvailability.ReadOnly;
            bool isBool = descriptor.Kind == RpValueKind.Bool || descriptor.Kind == RpValueKind.BoolScalable;
            bool isEnum = descriptor.Kind == RpValueKind.Enum;
            InspectorFieldView view = null;
            if (!editable && readOnlyTemplate != null)
                view = Instantiate(readOnlyTemplate, container);
            else if (isBool && boolTemplate != null)
                view = Instantiate(boolTemplate, container);
            else if (isEnum && enumTemplate != null)
                view = Instantiate(enumTemplate, container);
            else if (numberTemplate != null)
                view = Instantiate(numberTemplate, container);
            else if (readOnlyTemplate != null)
                view = Instantiate(readOnlyTemplate, container);
            if (view == null)
                return null;
            view.gameObject.name = "VField_" + descriptor.Id;
            view.gameObject.SetActive(true);
            ApplyRowMetrics(view.gameObject);
            return view;
        }

        private void CleanupStaleHeaders()
        {
            _staleKeys.Clear();
            foreach (KeyValuePair<string, InspectorGroupView> pair in _headers)
            {
                if (!_seenHeaders.Contains(pair.Key))
                    _staleKeys.Add(pair.Key);
            }
            for (int i = 0; i < _staleKeys.Count; i++)
            {
                string key = _staleKeys[i];
                InspectorGroupView view;
                if (_headers.TryGetValue(key, out view) && view != null)
                    Destroy(view.gameObject);
                _headers.Remove(key);
                _headerTitles.Remove(key);
                _headerTitleWidths.Remove(key);
            }
        }

        private void CleanupStaleFields()
        {
            _staleKeys.Clear();
            foreach (KeyValuePair<string, InspectorFieldView> pair in _fieldViews)
            {
                if (!_seenFields.Contains(pair.Key))
                    _staleKeys.Add(pair.Key);
                else if (!_activeFields.Contains(pair.Key) && pair.Value != null && pair.Value.gameObject.activeSelf)
                    pair.Value.gameObject.SetActive(false);
            }
            for (int i = 0; i < _staleKeys.Count; i++)
            {
                string key = _staleKeys[i];
                InspectorFieldView view;
                if (_fieldViews.TryGetValue(key, out view) && view != null)
                    Destroy(view.gameObject);
                _fieldViews.Remove(key);
            }
        }

        private void ApplyRowMetrics(GameObject target)
        {
            if (target == null)
                return;
            CompactRowLayout row = target.GetComponent<CompactRowLayout>();
            if (row != null)
                row.SetLayout(_compact, _minTouch);
            else
                ApplyRowHeight(target, _minTouch);
        }

        private void ApplyRowHeight(GameObject target, float height)
        {
            if (target == null)
                return;
            LayoutElement element = target.GetComponent<LayoutElement>();
            if (element == null)
                element = target.AddComponent<LayoutElement>();
            element.minHeight = height;
            element.preferredHeight = height;
            element.flexibleHeight = 0f;
        }

        private static string BuildVolumeTitle(VolumeItemViewState volume)
        {
            string title = volume.Name;
            if (!volume.GameObjectActive)
                title += " · " + DebugLocalization.T("未激活", "Inactive");
            else if (!volume.Enabled)
                title += " · " + DebugLocalization.T("已禁用", "Disabled");
            if (!string.IsNullOrEmpty(volume.ProfileName))
                title += " · " + volume.ProfileName;
            return title;
        }

        private static string BuildFeatureTitle(VolumeFeatureViewState feature)
        {
            return (feature.Active ? string.Empty : "○ ") + feature.DisplayName;
        }
    }
}
