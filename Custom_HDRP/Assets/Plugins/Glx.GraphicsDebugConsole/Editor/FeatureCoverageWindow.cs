using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Glx.GraphicsDebug.Editor
{
    public sealed class FeatureCoverageWindow : EditorWindow
    {
        private const string Label = "HDRP:IncludeInBuild";
        private const string TrackedKey = "Glx.GraphicsDebugConsole.FeatureCoverage.ManagedPaths";
        private readonly List<AssetChoice> _choices = new List<AssetChoice>();
        private Vector2 _scroll;
        private FeatureCoverageBuildData _preview;
        private bool _hasPreview;

        [MenuItem("Tools/GraphicsDebugConsole/Feature Coverage")]
        public static void Open()
        {
            GetWindow<FeatureCoverageWindow>("Feature Coverage");
        }

        private void OnEnable()
        {
            RefreshChoices();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("HDRP 14.0.12 build coverage", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Asset labels change only after Apply. Existing labels and allowShaderVariantStripping are preserved.", MessageType.Info);
            if (GUILayout.Button("Refresh"))
                RefreshChoices();

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            for (int i = 0; i < _choices.Count; i++)
            {
                AssetChoice choice = _choices[i];
                choice.Selected = EditorGUILayout.ToggleLeft(choice.Path + "  [" + choice.Asset.name + "]", choice.Selected);
                _choices[i] = choice;
            }
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space(8);
            if (GUILayout.Button("Preview union"))
            {
                IEnumerable<HDRenderPipelineAsset> selectedAssets = _choices.Where(choice => choice.Selected).Select(choice => choice.Asset);
                _preview = FeatureCoverageGenerator.CollectForSelection(selectedAssets);
                _hasPreview = true;
            }
            if (_hasPreview)
            {
                EditorGUILayout.LabelField("Included assets", _preview.IncludedAssetPaths.Length.ToString());
                EditorGUILayout.LabelField("Covered features", string.Join(", ", _preview.AnySupportedFeatures));
            }
            bool canApply = _choices.Any(choice => choice.Selected) || ReadManagedPaths().Count > 0;
            using (new EditorGUI.DisabledScope(!canApply))
            {
                if (GUILayout.Button("Apply selected assets"))
                    ApplySelection();
            }
        }

        private void RefreshChoices()
        {
            _choices.Clear();
            string[] guids = AssetDatabase.FindAssets("t:HDRenderPipelineAsset");
            HashSet<string> managed = ReadManagedPaths();
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                HDRenderPipelineAsset asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(path);
                if (asset == null)
                    continue;
                string[] labels = AssetDatabase.GetLabels(asset);
                bool selected = labels.Contains(Label, StringComparer.Ordinal) && managed.Contains(path);
                _choices.Add(new AssetChoice(path, asset, selected));
            }
            _choices.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        }

        private void ApplySelection()
        {
            HashSet<string> selected = new HashSet<string>(_choices.Where(choice => choice.Selected).Select(choice => choice.Path), StringComparer.Ordinal);
            HashSet<string> previouslyManaged = ReadManagedPaths();
            foreach (AssetChoice choice in _choices)
            {
                bool shouldHaveLabel = selected.Contains(choice.Path);
                string[] labels = AssetDatabase.GetLabels(choice.Asset).ToArray();
                if (shouldHaveLabel)
                {
                    AssetDatabase.SetLabels(choice.Asset, ApplyManagedLabel(labels, true));
                }
                else if (previouslyManaged.Contains(choice.Path))
                {
                    AssetDatabase.SetLabels(choice.Asset, ApplyManagedLabel(labels, false));
                }
            }
            WriteManagedPaths(selected);
            AssetDatabase.Refresh();
            RefreshChoices();
            _preview = FeatureCoverageGenerator.Collect();
            _hasPreview = true;
        }

        public static string[] ApplyManagedLabel(IEnumerable<string> labels, bool include)
        {
            IEnumerable<string> source = labels ?? Array.Empty<string>();
            if (include)
            {
                return source.Concat(new[] { Label }).Distinct(StringComparer.Ordinal).ToArray();
            }
            return source.Where(label => !string.Equals(label, Label, StringComparison.Ordinal)).ToArray();
        }

        private static HashSet<string> ReadManagedPaths()
        {
            string value = EditorPrefs.GetString(TrackedKey, string.Empty);
            return new HashSet<string>(value.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
        }

        private static void WriteManagedPaths(IEnumerable<string> paths)
        {
            EditorPrefs.SetString(TrackedKey, string.Join("\n", paths.OrderBy(path => path, StringComparer.Ordinal)));
        }

        private struct AssetChoice
        {
            public string Path;
            public HDRenderPipelineAsset Asset;
            public bool Selected;

            public AssetChoice(string path, HDRenderPipelineAsset asset, bool selected)
            {
                Path = path;
                Asset = asset;
                Selected = selected;
            }
        }
    }
}
