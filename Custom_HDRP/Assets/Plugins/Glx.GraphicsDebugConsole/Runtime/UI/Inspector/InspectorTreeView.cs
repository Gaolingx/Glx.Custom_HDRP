using System;
using System.Collections.Generic;
using Glx.GraphicsDebug.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Glx.GraphicsDebug.UI
{
    public sealed class InspectorTreeView : MonoBehaviour
    {
        [SerializeField] private RectTransform container;
        [SerializeField] private InspectorGroupView groupTemplate;
        [SerializeField] private InspectorBoolFieldView boolTemplate;
        [SerializeField] private InspectorNumberFieldView numberTemplate;
        [SerializeField] private InspectorEnumFieldView enumTemplate;
        [SerializeField] private InspectorReadOnlyFieldView readOnlyTemplate;
        private readonly Dictionary<string, InspectorGroupView> _groupViews = new Dictionary<string, InspectorGroupView>(StringComparer.Ordinal);
        private readonly Dictionary<string, InspectorFieldView> _fieldViews = new Dictionary<string, InspectorFieldView>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<RpFieldViewState>> _grouped = new Dictionary<string, List<RpFieldViewState>>(StringComparer.Ordinal);
        private readonly List<string> _groupOrder = new List<string>();
        private readonly Dictionary<string, float> _titleWidths = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly HashSet<string> _expanded = new HashSet<string>(StringComparer.Ordinal) { "DynamicRes", "LightLoop", "Features" };
        private PipelineSnapshot _snapshot;
        private ICommandBus _commands;
        private bool _busy;
        private float _minTouch = UiConstants.DefaultFieldHeight;
        private bool _compact;
        private string _structureKey;
        private bool _orderDirty;

        public int FieldViewCount
        {
            get { return _fieldViews.Count; }
        }

        public bool IsGroupExpanded(string groupId)
        {
            return !string.IsNullOrEmpty(groupId) && _expanded.Contains(groupId);
        }

        public void SetMinTouch(float minTouch)
        {
            float value = Mathf.Max(UiConstants.DefaultFieldHeight, minTouch);
            if (Mathf.Approximately(value, _minTouch))
                return;
            _minTouch = value;
            foreach (KeyValuePair<string, InspectorFieldView> pair in _fieldViews)
                ApplyRowMetrics(pair.Value.gameObject);
            foreach (KeyValuePair<string, InspectorGroupView> pair in _groupViews)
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
            _titleWidths.Clear();
            if (_snapshot != null)
                Render(_snapshot, _commands, _busy);
        }

        public void Render(PipelineSnapshot snapshot, ICommandBus commands, bool busy)
        {
            if (container == null)
                return;
            _commands = commands;
            _busy = busy;
            if (snapshot == null)
                return;
            string key = (snapshot.IsHdrp ? "hdrp:" : "other:") + snapshot.AssetId + ":" + (snapshot.Groups != null ? snapshot.Groups.Count : 0);
            if (!string.Equals(key, _structureKey, StringComparison.Ordinal))
            {
                _structureKey = key;
                _orderDirty = true;
            }
            _snapshot = snapshot;
            BuildGroups(snapshot);

            RefreshGroupViews(snapshot);
            RefreshFieldViews(snapshot);
            if (_orderDirty)
            {
                ApplyOrder();
                _orderDirty = false;
            }
        }

        public void ToggleGroup(string groupId)
        {
            if (string.IsNullOrEmpty(groupId))
                return;
            if (_expanded.Contains(groupId))
                _expanded.Remove(groupId);
            else
                _expanded.Add(groupId);
            _orderDirty = true;
            if (_snapshot != null)
            {
                BuildGroups(_snapshot);
                RefreshGroupViews(_snapshot);
                RefreshFieldViews(_snapshot);
                ApplyOrder();
                _orderDirty = false;
            }
        }

        private void BuildGroups(PipelineSnapshot snapshot)
        {
            _groupOrder.Clear();
            foreach (KeyValuePair<string, List<RpFieldViewState>> pair in _grouped)
                pair.Value.Clear();
            if (snapshot != null && snapshot.Groups != null)
            {
                for (int i = 0; i < snapshot.Groups.Count; i++)
                {
                    RpFieldViewState state = snapshot.Groups[i];
                    if (state == null || state.Descriptor == null)
                        continue;
                    string groupId = string.IsNullOrEmpty(state.Descriptor.GroupId) ? "Other" : state.Descriptor.GroupId;
                    List<RpFieldViewState> list;
                    if (!_grouped.TryGetValue(groupId, out list))
                    {
                        list = new List<RpFieldViewState>();
                        _grouped.Add(groupId, list);
                    }
                    if (list.Count == 0)
                    {
                        _groupOrder.Add(groupId);
                    }
                    list.Add(state);
                }
            }
        }

        private void RefreshGroupViews(PipelineSnapshot snapshot)
        {
            if (groupTemplate == null)
                return;
            float maxTitleWidth = 0f;
            for (int i = 0; i < _groupOrder.Count; i++)
            {
                string groupId = _groupOrder[i];
                List<RpFieldViewState> fields;
                if (!_grouped.TryGetValue(groupId, out fields))
                    continue;
                InspectorGroupView view;
                if (!_groupViews.TryGetValue(groupId, out view) || view == null)
                {
                    view = Instantiate(groupTemplate, container);
                    view.gameObject.name = "Group_" + groupId;
                    view.gameObject.SetActive(true);
                    ApplyRowHeight(view.gameObject, _minTouch);
                    _groupViews[groupId] = view;
                }
                bool anyDirty = false;
                for (int f = 0; f < fields.Count; f++)
                {
                    if (fields[f] != null && fields[f].IsDirty)
                    {
                        anyDirty = true;
                        break;
                    }
                }
                bool expanded = _expanded.Contains(groupId);
                InspectorGroupView captured = view;
                string displayName = DisplayGroupName(groupId) + " · " + groupId;
                view.Render(displayName, fields.Count, anyDirty, expanded, () => ToggleGroup(groupId));
                if (!captured.gameObject.activeSelf)
                    captured.gameObject.SetActive(true);
                float titleWidth = 0f;
                if (!_titleWidths.TryGetValue(displayName, out titleWidth))
                {
                    titleWidth = 0f;
                    if (view.gameObject.activeInHierarchy)
                    {
                        titleWidth = view.MeasureTitleWidth(displayName);
                        _titleWidths[displayName] = titleWidth;
                    }
                }
                if (titleWidth > maxTitleWidth)
                    maxTitleWidth = titleWidth;
            }
            float columnWidth = maxTitleWidth > 0f ? Mathf.Ceil(maxTitleWidth) + 2f : 0f;
            foreach (KeyValuePair<string, InspectorGroupView> pair in _groupViews)
            {
                if (pair.Value != null)
                    pair.Value.SetTitleColumnWidth(columnWidth);
            }
        }

        private void RefreshFieldViews(PipelineSnapshot snapshot)
        {
            for (int g = 0; g < _groupOrder.Count; g++)
            {
                string groupId = _groupOrder[g];
                List<RpFieldViewState> fields;
                if (!_grouped.TryGetValue(groupId, out fields))
                    continue;
                bool expanded = _expanded.Contains(groupId);
                for (int i = 0; i < fields.Count; i++)
                {
                    RpFieldViewState state = fields[i];
                    if (state == null || state.Descriptor == null || string.IsNullOrEmpty(state.Descriptor.Id))
                        continue;
                    string fieldId = state.Descriptor.Id;
                    InspectorFieldView view;
                    if (!_fieldViews.TryGetValue(fieldId, out view) || view == null)
                    {
                        if (!expanded)
                            continue;
                        view = CreateFieldView(state, groupId);
                        if (view == null)
                            continue;
                        _fieldViews[fieldId] = view;
                    }
                    view.gameObject.SetActive(expanded);
                    if (expanded)
                    {
                        view.Bind(state, _commands);
                        view.Refresh(state, _busy);
                    }
                }
            }
        }

        private InspectorFieldView CreateFieldView(RpFieldViewState state, string groupId)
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
            view.gameObject.name = "Field_" + descriptor.Id;
            view.gameObject.SetActive(true);
            ApplyRowMetrics(view.gameObject);
            return view;
        }

        private void ApplyOrder()
        {
            int index = 0;
            for (int g = 0; g < _groupOrder.Count; g++)
            {
                string groupId = _groupOrder[g];
                InspectorGroupView groupView;
                if (_groupViews.TryGetValue(groupId, out groupView) && groupView != null)
                    groupView.transform.SetSiblingIndex(index++);
                List<RpFieldViewState> fields;
                if (!_grouped.TryGetValue(groupId, out fields) || !_expanded.Contains(groupId))
                    continue;
                for (int i = 0; i < fields.Count; i++)
                {
                    RpFieldViewState state = fields[i];
                    if (state == null || state.Descriptor == null)
                        continue;
                    InspectorFieldView fieldView;
                    if (_fieldViews.TryGetValue(state.Descriptor.Id, out fieldView) && fieldView != null && fieldView.gameObject.activeSelf)
                        fieldView.transform.SetSiblingIndex(index++);
                }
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
        }

        private static string DisplayGroupName(string groupId)
        {
            switch (groupId)
            {
                case "LightLoop": return DebugLocalization.T("光照循环", "Light Loop");
                case "Shadows": return DebugLocalization.T("阴影", "Shadows");
                case "PostProcess": return DebugLocalization.T("后处理", "Post Process");
                case "Decals": return DebugLocalization.T("贴花", "Decals");
                case "Features": return DebugLocalization.T("特性", "Features");
                case "DynamicRes": return DebugLocalization.T("动态分辨率", "Dynamic Res");
                case "Rendering": return DebugLocalization.T("渲染", "Rendering");
                case "Scalable": return DebugLocalization.T("可伸缩", "Scalable");
                default: return groupId;
            }
        }
    }
}
