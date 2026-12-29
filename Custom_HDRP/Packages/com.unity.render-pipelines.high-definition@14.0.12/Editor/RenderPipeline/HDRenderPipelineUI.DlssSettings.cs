using System;
using Glx.DLSSRR.Contracts;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace UnityEditor.Rendering.HighDefinition
{
    static partial class HDRenderPipelineUI
    {
        const string k_DlssPreviewWidthKey = "Glx.DLSS.Panel.PreviewWidth";
        const string k_DlssPreviewHeightKey = "Glx.DLSS.Panel.PreviewHeight";

        static readonly GUIContent s_DlssSettingsTitle = EditorGUIUtility.TrTextContent("DLSS Settings",
            "Unified DLSS resolution settings shared by DLSS Super Resolution and DLSS Ray Reconstruction.");
        static readonly GUIContent s_DlssResolutionMode = EditorGUIUtility.TrTextContent("Resolution",
            "Preset uses the SDK optimal size for the selected quality preset. Custom Scale maps an explicit render scale into the SDK allowed range.");
        static readonly GUIContent s_DlssResolutionPreset = EditorGUIUtility.TrTextContent("Quality Preset",
            "Canonical DLSS quality preset shared by DLSS-SR and DLSS-RR. Custom Scale still uses this preset for the SDK model and allowed range.");
        static readonly GUIContent s_DlssCustomScale = EditorGUIUtility.TrTextContent("Render Scale",
            "Explicit render scale in (0, 1] used in Custom Scale mode.");
        static readonly GUIContent s_DlssCustomScaleNumber = EditorGUIUtility.TrTextContent("Scale Value",
            "Explicit render scale value in (0, 1].");
        static readonly GUIContent s_DlssInjectionPoint = EditorGUIUtility.TrTextContent("Injection Point",
            "The injection point at which to apply DLSS Super Resolution upscaling.");
        static readonly GUIContent s_DlssRRPreset = EditorGUIUtility.TrTextContent("RR Model Preset",
            "DLSS-RR SDK model preset.");
        static readonly GUIContent s_DlssRRProfileFoldout = EditorGUIUtility.TrTextContent("RR Content Profile",
            "DLSS-RR content profile used for coverage validation. SR does not consume this profile.");
        static readonly GUIContent s_DlssRRUseCustom = EditorGUIUtility.TrTextContent("Use Custom Profile",
            "When false, DLSS-RR uses the synthetic default content profile.");
        static readonly GUIContent s_DlssRRProfileId = EditorGUIUtility.TrTextContent("Profile Id", "Inline content profile identity.");
        static readonly GUIContent s_DlssRRProfileVersion = EditorGUIUtility.TrTextContent("Version", "Inline content profile version.");
        static readonly GUIContent s_DlssRRProfileProducerVersion = EditorGUIUtility.TrTextContent("Producer Version", "Inline content profile producer version.");
        static readonly GUIContent s_DlssRRSupportedClasses = EditorGUIUtility.TrTextContent("Supported Classes", "Inline content profile renderable class mask.");
        static readonly GUIContent s_DlssRRTransparencyPolicy = EditorGUIUtility.TrTextContent("Transparency Policy", "Inline content profile transparency policy.");
        static readonly GUIContent s_DlssRRSssGuide = EditorGUIUtility.TrTextContent("SSS Guide Expected", "Inline content profile SSS guide expectation.");
        static readonly GUIContent s_DlssRRRtSssGuide = EditorGUIUtility.TrTextContent("RT SSS Guide Expected", "Inline content profile ray traced SSS guide expectation.");
        static readonly GUIContent s_DlssRRHitDistance = EditorGUIUtility.TrTextContent("Specular Hit Distance Expected", "Inline content profile specular hit distance guide expectation.");
        static readonly GUIContent s_DlssPreviewOutput = EditorGUIUtility.TrTextContent("Reference Output", "Output resolution used for the Edit Mode preview.");
        static readonly GUIContent s_DlssPreviewLine = EditorGUIUtility.TrTextContent("Preview", "Estimated input mapping for the reference output.");

        static readonly GUIContent[] s_DlssPresetContent =
        {
            new GUIContent("Performance (2x)"),
            new GUIContent("Balanced (~1.7x)"),
            new GUIContent("Quality (1.5x)"),
            new GUIContent("Ultra Performance (3x)"),
            new GUIContent("DLAA (1x)")
        };
        static readonly int[] s_DlssPresetValues = { 0, 1, 2, 3, 4 };

        static bool s_DlssProfileExpanded = true;

        static Vector2Int DlssPreviewOutput
        {
            get => new Vector2Int(Mathf.Max(1, EditorPrefs.GetInt(k_DlssPreviewWidthKey, 2560)),
                Mathf.Max(1, EditorPrefs.GetInt(k_DlssPreviewHeightKey, 1440)));
            set
            {
                EditorPrefs.SetInt(k_DlssPreviewWidthKey, Mathf.Max(1, value.x));
                EditorPrefs.SetInt(k_DlssPreviewHeightKey, Mathf.Max(1, value.y));
            }
        }

        internal static void Drawer_UnifiedDlssSettings(SerializedHDRenderPipelineAsset serialized, Editor owner, UpscalerMode mode)
        {
            var pipeline = serialized.renderPipelineSettings;
            bool rr = mode == UpscalerMode.DLSSRayReconstruction;
            bool sr = mode == UpscalerMode.DLSSSuperResolution;
            EditorGUILayout.LabelField(s_DlssSettingsTitle, EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            using (new EditorGUI.IndentLevelScope())
            {
                EditorGUILayout.PropertyField(pipeline.dlssResolutionMode, s_DlssResolutionMode);

                int presetIndex = Mathf.Clamp(pipeline.dlssResolutionPreset.intValue, 0, 4);
                EditorGUI.showMixedValue = pipeline.dlssResolutionPreset.hasMultipleDifferentValues;
                int selectedPreset = EditorGUILayout.IntPopup(s_DlssResolutionPreset, presetIndex, s_DlssPresetContent, s_DlssPresetValues);
                EditorGUI.showMixedValue = false;
                if (selectedPreset != presetIndex)
                    pipeline.dlssResolutionPreset.intValue = selectedPreset;

                int resolutionMode = pipeline.dlssResolutionMode.intValue;
                if (resolutionMode == (int)DlssResolutionMode.CustomScale)
                {
                    using (new EditorGUI.IndentLevelScope())
                    {
                        float custom = pipeline.dlssResolutionCustomScale.floatValue;
                        EditorGUI.showMixedValue = pipeline.dlssResolutionCustomScale.hasMultipleDifferentValues;
                        float slider = EditorGUILayout.Slider(s_DlssCustomScale, Mathf.Clamp(custom, 0.01f, 1f), 0.01f, 1f);
                        EditorGUI.showMixedValue = false;
                        if (!Mathf.Approximately(slider, Mathf.Clamp(custom, 0.01f, 1f)))
                            pipeline.dlssResolutionCustomScale.floatValue = Mathf.Round(slider * 100f) / 100f;
                        float typed = EditorGUILayout.DelayedFloatField(s_DlssCustomScaleNumber, pipeline.dlssResolutionCustomScale.floatValue);
                        if (!Mathf.Approximately(typed, pipeline.dlssResolutionCustomScale.floatValue))
                            pipeline.dlssResolutionCustomScale.floatValue = typed;
                    }
                }

                if (sr)
                    EditorGUILayout.PropertyField(pipeline.dynamicResolutionSettings.DLSSInjectionPoint, s_DlssInjectionPoint);

                if (rr)
                {
                    EditorGUILayout.PropertyField(pipeline.dlssRRPreset, s_DlssRRPreset);
                    s_DlssProfileExpanded = EditorGUILayout.Foldout(s_DlssProfileExpanded, s_DlssRRProfileFoldout, true);
                    if (s_DlssProfileExpanded)
                    {
                        using (new EditorGUI.IndentLevelScope())
                        {
                            EditorGUILayout.PropertyField(pipeline.dlssRRUseCustomContentProfile, s_DlssRRUseCustom);
                            if (pipeline.dlssRRUseCustomContentProfile.boolValue)
                            {
                                using (new EditorGUI.IndentLevelScope())
                                {
                                    EditorGUILayout.PropertyField(pipeline.dlssRRContentProfileId, s_DlssRRProfileId);
                                    EditorGUILayout.PropertyField(pipeline.dlssRRContentProfileVersion, s_DlssRRProfileVersion);
                                    EditorGUILayout.PropertyField(pipeline.dlssRRContentProfileProducerVersion, s_DlssRRProfileProducerVersion);
                                    EditorGUILayout.PropertyField(pipeline.dlssRRContentSupportedClassMask, s_DlssRRSupportedClasses);
                                    EditorGUILayout.PropertyField(pipeline.dlssRRContentTransparencyPolicy, s_DlssRRTransparencyPolicy);
                                    EditorGUILayout.PropertyField(pipeline.dlssRRContentSssGuideExpected, s_DlssRRSssGuide);
                                    EditorGUILayout.PropertyField(pipeline.dlssRRContentRtSssGuideExpected, s_DlssRRRtSssGuide);
                                    EditorGUILayout.PropertyField(pipeline.dlssRRContentSpecularHitDistanceExpected, s_DlssRRHitDistance);
                                }
                            }
                        }
                    }
                }

                Vector2Int previewOutput = DlssPreviewOutput;
                Vector2Int newPreviewOutput = EditorGUILayout.Vector2IntField(s_DlssPreviewOutput, previewOutput);
                if (newPreviewOutput != previewOutput)
                    DlssPreviewOutput = new Vector2Int(Mathf.Max(1, newPreviewOutput.x), Mathf.Max(1, newPreviewOutput.y));

                DrawDlssPreviewAndStatus(serialized, rr, newPreviewOutput);
            }

            if (EditorGUI.EndChangeCheck())
            {
                if (Application.isPlaying && owner != null && owner.target is HDRenderPipelineAsset asset &&
                    asset == HDRenderPipeline.currentAsset)
                {
                    ApplyDlssPanelToRuntimeAsset(serialized, asset);
                    serialized.Update();
                }
                else
                {
                    serialized.Apply();
                    serialized.Update();
                }
            }
        }

        static void ApplyDlssPanelToRuntimeAsset(SerializedHDRenderPipelineAsset serialized, HDRenderPipelineAsset asset)
        {
            var pipeline = serialized.renderPipelineSettings;
            var current = asset.currentPlatformRenderPipelineSettings;
            var drs = current.dynamicResolutionSettings;
            drs.DLSSInjectionPoint = (DynamicResolutionHandler.UpsamplerScheduleType)
                pipeline.dynamicResolutionSettings.DLSSInjectionPoint.intValue;
            asset.ApplyRuntimeDynamicResolutionSettings(
                drs,
                pipeline.allowDLSSRayReconstruction.boolValue,
                pipeline.allowDLSSRRPresent.boolValue,
                (DlssRRPreset)pipeline.dlssRRPreset.intValue,
                (DlssResolutionMode)pipeline.dlssResolutionMode.intValue,
                (DlssResolutionPreset)pipeline.dlssResolutionPreset.intValue,
                pipeline.dlssResolutionCustomScale.floatValue,
                pipeline.dlssRRUseCustomContentProfile.boolValue,
                unchecked((ulong)pipeline.dlssRRContentProfileId.longValue),
                unchecked((uint)pipeline.dlssRRContentProfileVersion.intValue),
                unchecked((uint)pipeline.dlssRRContentProfileProducerVersion.intValue),
                (DlssRRRenderableClass)unchecked((ulong)pipeline.dlssRRContentSupportedClassMask.longValue),
                (DlssRRTransparencyPolicy)pipeline.dlssRRContentTransparencyPolicy.intValue,
                pipeline.dlssRRContentSssGuideExpected.boolValue,
                pipeline.dlssRRContentRtSssGuideExpected.boolValue,
                pipeline.dlssRRContentSpecularHitDistanceExpected.boolValue);
        }

        static void DrawDlssPreviewAndStatus(SerializedHDRenderPipelineAsset serialized, bool rr, Vector2Int output)
        {
            var pipeline = serialized.renderPipelineSettings;
            var mode = (DlssResolutionMode)pipeline.dlssResolutionMode.intValue;
            var preset = (DlssResolutionPreset)pipeline.dlssResolutionPreset.intValue;
            float scale = pipeline.dlssResolutionCustomScale.floatValue;
            bool authoritative = Application.isPlaying;
            bool ok = TryEvaluateDlssPanel(rr, mode, preset, scale, (uint)output.x, (uint)output.y, authoritative,
                out uint inputW, out uint inputH, out var range, out var rejection, out var hasRange, out var estimated, out var rangeText);

            if (ok)
            {
                string multiplier = inputW > 0 ? (output.x / (float)inputW).ToString("F2") : "0";
                string preview = $"output={output.x}x{output.y} -> input={inputW}x{inputH} ({multiplier}x)";
                if (hasRange)
                    preview += $" | allowed={range.MinWidth}x{range.MinHeight}..{range.MaxWidth}x{range.MaxHeight}";
                else
                    preview += " | SDK allowed range estimated";
                EditorGUILayout.HelpBox(preview + (estimated ? " | " + rangeText : string.Empty), MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox(rejection.Code + ": " + rejection.Detail, MessageType.Error);
            }

            if (rr)
            {
                if (pipeline.dlssRRUseCustomContentProfile.boolValue)
                {
                    string profileReason = ValidateInlineProfile(pipeline);
                    if (!string.IsNullOrEmpty(profileReason))
                        EditorGUILayout.HelpBox("RR content profile: " + profileReason, MessageType.Error);
                    else if (authoritative && DlssRRServiceRegistry.Service is IDlssRRRuntimeService service &&
                        !service.TryGetCoverageProfile(0, out _, out int profileCode, out string coverageReason))
                        EditorGUILayout.HelpBox($"RR coverage rejected ({profileCode}): {coverageReason}", MessageType.Error);
                }
                else if (authoritative && DlssRRServiceRegistry.Service is IDlssRRRuntimeService defaultService &&
                    !defaultService.TryGetCoverageProfile(0, out _, out int defaultCode, out string defaultReason))
                    EditorGUILayout.HelpBox($"RR coverage rejected ({defaultCode}): {defaultReason}", MessageType.Error);
            }
            if (estimated && ok)
                EditorGUILayout.HelpBox("Edit Mode status only reports structural errors and nominal sizes; the runtime SDK query is authoritative.",
                    MessageType.None);
        }

        static string ValidateInlineProfile(SerializedRenderPipelineSettings pipeline)
        {
            ulong id = unchecked((ulong)pipeline.dlssRRContentProfileId.longValue);
            uint version = unchecked((uint)pipeline.dlssRRContentProfileVersion.intValue);
            uint producer = unchecked((uint)pipeline.dlssRRContentProfileProducerVersion.intValue);
            ulong mask = unchecked((ulong)pipeline.dlssRRContentSupportedClassMask.longValue);
            var policy = (DlssRRTransparencyPolicy)pipeline.dlssRRContentTransparencyPolicy.intValue;
            bool sss = pipeline.dlssRRContentSssGuideExpected.boolValue;
            bool rtSss = pipeline.dlssRRContentRtSssGuideExpected.boolValue;
            bool hit = pipeline.dlssRRContentSpecularHitDistanceExpected.boolValue;
            if (id == 0 || version == 0 || producer == 0)
                return "Invalid RR profile identity";
            const ulong known = ((ulong)DlssRRRenderableClass.Custom << 1) - 1;
            if (mask == 0 || (mask & ~known) != 0 || !hit ||
                (policy != DlssRRTransparencyPolicy.ColorBeforeTransparency &&
                 (policy != DlssRRTransparencyPolicy.Unsupported || (mask & (ulong)DlssRRRenderableClass.Transparent) != 0)) ||
                ((mask & (ulong)DlssRRRenderableClass.Sss) != 0 && !sss) ||
                ((mask & (ulong)DlssRRRenderableClass.RtSss) != 0 && !rtSss))
                return "Invalid RR class or missing guide declaration";
            return null;
        }

        internal static bool TryEvaluateDlssPanel(bool rr, DlssResolutionMode mode, DlssResolutionPreset preset, float scale,
            uint outputWidth, uint outputHeight, bool authoritative, out uint inputWidth, out uint inputHeight,
            out DlssResolutionRange range, out DlssResolutionRejection rejection, out bool hasRange, out bool estimated,
            out string note)
        {
            inputWidth = inputHeight = 0;
            range = default;
            rejection = DlssResolutionRejection.None;
            hasRange = false;
            estimated = !authoritative;
            note = string.Empty;
            if (outputWidth == 0 || outputHeight == 0 ||
                outputWidth > DlssResolutionRules.MaxOutputExtent || outputHeight > DlssResolutionRules.MaxOutputExtent)
            {
                rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.SizeNotRepresentable,
                    $"output={outputWidth}x{outputHeight}");
                return false;
            }
            if (!DlssResolutionRules.TryMapSrQuality(preset, out _) ||
                (rr && !DlssResolutionRules.TryMapRrMode(preset, out _)))
            {
                rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.UnsupportedPreset,
                    $"preset={(int)preset} kind={(rr ? "RR" : "SR")} supported=Performance,Balanced,Quality,UltraPerformance,DLAA");
                return false;
            }

            if (authoritative)
            {
                if (rr)
                {
                    var service = DlssRRServiceRegistry.Service;
                    if (service == null)
                    {
                        rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.OptimalRejected,
                            $"SDK service unavailable; output={outputWidth}x{outputHeight}");
                        return false;
                    }
                    if (!DlssResolutionRules.TryMapRrMode(preset, out var rrMode))
                    {
                        rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.UnsupportedPreset,
                            $"preset={(int)preset} kind=RR supported=Performance,Balanced,Quality,UltraPerformance,DLAA");
                        return false;
                    }
                    if (!(service is IDlssRRResolutionRangeService rangeService))
                    {
                        rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.OptimalRejected,
                            $"SDK range query unavailable; output={outputWidth}x{outputHeight}");
                        return false;
                    }
                    if (!rangeService.TryGetInputSizeRange(outputWidth, outputHeight, rrMode,
                            out uint optimalW, out uint optimalH, out uint minW, out uint minH,
                            out uint maxW, out uint maxH, out int code, out string reason))
                    {
                        rejection = !string.IsNullOrEmpty(reason) && reason.Contains("Unsupported quality or preset")
                            ? new DlssResolutionRejection(DlssResolutionRejectionCode.UnsupportedPreset,
                                $"preset={(int)preset} kind=RR supported=Performance,Balanced,Quality,UltraPerformance,DLAA")
                            : new DlssResolutionRejection(DlssResolutionRejectionCode.OptimalRejected,
                                $"SDK code={code} reason={reason} output={outputWidth}x{outputHeight}");
                        return false;
                    }
                    range = new DlssResolutionRange(optimalW, optimalH, minW, minH, maxW, maxH);
                    hasRange = true;
                }
                else
                {
                    var service = DlssSRServiceRegistry.Service;
                    if (service == null || !DlssResolutionRules.TryMapSrQuality(preset, out var quality))
                    {
                        rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.OptimalRejected,
                            $"SDK service unavailable; output={outputWidth}x{outputHeight}");
                        return false;
                    }
                    var settings = new SrSettings(quality, SrPreset.Default, SrExposurePolicy.SdkAuto, true,
                        false, false, outputWidth, outputHeight, 1);
                    var request = new SrRequestSnapshot(true, true, true, 1, settings);
                    var optimal = service.GetOptimalSettings(in request);
                    if (optimal.Reason != SrApiResult.Ok)
                    {
                        rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.OptimalRejected,
                            $"SDK code={(int)optimal.Reason} reason={optimal.Reason} output={outputWidth}x{outputHeight}");
                        return false;
                    }
                    range = DLSSResolutionPlanner.ToRange(in optimal);
                    hasRange = true;
                }
            }
            else
            {
                if (mode == DlssResolutionMode.CustomScale && !DlssResolutionRules.IsValidScale(scale))
                {
                    rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InvalidScale,
                        $"scale={scale} output={outputWidth}x{outputHeight}");
                    return false;
                }
                float previewScale = mode == DlssResolutionMode.CustomScale ? scale : 0f;
                if (!DlssResolutionRules.TryStaticPreview(preset, outputWidth, outputHeight, previewScale,
                        out var preview, out string warning))
                {
                    rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.SizeNotRepresentable,
                        $"output={outputWidth}x{outputHeight} preset={preset}");
                    return false;
                }
                inputWidth = preview.InputWidth;
                inputHeight = preview.InputHeight;
                range = preview.Range;
                note = warning;
                return true;
            }

            if (mode == DlssResolutionMode.CustomScale)
            {
                if (!DlssResolutionRules.IsValidScale(scale))
                {
                    rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InvalidScale,
                        $"scale={scale} output={outputWidth}x{outputHeight}");
                    return false;
                }
                if (!DlssResolutionRules.EvenRoundInput(outputWidth, scale, out inputWidth) ||
                    !DlssResolutionRules.EvenRoundInput(outputHeight, scale, out inputHeight))
                {
                    rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InputOutOfRange,
                        $"output={outputWidth}x{outputHeight} scale={scale} input=0x0 {DlssResolutionRules.DescribeRange(in range)}");
                    return false;
                }
                if (!DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inputWidth, inputHeight,
                        in range, preset, out rejection, scale))
                    return false;
            }
            else
            {
                if (!DlssResolutionRules.TryNormalizeEven(range.OptimalWidth, range.MinWidth, range.MaxWidth, out inputWidth) ||
                    !DlssResolutionRules.TryNormalizeEven(range.OptimalHeight, range.MinHeight, range.MaxHeight, out inputHeight))
                {
                    rejection = new DlssResolutionRejection(DlssResolutionRejectionCode.InputOutOfRange,
                        $"output={outputWidth}x{outputHeight} input={range.OptimalWidth}x{range.OptimalHeight} {DlssResolutionRules.DescribeRange(in range)}");
                    return false;
                }
                if (!DlssResolutionRules.TryValidateRange(outputWidth, outputHeight, inputWidth, inputHeight,
                        in range, preset, out rejection))
                    return false;
            }
            rejection = DlssResolutionRejection.None;
            return true;
        }
    }
}
