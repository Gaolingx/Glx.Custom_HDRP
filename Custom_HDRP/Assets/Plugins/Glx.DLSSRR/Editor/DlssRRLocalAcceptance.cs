#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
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
        const string Key = "GLX.RRLocalAcceptance.Pending";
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
                float scale = inputWidth / (float)outputWidth;
                Require(DlssRRScale.TryGetInputSize(outputWidth, outputHeight, scale,
                        out uint actualWidth, out uint actualHeight) &&
                    actualWidth == (uint)inputWidth && actualHeight == (uint)inputHeight,
                    "GLX_RR_HOST_INPUT must match the output aspect ratio and even input dimensions.");
                settings.dlssRRRenderScale = scale;
            }
            else if (!string.IsNullOrWhiteSpace(qualityText))
            {
                Require(Enum.TryParse(qualityText, true, out DlssRRQualityMode quality), "GLX_RR_HOST_QUALITY is invalid.");
                settings.dlssRRRenderScale = quality switch
                {
                    DlssRRQualityMode.DLAA => 1f,
                    DlssRRQualityMode.Quality => 2f / 3f,
                    DlssRRQualityMode.Balanced => 0.58f,
                    DlssRRQualityMode.Performance => 0.5f,
                    _ => 1f / 3f
                };
            }
            else if (optimalInput)
                settings.dlssRRRenderScale = 0f;
            pipeline.currentPlatformRenderPipelineSettings = settings;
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
                s_HadPreference = PlayerPrefs.HasKey(DlssRRUserSettings.RayReconstructionPreferenceKey);
                s_Preference = PlayerPrefs.GetInt(DlssRRUserSettings.RayReconstructionPreferenceKey, 0);
                SessionState.SetBool(Key, true);
                SessionState.SetString(BaseKey + "Pipeline", s_OriginalPipelinePath ?? string.Empty);
                SessionState.SetBool(BaseKey + "HadPreference", s_HadPreference);
                SessionState.SetInt(BaseKey + "Preference", s_Preference);
                EditorSceneManager.OpenScene(ScenePath);
                QualitySettings.renderPipeline = asset;
                ApplyAcceptanceHostSettings(asset);
                Require(!ReenterPlay || DlssRREditorHostSettings.Display == DlssRRHostDisplayMode.GameView,
                    "Play re-entry acceptance requires Game View.");
                SessionState.EraseString(FirstPlayReceiptKey);
                Require(DlssRRUserSettings.SetRayReconstructionEnabled(true),
                    "The explicit RR user option could not be enabled.");
                var appliedSettings = asset.currentPlatformRenderPipelineSettings;
                File.WriteAllText(Path.Combine(s_Dir, "Command.txt"),
                    Environment.CommandLine + Environment.NewLine +
                    $"unityVersion={Application.unityVersion}{Environment.NewLine}" +
                    $"graphicsDevice={SystemInfo.graphicsDeviceType}{Environment.NewLine}" +
                    $"pipelineAsset={PipelinePath}{Environment.NewLine}" +
                    $"userOption={DlssRRUserSettings.RayReconstructionEnabled}{Environment.NewLine}" +
                    $"hostOutput={DlssRREditorHostSettings.OutputWidth}x{DlssRREditorHostSettings.OutputHeight}{Environment.NewLine}" +
                    $"pipelineRenderScale={appliedSettings.dlssRRRenderScale}{Environment.NewLine}" +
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
            if (!SessionState.GetBool(Key, false)) return;
            LoadSession();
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
                var asset = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(PipelinePath);
                if (asset && QualitySettings.renderPipeline != asset)
                    QualitySettings.renderPipeline = asset;
                DlssRREditorHostRuntime.StartIfAllowed();
            }
            else if (state == PlayModeStateChange.EnteredEditMode && ReenterPlay && s_CycleNumber == 2)
                EditorApplication.delayCall += EnterSecondPlay;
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
                    if (EditorApplication.timeSinceStartup > s_Deadline)
                        throw new TimeoutException("Editor did not enter Play Mode for local RR acceptance.");
                    return;
                }
                if (DlssRREditorHostRuntime.Completed)
                {
                    bool success = AcceptanceSucceeded();
                    if (ReenterPlay && success)
                    {
                        var first = s_CycleStates[0].Element("editor-rr-host");
                        success = (bool)first.Attribute("visibleProofVerified") && (bool)first.Attribute("releaseSubmitted") &&
                            (ulong)first.Attribute("releaseTarget") > (ulong)first.Attribute("lastBoundary") &&
                            (ulong)first.Attribute("releaseCompletedFence") >= (ulong)first.Attribute("releaseTarget");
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
                        if (!DlssRRUserSettings.SetRayReconstructionEnabled(true))
                            throw new InvalidOperationException("The explicit RR user option could not be re-enabled for the next cycle.");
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
                    DlssRRUserSettings.SetRayReconstructionEnabled(false);
                    RestoreAndExit(1);
                    return;
                }
                bool firstPlayStop = ReenterPlay && s_CycleNumber == 1;
                if (!s_StopRequested && DlssRREditorHostRuntime.SuccessfulFrames >= 4 &&
                    (!firstPlayStop || DlssRREditorHostRuntime.FrameInFlight))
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
                        DlssRREditorHostRuntime.RequestStop();
                        DlssRRUserSettings.SetRayReconstructionEnabled(false);
                    }
                }
                if (EditorApplication.timeSinceStartup > s_Deadline)
                {
                    DlssRREditorHostRuntime.RequestStop();
                    DlssRRUserSettings.SetRayReconstructionEnabled(false);
                    throw new TimeoutException("Local RR acceptance did not complete before its deadline.");
                }
            }
            catch (Exception error)
            {
                WriteReport(error);
                DlssRREditorHostRuntime.RequestStop();
                try { DlssRRUserSettings.SetRayReconstructionEnabled(false); } catch (Exception) { }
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
                new XAttribute("userOptionEnabledByTest", true),
                new XAttribute("defaultModeRemainsOff", true),
                new XAttribute("sdkUnloadResidualRecorded", DlssRREditorHostRuntime.SdkUnloadStatus != 0),
                new XAttribute("cycles", s_CycleStates.Count),
                new XAttribute("playReentry", ReenterPlay),
                new XElement("limits",
                    ReenterPlay ? "Normal Stop with RR in flight, immediate Play re-entry, retained SDK and a new RR viewport. Local Windows Editor only." :
                    "Local Windows Editor acceptance covers the explicit user option, HDRP asset gate, late backend registration, visible native RR frame, release/retirement, Present restore and repeated user-enable cycles in one Play session. It does not establish clean SDK module unload (nvngx_dlssd.dll may remain loaded), Player runtime support, production support, release or redistribution."),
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
            try
            {
                if (s_HasOriginalPipelineSettings && s_Pipeline)
                {
                    s_Pipeline.currentPlatformRenderPipelineSettings = s_OriginalPipelineSettings;
                    s_Pipeline = null;
                    s_HasOriginalPipelineSettings = false;
                }
                if (string.IsNullOrEmpty(s_OriginalPipelinePath))
                    QualitySettings.renderPipeline = null;
                else
                {
                    var original = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(s_OriginalPipelinePath);
                    if (original) QualitySettings.renderPipeline = original;
                }
                if (s_HadPreference)
                {
                    PlayerPrefs.SetInt(DlssRRUserSettings.RayReconstructionPreferenceKey, s_Preference);
                    PlayerPrefs.Save();
                }
                else DlssRRUserSettings.ClearSavedChoice();
                RestoreHostPrefs();
            }
            catch (Exception restoreError)
            {
                Debug.LogException(restoreError);
            }
            SessionState.EraseBool(Key);
            SessionState.EraseString(BaseKey + "Pipeline");
            SessionState.EraseBool(BaseKey + "HadPreference");
            SessionState.EraseInt(BaseKey + "Preference");
            try { File.WriteAllText(Path.Combine(s_Dir, "ExitCode.txt"), exitCode.ToString()); } catch (Exception) { }
            EditorApplication.Exit(exitCode);
        }
    }
}
#endif
