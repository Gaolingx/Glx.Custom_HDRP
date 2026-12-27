using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace UnityEditor.Rendering.HighDefinition
{
    using CED = CoreEditorDrawer<SerializedHDCamera>;

    static partial class HDCameraUI
    {
        partial class Rendering
        {
            enum AdditionalProperties
            {
                Rendering = 1 << 5,
            }
            readonly static AdditionalPropertiesState<AdditionalProperties, HDAdditionalCameraData> k_AdditionalPropertiesState = new AdditionalPropertiesState<AdditionalProperties, HDAdditionalCameraData>(0, "HDRP");
            static bool s_IsRunningTAAU = false;


            public static readonly CED.IDrawer RenderingDrawer = CED.Group(
                CED.Group(
                    Drawer_Rendering_AllowDynamicResolution,
                    Drawer_Rendering_Antialiasing
                    ),
                AntialiasingModeDrawer(
                    HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing,
                    Drawer_Rendering_Antialiasing_SMAA),
                AntialiasingModeDrawer(
                    HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing,
                    Drawer_Rendering_Antialiasing_TAA),
                CED.Group(
                    CameraUI.Rendering.Drawer_Rendering_StopNaNs,
                    CameraUI.Rendering.Drawer_Rendering_Dithering,
                    CameraUI.Rendering.Drawer_Rendering_CullingMask,
                    CameraUI.Rendering.Drawer_Rendering_OcclusionCulling,
                    Drawer_Rendering_ExposureTarget,
                    Drawer_Rendering_RenderingPath,
                    Drawer_Rendering_CameraWarnings
                    ),
                CED.Conditional(
                    (serialized, owner) => !serialized.passThrough.boolValue && serialized.customRenderingSettings.boolValue,
                    (serialized, owner) => FrameSettingsUI.Inspector().Draw(serialized.frameSettings, owner)
                )
            );

            public static readonly CED.IDrawer Drawer = CED.AdditionalPropertiesFoldoutGroup(CameraUI.Rendering.Styles.header, Expandable.Rendering, k_ExpandedState, AdditionalProperties.Rendering, k_AdditionalPropertiesState, RenderingDrawer, Draw_Rendering_Advanced);

            internal static void RegisterEditor(HDCameraEditor editor)
            {
                k_AdditionalPropertiesState.RegisterEditor(editor);
            }

            internal static void UnregisterEditor(HDCameraEditor editor)
            {
                k_AdditionalPropertiesState.UnregisterEditor(editor);
            }

            [SetAdditionalPropertiesVisibility]
            internal static void SetAdditionalPropertiesVisibility(bool value)
            {
                if (value)
                    k_AdditionalPropertiesState.ShowAll();
                else
                    k_AdditionalPropertiesState.HideAll();
            }

            static void Draw_Rendering_Advanced(SerializedHDCamera p, Editor owner)
            { }

            public static readonly CED.IDrawer DrawerPreset = CED.FoldoutGroup(
                CameraUI.Rendering.Styles.header,
                Expandable.Rendering,
                k_ExpandedState,
                FoldoutOption.Indent,
                CameraUI.Rendering.Drawer_Rendering_CullingMask,
                CameraUI.Rendering.Drawer_Rendering_OcclusionCulling
            );

            static void Drawer_Rendering_AllowDynamicResolution(SerializedHDCamera p, Editor owner)
            {
                CameraUI.Output.Drawer_Output_AllowDynamicResolution(p, owner);

                var dynamicResSettings = HDRenderPipeline.currentAsset.currentPlatformRenderPipelineSettings.dynamicResolutionSettings;
                s_IsRunningTAAU = p.allowDynamicResolution.boolValue && dynamicResSettings.upsampleFilter == UnityEngine.Rendering.DynamicResUpscaleFilter.TAAU && dynamicResSettings.enabled;

                if (s_IsRunningTAAU)
                {
                    EditorGUILayout.HelpBox(Styles.taauInfoBox, MessageType.Info);
                    p.antialiasing.intValue = (int)HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing;
                }

                if (Application.isPlaying && !p.serializedAdditionalDataObject.isEditingMultipleObjects &&
                    p.serializedAdditionalDataObject.targetObject is HDAdditionalCameraData cameraData)
                {
                    var reason = cameraData.streamlineSRRejection switch
                    {
                        HDRenderPipeline.StreamlineSRRejection.AssetPermissionOff => "The active HDRP asset does not allow DLSS Super Resolution.",
                        HDRenderPipeline.StreamlineSRRejection.CameraPermissionOff => "This camera does not allow DLSS Super Resolution.",
                        HDRenderPipeline.StreamlineSRRejection.DynamicResolutionUnavailable => "Dynamic resolution is unavailable for this camera.",
                        HDRenderPipeline.StreamlineSRRejection.XRNotAdmitted => "XR has not been admitted.",
                        HDRenderPipeline.StreamlineSRRejection.UnsupportedGraphicsHost => "Streamline SR requires a Windows D3D12 host.",
                        HDRenderPipeline.StreamlineSRRejection.InvalidOutputExtent => "The output extent is empty.",
                        HDRenderPipeline.StreamlineSRRejection.InvalidQuality => "The selected SR quality is not recognized.",
                        HDRenderPipeline.StreamlineSRRejection.InvalidInjectionPoint => "The selected SR injection point is not recognized.",
                        HDRenderPipeline.StreamlineSRRejection.NoAdmittedBackend => "No production Streamline SR backend is admitted.",
                        HDRenderPipeline.StreamlineSRRejection.MotionVectorsDisabled => "Motion vectors are disabled in this camera's effective Frame Settings.",
                        HDRenderPipeline.StreamlineSRRejection.BackendUnavailable => "The registered Streamline SR provider is unavailable on this host.",
                        HDRenderPipeline.StreamlineSRRejection.OptimalSettingsRejected => "The Streamline SR provider rejected the optimal settings query.",
                        HDRenderPipeline.StreamlineSRRejection.ExecutionPathUnavailable => "Streamline SR is ready, but the HDRP SR execution path is not wired yet.",
                        _ => null
                    };
                    if (reason != null)
                        EditorGUILayout.HelpBox(L10n.Tr("Last camera setup: Streamline SR rejected before submission; HDRP selected Classic.") + " " + L10n.Tr(reason), MessageType.Info);
                }

                if (p.allowDynamicResolution.boolValue)
                {
                    using (new EditorGUI.IndentLevelScope())
                        Drawer_Draw_DLSS_Section(p);

                    using (new EditorGUI.IndentLevelScope())
                    {
                        Drawer_Draw_FSR_Section(p, owner);
                    }
                }
            }

            static void Drawer_Draw_DLSS_Section(SerializedHDCamera p)
            {
                bool isDLSSEnabledInQualityAsset = HDRenderPipeline.currentAsset.currentPlatformRenderPipelineSettings.dynamicResolutionSettings.enableDLSS;

                EditorGUILayout.PropertyField(p.allowDeepLearningSuperSampling, Styles.DLSSAllow);
                if (!p.allowDeepLearningSuperSampling.boolValue || p.allowDeepLearningSuperSampling.hasMultipleDifferentValues)
                    return;

                if (!isDLSSEnabledInQualityAsset)
                    EditorGUILayout.HelpBox(Styles.DLSSNotEnabledInQualityAsset, MessageType.Info);

                using (new EditorGUI.IndentLevelScope())
                {
                    EditorGUILayout.PropertyField(p.deepLearningSuperSamplingUseCustomQualitySettings, Styles.DLSSCustomQualitySettings);
                    if (p.deepLearningSuperSamplingUseCustomQualitySettings.boolValue && !p.deepLearningSuperSamplingUseCustomQualitySettings.hasMultipleDifferentValues)
                    {
                        using (new EditorGUI.IndentLevelScope())
                            EditorGUILayout.IntPopup(p.deepLearningSuperSamplingQuality, HDRenderPipelineUI.Styles.DLSSQualityNames,
                                HDRenderPipelineUI.Styles.DLSSQualityValues, HDRenderPipelineUI.Styles.DLSSQualitySettingContent);
                    }

                    EditorGUILayout.PropertyField(p.deepLearningSuperSamplingUseCustomAttributes, Styles.DLSSUseCustomAttributes);
                    if (p.deepLearningSuperSamplingUseCustomAttributes.boolValue && !p.deepLearningSuperSamplingUseCustomAttributes.hasMultipleDifferentValues)
                    {
                        using (new EditorGUI.IndentLevelScope())
                        {
                            EditorGUILayout.PropertyField(p.deepLearningSuperSamplingUseOptimalSettings, HDRenderPipelineUI.Styles.DLSSUseOptimalSettingsContent);
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
                            using (new EditorGUI.DisabledScope(p.deepLearningSuperSamplingUseOptimalSettings.boolValue))
                                EditorGUILayout.PropertyField(p.deepLearningSuperSamplingSharpening, HDRenderPipelineUI.Styles.DLSSSharpnessContent);
#endif
                        }
                    }
                }

#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
                if (isDLSSEnabledInQualityAsset)
                {
                    bool featureDetected = HDDynamicResolutionPlatformCapabilities.DLSSDetected;
                    EditorGUILayout.HelpBox(
                        featureDetected ? Styles.DLSSFeatureDetectedMsg : Styles.DLSSFeatureNotDetectedMsg,
                        featureDetected ? MessageType.Info : MessageType.Warning);
                }
#endif
            }
            static void Drawer_Draw_FSR_Section(SerializedHDCamera p, Editor owner)
            {
                var dynamicResSettings = HDRenderPipeline.currentAsset.currentPlatformRenderPipelineSettings.dynamicResolutionSettings;

                // Only display the per-camera sharpness override if the pipeline level override is enabled
                if (dynamicResSettings.fsrOverrideSharpness)
                {
                    EditorGUILayout.PropertyField(p.fsrOverrideSharpness, Styles.fsrOverrideSharpness);

                    bool overrideSharpness = p.fsrOverrideSharpness.boolValue;
                    if (overrideSharpness)
                    {
                        using (new EditorGUI.IndentLevelScope())
                        {
                            EditorGUILayout.PropertyField(p.fsrSharpness, HDRenderPipelineUI.Styles.fsrSharpnessText);
                        }
                    }
                }
            }

            static void Drawer_Rendering_Antialiasing(SerializedHDCamera p, Editor owner)
            {
                bool showAntialiasContentAsFallback = false;

#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
                bool isDLSSEnabled = HDRenderPipeline.currentAsset.currentPlatformRenderPipelineSettings.dynamicResolutionSettings.enableDLSS
                    && p.allowDeepLearningSuperSampling.boolValue;
                showAntialiasContentAsFallback = isDLSSEnabled;
#endif

                using (new EditorGUI.DisabledScope(s_IsRunningTAAU))
                {
                    Rect antiAliasingRect = EditorGUILayout.GetControlRect();
                    EditorGUI.BeginProperty(antiAliasingRect, Styles.antialiasing, p.antialiasing);
                    {
                        EditorGUI.BeginChangeCheck();
                        int selectedValue = (int)(HDAdditionalCameraData.AntialiasingMode)EditorGUI.EnumPopup(antiAliasingRect, showAntialiasContentAsFallback ? Styles.antialiasingContentFallback : Styles.antialiasing, (HDAdditionalCameraData.AntialiasingMode)p.antialiasing.intValue);

                        if (EditorGUI.EndChangeCheck())
                            p.antialiasing.intValue = selectedValue;
                    }
                    EditorGUI.EndProperty();
                }
            }

            static CED.IDrawer AntialiasingModeDrawer(HDAdditionalCameraData.AntialiasingMode antialiasingMode, CED.ActionDrawer antialiasingDrawer)
            {
                return CED.Conditional(
                    (serialized, owner) => (serialized.antialiasing.intValue == (int)antialiasingMode) && (s_IsRunningTAAU ? serialized.antialiasing.intValue == (int)HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing : true),
                    CED.Group(
                        GroupOption.Indent,
                        antialiasingDrawer
                    )
                );
            }

            static void Drawer_Rendering_Antialiasing_SMAA(SerializedHDCamera p, Editor owner)
            {
                EditorGUILayout.PropertyField(p.SMAAQuality, Styles.SMAAQualityPresetContent);
            }

            static void Draw_Rendering_Antialiasing_TAA_Advanced(SerializedHDCamera p, Editor owner)
            {
                EditorGUILayout.PropertyField(p.taaBaseBlendFactor, Styles.TAABaseBlendFactor);
                using (new EditorGUI.DisabledScope(s_IsRunningTAAU))
                {
                    EditorGUILayout.PropertyField(p.taaJitterScale, Styles.TAAJitterScale);
                }
            }

            static void Drawer_Rendering_Antialiasing_TAA(SerializedHDCamera p, Editor owner)
            {
                using (new EditorGUI.DisabledScope(s_IsRunningTAAU))
                {
                    EditorGUILayout.PropertyField(p.taaQualityLevel, Styles.TAAQualityLevel);
                }
                if (s_IsRunningTAAU)
                    p.taaQualityLevel.intValue = (int)HDAdditionalCameraData.TAAQualityLevel.High;

                EditorGUILayout.PropertyField(p.taaSharpenStrength, Styles.TAASharpen);

                if (p.taaQualityLevel.intValue > (int)HDAdditionalCameraData.TAAQualityLevel.Low)
                {
                    EditorGUILayout.PropertyField(p.taaHistorySharpening, Styles.TAAHistorySharpening);
                    EditorGUILayout.PropertyField(p.taaAntiFlicker, Styles.TAAAntiFlicker);
                }

                if (p.taaQualityLevel.intValue == (int)HDAdditionalCameraData.TAAQualityLevel.High)
                {
                    EditorGUILayout.PropertyField(p.taaMotionVectorRejection, Styles.TAAMotionVectorRejection);
                    EditorGUILayout.PropertyField(p.taaAntiRinging, Styles.TAAAntiRinging);
                }

                if (k_AdditionalPropertiesState[AdditionalProperties.Rendering])
                {
                    Draw_Rendering_Antialiasing_TAA_Advanced(p, owner);
                }
            }

            static void Drawer_Rendering_RenderingPath(SerializedHDCamera p, Editor owner)
            {
                EditorGUILayout.PropertyField(p.passThrough, Styles.fullScreenPassthrough);
                using (new EditorGUI.DisabledScope(p.passThrough.boolValue))
                    EditorGUILayout.PropertyField(p.customRenderingSettings, Styles.renderingPath);
            }

            static void Drawer_Rendering_ExposureTarget(SerializedHDCamera p, Editor owner)
            {
                EditorGUILayout.PropertyField(p.exposureTarget, Styles.exposureTarget);
            }

            static readonly MethodInfo k_Camera_GetCameraBufferWarnings = typeof(Camera).GetMethod("GetCameraBufferWarnings", BindingFlags.Instance | BindingFlags.NonPublic);
            static string[] GetCameraBufferWarnings(Camera camera)
            {
                return (string[])k_Camera_GetCameraBufferWarnings.Invoke(camera, null);
            }

            static void Drawer_Rendering_CameraWarnings(SerializedHDCamera p, Editor owner)
            {
                foreach (Camera camera in p.serializedObject.targetObjects)
                {
                    var warnings = GetCameraBufferWarnings(camera);
                    if (warnings.Length > 0)
                        EditorGUILayout.HelpBox(string.Join("\n\n", warnings), MessageType.Warning, true);
                }
            }
        }
    }
}
