using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Glx.GraphicsDebug.Runtime.Catalog;

namespace Glx.GraphicsDebug.Editor
{
    public static class FeatureCoverageGenerator
    {
        private const string CoverageAssetPath = "Assets/Plugins/Glx.GraphicsDebugConsole/Config/DebugFeatureCoverage.asset";

        [MenuItem("Tools/GraphicsDebugConsole/Rebuild Feature Coverage")]
        public static void RebuildMenu()
        {
            FeatureCoverageAsset asset = AssetDatabase.LoadAssetAtPath<FeatureCoverageAsset>(CoverageAssetPath);
            if (asset == null)
            {
                EnsureFolder("Assets/Plugins/Glx.GraphicsDebugConsole", "Config");
                asset = ScriptableObject.CreateInstance<FeatureCoverageAsset>();
                AssetDatabase.CreateAsset(asset, CoverageAssetPath);
                AssetDatabase.SaveAssets();
            }
            Rebuild(asset);
        }

        public static FeatureCoverageBuildData Collect()
        {
            return CollectForSelection(null);
        }

        public static FeatureCoverageBuildData CollectForSelection(IEnumerable<HDRenderPipelineAsset> explicitAssets)
        {
            var assets = new HashSet<HDRenderPipelineAsset>();
            AddPlatformAssets(assets);
            AddSceneDependencies(assets);
            AddLabeledAssets(assets);
            if (explicitAssets != null)
            {
                foreach (HDRenderPipelineAsset asset in explicitAssets)
                {
                    if (asset != null)
                        assets.Add(asset);
                }
            }

            return BuildData(assets);
        }

        public static void Rebuild(FeatureCoverageAsset target)
        {
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            FeatureCoverageBuildData data = Collect();
            target.SetGeneratedData(data.IncludedAssetPaths, data.AnySupportedFeatures, data.Notes);
            EditorUtility.SetDirty(target);
            AssetDatabase.SaveAssetIfDirty(target);
            Debug.Log("[GraphicsDebugConsole] Feature coverage rebuilt for " + data.IncludedAssetPaths.Length + " HDRP assets.");
        }

        private static FeatureCoverageBuildData BuildData(HashSet<HDRenderPipelineAsset> assets)
        {
            var paths = new List<string>();
            var features = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (HDRenderPipelineAsset asset in assets)
            {
                if (asset == null)
                    continue;
                string path = AssetDatabase.GetAssetPath(asset);
                if (!string.IsNullOrEmpty(path))
                    paths.Add(path);
                AddFeatures(asset.currentPlatformRenderPipelineSettings, features);
            }

            paths.Sort(StringComparer.Ordinal);
            string[] featureArray = features.OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray();
            return new FeatureCoverageBuildData(paths.ToArray(), featureArray, new[]
            {
                "Unity HDRP 14.0.12 asset union.",
                "Active build target quality overrides, conditional Graphics default fallback, enabled scene dependencies, and HDRP:IncludeInBuild labels.",
                "Feature values are read from currentPlatformRenderPipelineSettings; allowShaderVariantStripping is unchanged."
            });
        }

        private static void AddFeatures(RenderPipelineSettings settings, HashSet<string> features)
        {
            if (settings.supportSSR) features.Add("SSR");
            if (settings.supportSSRTransparent) features.Add("SSRTransparent");
            if (settings.supportSSGI) features.Add("SSGI");
            if (settings.supportRayTracing) features.Add("RT");
            if (settings.supportVolumetrics) features.Add("Volumetrics");
            if (settings.supportVolumetricClouds) features.Add("VolumetricClouds");
            if (settings.supportDecals) features.Add("Decals");
            if (settings.supportDecalLayers) features.Add("DecalLayers");
            if (settings.supportShadowMask) features.Add("ShadowMask");
            if (settings.supportSSAO) features.Add("SSAO");
            if (settings.supportSubsurfaceScattering) features.Add("SubsurfaceScattering");
            if (settings.supportMotionVectors) features.Add("MotionVectors");
            if (settings.supportDistortion) features.Add("Distortion");
            if (settings.supportTransparentBackface) features.Add("TransparentBackface");
            if (settings.supportTransparentDepthPrepass) features.Add("TransparentDepthPrepass");
            if (settings.supportTransparentDepthPostpass) features.Add("TransparentDepthPostpass");
            if (settings.supportDitheringCrossFade) features.Add("DitheringCrossFade");
            if (settings.supportLightLayers) features.Add("LightLayers");
            if (settings.supportRuntimeAOVAPI) features.Add("RuntimeAOVAPI");
            if (settings.supportProbeVolumeStreaming) features.Add("ProbeVolumeStreaming");
            if (settings.lightLoopSettings.supportFabricConvolution) features.Add("Fabric");
            if (settings.dynamicResolutionSettings.enabled) features.Add("DynamicRes");
        }

