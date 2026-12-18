using System;
using System.Collections.Generic;
using UnityEngine.Rendering.HighDefinition;

namespace Glx.GraphicsDebug.Runtime.Catalog
{
    using Glx.GraphicsDebug.Core;

    public delegate object RpGetter(ref RenderPipelineSettings settings);
    public delegate void RpSetter(ref RenderPipelineSettings settings, object value);

    public sealed class RpBinding
    {
        public RpFieldDescriptor Descriptor;
        public RpGetter Get;
        public RpSetter Set;

        public object Read(ref RenderPipelineSettings settings)
        {
            return Get == null ? null : Get(ref settings);
        }

        public bool Write(ref RenderPipelineSettings settings, object value)
        {
            if (Set == null)
                return false;
            Set(ref settings, value);
            return true;
        }
    }

    public static class RpTunableCatalog
    {
        private static readonly IReadOnlyList<RpBinding> s_Bindings = Build();

        public static IReadOnlyList<RpBinding> Bindings => s_Bindings;

        public static RpBinding Find(string id)
        {
            for (int i = 0; i < s_Bindings.Count; i++)
            {
                if (string.Equals(s_Bindings[i].Descriptor.Id, id, StringComparison.Ordinal))
                    return s_Bindings[i];
            }
            return null;
        }

