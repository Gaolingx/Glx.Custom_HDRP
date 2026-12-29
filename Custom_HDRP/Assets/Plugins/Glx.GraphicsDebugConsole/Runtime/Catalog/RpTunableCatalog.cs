using System;
using System.Collections.Generic;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.Rendering;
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
        public const string UpscalerModeFieldId = "dynamicRes.upscalerMode";
        public const string DrsEnabledFieldId = "dynamicRes.enabled";
        public const string UpsampleFilterFieldId = "dynamicRes.upsampleFilter";

        public static int GetUpscalerMode(in RenderPipelineSettings settings)
        {
            var drs = settings.dynamicResolutionSettings;
            if (settings.allowDLSSRayReconstruction)
                return 4;
            if (drs.enableDLSS)
                return 3;
            if (!drs.enabled)
                return 0;
            return drs.upsampleFilter == DynamicResUpscaleFilter.TAAU ? 2 : 1;
        }

        public static void SetUpscalerMode(ref RenderPipelineSettings settings, int mode)
        {
            mode = Math.Max(0, Math.Min(4, mode));
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = mode == 1 || mode == 2 || mode == 3;
            drs.enableDLSS = mode == 3;
            settings.allowDLSSRayReconstruction = mode == 4;
            if (mode == 4)
                settings.allowDLSSRRPresent = true;
            if (mode == 2)
                drs.upsampleFilter = DynamicResUpscaleFilter.TAAU;
            else if (drs.upsampleFilter == DynamicResUpscaleFilter.TAAU)
                drs.upsampleFilter = DynamicResUpscaleFilter.CatmullRom;
            settings.dynamicResolutionSettings = drs;
        }

        public static string DescribeRuntimeStatus(ref RenderPipelineSettings settings)
        {
            try
            {
                int mode = GetUpscalerMode(settings);
                var scaleHandler = DynamicResolutionHandler.instance;
                int percent = scaleHandler != null ? Mathf.RoundToInt(scaleHandler.GetCurrentScale() * 100f) : 100;
                Camera camera = FindRepresentativeGameCamera();
                HDAdditionalCameraData hdCam = camera != null && camera.TryGetComponent<HDAdditionalCameraData>(out var data) ? data : null;

                if (mode == 4)
                {
                    var service = DlssRRServiceRegistry.Service;
                    if (service == null)
                        return "RR: runtime service unavailable";
                    var snapshot = service.GetCameraSnapshot(camera != null ? camera.GetInstanceID() : 0);
                    string reason = snapshot.ActiveMode == DlssRRActiveMode.Off ? snapshot.FailureReason : null;
                    return string.IsNullOrEmpty(reason)
                        ? $"RR: {snapshot.ActiveMode} ({snapshot.Availability})"
                        : $"RR: {snapshot.Availability} - {reason}";
                }
                if (mode == 3)
                {
                    if (hdCam == null)
                        return "DLSS-SR: no game camera";
                    string detail = hdCam.streamlineSRRejectionDetailText;
                    return hdCam.streamlineSRActive
                        ? "DLSS-SR: Active"
                        : string.IsNullOrEmpty(detail)
                            ? $"DLSS-SR: {hdCam.streamlineSRRejectionName}"
                            : $"DLSS-SR: {hdCam.streamlineSRRejectionName} - {detail}";
                }
                if (mode == 2)
                {
                    bool active = scaleHandler != null && scaleHandler.DynamicResolutionEnabled() &&
                        scaleHandler.filter == DynamicResUpscaleFilter.TAAU;
                    return active ? $"TAAU: Active ({percent}%)" : "TAAU: inactive (camera DRS disabled)";
                }
                return mode == 1 ? $"Classic DRS: {percent}%" : "Off (native resolution)";
            }
            catch (Exception exception)
            {
                return "Status unavailable: " + exception.GetType().Name;
            }
        }

        private static Camera FindRepresentativeGameCamera()
        {
            Camera main = Camera.main;
            if (main != null && main.cameraType == CameraType.Game)
                return main;
            Camera[] cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; i++)
            {
                if (cameras[i] != null && cameras[i].cameraType == CameraType.Game)
                    return cameras[i];
            }
            return null;
        }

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

            AddDynamicResolution(list);
            AddEnum(list, "rendering.supportedLitShaderMode", "Rendering", "Supported Lit Shader Mode", typeof(RenderPipelineSettings.SupportedLitShaderMode), (ref RenderPipelineSettings s) => (int)s.supportedLitShaderMode, (ref RenderPipelineSettings s, object v) => s.supportedLitShaderMode = (RenderPipelineSettings.SupportedLitShaderMode)Convert.ToInt32(v));
            AddEnum(list, "rendering.msaaSampleCount", "Rendering", "MSAA Sample Count", typeof(MSAASamples), (ref RenderPipelineSettings s) => (int)s.msaaSampleCount, (ref RenderPipelineSettings s, object v) => s.msaaSampleCount = (MSAASamples)Convert.ToInt32(v));
            AddEnum(list, "rendering.colorBufferFormat", "Rendering", "Color Buffer Format", typeof(RenderPipelineSettings.ColorBufferFormat), (ref RenderPipelineSettings s) => (int)s.colorBufferFormat, (ref RenderPipelineSettings s, object v) => s.colorBufferFormat = (RenderPipelineSettings.ColorBufferFormat)Convert.ToInt32(v));
            AddEnum(list, "rendering.customBufferFormat", "Rendering", "Custom Buffer Format", typeof(RenderPipelineSettings.CustomBufferFormat), (ref RenderPipelineSettings s) => (int)s.customBufferFormat, (ref RenderPipelineSettings s, object v) => s.customBufferFormat = (RenderPipelineSettings.CustomBufferFormat)Convert.ToInt32(v));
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
            {
                Array values = Enum.GetValues(enumType);
                string[] names = new string[values.Length];
                int[] enumValues = new int[values.Length];
                for (int i = 0; i < values.Length; i++)
                {
                    object raw = values.GetValue(i);
                    names[i] = Enum.GetName(enumType, raw);
                    enumValues[i] = Convert.ToInt32(raw);
                }
                descriptor.EnumNames = names;
                descriptor.EnumValues = enumValues;
            }
            list.Add(new RpBinding { Descriptor = descriptor, Get = getter, Set = setter });
        }

        private static void AddReadOnly(List<RpBinding> list, string id, string group, string label, RpValueKind kind, RpGetter getter)
        {
            list.Add(new RpBinding { Descriptor = Descriptor(id, group, label, kind, null, false, 0, 0), Get = getter, Set = null });
        }

        private static void AddDynamicResolution(List<RpBinding> list)
        {
            list.Add(new RpBinding
            {
                Descriptor = LiveDescriptor(UpscalerModeFieldId, "Upscaler Mode", RpValueKind.Enum, 0, 0),
                Get = (ref RenderPipelineSettings s) => GetUpscalerMode(s),
                Set = (ref RenderPipelineSettings s, object v) => SetUpscalerMode(ref s, Convert.ToInt32(v))
            });
            var modeDescriptor = list[list.Count - 1].Descriptor;
            modeDescriptor.EnumNames = new[] { "Off", "Dynamic Resolution", "TAAU", "DLSS Super Resolution", "DLSS Ray Reconstruction" };

            AddLiveBool(list, DrsEnabledFieldId, "Dynamic Resolution Enabled", (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.enabled, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.enabled = Convert.ToBoolean(v); s.dynamicResolutionSettings = d; });
            AddLiveBool(list, "dynamicRes.forceResolution", "Force Resolution Percentage", (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.forceResolution, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.forceResolution = Convert.ToBoolean(v); s.dynamicResolutionSettings = d; });
            AddLiveFloat(list, "dynamicRes.forcedPercentage", "Forced Percentage", 10, 200, (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.forcedPercentage, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.forcedPercentage = Convert.ToSingle(v); s.dynamicResolutionSettings = d; });
            AddLiveFloat(list, "dynamicRes.minPercentage", "Min Percentage", 10, 100, (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.minPercentage, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.minPercentage = Convert.ToSingle(v); s.dynamicResolutionSettings = d; });
            AddLiveFloat(list, "dynamicRes.maxPercentage", "Max Percentage", 10, 100, (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.maxPercentage, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.maxPercentage = Convert.ToSingle(v); s.dynamicResolutionSettings = d; });

            var typeDesc = LiveDescriptor("dynamicRes.dynResType", "DRS Type", RpValueKind.Enum, 0, 0);
            typeDesc.EnumNames = new[] { "Software", "Hardware" };
            list.Add(new RpBinding
            {
                Descriptor = typeDesc,
                Get = (ref RenderPipelineSettings s) => (int)s.dynamicResolutionSettings.dynResType,
                Set = (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.dynResType = (DynamicResolutionType)Convert.ToInt32(v); s.dynamicResolutionSettings = d; }
            });

            var filterDesc = LiveDescriptor(UpsampleFilterFieldId, "Classic Upscale Filter", RpValueKind.Enum, 0, 0);
            filterDesc.EnumNames = new[] { "Catmull-Rom", "Contrast Adaptive Sharpen", "FSR 1.0", "TAAU" };
            filterDesc.EnumValues = new[]
            {
                (int)DynamicResUpscaleFilter.CatmullRom,
                (int)DynamicResUpscaleFilter.ContrastAdaptiveSharpen,
                (int)DynamicResUpscaleFilter.EdgeAdaptiveScalingUpres,
                (int)DynamicResUpscaleFilter.TAAU
            };
            list.Add(new RpBinding
            {
                Descriptor = filterDesc,
                Get = (ref RenderPipelineSettings s) => (int)s.dynamicResolutionSettings.upsampleFilter,
                Set = (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.upsampleFilter = (DynamicResUpscaleFilter)Convert.ToInt32(v); s.dynamicResolutionSettings = d; }
            });

            AddLiveBool(list, "dynamicRes.useMipBias", "Use Mip Bias", (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.useMipBias, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.useMipBias = Convert.ToBoolean(v); s.dynamicResolutionSettings = d; });

            var injectionDesc = LiveDescriptor("dynamicRes.DLSSInjectionPoint", "DLSS Injection Point", RpValueKind.Enum, 0, 0);
            injectionDesc.EnumNames = new[] { "Before Post Process", "After Depth Of Field", "After Post Process" };
            list.Add(new RpBinding
            {
                Descriptor = injectionDesc,
                Get = (ref RenderPipelineSettings s) => (int)s.dynamicResolutionSettings.DLSSInjectionPoint,
                Set = (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.DLSSInjectionPoint = (DynamicResolutionHandler.UpsamplerScheduleType)Convert.ToInt32(v); s.dynamicResolutionSettings = d; }
            });

            AddLiveFloat(list, "dynamicRes.DLSSSharpness", "Legacy DLSS Sharpness", 0, 1, (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.DLSSSharpness, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.DLSSSharpness = Convert.ToSingle(v); s.dynamicResolutionSettings = d; });
            AddLiveBool(list, "dynamicRes.fsrOverrideSharpness", "FSR Override Sharpness", (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.fsrOverrideSharpness, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.fsrOverrideSharpness = Convert.ToBoolean(v); s.dynamicResolutionSettings = d; });
            AddLiveFloat(list, "dynamicRes.fsrSharpness", "FSR Sharpness", 0, 1, (ref RenderPipelineSettings s) => s.dynamicResolutionSettings.fsrSharpness, (ref RenderPipelineSettings s, object v) => { var d = s.dynamicResolutionSettings; d.fsrSharpness = Convert.ToSingle(v); s.dynamicResolutionSettings = d; });

            var resolutionModeDesc = LiveDescriptor("dynamicRes.dlssResolutionMode", "DLSS Resolution Mode", RpValueKind.Enum, 0, 1);
            resolutionModeDesc.EnumNames = new[] { "Preset", "Custom Scale" };
            list.Add(new RpBinding
            {
                Descriptor = resolutionModeDesc,
                Get = (ref RenderPipelineSettings s) => (int)s.dlssResolutionMode,
                Set = (ref RenderPipelineSettings s, object v) => s.dlssResolutionMode = (DlssResolutionMode)Math.Max(0, Math.Min(1, Convert.ToInt32(v)))
            });
            var resolutionPresetDesc = LiveDescriptor("dynamicRes.dlssResolutionPreset", "DLSS Quality Preset", RpValueKind.Enum, 0, 4);
            resolutionPresetDesc.EnumNames = new[] { "Performance", "Balanced", "Quality", "Ultra Performance", "DLAA" };
            list.Add(new RpBinding
            {
                Descriptor = resolutionPresetDesc,
                Get = (ref RenderPipelineSettings s) => (int)s.dlssResolutionPreset,
                Set = (ref RenderPipelineSettings s, object v) => s.dlssResolutionPreset = (DlssResolutionPreset)Math.Max(0, Math.Min(4, Convert.ToInt32(v)))
            });
            AddLiveFloat(list, "dynamicRes.dlssResolutionCustomScale", "DLSS Custom Render Scale", 0, 1, (ref RenderPipelineSettings s) => s.dlssResolutionCustomScale, (ref RenderPipelineSettings s, object v) => s.dlssResolutionCustomScale = Convert.ToSingle(v));
            var presetDesc = LiveDescriptor("dynamicRes.dlssRRPreset", "DLSS-RR Preset", RpValueKind.Enum, 0, 0);
            presetDesc.EnumNames = new[] { "Default", "D", "E", "F" };
            list.Add(new RpBinding
            {
                Descriptor = presetDesc,
                Get = (ref RenderPipelineSettings s) => (int)s.dlssRRPreset,
                Set = (ref RenderPipelineSettings s, object v) => s.dlssRRPreset = (DlssRRPreset)Convert.ToInt32(v)
            });
            AddLiveBool(list, "dynamicRes.dlssRRUseCustomContentProfile", "DLSS-RR Use Custom Content Profile", (ref RenderPipelineSettings s) => s.dlssRRUseCustomContentProfile, (ref RenderPipelineSettings s, object v) => s.dlssRRUseCustomContentProfile = Convert.ToBoolean(v));
            AddLiveInt(list, "dynamicRes.dlssRRContentProfileId", "DLSS-RR Content Profile Id", 0, int.MaxValue,
                (ref RenderPipelineSettings s) => (int)Math.Min(s.dlssRRContentProfileId, int.MaxValue),
                (ref RenderPipelineSettings s, object v) => s.dlssRRContentProfileId = (ulong)Math.Max(0, Convert.ToInt32(v)));
            AddLiveInt(list, "dynamicRes.dlssRRContentProfileVersion", "DLSS-RR Content Profile Version", 0, int.MaxValue,
                (ref RenderPipelineSettings s) => (int)Math.Min(s.dlssRRContentProfileVersion, int.MaxValue),
                (ref RenderPipelineSettings s, object v) => s.dlssRRContentProfileVersion = (uint)Math.Max(0, Convert.ToInt32(v)));
            AddLiveInt(list, "dynamicRes.dlssRRContentProfileProducerVersion", "DLSS-RR Content Producer Version", 0, int.MaxValue,
                (ref RenderPipelineSettings s) => (int)Math.Min(s.dlssRRContentProfileProducerVersion, int.MaxValue),
                (ref RenderPipelineSettings s, object v) => s.dlssRRContentProfileProducerVersion = (uint)Math.Max(0, Convert.ToInt32(v)));
            AddLiveInt(list, "dynamicRes.dlssRRContentSupportedClassMask", "DLSS-RR Content Class Mask", 0, int.MaxValue,
                (ref RenderPipelineSettings s) => (int)Math.Min((ulong)s.dlssRRContentSupportedClasses, int.MaxValue),
                (ref RenderPipelineSettings s, object v) => s.dlssRRContentSupportedClasses = (DlssRRRenderableClass)(ulong)Math.Max(0, Convert.ToInt32(v)));
            var policyDesc = LiveDescriptor("dynamicRes.dlssRRContentTransparencyPolicy", "DLSS-RR Transparency Policy", RpValueKind.Enum, 0, 1);
            policyDesc.EnumNames = new[] { "Unsupported", "Color Before Transparency" };
            list.Add(new RpBinding
            {
                Descriptor = policyDesc,
                Get = (ref RenderPipelineSettings s) => (int)s.dlssRRContentTransparencyPolicy,
                Set = (ref RenderPipelineSettings s, object v) => s.dlssRRContentTransparencyPolicy = (DlssRRTransparencyPolicy)Math.Max(0, Math.Min(1, Convert.ToInt32(v)))
            });
            AddLiveBool(list, "dynamicRes.dlssRRContentSssGuideExpected", "DLSS-RR Content SSS Guide Expected", (ref RenderPipelineSettings s) => s.dlssRRContentSssGuideExpected, (ref RenderPipelineSettings s, object v) => s.dlssRRContentSssGuideExpected = Convert.ToBoolean(v));
            AddLiveBool(list, "dynamicRes.dlssRRContentRtSssGuideExpected", "DLSS-RR Content RT SSS Guide Expected", (ref RenderPipelineSettings s) => s.dlssRRContentRtSssGuideExpected, (ref RenderPipelineSettings s, object v) => s.dlssRRContentRtSssGuideExpected = Convert.ToBoolean(v));
            AddLiveBool(list, "dynamicRes.dlssRRContentSpecularHitDistanceExpected", "DLSS-RR Content Hit Distance Expected", (ref RenderPipelineSettings s) => s.dlssRRContentSpecularHitDistanceExpected, (ref RenderPipelineSettings s, object v) => s.dlssRRContentSpecularHitDistanceExpected = Convert.ToBoolean(v));

            list.Add(new RpBinding
            {
                Descriptor = Descriptor("dynamicRes.runtimeStatus", "DynamicRes", "Runtime Upscaler Status", RpValueKind.Int, null, false, 0, 0),
                Get = (ref RenderPipelineSettings s) => DescribeRuntimeStatus(ref s),
                Set = null
            });
        }

        private static void AddLiveBool(List<RpBinding> list, string id, string label, RpGetter getter, RpSetter setter)
        {
            list.Add(new RpBinding { Descriptor = LiveDescriptor(id, label, RpValueKind.Bool, 0, 1), Get = getter, Set = setter });
        }

        private static void AddLiveFloat(List<RpBinding> list, string id, string label, double min, double max, RpGetter getter, RpSetter setter)
        {
            list.Add(new RpBinding { Descriptor = LiveDescriptor(id, label, RpValueKind.Float, min, max), Get = getter, Set = setter });
        }

        private static void AddLiveInt(List<RpBinding> list, string id, string label, double min, double max, RpGetter getter, RpSetter setter)
        {
            list.Add(new RpBinding { Descriptor = LiveDescriptor(id, label, RpValueKind.Int, min, max), Get = getter, Set = setter });
        }

        private static RpFieldDescriptor LiveDescriptor(string id, string label, RpValueKind kind, double min, double max)
        {
            RpFieldDescriptor descriptor = Descriptor(id, "DynamicRes", label, kind, null, true, min, max);
            descriptor.RebuildRequired = false;
            descriptor.EditCommand = CommandKind.EditRpField;
            descriptor.EditPhase = CommandPhase.Immediate;
            descriptor.CommandKeyPrefix = "rp:";
            descriptor.Tooltip = label + " (applies live without rebuilding HDRP)";
            return descriptor;
        }

        private static RpFieldDescriptor Descriptor(string id, string group, string label, RpValueKind kind, string gate, bool editable, double min, double max)
        {
            return new RpFieldDescriptor { Id = id, GroupId = group, Label = label, Tooltip = id, Kind = kind, RebuildRequired = true, FeatureGate = gate, Min = min, Max = max, Step = kind == RpValueKind.Float ? 0.01 : 1, Editable = editable };
        }
    }
}