        private static void AddPlatformAssets(HashSet<HDRenderPipelineAsset> assets)
        {
            var platformAssets = new List<HDRenderPipelineAsset>();
            bool resolved = false;
            try
            {
                resolved = EditorUserBuildSettings.activeBuildTarget.TryGetRenderPipelineAssets<HDRenderPipelineAsset>(platformAssets);
            }
            catch (Exception exception)
            {
                Debug.Log("[GraphicsDebugConsole] Platform HDRP asset lookup failed: " + exception.Message);
            }
            if (resolved)
            {
                for (int i = 0; i < platformAssets.Count; i++)
                {
                    if (platformAssets[i] != null)
                        assets.Add(platformAssets[i]);
                }
                return;
            }
            AddQualityAssets(assets);
            AddGraphicsAssetIfNeeded(assets);
        }

        private static void AddQualityAssets(HashSet<HDRenderPipelineAsset> assets)
        {
            string[] names = QualitySettings.names ?? Array.Empty<string>();
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    HDRenderPipelineAsset asset = QualitySettings.GetRenderPipelineAssetAt(i) as HDRenderPipelineAsset;
                    if (asset != null)
                        assets.Add(asset);
                }
                catch
                {
                }
            }
        }

        private static void AddGraphicsAssetIfNeeded(HashSet<HDRenderPipelineAsset> assets)
        {
            string[] names = QualitySettings.names ?? Array.Empty<string>();
            if (names.Length == 0)
            {
                AddDefaultAsset(assets);
                return;
            }
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    if (QualitySettings.GetRenderPipelineAssetAt(i) == null)
                    {
                        AddDefaultAsset(assets);
                        return;
                    }
                }
                catch
                {
                    AddDefaultAsset(assets);
                    return;
                }
            }
        }

        private static void AddDefaultAsset(HashSet<HDRenderPipelineAsset> assets)
        {
            HDRenderPipelineAsset asset = GraphicsSettings.defaultRenderPipeline as HDRenderPipelineAsset;
            if (asset != null)
                assets.Add(asset);
        }

        private static void AddSceneDependencies(HashSet<HDRenderPipelineAsset> assets)
        {
            string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            if (scenes.Length == 0)
                return;
            string[] dependencies = AssetDatabase.GetDependencies(scenes, true);
            for (int i = 0; i < dependencies.Length; i++)
            {
                HDRenderPipelineAsset asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(dependencies[i]);
                if (asset != null)
                    assets.Add(asset);
            }
        }

        private static void EnsureFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + child))
                AssetDatabase.CreateFolder(parent, child);
        }

        private static void AddLabeledAssets(HashSet<HDRenderPipelineAsset> assets)
        {
            string[] guids = AssetDatabase.FindAssets("t:HDRenderPipelineAsset l:HDRP:IncludeInBuild");
            for (int i = 0; i < guids.Length; i++)
            {
                HDRenderPipelineAsset asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guids[i]));
                if (asset != null)
                    assets.Add(asset);
            }
        }
    }

    public readonly struct FeatureCoverageBuildData
    {
        public readonly string[] IncludedAssetPaths;
        public readonly string[] AnySupportedFeatures;
        public readonly string[] Notes;

        public FeatureCoverageBuildData(string[] includedAssetPaths, string[] anySupportedFeatures, string[] notes)
        {
            IncludedAssetPaths = includedAssetPaths;
            AnySupportedFeatures = anySupportedFeatures;
            Notes = notes;
        }
    }
}