        private static List<RpBinding> Build()
        {
            var list = new List<RpBinding>();
            AddInt(list, "lightLoop.maxDirectionalLightsOnScreen", "LightLoop", "Max Directional Lights", refGetter: (ref RenderPipelineSettings s) => s.lightLoopSettings.maxDirectionalLightsOnScreen, refSetter: (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.maxDirectionalLightsOnScreen = Convert.ToInt32(v); s.lightLoopSettings = x; }, 0, 4096);
            AddInt(list, "lightLoop.maxPunctualLightsOnScreen", "LightLoop", "Max Punctual Lights", (ref RenderPipelineSettings s) => s.lightLoopSettings.maxPunctualLightsOnScreen, (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.maxPunctualLightsOnScreen = Convert.ToInt32(v); s.lightLoopSettings = x; }, 0, 4096);
            AddInt(list, "lightLoop.maxAreaLightsOnScreen", "LightLoop", "Max Area Lights", (ref RenderPipelineSettings s) => s.lightLoopSettings.maxAreaLightsOnScreen, (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.maxAreaLightsOnScreen = Convert.ToInt32(v); s.lightLoopSettings = x; }, 0, 4096);
            AddInt(list, "lightLoop.maxDecalsOnScreen", "LightLoop", "Max Decals", (ref RenderPipelineSettings s) => s.lightLoopSettings.maxDecalsOnScreen, (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.maxDecalsOnScreen = Convert.ToInt32(v); s.lightLoopSettings = x; }, 0, 4096);
            AddInt(list, "lightLoop.maxCubeReflectionOnScreen", "LightLoop", "Max Cube Reflections", (ref RenderPipelineSettings s) => s.lightLoopSettings.maxCubeReflectionOnScreen, (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.maxCubeReflectionOnScreen = Convert.ToInt32(v); s.lightLoopSettings = x; }, 0, 4096);
            AddInt(list, "lightLoop.maxPlanarReflectionOnScreen", "LightLoop", "Max Planar Reflections", (ref RenderPipelineSettings s) => s.lightLoopSettings.maxPlanarReflectionOnScreen, (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.maxPlanarReflectionOnScreen = Convert.ToInt32(v); s.lightLoopSettings = x; }, 0, 4096);
            AddInt(list, "lightLoop.maxLightsPerClusterCell", "LightLoop", "Max Lights Per Cluster Cell", (ref RenderPipelineSettings s) => s.lightLoopSettings.maxLightsPerClusterCell, (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.maxLightsPerClusterCell = Convert.ToInt32(v); s.lightLoopSettings = x; }, 1, 1024);
            AddInt(list, "lightLoop.maxLocalVolumetricFogOnScreen", "LightLoop", "Max Local Volumetric Fog", (ref RenderPipelineSettings s) => s.lightLoopSettings.maxLocalVolumetricFogOnScreen, (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.maxLocalVolumetricFogOnScreen = Convert.ToInt32(v); s.lightLoopSettings = x; }, 0, 4096);
            AddBool(list, "lightLoop.supportFabricConvolution", "LightLoop", "Support Fabric Convolution", "Fabric", (ref RenderPipelineSettings s) => s.lightLoopSettings.supportFabricConvolution, (ref RenderPipelineSettings s, object v) => { var x = s.lightLoopSettings; x.supportFabricConvolution = Convert.ToBoolean(v); s.lightLoopSettings = x; });

            AddInt(list, "shadows.maxShadowRequests", "Shadows", "Max Shadow Requests", (ref RenderPipelineSettings s) => s.hdShadowInitParams.maxShadowRequests, (ref RenderPipelineSettings s, object v) => { var x = s.hdShadowInitParams; x.maxShadowRequests = Convert.ToInt32(v); s.hdShadowInitParams = x; }, 0, 4096);
            AddEnum(list, "shadows.shadowFilteringQuality", "Shadows", "Shadow Filtering Quality", typeof(HDShadowFilteringQuality), (ref RenderPipelineSettings s) => s.hdShadowInitParams.shadowFilteringQuality, (ref RenderPipelineSettings s, object v) => { var x = s.hdShadowInitParams; x.shadowFilteringQuality = (HDShadowFilteringQuality)Enum.ToObject(typeof(HDShadowFilteringQuality), Convert.ToInt32(v)); s.hdShadowInitParams = x; });
            AddEnum(list, "shadows.areaShadowFilteringQuality", "Shadows", "Area Shadow Filtering Quality", typeof(HDAreaShadowFilteringQuality), (ref RenderPipelineSettings s) => s.hdShadowInitParams.areaShadowFilteringQuality, (ref RenderPipelineSettings s, object v) => { var x = s.hdShadowInitParams; x.areaShadowFilteringQuality = (HDAreaShadowFilteringQuality)Enum.ToObject(typeof(HDAreaShadowFilteringQuality), Convert.ToInt32(v)); s.hdShadowInitParams = x; });
            AddInt(list, "shadows.punctualLightShadowAtlas.shadowAtlasResolution", "Shadows", "Punctual Shadow Atlas Resolution", (ref RenderPipelineSettings s) => s.hdShadowInitParams.punctualLightShadowAtlas.shadowAtlasResolution, (ref RenderPipelineSettings s, object v) => { var x = s.hdShadowInitParams; var atlas = x.punctualLightShadowAtlas; atlas.shadowAtlasResolution = Convert.ToInt32(v); x.punctualLightShadowAtlas = atlas; s.hdShadowInitParams = x; }, 16, 16384);
            AddInt(list, "shadows.areaLightShadowAtlas.shadowAtlasResolution", "Shadows", "Area Shadow Atlas Resolution", (ref RenderPipelineSettings s) => s.hdShadowInitParams.areaLightShadowAtlas.shadowAtlasResolution, (ref RenderPipelineSettings s, object v) => { var x = s.hdShadowInitParams; var atlas = x.areaLightShadowAtlas; atlas.shadowAtlasResolution = Convert.ToInt32(v); x.areaLightShadowAtlas = atlas; s.hdShadowInitParams = x; }, 16, 16384);
            AddBool(list, "shadows.punctualLightShadowAtlas.useDynamicViewportRescale", "Shadows", "Punctual Dynamic Viewport Rescale", null, (ref RenderPipelineSettings s) => s.hdShadowInitParams.punctualLightShadowAtlas.useDynamicViewportRescale, (ref RenderPipelineSettings s, object v) => { var x = s.hdShadowInitParams; var atlas = x.punctualLightShadowAtlas; atlas.useDynamicViewportRescale = Convert.ToBoolean(v); x.punctualLightShadowAtlas = atlas; s.hdShadowInitParams = x; });
            AddBool(list, "shadows.cachedPunctualLightShadowAtlas", "Shadows", "Cached Punctual Shadow Atlas", null, (ref RenderPipelineSettings s) => s.hdShadowInitParams.cachedPunctualLightShadowAtlas > 0, (ref RenderPipelineSettings s, object v) => { var x = s.hdShadowInitParams; x.cachedPunctualLightShadowAtlas = Convert.ToBoolean(v) ? Math.Max(1, x.cachedPunctualLightShadowAtlas) : 0; s.hdShadowInitParams = x; });
            AddBool(list, "shadows.allowDirectionalMixedCachedShadows", "Shadows", "Allow Directional Mixed Cached Shadows", null, (ref RenderPipelineSettings s) => s.hdShadowInitParams.allowDirectionalMixedCachedShadows, (ref RenderPipelineSettings s, object v) => { var x = s.hdShadowInitParams; x.allowDirectionalMixedCachedShadows = Convert.ToBoolean(v); s.hdShadowInitParams = x; });

            AddInt(list, "postProcess.lutSize", "PostProcess", "LUT Size", (ref RenderPipelineSettings s) => s.postProcessSettings.lutSize, (ref RenderPipelineSettings s, object v) => { var x = s.postProcessSettings; x.lutSize = Convert.ToInt32(v); s.postProcessSettings = x; }, 16, 65);
            AddEnum(list, "postProcess.lutFormat", "PostProcess", "LUT Format", typeof(GradingLutFormat), (ref RenderPipelineSettings s) => s.postProcessSettings.lutFormat, (ref RenderPipelineSettings s, object v) => { var x = s.postProcessSettings; x.lutFormat = (GradingLutFormat)Enum.ToObject(typeof(GradingLutFormat), Convert.ToInt32(v)); s.postProcessSettings = x; });
            AddEnum(list, "postProcess.bufferFormat", "PostProcess", "Buffer Format", typeof(PostProcessBufferFormat), (ref RenderPipelineSettings s) => s.postProcessSettings.bufferFormat, (ref RenderPipelineSettings s, object v) => { var x = s.postProcessSettings; x.bufferFormat = (PostProcessBufferFormat)Enum.ToObject(typeof(PostProcessBufferFormat), Convert.ToInt32(v)); s.postProcessSettings = x; });

            AddInt(list, "decals.drawDistance", "Decals", "Draw Distance", (ref RenderPipelineSettings s) => s.decalSettings.drawDistance, (ref RenderPipelineSettings s, object v) => { var x = s.decalSettings; x.drawDistance = Convert.ToInt32(v); s.decalSettings = x; }, 0, 100000);
            AddInt(list, "decals.atlasWidth", "Decals", "Atlas Width", (ref RenderPipelineSettings s) => s.decalSettings.atlasWidth, (ref RenderPipelineSettings s, object v) => { var x = s.decalSettings; x.atlasWidth = Convert.ToInt32(v); s.decalSettings = x; }, 16, 16384);
            AddInt(list, "decals.atlasHeight", "Decals", "Atlas Height", (ref RenderPipelineSettings s) => s.decalSettings.atlasHeight, (ref RenderPipelineSettings s, object v) => { var x = s.decalSettings; x.atlasHeight = Convert.ToInt32(v); s.decalSettings = x; }, 16, 16384);
            AddBool(list, "decals.perChannelMask", "Decals", "Per Channel Mask", "Decals", (ref RenderPipelineSettings s) => s.decalSettings.perChannelMask, (ref RenderPipelineSettings s, object v) => { var x = s.decalSettings; x.perChannelMask = Convert.ToBoolean(v); s.decalSettings = x; });

            AddFeature(list, "features.supportSSR", "Support SSR", "SSR", (ref RenderPipelineSettings s) => s.supportSSR, (ref RenderPipelineSettings s, object v) => s.supportSSR = Convert.ToBoolean(v));
            AddFeature(list, "features.supportSSRTransparent", "Support Transparent SSR", "SSRTransparent", (ref RenderPipelineSettings s) => s.supportSSRTransparent, (ref RenderPipelineSettings s, object v) => s.supportSSRTransparent = Convert.ToBoolean(v));
            AddFeature(list, "features.supportSSGI", "Support SSGI", "SSGI", (ref RenderPipelineSettings s) => s.supportSSGI, (ref RenderPipelineSettings s, object v) => s.supportSSGI = Convert.ToBoolean(v));
            AddFeature(list, "features.supportSSAO", "Support SSAO", "SSAO", (ref RenderPipelineSettings s) => s.supportSSAO, (ref RenderPipelineSettings s, object v) => s.supportSSAO = Convert.ToBoolean(v));
            AddFeature(list, "features.supportVolumetrics", "Support Volumetrics", "Volumetrics", (ref RenderPipelineSettings s) => s.supportVolumetrics, (ref RenderPipelineSettings s, object v) => s.supportVolumetrics = Convert.ToBoolean(v));
            AddFeature(list, "features.supportVolumetricClouds", "Support Volumetric Clouds", "VolumetricClouds", (ref RenderPipelineSettings s) => s.supportVolumetricClouds, (ref RenderPipelineSettings s, object v) => s.supportVolumetricClouds = Convert.ToBoolean(v));
            AddFeature(list, "features.supportSubsurfaceScattering", "Support Subsurface Scattering", "SubsurfaceScattering", (ref RenderPipelineSettings s) => s.supportSubsurfaceScattering, (ref RenderPipelineSettings s, object v) => s.supportSubsurfaceScattering = Convert.ToBoolean(v));
            AddFeature(list, "features.supportDecals", "Support Decals", "Decals", (ref RenderPipelineSettings s) => s.supportDecals, (ref RenderPipelineSettings s, object v) => s.supportDecals = Convert.ToBoolean(v));
            AddFeature(list, "features.supportDecalLayers", "Support Decal Layers", "DecalLayers", (ref RenderPipelineSettings s) => s.supportDecalLayers, (ref RenderPipelineSettings s, object v) => s.supportDecalLayers = Convert.ToBoolean(v));
            AddFeature(list, "features.supportMotionVectors", "Support Motion Vectors", "MotionVectors", (ref RenderPipelineSettings s) => s.supportMotionVectors, (ref RenderPipelineSettings s, object v) => s.supportMotionVectors = Convert.ToBoolean(v));
            AddFeature(list, "features.supportDistortion", "Support Distortion", "Distortion", (ref RenderPipelineSettings s) => s.supportDistortion, (ref RenderPipelineSettings s, object v) => s.supportDistortion = Convert.ToBoolean(v));
            AddFeature(list, "features.supportTransparentBackface", "Support Transparent Backface", "TransparentBackface", (ref RenderPipelineSettings s) => s.supportTransparentBackface, (ref RenderPipelineSettings s, object v) => s.supportTransparentBackface = Convert.ToBoolean(v));
            AddFeature(list, "features.supportTransparentDepthPrepass", "Support Transparent Depth Prepass", "TransparentDepthPrepass", (ref RenderPipelineSettings s) => s.supportTransparentDepthPrepass, (ref RenderPipelineSettings s, object v) => s.supportTransparentDepthPrepass = Convert.ToBoolean(v));
            AddFeature(list, "features.supportTransparentDepthPostpass", "Support Transparent Depth Postpass", "TransparentDepthPostpass", (ref RenderPipelineSettings s) => s.supportTransparentDepthPostpass, (ref RenderPipelineSettings s, object v) => s.supportTransparentDepthPostpass = Convert.ToBoolean(v));
            AddFeature(list, "features.supportDitheringCrossFade", "Support Dithering Cross Fade", "DitheringCrossFade", (ref RenderPipelineSettings s) => s.supportDitheringCrossFade, (ref RenderPipelineSettings s, object v) => s.supportDitheringCrossFade = Convert.ToBoolean(v));
            AddFeature(list, "features.supportShadowMask", "Support Shadow Mask", "ShadowMask", (ref RenderPipelineSettings s) => s.supportShadowMask, (ref RenderPipelineSettings s, object v) => s.supportShadowMask = Convert.ToBoolean(v));
            AddFeature(list, "features.supportLightLayers", "Support Light Layers", "LightLayers", (ref RenderPipelineSettings s) => s.supportLightLayers, (ref RenderPipelineSettings s, object v) => s.supportLightLayers = Convert.ToBoolean(v));
            AddFeature(list, "features.supportRayTracing", "Support Ray Tracing", "RT", (ref RenderPipelineSettings s) => s.supportRayTracing, (ref RenderPipelineSettings s, object v) => s.supportRayTracing = Convert.ToBoolean(v));
            AddFeature(list, "features.supportRuntimeAOVAPI", "Support Runtime AOV API", "RuntimeAOVAPI", (ref RenderPipelineSettings s) => s.supportRuntimeAOVAPI, (ref RenderPipelineSettings s, object v) => s.supportRuntimeAOVAPI = Convert.ToBoolean(v));
            AddFeature(list, "features.supportProbeVolumeStreaming", "Support Probe Volume Streaming", "ProbeVolumeStreaming", (ref RenderPipelineSettings s) => s.supportProbeVolumeStreaming, (ref RenderPipelineSettings s, object v) => s.supportProbeVolumeStreaming = Convert.ToBoolean(v));

            AddReadOnly(list, "dynamicRes.dynamicResolutionSettings", "DynamicRes", "Dynamic Resolution Settings", RpValueKind.BoolScalable, (ref RenderPipelineSettings s) => s.dynamicResolutionSettings);
            AddReadOnly(list, "rendering.supportedLitShaderMode", "Rendering", "Supported Lit Shader Mode", RpValueKind.Enum, (ref RenderPipelineSettings s) => s.supportedLitShaderMode);
            AddReadOnly(list, "rendering.msaaSampleCount", "Rendering", "MSAA Sample Count", RpValueKind.Enum, (ref RenderPipelineSettings s) => s.msaaSampleCount);
            AddReadOnly(list, "rendering.colorBufferFormat", "Rendering", "Color Buffer Format", RpValueKind.Enum, (ref RenderPipelineSettings s) => s.colorBufferFormat);
            AddReadOnly(list, "rendering.customBufferFormat", "Rendering", "Custom Buffer Format", RpValueKind.Enum, (ref RenderPipelineSettings s) => s.customBufferFormat);
            AddReadOnly(list, "scalable.lodBias", "Scalable", "LOD Bias", RpValueKind.FloatScalable, (ref RenderPipelineSettings s) => s.lodBias);
            AddReadOnly(list, "scalable.maximumLODLevel", "Scalable", "Maximum LOD Level", RpValueKind.IntScalable, (ref RenderPipelineSettings s) => s.maximumLODLevel);
            AddReadOnly(list, "scalable.sssSampleBudget", "Scalable", "SSS Sample Budget", RpValueKind.IntScalable, (ref RenderPipelineSettings s) => s.sssSampleBudget);
            return list;
        }

