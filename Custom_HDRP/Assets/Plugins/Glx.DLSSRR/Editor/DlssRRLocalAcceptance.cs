#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Glx.DLSSRR.Editor
{
    // Local Editor acceptance driver. It never enables RR by itself: it uses the shared user option
    // and requires an HDRP pipeline asset with the RR permission flag already enabled.
    public static class DlssRRLocalAcceptance
    {
        internal const string PendingSessionKey = "GLX.RRLocalAcceptance.Pending";
        const string BaseKey = "GLX.RRLocalAcceptance.";
        const string ScenePath = "Assets/Art/ClassicSponza/Scenes/Sponza_2.unity";
        const string PipelinePath = "Assets/Plugins/Glx.DLSSRR/Config/SponzaRREnabledPipeline.asset";
        static string s_Dir;
        static string s_OriginalPipelinePath;
        static bool s_HadPreference;
        static int s_Preference;
        static bool s_EnteredPlay;
        static bool s_StopRequested;
        static bool s_Finished;
        static double s_Deadline;
        static int s_CycleNumber;
        static readonly List<XElement> s_CycleStates = new List<XElement>();
        const int CycleCount = 2;
        const string FirstPlayReceiptKey = BaseKey + "FirstPlayReceipt";
        static bool ReenterPlay => Environment.GetEnvironmentVariable("GLX_RR_ACCEPTANCE_REENTER_PLAY") == "1";
        static bool ResizeGameView => Environment.GetEnvironmentVariable("GLX_RR_ACCEPTANCE_RESIZE") == "1";
        static bool Lifecycle => Environment.GetEnvironmentVariable("GLX_RR_ACCEPTANCE_LIFECYCLE") == "1";
        static XElement s_BeforeResize;
        static int s_ResizeCount;
        static int s_ResizeFrame;
        static Volume s_LifecycleVolume;
        const string ResizeReceiptKey = BaseKey + "ResizeReceipt";
        const string ResourceReceiptKey = BaseKey + "ResourceReceipt";

        static void ApplyLifecycleFixture()
        {
            if (!Lifecycle || s_LifecycleVolume) return;
            var camera = Camera.main;
            Require(camera && camera.name == "Camera_1", "Lifecycle acceptance requires Sponza Camera_1.");
            var data = camera.GetComponent<HDAdditionalCameraData>();
            data.customRenderingSettings = true;
            data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.RayTracing, true);
            data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.RayTracing] = true;
            var owner = new GameObject("RR lifecycle RTR fixture") { hideFlags = HideFlags.HideAndDontSave };
            s_LifecycleVolume = owner.AddComponent<Volume>();
            s_LifecycleVolume.isGlobal = true;
            s_LifecycleVolume.priority = 10000f;
            var reflection = s_LifecycleVolume.profile.Add<ScreenSpaceReflection>(true);
            reflection.enabled.Override(true);
            reflection.tracing.Override(RayCastingMode.RayTracing);
            reflection.mode.Override(RayTracingMode.Performance);
            reflection.quality.levelAndOverride = (0, true);
            reflection.minSmoothness = 0f;
            reflection.smoothnessFadeStart = .05f;
            reflection.rayLength = 100f;
            reflection.layerMask.Override(-1);
            s_LifecycleVolume.profile.Add<SubSurfaceScattering>(true).rayTracing.Override(false);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 8)]
        struct NativeDiagnostics
        {
            public uint size, flags;
            public ulong deviceGeneration;
            public int removedReason, settingsHr, interfaceHr, breadcrumbHr, pageFaultHr;
            public uint registered, active, pending;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string summary;
        }

        [DllImport("GlxDLSSRREditorHost", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        static extern int glx_rr_host_diagnostics_v1(ref NativeDiagnostics report);

        static void RecordResources(string stage)
        {
            if (!Lifecycle) return;
            var textures = Resources.FindObjectsOfTypeAll<RenderTexture>().Where(t => t.IsCreated()).ToArray();
            var rr = textures.Where(t => t.name.StartsWith("RR ", StringComparison.Ordinal)).ToArray();
            var sample = new XElement("sample", new XAttribute("stage", stage), new XAttribute("cycle", s_CycleNumber),
                new XAttribute("paused", EditorApplication.isPaused), new XAttribute("renderTextures", textures.Length),
                new XAttribute("rrNamedRenderTextures", rr.Length),
                rr.GroupBy(t => (t.name, t.width, t.height)).OrderBy(g => g.Key.name).Select(g => new XElement("texture",
                    new XAttribute("name", g.Key.name), new XAttribute("width", g.Key.width),
                    new XAttribute("height", g.Key.height), new XAttribute("count", g.Count()))));
            var native = new NativeDiagnostics { size = (uint)Marshal.SizeOf<NativeDiagnostics>() };
            int status = glx_rr_host_diagnostics_v1(ref native);
            sample.Add(new XElement("native", new XAttribute("status", status), new XAttribute("flags", $"0x{native.flags:X}"),
                new XAttribute("deviceGeneration", native.deviceGeneration), new XAttribute("removedReason", $"0x{native.removedReason:X8}"),
                new XAttribute("settingsHr", $"0x{native.settingsHr:X8}"), new XAttribute("interfaceHr", $"0x{native.interfaceHr:X8}"),
                new XAttribute("breadcrumbHr", $"0x{native.breadcrumbHr:X8}"), new XAttribute("pageFaultHr", $"0x{native.pageFaultHr:X8}"),
                new XAttribute("registered", native.registered), new XAttribute("active", native.active), new XAttribute("pending", native.pending),
                native.summary ?? string.Empty));
            var prior = SessionState.GetString(ResourceReceiptKey, string.Empty);
            var samples = prior.Length == 0 ? new XElement("resources") : XElement.Parse(prior);
            samples.Add(sample);
            SessionState.SetString(ResourceReceiptKey, samples.ToString(SaveOptions.DisableFormatting));
            uint requiredFlags = stage == "edit-baseline" ? 0x41u : 0x43u;
            Require(status == 0 && (native.flags & requiredFlags) == requiredFlags && native.settingsHr == 0,
                $"RR ownership, device status, or DRED configuration diagnostics unavailable at {stage}.");
            Require((native.flags & 0x04) == 0, $"D3D12 device removed at {stage}: 0x{native.removedReason:X8}.");
            if (stage == "first-stop" || stage == "stop")
                Require(native.registered == 0 && native.active == 0 && native.pending == 0 && rr.Length == 0,
                    $"RR native or Unity resources remained after {stage}.");
            else if (stage != "edit-baseline")
                Require(native.active > 0 && native.active == native.registered,
                    $"RR native ownership does not match the active viewport at {stage}.");
        }
        const string OriginalGameViewSizeKey = BaseKey + "OriginalGameViewSize";
        const string OriginalRenderScaleKey = BaseKey + "OriginalResolutionCustomScale";
        const string OriginalPresetKey = BaseKey + "OriginalPreset";
        const string OriginalResolutionModeKey = BaseKey + "OriginalResolutionMode";
        const string OriginalResolutionPresetKey = BaseKey + "OriginalResolutionPreset";
        const string OriginalRenderScaleSavedKey = BaseKey + "OriginalRenderScaleSaved";

        static EditorWindow GameView() => Array.Find(Resources.FindObjectsOfTypeAll<EditorWindow>(),
            window => window.GetType().FullName == "UnityEditor.GameView");

        const System.Reflection.BindingFlags ViewMembers = System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

        static void ResizeView()
        {
            var view = GameView();
            Require(view, "Game View unavailable for resize acceptance.");
            var type = view.GetType();
            var selected = type.GetProperty("selectedSizeIndex", ViewMembers);
            int original = (int)selected.GetValue(view);
            if (SessionState.GetInt(OriginalGameViewSizeKey, -1) < 0)
                SessionState.SetInt(OriginalGameViewSizeKey, original);
            var sizes = type.Assembly.GetType("UnityEditor.GameViewSizes", true);
            const System.Reflection.BindingFlags staticMembers = System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var instances = sizes.BaseType.GetProperty("instance", staticMembers);
            var groupType = type.GetProperty("currentSizeGroupType", staticMembers).GetValue(null);
            var group = sizes.GetMethod("GetGroup", ViewMembers).Invoke(instances.GetValue(null), new[] { groupType });
            var getSize = group.GetType().GetMethod("GetGameViewSize", ViewMembers);
            int count = (int)group.GetType().GetMethod("GetTotalCount", ViewMembers).Invoke(group, null);
            for (int index = 0; index < count; ++index)
            {
                var size = getSize.Invoke(group, new object[] { index });
                int width = (int)size.GetType().GetProperty("width", ViewMembers).GetValue(size);
                int height = (int)size.GetType().GetProperty("height", ViewMembers).GetValue(size);
                if ((width != 1920 || height != 1080) && (width != 2560 || height != 1440)) continue;
                if (width == DlssRREditorHostRuntime.TargetWidth && height == DlssRREditorHostRuntime.TargetHeight) continue;
                selected.SetValue(view, index);
                view.Repaint();
                return;
            }
            throw new InvalidOperationException("No alternate 1080p/QHD Game View resolution found.");
        }
        static readonly string[] HostPrefKeys = { "Display", "OutputWidth", "OutputHeight" };
        static HDRenderPipelineAsset s_Pipeline;
        static RenderPipelineSettings s_OriginalPipelineSettings;
        static bool s_HasOriginalPipelineSettings;

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static void SaveHostPrefs()
        {
            SessionState.SetBool(BaseKey + "HostPrefsSaved", true);
            foreach (var key in HostPrefKeys)
            {
                string full = DlssRREditorHostSettings.Prefix + key;
                SessionState.SetBool(BaseKey + "HostPrefHas." + key, EditorPrefs.HasKey(full));
                SessionState.SetInt(BaseKey + "HostPrefVal." + key, EditorPrefs.GetInt(full, 0));
            }
        }

        static void RestoreHostPrefs()
        {
            if (!SessionState.GetBool(BaseKey + "HostPrefsSaved", false)) return;
            foreach (var key in HostPrefKeys)
            {
                string full = DlssRREditorHostSettings.Prefix + key;
                if (SessionState.GetBool(BaseKey + "HostPrefHas." + key, false))
                    EditorPrefs.SetInt(full, SessionState.GetInt(BaseKey + "HostPrefVal." + key, 0));
                else
                    EditorPrefs.DeleteKey(full);
                SessionState.EraseBool(BaseKey + "HostPrefHas." + key);
                SessionState.EraseInt(BaseKey + "HostPrefVal." + key);
            }
            SessionState.EraseBool(BaseKey + "HostPrefsSaved");
        }

        static bool TryParseSize(string text, out int width, out int height)
        {
            width = height = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text.Trim().Split('x', 'X');
            return parts.Length == 2 && int.TryParse(parts[0], out width) && int.TryParse(parts[1], out height) &&
                width >= 0 && height >= 0;
        }

        static void ApplyAcceptanceHostSettings(HDRenderPipelineAsset pipeline)
        {
            SaveHostPrefs();
            int outputWidth = 1920, outputHeight = 1080;
            var outputText = Environment.GetEnvironmentVariable("GLX_RR_HOST_OUTPUT");
            if (!string.IsNullOrWhiteSpace(outputText))
            {
                Require(TryParseSize(outputText, out outputWidth, out outputHeight) && outputWidth > 0 && outputHeight > 0,
                    "GLX_RR_HOST_OUTPUT must use WxH with positive dimensions.");
            }
            var display = DlssRRHostDisplayMode.OffscreenPreview;
            var displayText = Environment.GetEnvironmentVariable("GLX_RR_HOST_DISPLAY");
            if (!string.IsNullOrWhiteSpace(displayText))
                Require(Enum.TryParse(displayText, true, out display), "GLX_RR_HOST_DISPLAY is invalid.");
            DlssRREditorHostSettings.Display = display;
            DlssRREditorHostSettings.OutputWidth = outputWidth;
            DlssRREditorHostSettings.OutputHeight = outputHeight;

            var settings = pipeline.currentPlatformRenderPipelineSettings;
            s_Pipeline = pipeline;
            s_OriginalPipelineSettings = settings;
            s_HasOriginalPipelineSettings = true;
            SessionState.SetInt(OriginalResolutionModeKey, (int)settings.dlssResolutionMode);
            SessionState.SetInt(OriginalResolutionPresetKey, (int)settings.dlssResolutionPreset);
            SessionState.SetFloat(OriginalRenderScaleKey, settings.dlssResolutionCustomScale);
            SessionState.SetInt(OriginalPresetKey, (int)settings.dlssRRPreset);
            SessionState.SetBool(OriginalRenderScaleSavedKey, true);

            ApplyPipelineEnvOverrides(ref settings);
            pipeline.currentPlatformRenderPipelineSettings = settings;
        }

        static void ApplyPipelineEnvOverrides(ref RenderPipelineSettings settings)
        {
            var display = DlssRREditorHostSettings.Display;
            var presetText = Environment.GetEnvironmentVariable("GLX_RR_HOST_PRESET");
            if (!string.IsNullOrWhiteSpace(presetText))
            {
                Require(Enum.TryParse(presetText, true, out DlssRRPreset preset), "GLX_RR_HOST_PRESET is invalid.");
                settings.dlssRRPreset = preset;
            }

            var inputText = Environment.GetEnvironmentVariable("GLX_RR_HOST_INPUT");
            var qualityText = Environment.GetEnvironmentVariable("GLX_RR_HOST_QUALITY");
            bool optimalInput = !string.IsNullOrWhiteSpace(inputText) &&
                inputText.Trim().ToLowerInvariant() == "optimal";
            if (!string.IsNullOrWhiteSpace(inputText) && !optimalInput)
            {
                Require(display == DlssRRHostDisplayMode.OffscreenPreview,
                    "GLX_RR_HOST_INPUT WxH requires OffscreenPreview because the pipeline asset drives render scale.");
                Require(TryParseSize(inputText, out int inputWidth, out int inputHeight) && inputWidth > 0 && inputHeight > 0,
                    "GLX_RR_HOST_INPUT must use WxH or 'optimal'.");
                int outputWidth = DlssRREditorHostSettings.OutputWidth;
                int outputHeight = DlssRREditorHostSettings.OutputHeight;
                float scale = inputWidth / (float)outputWidth;
                Require(DlssResolutionRules.EvenRoundInput((uint)outputWidth, scale, out uint actualWidth) &&
                    DlssResolutionRules.EvenRoundInput((uint)outputHeight, scale, out uint actualHeight) &&
                    actualWidth == (uint)inputWidth && actualHeight == (uint)inputHeight,
                    "GLX_RR_HOST_INPUT must match the output aspect ratio and even input dimensions.");
                settings.dlssResolutionMode = DlssResolutionMode.CustomScale;
                settings.dlssResolutionCustomScale = scale;
            }
            else if (!string.IsNullOrWhiteSpace(qualityText))
            {
                Require(Enum.TryParse(qualityText, true, out DlssRRQualityMode quality), "GLX_RR_HOST_QUALITY is invalid.");
                Require(DlssResolutionRules.TryMapPreset(quality, out var canonical), "GLX_RR_HOST_QUALITY is invalid.");
                settings.dlssResolutionMode = DlssResolutionMode.Preset;
                settings.dlssResolutionPreset = canonical;
            }
            else if (optimalInput)
                settings.dlssResolutionMode = DlssResolutionMode.Preset;
        }

        static void ReapplyPipelineEnvOverridesInPlay()
        {
            var asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(PipelinePath);
            if (!asset) return;
            if (QualitySettings.renderPipeline != asset)
                QualitySettings.renderPipeline = asset;
            var settings = asset.currentPlatformRenderPipelineSettings;
            ApplyPipelineEnvOverrides(ref settings);
            asset.currentPlatformRenderPipelineSettings = settings;
        }

        static void RestorePipelineEnvOverrides()
        {
            if (!SessionState.GetBool(OriginalRenderScaleSavedKey, false)) return;
            var asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(PipelinePath);
            if (asset)
            {
                var settings = asset.currentPlatformRenderPipelineSettings;
                var mode = (DlssResolutionMode)SessionState.GetInt(OriginalResolutionModeKey, (int)settings.dlssResolutionMode);
                var resolutionPreset = (DlssResolutionPreset)SessionState.GetInt(OriginalResolutionPresetKey, (int)settings.dlssResolutionPreset);
                float customScale = SessionState.GetFloat(OriginalRenderScaleKey, settings.dlssResolutionCustomScale);
                var preset = (DlssRRPreset)SessionState.GetInt(OriginalPresetKey, (int)settings.dlssRRPreset);
                if (settings.dlssResolutionMode != mode || settings.dlssResolutionPreset != resolutionPreset ||
                    settings.dlssResolutionCustomScale != customScale || settings.dlssRRPreset != preset)
                {
                    settings.dlssResolutionMode = mode;
                    settings.dlssResolutionPreset = resolutionPreset;
                    settings.dlssResolutionCustomScale = customScale;
                    settings.dlssRRPreset = preset;
                    asset.currentPlatformRenderPipelineSettings = settings;
                }
            }
            SessionState.EraseBool(OriginalRenderScaleSavedKey);
            SessionState.EraseFloat(OriginalRenderScaleKey);
            SessionState.EraseInt(OriginalPresetKey);
            SessionState.EraseInt(OriginalResolutionModeKey);
            SessionState.EraseInt(OriginalResolutionPresetKey);
        }

        public static void Start()
        {
            try
            {
                Require(!Application.isBatchMode, "Local RR acceptance requires a graphical Windows Editor session.");
                Require(Application.unityVersion == "2022.3.62f1", "Local RR acceptance expects Unity 2022.3.62f1.");
                Require(SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12, "Local RR acceptance requires D3D12.");
                s_Dir = Environment.GetEnvironmentVariable("GLX_RR_ACCEPTANCE_DIR");
                Require(!string.IsNullOrWhiteSpace(s_Dir) && Path.IsPathRooted(s_Dir) && Directory.Exists(s_Dir),
                    "GLX_RR_ACCEPTANCE_DIR must point to a fresh external evidence directory.");
                Require(!File.Exists(Path.Combine(s_Dir, "Acceptance.xml")), "The acceptance evidence directory is not fresh.");
                var asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(PipelinePath);
                Require(asset != null && asset.currentPlatformRenderPipelineSettings.allowDLSSRayReconstruction,
                    "The RR-enabled HDRP pipeline asset is missing or does not allow RR.");
                s_OriginalPipelinePath = AssetDatabase.GetAssetPath(QualitySettings.renderPipeline);
                s_HadPreference = PlayerPrefs.HasKey(DlssRRUserSettings.FollowPipelineAssetPreferenceKey);
                s_Preference = PlayerPrefs.GetInt(DlssRRUserSettings.FollowPipelineAssetPreferenceKey, 1);
                SessionState.SetBool(PendingSessionKey, true);
                SessionState.SetString(BaseKey + "Pipeline", s_OriginalPipelinePath ?? string.Empty);
                SessionState.SetBool(BaseKey + "HadPreference", s_HadPreference);
                SessionState.SetInt(BaseKey + "Preference", s_Preference);
                EditorSceneManager.OpenScene(ScenePath);
                QualitySettings.renderPipeline = asset;
                ApplyAcceptanceHostSettings(asset);
                Require(!(ReenterPlay || ResizeGameView) || DlssRREditorHostSettings.Display == DlssRRHostDisplayMode.GameView,
                    "Resize and Play re-entry acceptance require Game View.");
                Require(!Lifecycle || ReenterPlay && ResizeGameView, "Lifecycle acceptance requires resize and Play re-entry.");
                SessionState.EraseString(FirstPlayReceiptKey);
                SessionState.EraseString(ResizeReceiptKey);
                s_BeforeResize = null;
                s_ResizeCount = s_ResizeFrame = 0;
                SessionState.EraseString(ResourceReceiptKey);
                RecordResources("edit-baseline");
                Require(DlssRRUserSettings.SetFollowPipelineAsset(true),
                    "Follow Pipeline Asset could not be enabled.");
                var appliedSettings = asset.currentPlatformRenderPipelineSettings;
                File.WriteAllText(Path.Combine(s_Dir, "Command.txt"),
                    Environment.CommandLine + Environment.NewLine +
                    $"unityVersion={Application.unityVersion}{Environment.NewLine}" +
                    $"graphicsDevice={SystemInfo.graphicsDeviceType}{Environment.NewLine}" +
                    $"pipelineAsset={PipelinePath}{Environment.NewLine}" +
                    $"followPipelineAsset={DlssRRUserSettings.FollowPipelineAsset}{Environment.NewLine}" +
                    $"hostOutput={DlssRREditorHostSettings.OutputWidth}x{DlssRREditorHostSettings.OutputHeight}{Environment.NewLine}" +
                    $"pipelineResolutionMode={appliedSettings.dlssResolutionMode}{Environment.NewLine}" +
                    $"pipelineResolutionPreset={appliedSettings.dlssResolutionPreset}{Environment.NewLine}" +
                    $"pipelineResolutionCustomScale={appliedSettings.dlssResolutionCustomScale}{Environment.NewLine}" +
                    $"pipelinePreset={appliedSettings.dlssRRPreset}{Environment.NewLine}" +
                    $"hostDisplay={DlssRREditorHostSettings.Display}{Environment.NewLine}");
                s_Finished = false;
                s_StopRequested = false;
                s_EnteredPlay = false;
                s_CycleNumber = 1;
                s_CycleStates.Clear();
                s_Deadline = EditorApplication.timeSinceStartup + 60;
                Hook();
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error)
            {
                WriteReport(error);
                RestoreAndExit(1);
            }
        }

        [InitializeOnLoadMethod]
        static void Initialize()
        {
            if (!SessionState.GetBool(PendingSessionKey, false)) return;
            LoadSession();
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                try { ReapplyPipelineEnvOverridesInPlay(); }
                catch (Exception error)
                {
                    WriteReport(error);
                    RestoreAndExit(1);
                    return;
                }
            }
            Hook();
            if (EditorApplication.isPlaying)
            {
                s_EnteredPlay = true;
                s_Deadline = EditorApplication.timeSinceStartup + 120;
            }
            else if (ReenterPlay && s_CycleNumber == 2)
                EditorApplication.delayCall += EnterSecondPlay;
        }

        static void LoadSession()
        {
            s_Dir = Environment.GetEnvironmentVariable("GLX_RR_ACCEPTANCE_DIR");
            s_OriginalPipelinePath = SessionState.GetString(BaseKey + "Pipeline", string.Empty);
            s_HadPreference = SessionState.GetBool(BaseKey + "HadPreference", false);
            s_Preference = SessionState.GetInt(BaseKey + "Preference", 0);
            s_Finished = false;
            s_StopRequested = false;
            s_EnteredPlay = false;
            s_CycleNumber = 1;
            s_CycleStates.Clear();
            var first = SessionState.GetString(FirstPlayReceiptKey, string.Empty);
            if (ReenterPlay && first.Length != 0)
            {
                s_CycleStates.Add(XElement.Parse(first));
                s_CycleNumber = 2;
            }
            s_Deadline = EditorApplication.timeSinceStartup + 60;
        }

        static void Hook()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            DlssRREditorHostRuntime.SessionStopped -= OnHostStopped;
            DlssRREditorHostRuntime.SessionStopped += OnHostStopped;
        }

        static void OnHostStopped()
        {
            if (!ReenterPlay || s_Finished || s_CycleNumber != 1 || !s_StopRequested) return;
            try { RecordResources("first-stop"); }
            catch (Exception error)
            {
                WriteReport(error);
                RestoreAndExit(1);
                return;
            }
            var first = new XElement("cycle", new XAttribute("index", 1), HostState());
            s_CycleStates.Add(first);
            SessionState.SetString(FirstPlayReceiptKey, first.ToString(SaveOptions.DisableFormatting));
            s_CycleNumber = 2;
            s_StopRequested = s_EnteredPlay = false;
            EditorApplication.delayCall += EnterSecondPlay;
        }

        static void EnterSecondPlay()
        {
            if (!s_Finished && !EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
                !DlssRREditorHostRuntime.Active)
                EditorApplication.EnterPlaymode();
        }

        static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                s_EnteredPlay = true;
                s_Deadline = EditorApplication.timeSinceStartup + 120;
                try
                {
                    ReapplyPipelineEnvOverridesInPlay();
                    ApplyLifecycleFixture();
                }
                catch (Exception error)
                {
                    WriteReport(error);
                    RestoreAndExit(1);
                    return;
                }
                DlssRREditorHostRuntime.StartIfAllowed();
            }
            else if (state == PlayModeStateChange.EnteredEditMode && ReenterPlay && s_CycleNumber == 2)
            {
                RestorePipelineEnvOverrides();
                EditorApplication.delayCall += EnterSecondPlay;
            }
        }

        static bool AcceptanceSucceeded() =>
            DlssRREditorHostRuntime.Completed && string.IsNullOrEmpty(DlssRREditorHostRuntime.Error) &&
            DlssRREditorHostRuntime.SuccessfulFrames >= 4 && DlssRREditorHostRuntime.VisibleProofVerified &&
            DlssRREditorHostRuntime.ReleaseSubmitted && DlssRREditorHostRuntime.ReleaseTicket != 0 &&
            DlssRREditorHostRuntime.ReleaseLastWork != 0 &&
            DlssRREditorHostRuntime.ReleaseLastWork == DlssRREditorHostRuntime.LastTarget &&
            DlssRREditorHostRuntime.ReleaseCompletedFence >= DlssRREditorHostRuntime.ReleaseTarget &&
            DlssRREditorHostRuntime.SdkStopStatus == 0 && DlssRREditorHostRuntime.PresentRestoreStatus == 0 &&
            DlssRREditorHostRuntime.HostResetStatus == 0;

        static void Tick()
        {
            if (s_Finished) return;
            try
            {
                if (!s_EnteredPlay)
                {
                    if (ReenterPlay && s_CycleNumber == 2 && !EditorApplication.isPlaying &&
                        !EditorApplication.isPlayingOrWillChangePlaymode && !DlssRREditorHostRuntime.Active)
                        EditorApplication.EnterPlaymode();
                    if (EditorApplication.timeSinceStartup > s_Deadline)
                        throw new TimeoutException("Editor did not enter Play Mode for local RR acceptance.");
                    return;
                }
                string previousLog = (string)s_CycleStates.LastOrDefault()?.Element("editor-rr-host")?.Attribute("logDirectory");
                if (DlssRREditorHostRuntime.Completed && DlssRREditorHostRuntime.HostLogDirectory != previousLog)
                {
                    RecordResources("stop");
                    bool success = AcceptanceSucceeded() && (!Lifecycle || EditorApplication.isPaused && EditorApplication.isPlaying);
                    if (ReenterPlay && success)
                    {
                        var first = s_CycleStates[0].Element("editor-rr-host");
                        success = (bool)first.Attribute("visibleProofVerified") && (bool)first.Attribute("releaseSubmitted") &&
                            (ulong)first.Attribute("releaseTarget") > (ulong)first.Attribute("lastBoundary") &&
                            (ulong)first.Attribute("releaseCompletedFence") >= (ulong)first.Attribute("releaseTarget");
                        if (Lifecycle)
                            success &= s_CycleNumber == 2 &&
                                (ulong)first.Attribute("deviceGeneration") == DlssRREditorHostRuntime.DeviceGeneration &&
                                (ulong)first.Attribute("resourceGeneration") < DlssRREditorHostRuntime.ResourceGeneration &&
                                XElement.Parse(SessionState.GetString(ResizeReceiptKey, "<resizes/>")).Elements("resize").Count() == 2;
                    }
                    s_CycleStates.Add(new XElement("cycle", new XAttribute("index", s_CycleNumber), HostState()));
                    if (!success)
                    {
                        WriteReport(new InvalidOperationException($"Host cycle {s_CycleNumber} finished without satisfying the local acceptance checks."));
                        RestoreAndExit(1);
                        return;
                    }
                    if (s_CycleNumber < CycleCount)
                    {
                        ++s_CycleNumber;
                        s_StopRequested = false;
                        s_Deadline = EditorApplication.timeSinceStartup + 90;
                        if (!DlssRRUserSettings.SetFollowPipelineAsset(true))
                            throw new InvalidOperationException("Follow Pipeline Asset could not be re-enabled for the next cycle.");
                        DlssRREditorHostRuntime.StartIfAllowed();
                        return;
                    }
                    WriteReport(null);
                    RestoreAndExit(0);
                    return;
                }
                if (!string.IsNullOrEmpty(DlssRREditorHostRuntime.Error))
                {
                    WriteReport(new InvalidOperationException(DlssRREditorHostRuntime.Error));
                    DlssRREditorHostRuntime.RequestStop();
                    DlssRRUserSettings.SetFollowPipelineAsset(false);
                    RestoreAndExit(1);
                    return;
                }
                Require(EditorApplication.timeSinceStartup <= s_Deadline, "Local RR acceptance did not complete before its deadline.");
                int resizeGoal = ResizeGameView ? (Lifecycle ? 2 : 1) : 0;
                if (s_ResizeCount < resizeGoal && s_CycleNumber == 1 && DlssRREditorHostRuntime.Active &&
                    DlssRREditorHostRuntime.SuccessfulFrames >= s_ResizeFrame + 4 && DlssRREditorHostRuntime.VisibleProofVerified)
                {
                    if (s_BeforeResize == null)
                    {
                        s_BeforeResize = HostState();
                        RecordResources($"before-resize-{s_ResizeCount + 1}");
                        ResizeView();
                        return;
                    }
                    if (s_BeforeResize != null)
                    {
                        var after = HostState();
                        if ((ulong)after.Attribute("resourceGeneration") == (ulong)s_BeforeResize.Attribute("resourceGeneration"))
                        {
                            Require(EditorApplication.timeSinceStartup < s_Deadline, "Game View resize did not produce a new RR resource generation.");
                            return;
                        }
                        Require((string)after.Attribute("logDirectory") == (string)s_BeforeResize.Attribute("logDirectory") &&
                            (ulong)after.Attribute("sdkStartTarget") == (ulong)s_BeforeResize.Attribute("sdkStartTarget") &&
                            (int)after.Attribute("registrationTicket") > (int)s_BeforeResize.Attribute("registrationTicket") &&
                            ((int)after.Attribute("targetWidth") != (int)s_BeforeResize.Attribute("targetWidth") ||
                             (int)after.Attribute("targetHeight") != (int)s_BeforeResize.Attribute("targetHeight")),
                            "Game View resize did not rebuild RR resources inside the same SDK session.");
                        if (Lifecycle && (!DlssRREditorHostRuntime.RegistrationCompleted ||
                            DlssRREditorHostRuntime.SuccessfulFrames <= (int)s_BeforeResize.Attribute("successfulFrames")))
                            return;
                        var prior = SessionState.GetString(ResizeReceiptKey, string.Empty);
                        var resizes = prior.Length == 0 ? new XElement("resizes") : XElement.Parse(prior);
                        resizes.Add(new XElement("resize", new XElement("before", s_BeforeResize), new XElement("after", after)));
                        SessionState.SetString(ResizeReceiptKey, resizes.ToString(SaveOptions.DisableFormatting));
                        ++s_ResizeCount;
                        RecordResources($"after-resize-{s_ResizeCount}");
                        s_BeforeResize = null;
                        s_ResizeFrame = DlssRREditorHostRuntime.SuccessfulFrames;
                        if (s_ResizeCount < resizeGoal) return;
                    }
                }
                bool firstPlayStop = ReenterPlay && s_CycleNumber == 1;
                if (!s_StopRequested && DlssRREditorHostRuntime.SuccessfulFrames >= 4 &&
                    (!firstPlayStop || DlssRREditorHostRuntime.FrameInFlight && s_ResizeCount >= resizeGoal))
                {
                    if (firstPlayStop)
                    {
                        s_StopRequested = true;
                        s_Deadline = EditorApplication.timeSinceStartup + 90;
                        EditorApplication.ExitPlaymode();
                    }
                    else
                    {
                        s_StopRequested = true;
                        s_Deadline = EditorApplication.timeSinceStartup + 90;
                        if (Lifecycle)
                        {
                            EditorApplication.isPaused = true;
                            RecordResources("paused-before-stop");
                        }
                        DlssRREditorHostRuntime.RequestStop();
                        DlssRRUserSettings.SetFollowPipelineAsset(false);
                    }
                }
            }
            catch (Exception error)
            {
                WriteReport(error);
                DlssRREditorHostRuntime.RequestStop();
                try { DlssRRUserSettings.SetFollowPipelineAsset(false); } catch (Exception) { }
                RestoreAndExit(1);
            }
        }

        static XElement HostState() =>
            new XElement("editor-rr-host",
                new XAttribute("completed", DlssRREditorHostRuntime.Completed),
                new XAttribute("displayMode", DlssRREditorHostRuntime.GameViewOutput ? "GameView" : "OffscreenPreview"),
                new XAttribute("state", DlssRREditorHostRuntime.State ?? string.Empty),
                new XAttribute("error", DlssRREditorHostRuntime.Error ?? string.Empty),
                new XAttribute("cleanupError", DlssRREditorHostRuntime.CleanupError ?? string.Empty),
                new XAttribute("logDirectory", DlssRREditorHostRuntime.HostLogDirectory ?? string.Empty),
                new XAttribute("deviceGeneration", DlssRREditorHostRuntime.DeviceGeneration),
                new XAttribute("sdkStartTarget", DlssRREditorHostRuntime.SdkStartTarget),
                new XAttribute("sdkStartCompleted", DlssRREditorHostRuntime.SdkStartCompleted),
                new XAttribute("registrationCompleted", DlssRREditorHostRuntime.RegistrationCompleted),
                new XAttribute("resourceGeneration", DlssRREditorHostRuntime.ResourceGeneration),
                new XAttribute("sdkRetiredWithResidentNgx", DlssRREditorHostRuntime.SdkRetiredWithResidentNgx),
                new XAttribute("registrationTicket", DlssRREditorHostRuntime.RegistrationTicket),
                new XAttribute("registrationTarget", DlssRREditorHostRuntime.RegistrationTarget),
                new XAttribute("registrationCompletedFence", DlssRREditorHostRuntime.RegistrationCompletedFence),
                new XAttribute("successfulFrames", DlssRREditorHostRuntime.SuccessfulFrames),
                new XAttribute("lastOrdinal", DlssRREditorHostRuntime.LastOrdinal),
                new XAttribute("lastUnityFrame", DlssRREditorHostRuntime.LastUnityFrame),
                new XAttribute("lastViewport", DlssRREditorHostRuntime.LastViewport),
                new XAttribute("lastHandle", DlssRREditorHostRuntime.LastHandle),
                new XAttribute("lastCreate", DlssRREditorHostRuntime.LastCreate),
                new XAttribute("lastAllocate", DlssRREditorHostRuntime.LastAllocate),
                new XAttribute("lastEvaluate", DlssRREditorHostRuntime.LastEvaluate),
                new XAttribute("lastTarget", DlssRREditorHostRuntime.LastTarget),
                new XAttribute("lastBoundary", DlssRREditorHostRuntime.LastBoundary),
                new XAttribute("lastCompletedFence", DlssRREditorHostRuntime.LastCompletedFence),
                new XAttribute("lastOutcome", DlssRREditorHostRuntime.LastOutcome),
                new XAttribute("lastSdkResult", DlssRREditorHostRuntime.LastSdkResult?.ToString() ?? string.Empty),
                new XAttribute("lastFailure", DlssRREditorHostRuntime.LastFailure),
                new XAttribute("lastHandoffAccepted", DlssRREditorHostRuntime.LastHandoffAccepted),
                new XAttribute("lastReset", DlssRREditorHostRuntime.LastReset),
                new XAttribute("lastPreExposure", DlssRREditorHostRuntime.LastPreExposure.ToString("R")),
                new XAttribute("lastExposureScale", DlssRREditorHostRuntime.LastExposureScale.ToString("R")),
                new XAttribute("visibleProofVerified", DlssRREditorHostRuntime.VisibleProofVerified),
                new XAttribute("visibleProofDetail", DlssRREditorHostRuntime.VisibleProofDetail ?? string.Empty),
                new XAttribute("targetWidth", DlssRREditorHostRuntime.TargetWidth),
                new XAttribute("targetHeight", DlssRREditorHostRuntime.TargetHeight),
                new XAttribute("appliedQuality", DlssRREditorHostRuntime.AppliedQuality),
                new XAttribute("appliedPreset", DlssRREditorHostRuntime.AppliedPreset),
                new XAttribute("actualInputWidth", DlssRREditorHostRuntime.ActualInputWidth),
                new XAttribute("actualInputHeight", DlssRREditorHostRuntime.ActualInputHeight),
                new XAttribute("optimalInputWidth", DlssRREditorHostRuntime.OptimalInputWidth),
                new XAttribute("optimalInputHeight", DlssRREditorHostRuntime.OptimalInputHeight),
                new XAttribute("allowedInput", $"{DlssRREditorHostRuntime.InputMinWidth}x{DlssRREditorHostRuntime.InputMinHeight}..{DlssRREditorHostRuntime.InputMaxWidth}x{DlssRREditorHostRuntime.InputMaxHeight}"),
                new XAttribute("releaseSubmitted", DlssRREditorHostRuntime.ReleaseSubmitted),
                new XAttribute("releaseTicket", DlssRREditorHostRuntime.ReleaseTicket),
                new XAttribute("releaseLastWork", DlssRREditorHostRuntime.ReleaseLastWork),
                new XAttribute("releaseTarget", DlssRREditorHostRuntime.ReleaseTarget),
                new XAttribute("releaseCompletedFence", DlssRREditorHostRuntime.ReleaseCompletedFence),
                new XAttribute("registrationDiscarded", DlssRREditorHostRuntime.RegistrationDiscarded),
                new XAttribute("sdkStopStatus", DlssRREditorHostRuntime.SdkStopStatus),
                new XAttribute("sdkStopFenceTarget", DlssRREditorHostRuntime.SdkStopFenceTarget),
                new XAttribute("sdkStopFenceCompleted", DlssRREditorHostRuntime.SdkStopFenceCompleted),
                new XAttribute("sdkUnloadStatus", DlssRREditorHostRuntime.SdkUnloadStatus),
                new XAttribute("presentRestoreStatus", DlssRREditorHostRuntime.PresentRestoreStatus),
                new XAttribute("hostResetStatus", DlssRREditorHostRuntime.HostResetStatus));

        static void WriteReport(Exception error)
        {
            if (string.IsNullOrWhiteSpace(s_Dir)) return;
            Directory.CreateDirectory(s_Dir);
            bool success = error == null && AcceptanceSucceeded();
            var root = new XElement("rr-local-user-acceptance",
                new XAttribute("result", success ? "LocalPass" : "Failed"),
                new XAttribute("scope", "Local Windows Editor only; not production support, release or redistribution verification."),
                new XAttribute("unityVersion", Application.unityVersion),
                new XAttribute("graphicsDevice", SystemInfo.graphicsDeviceType),
                new XAttribute("pipelineAsset", PipelinePath),
                new XAttribute("followPipelineAssetEnabledByTest", true),
                new XAttribute("defaultModeRemainsOff", true),
                new XAttribute("sdkUnloadResidualRecorded", DlssRREditorHostRuntime.SdkUnloadStatus != 0),
                new XAttribute("cycles", s_CycleStates.Count),
                new XAttribute("playReentry", ReenterPlay),
                new XElement("limits",
                    ReenterPlay ? "Normal Stop with RR in flight, immediate Play re-entry, retained SDK and a new RR viewport. Local Windows Editor only." :
                    "Local Windows Editor acceptance covers the Follow Pipeline Asset toggle, HDRP asset gate, late backend registration, visible native RR frame, release/retirement, Present restore and repeated enable cycles in one Play session. It does not establish clean SDK module unload (nvngx_dlssd.dll may remain loaded), Player runtime support, production support, release or redistribution."),
                new XElement("cycles-run", s_CycleStates),
                HostState());
            var rgba = DlssRREditorHostRuntime.FirstFrameRgba;
            if (rgba != null && DlssRREditorHostRuntime.FirstFrameSize.x > 0 && DlssRREditorHostRuntime.FirstFrameSize.y > 0)
            {
                try
                {
                    var size = DlssRREditorHostRuntime.FirstFrameSize;
                    var texture = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, false);
                    try
                    {
                        texture.LoadRawTextureData(rgba);
                        texture.Apply(false, false);
                        var png = texture.EncodeToPNG();
                        var pngPath = Path.Combine(s_Dir, "FirstRR.png");
                        File.WriteAllBytes(pngPath, png);
                        using var sha = System.Security.Cryptography.SHA256.Create();
                        root.Add(new XElement("visible-frame",
                            new XAttribute("png", "FirstRR.png"),
                            new XAttribute("bytes", png.Length),
                            new XAttribute("width", size.x),
                            new XAttribute("height", size.y),
                            new XAttribute("sha256", BitConverter.ToString(sha.ComputeHash(rgba)).Replace("-", "").ToLowerInvariant())));
                    }
                    finally { UnityEngine.Object.Destroy(texture); }
                }
                catch (Exception captureError)
                {
                    root.Add(new XElement("capture-error", captureError.ToString()));
                }
            }
            var resizeReceipt = SessionState.GetString(ResizeReceiptKey, string.Empty);
            if (resizeReceipt.Length != 0)
            {
                var resizes = XElement.Parse(resizeReceipt);
                root.Add(Lifecycle ? resizes : resizes.Element("resize"));
            }
            var resourceReceipt = SessionState.GetString(ResourceReceiptKey, string.Empty);
            if (resourceReceipt.Length != 0) root.Add(XElement.Parse(resourceReceipt));
            if (error != null) root.SetAttributeValue("error", error.ToString());
            root.Save(Path.Combine(s_Dir, "Acceptance.xml"));
        }

        static void RestoreAndExit(int exitCode)
        {
            if (s_Finished) return;
            s_Finished = true;
            EditorApplication.update -= Tick;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            DlssRREditorHostRuntime.SessionStopped -= OnHostStopped;
            EditorApplication.delayCall -= EnterSecondPlay;
            SessionState.EraseString(FirstPlayReceiptKey);
            SessionState.EraseString(ResizeReceiptKey);
            SessionState.EraseString(ResourceReceiptKey);
            if (Lifecycle && EditorApplication.isPaused) EditorApplication.isPaused = false;
            try
            {
                int originalViewSize = SessionState.GetInt(OriginalGameViewSizeKey, -1);
                SessionState.EraseInt(OriginalGameViewSizeKey);
                if (originalViewSize >= 0 && GameView() is EditorWindow view)
                {
                    view.GetType().GetProperty("selectedSizeIndex", ViewMembers).SetValue(view, originalViewSize);
                    view.Repaint();
                }
                if (s_HasOriginalPipelineSettings && s_Pipeline)
                {
                    s_Pipeline.currentPlatformRenderPipelineSettings = s_OriginalPipelineSettings;
                    s_Pipeline = null;
                    s_HasOriginalPipelineSettings = false;
                }
                RestorePipelineEnvOverrides();
                if (string.IsNullOrEmpty(s_OriginalPipelinePath))
                    QualitySettings.renderPipeline = null;
                else
                {
                    var original = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(s_OriginalPipelinePath);
                    if (original) QualitySettings.renderPipeline = original;
                }
                if (s_HadPreference)
                {
                    PlayerPrefs.SetInt(DlssRRUserSettings.FollowPipelineAssetPreferenceKey, s_Preference);
                    PlayerPrefs.Save();
                }
                else DlssRRUserSettings.ResetToDefault();
                RestoreHostPrefs();
            }
            catch (Exception restoreError)
            {
                Debug.LogException(restoreError);
            }
            SessionState.EraseBool(PendingSessionKey);
            SessionState.EraseString(BaseKey + "Pipeline");
            SessionState.EraseBool(BaseKey + "HadPreference");
            SessionState.EraseInt(BaseKey + "Preference");
            try { File.WriteAllText(Path.Combine(s_Dir, "ExitCode.txt"), exitCode.ToString()); } catch (Exception) { }
            EditorApplication.Exit(exitCode);
        }
    }
}
#endif