        private static void AddInt(List<RpBinding> list, string id, string group, string label, RpGetter refGetter, RpSetter refSetter, double min, double max)
        {
            list.Add(new RpBinding { Descriptor = Descriptor(id, group, label, RpValueKind.Int, null, true, min, max), Get = refGetter, Set = refSetter });
        }

        private static void AddBool(List<RpBinding> list, string id, string group, string label, string gate, RpGetter refGetter, RpSetter refSetter)
        {
            list.Add(new RpBinding { Descriptor = Descriptor(id, group, label, RpValueKind.Bool, gate, true, 0, 1), Get = refGetter, Set = refSetter });
        }

        private static void AddFeature(List<RpBinding> list, string id, string label, string gate, RpGetter getter, RpSetter setter)
        {
            AddBool(list, id, "Features", label, gate, getter, setter);
        }

        private static void AddEnum(List<RpBinding> list, string id, string group, string label, Type enumType, RpGetter getter, RpSetter setter)
        {
            RpFieldDescriptor descriptor = Descriptor(id, group, label, RpValueKind.Enum, null, true, 0, 0);
            if (enumType != null)
                descriptor.EnumNames = Enum.GetNames(enumType);
            list.Add(new RpBinding { Descriptor = descriptor, Get = getter, Set = setter });
        }

        private static void AddReadOnly(List<RpBinding> list, string id, string group, string label, RpValueKind kind, RpGetter getter)
        {
            list.Add(new RpBinding { Descriptor = Descriptor(id, group, label, kind, null, false, 0, 0), Get = getter, Set = null });
        }

        private static RpFieldDescriptor Descriptor(string id, string group, string label, RpValueKind kind, string gate, bool editable, double min, double max)
        {
            return new RpFieldDescriptor { Id = id, GroupId = group, Label = label, Tooltip = id, Kind = kind, RebuildRequired = true, FeatureGate = gate, Min = min, Max = max, Step = kind == RpValueKind.Float ? 0.01 : 1, Editable = editable };
        }
    }
}
