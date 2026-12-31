using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Editor;
using Glx.DLSSRR.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

public static class BNB4LiveDriver
{
    internal static string OutDir;
    internal static string SetupError;
    static RenderPipelineAsset s_OrigQualityRP, s_OrigGraphicsRP;

    public static void Start()
    {
        OutDir = Environment.GetEnvironmentVariable("GLX_BN_B4_OUT") ?? Path.Combine(Path.GetTempPath(), "BNB4Out");
        Directory.CreateDirectory(OutDir);
        SetupError = null;
        try
        {
            EditorSceneManager.OpenScene("Assets/Art/ClassicSponza/Scenes/Sponza_2.unity", OpenSceneMode.Single);
            var scene = SceneManager.GetSceneByPath("Assets/Art/ClassicSponza/Scenes/Sponza_2.unity");
            SceneManager.SetActiveScene(scene);
            PrepareSceneObjects();
            s_OrigQualityRP = QualitySettings.renderPipeline;
            s_OrigGraphicsRP = GraphicsSettings.defaultRenderPipeline;

            var gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (gameViewType != null)
            {
                var gv = EditorWindow.GetWindow(gameViewType, false, "Game", true);
                gv.Show();
                gv.Focus();
            }

            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.EnterPlaymode();
        }
        catch (Exception ex)
        {
            SetupError = ex.ToString();
            File.WriteAllText(Path.Combine(OutDir, "setup-error.txt"), SetupError);
            EditorApplication.Exit(2);
        }
    }

    static void SetFrameSetting(HDAdditionalCameraData hd, FrameSettingsField field, bool value)
    {
        hd.renderingPathCustomFrameSettings.SetEnabled(field, value);
        hd.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
    }

    static void PrepareSceneObjects()
    {
        var scene = SceneManager.GetSceneByPath("Assets/Art/ClassicSponza/Scenes/Sponza_2.unity");
        var cameras = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Camera>(true)).ToList();
        Camera main = cameras.FirstOrDefault(c => c.CompareTag("MainCamera") && c.enabled)
            ?? cameras.FirstOrDefault(c => c.enabled) ?? cameras.FirstOrDefault();
        if (main == null) throw new Exception("No camera found in Sponza_2");
        foreach (var cam in cameras)
        {
            if (!ReferenceEquals(cam, main))
            {
                if (cam.CompareTag("MainCamera")) cam.tag = "Untagged";
                if (cam.cameraType == CameraType.Game) cam.enabled = false;
            }
        }
        main.tag = "MainCamera";
        main.gameObject.SetActive(true);
        main.enabled = true;
        main.targetTexture = null;
        main.rect = new Rect(0f, 0f, 1f, 1f);
        main.cameraType = CameraType.Game;
        main.stereoTargetEye = StereoTargetEyeMask.None;

        var hd = main.GetComponent<HDAdditionalCameraData>() ?? main.gameObject.AddComponent<HDAdditionalCameraData>();
        hd.xrRendering = false;
        hd.allowDynamicResolution = false;
        hd.customRenderingSettings = true;
        foreach (var f in new[] { FrameSettingsField.OpaqueObjects, FrameSettingsField.MotionVectors,
            FrameSettingsField.ObjectMotionVectors, FrameSettingsField.RayTracing, FrameSettingsField.SSR,
            FrameSettingsField.Postprocess, FrameSettingsField.ScreenSpaceShadows })
            SetFrameSetting(hd, f, true);
        SetFrameSetting(hd, FrameSettingsField.SSGI, false);

        foreach (var light in UnityEngine.Object.FindObjectsOfType<Light>(true))
        {
            if (light.type != LightType.Directional) continue;
            light.shadows = LightShadows.Soft;
            var extra = light.GetComponent<HDAdditionalLightData>() ?? light.gameObject.AddComponent<HDAdditionalLightData>();
            extra.useScreenSpaceShadows = true;
            extra.useRayTracedShadows = true;
            extra.filterTracedShadow = true;
            extra.angularDiameter = 2f;
            extra.numRayTracingSamples = 1;
        }
        // Record camera identity for PlayMode fixture retrieval.
        File.WriteAllText(Path.Combine(OutDir, "edit-camera.txt"), $"{main.name} id={main.GetInstanceID()} pos={main.transform.position} rot={main.transform.rotation}");
    }

    static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode) return;
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        var go = new GameObject("BNB4LiveRunner");
        go.AddComponent<BNB4LiveRunner>();
    }

    internal static void Finish(int exitCode)
    {
        try
        {
            QualitySettings.renderPipeline = s_OrigQualityRP;
            GraphicsSettings.defaultRenderPipeline = s_OrigGraphicsRP;
        }
        catch { }
        EditorApplication.update -= OnUpdateExit;
        s_ExitCode = exitCode;
        EditorApplication.update += OnUpdateExit;
        EditorApplication.isPaused = false;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }

    static int s_ExitCode;
    static double s_ExitDeadline;
    static void OnUpdateExit()
    {
        if (s_ExitDeadline == 0) s_ExitDeadline = EditorApplication.timeSinceStartup + 60;
        if (!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode ||
            EditorApplication.timeSinceStartup > s_ExitDeadline)
        {
            EditorApplication.update -= OnUpdateExit;
            EditorApplication.Exit(s_ExitCode);
        }
    }
}

public class BNB4LiveRunner : MonoBehaviour
{
    string m_OutDir;
    readonly List<string> m_Rows = new List<string>();
    readonly List<string> m_Logs = new List<string>();
    readonly Dictionary<string, int> m_LogCounts = new Dictionary<string, int>();
    readonly List<string> m_Failures = new List<string>();
    readonly List<string> m_Notes = new List<string>();
    int m_SegStartFrame;
    Camera m_Camera;
    Vector3 m_BasePos;
    Quaternion m_BaseRot;
    MethodInfo m_IsRRMethod;
    FieldInfo m_CurrentProbeField;
    FieldInfo m_ProbeIdxField, m_ProbeDimField, m_ProbeIdxLegacyField;
    MethodInfo m_GetCamFrameMethod;
    FieldInfo m_ProbeShadowFrameField, m_ProbeShadowSamplesField, m_ProbeCameraField, m_ProbeBranchField,
        m_ProbeNoisyField, m_ProbeCountersField;
    Type m_ProbeType;
    object m_Probe;
    bool m_NewProbeFields;

    const string CSV_HEADER = "segment,localStep,timeFrame,cameraFrame,wallMs,deltaTime,requestedMode,activeMode,avail,outcome,failureCode,hdRR,hostActive,hostState,hostSuccess,nativeFrames,nativeEval,shadowIdxBase,shadowDimBase,shadowFrameIdx,shadowSamples,quarantined";

    void Start()
    {
        m_OutDir = Environment.GetEnvironmentVariable("GLX_BN_B4_OUT") ?? Path.Combine(Path.GetTempPath(), "BNB4Out");
        Directory.CreateDirectory(m_OutDir);
        Application.logMessageReceived += OnLog;
        StartCoroutine(RunAll());
    }

    void OnDestroy()
    {
        Application.logMessageReceived -= OnLog;
    }

    bool m_Finished;
    void OnLog(string condition, string stack, LogType type)
    {
        if (type == LogType.Exception && !m_Finished)
        {
            m_Failures.Add("Coroutine exception: " + condition);
            Finish(5);
        }
        m_Logs.Add($"{EditorApplication.timeSinceStartup:F3} [{type}] {condition}");
        void Bump(string key, string needle)
        {
            if (condition.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                m_LogCounts[key] = m_LogCounts.TryGetValue(key, out int n) ? n + 1 : 1;
        }
        Bump("missingProducers", "Missing RR producers");
        Bump("coverageRejected", "RR coverage rejected");
        Bump("admissionReject", "admission reject");
        Bump("backpressureTimeout", "backpressure timed out");
        Bump("crashAV", "0xc0000005");
        Bump("deviceRemoved", "Device removal");
        Bump("invalidReceipt", "Invalid Editor execution receipt");
    }

    static int CountLog(Dictionary<string, int> d, string k) => d.TryGetValue(k, out int n) ? n : 0;

    static T HostProp<T>(string name) =>
        (T)typeof(DlssRREditorHostRuntime).GetProperty(name, BindingFlags.Static | BindingFlags.Public).GetValue(null);

    bool IsHD_RR()
    {
        return (bool)m_IsRRMethod.Invoke(HDCamera.GetOrCreate(m_Camera), null);
    }

    void InitReflections()
    {
        m_IsRRMethod = typeof(HDCamera).GetMethod("IsDLSSRREnabled", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        m_ProbeType = typeof(HDCamera).Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRBranchProbe");
        const BindingFlags bf = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        m_CurrentProbeField = m_ProbeType.GetField("current", bf);
        m_ProbeIdxField = m_ProbeType.GetField("directionSampleIndexBase", bf);
        m_ProbeDimField = m_ProbeType.GetField("directionSampleDimBase", bf);
        m_ProbeIdxLegacyField = m_ProbeType.GetField("rrShadowSampleFrame", bf);
        m_GetCamFrameMethod = typeof(HDCamera).GetMethod("GetCameraFrameCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        m_ProbeShadowFrameField = m_ProbeType.GetField("shadowFrameIndex", bf);
        m_ProbeShadowSamplesField = m_ProbeType.GetField("shadowSamples", bf);
        m_ProbeCameraField = m_ProbeType.GetField("camera", bf);
        m_ProbeBranchField = m_ProbeType.GetField("branch", bf);
        m_ProbeNoisyField = m_ProbeType.GetField("noisy", bf);
        m_ProbeCountersField = m_ProbeType.GetField("countersOnly", bf);
        m_NewProbeFields = m_ProbeIdxField != null;
        m_Probe = Activator.CreateInstance(m_ProbeType, true);
        m_ProbeCameraField.SetValue(m_Probe, m_Camera);
        m_ProbeBranchField.SetValue(m_Probe, "Shadow");
        m_ProbeNoisyField.SetValue(m_Probe, false);
        m_ProbeCountersField.SetValue(m_Probe, true);
    }

    void EnableProbe() => m_CurrentProbeField.SetValue(null, m_Probe);
    void DisableProbe() => m_CurrentProbeField.SetValue(null, null);

    int ReadProbe(FieldInfo f, FieldInfo legacy = null, int fallback = -999)
    {
        if (f != null) return (int)f.GetValue(m_Probe);
        if (legacy != null) return (int)legacy.GetValue(m_Probe);
        return fallback;
    }

    IEnumerator RunAll()
    {
        yield return null;
        m_BasePos = default;
        var cameras = FindObjectsOfType<Camera>().Where(c => c.CompareTag("MainCamera") && c.enabled && c.targetTexture == null).ToList();
        m_Camera = cameras.FirstOrDefault() ?? FindObjectsOfType<Camera>().First(c => c.enabled);
        m_BasePos = m_Camera.transform.position;
        m_BaseRot = m_Camera.transform.rotation;
        InitReflections();
        m_Rows.Add(CSV_HEADER);
        m_SegStartFrame = Time.frameCount;

        try
        {
            // Pipeline clone + volume fixture inside PlayMode.
            var production = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>("Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset");
            var clone = Instantiate(production);
            clone.name = "BNB4_ClonedRRAsset";
            var settings = clone.currentPlatformRenderPipelineSettings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.supportRayTracing = true;
            settings.supportMotionVectors = true;
            settings.supportSSR = true;
            settings.supportSSRTransparent = true;
            settings.supportSSGI = true;
            settings.dlssResolutionMode = DlssResolutionMode.Preset;
            settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
            var dyn = settings.dynamicResolutionSettings;
            dyn.enabled = false; dyn.enableDLSS = false;
            settings.dynamicResolutionSettings = dyn;
            clone.currentPlatformRenderPipelineSettings = settings;
            QualitySettings.renderPipeline = clone;
            GraphicsSettings.defaultRenderPipeline = clone;
            DlssRRUserSettings.SetFollowPipelineAsset(true);

            var vgo = new GameObject("BNB4RuntimeVolume");
            var volume = vgo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10000f;
            volume.weight = 1f;
            var vp = ScriptableObject.CreateInstance<VolumeProfile>();
            volume.profile = vp;
            var ssr = vp.Add<ScreenSpaceReflection>(true);
            ssr.enabled.Override(true);
            ssr.tracing.Override(RayCastingMode.RayTracing);
            ssr.mode.Override(RayTracingMode.Performance);
            ssr.denoise = true;
            var gi = vp.Add<GlobalIllumination>(true);
            gi.enable.Override(false);
            var pt = vp.Add<PathTracing>(true);
            pt.enable.Override(false);
            var exp = vp.Add<Exposure>(true);
            exp.mode.Override(ExposureMode.Fixed);
            exp.fixedExposure.Override(10f);

            double t0 = EditorApplication.timeSinceStartup;
            while (DlssRRServiceRegistry.Service == null && EditorApplication.timeSinceStartup - t0 < 30)
                yield return null;
            var service = DlssRRServiceRegistry.Service;
            if (service == null) { m_Failures.Add("DlssRRServiceRegistry.Service is null"); Finish(3); yield break; }
            service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
            int camId = m_Camera.GetInstanceID();
            m_Notes.Add($"serviceType={service.GetType().FullName} newProbeFields={m_NewProbeFields}");

            // A. Wait for live RR steady state.
            bool steady = false;
            while (EditorApplication.timeSinceStartup - t0 < 120)
            {
                Sample("Warmup", -1, service, camId);
                if (HostProp<bool>("Active") && HostProp<string>("State") == "Running" &&
                    IsHD_RR() && service.GetCameraSnapshot(camId).ActiveMode == DlssRRActiveMode.RayReconstruction)
                {
                    steady = true;
                    break;
                }
                yield return null;
            }
            if (!steady)
            {
                m_Failures.Add($"RR not Running in 120s: state={HostProp<string>("State")} err={HostProp<string>("Error")}");
                Finish(3); yield break;
            }
            yield return ConvergeAndMeasure("ConvergePre", 90, service, camId);

            // B. Continuous >= 1000-frame RR evaluate segment.
            var cStart = NativeCounts(service);
            int sStart = HostProp<int>("SuccessfulFrames");
            int qFrames = 0, rrFrames = 0, modeFrames = 0;
            var wallTimes = new List<double>();
            for (int i = 0; i < 1100; ++i)
            {
                yield return null;
                Sample("ContinuousRR", i, service, camId, wallTimes);
                if (SessionState.GetBool("Glx.DLSSRR.NativeSessionQuarantined", false)) qFrames++;
                if (IsHD_RR()) rrFrames++;
                if (service.GetCameraSnapshot(camId).ActiveMode == DlssRRActiveMode.RayReconstruction) modeFrames++;
            }
            var cEnd = NativeCounts(service);
            int sEnd = HostProp<int>("SuccessfulFrames");
            double ratio = (double)modeFrames / 1100;
            m_Notes.Add($"ContinuousRR nativeFramesDelta={cEnd.frames - cStart.frames} nativeEvalDelta={cEnd.evaluates - cStart.evaluates} hostSuccessDelta={sEnd - sStart} rrEnabledFrames={rrFrames}/1100 activeModeRRFrames={modeFrames}/1100 quarantinedFrames={qFrames} hostState={HostProp<string>("State")} hostError={HostProp<string>("Error")}");
            if (qFrames != 0) m_Failures.Add($"ContinuousRR quarantinedFrames={qFrames}");
            if (ratio < 0.95) m_Failures.Add($"ContinuousRR activeMode ratio {ratio:F4} < 0.95");
            if (cEnd.evaluates - cStart.evaluates < 1000) m_Failures.Add($"ContinuousRR native evaluate delta too small: {cEnd.evaluates - cStart.evaluates}");
            WriteWallStats("ContinuousRR", wallTimes);

            // C. Classic <-> RR hot switching: RR -> C1 -> R1 -> C2 -> R2 (2 full rounds).
            var switchSummary = new List<string>();
            for (int round = 1; round <= 2; ++round)
            {
                service.RequestedMode = DlssRRRequestedMode.Off;
                yield return WaitForMode(false, service, camId, 60, $"SwitchC{round}");
                yield return ConvergeAndMeasure($"Classic{round}", 40, service, camId);
                // Assert Classic index policy on stable Classic frames (last 30 samples of segment).
                var classicRows = m_Rows.Skip(1).Where(r => r.Split(',')[0] == $"Classic{round}").TakeLast(30).ToList();
                int classicOk = 0;
                foreach (var r in classicRows)
                {
                    var f = r.Split(',');
                    int idx = int.Parse(f[17]), dim = int.Parse(f[18]), sf = int.Parse(f[19]), ss = int.Parse(f[20]);
                    if (m_NewProbeFields)
                    {
                        if (idx == sf * ss + (ss - 1) && dim == 0) classicOk++;
                    }
                    else if (idx == -1) classicOk++;
                }
                m_Notes.Add($"Classic{round} indexPolicyOk={classicOk}/30 (newProbe={m_NewProbeFields})");
                switchSummary.Add($"C{round}:{classicOk}/30");
                if (classicOk < 30) m_Failures.Add($"Classic{round} index policy failed {classicOk}/30");

                service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
                DlssRREditorHostRuntime.StartIfAllowed();
                yield return WaitForMode(true, service, camId, 90, $"SwitchR{round}");
                yield return ConvergeAndMeasure($"ReRR{round}", 40, service, camId);
                var rrRows = m_Rows.Skip(1).Where(r => r.Split(',')[0] == $"ReRR{round}").TakeLast(30).ToList();
                int rrOk = 0;
                foreach (var r in rrRows)
                {
                    var f = r.Split(',');
                    int idx = int.Parse(f[17]), dim = int.Parse(f[18]), cf = int.Parse(f[3]);
                    if (m_NewProbeFields)
                    {
                        if (idx == (int)((uint)cf & 0x7fffffffu) && dim == 68) rrOk++;
                    }
                    else if (idx == (int)((uint)cf & 0x7fffffffu)) rrOk++;
                }
                m_Notes.Add($"ReRR{round} indexPolicyOk={rrOk}/30");
                switchSummary.Add($"R{round}:{rrOk}/30");
                if (rrOk < 30) m_Failures.Add($"ReRR{round} index policy failed {rrOk}/30");
            }
            m_Notes.Add("HotSwitch results: " + string.Join(" ", switchSummary));

            // D. Static A/B window (fixed exposure, fixed camera, converged RR).
            m_Camera.transform.SetPositionAndRotation(m_BasePos, m_BaseRot);
            yield return ConvergeAndMeasure("StaticConverge", 60, service, camId);
            yield return CaptureFrames("static", 32, 0f, service, camId);

            // E. Dynamic A/B window (deterministic local-step camera path).
            // Warm along the same deterministic trajectory phase so history state is comparable.
            Vector3 right = m_BaseRot * Vector3.right, fwd = m_BaseRot * Vector3.forward, up = m_BaseRot * Vector3.up;
            for (int i = 0; i < 24; ++i)
            {
                m_Camera.transform.position = m_BasePos + fwd * (i * 0.004f) + right * (Mathf.Sin(i * 0.11f) * 0.08f);
                yield return null;
            }
            yield return CaptureFrames("dynamic", 32, 24f, service, camId);

            m_Camera.transform.SetPositionAndRotation(m_BasePos, m_BaseRot);
            m_Notes.Add($"missingProducers={CountLog(m_LogCounts, "missingProducers")} coverageRejected={CountLog(m_LogCounts, "coverageRejected")} admissionReject={CountLog(m_LogCounts, "admissionReject")} backpressureTimeout={CountLog(m_LogCounts, "backpressureTimeout")} invalidReceipt={CountLog(m_LogCounts, "invalidReceipt")} deviceRemoved={CountLog(m_LogCounts, "deviceRemoved")}");
            Finish(m_Failures.Count == 0 ? 0 : 4);
        }
        finally
        {
            DisableProbe();
        }
    }

    IEnumerator WaitForMode(bool wantRR, IDlssRRRuntimeService service, int camId, double timeoutSec, string label)
    {
        double t0 = EditorApplication.timeSinceStartup;
        bool reached = false;
        int stable = 0;
        while (EditorApplication.timeSinceStartup - t0 < timeoutSec)
        {
            yield return null;
            Sample(label, stable, service, camId);
            bool ok = wantRR
                ? (IsHD_RR() && HostProp<bool>("Active") && HostProp<string>("State") == "Running")
                : (!IsHD_RR() && !HostProp<bool>("Active"));
            if (ok) stable++; else stable = 0;
            if (stable >= 5) { reached = true; break; }
        }
        m_Notes.Add($"{label} reached={reached} state={HostProp<string>("State")} hostActive={HostProp<bool>("Active")}");
        if (!reached) m_Failures.Add($"{label} timed out: wantRR={wantRR} hdRR={IsHD_RR()} active={service.GetCameraSnapshot(camId).ActiveMode}");
    }

    IEnumerator ConvergeAndMeasure(string segment, int frames, IDlssRRRuntimeService service, int camId)
    {
        EnableProbe();
        for (int i = 0; i < frames; ++i)
        {
            yield return null;
            Sample(segment, i, service, camId);
        }
        DisableProbe();
    }

    IEnumerator CaptureFrames(string tag, int count, float pathStartStep, IDlssRRRuntimeService service, int camId)
    {
        Vector3 right = m_BaseRot * Vector3.right, fwd = m_BaseRot * Vector3.forward;
        var buffers = new List<byte[]>();
        for (int i = 0; i < count; ++i)
        {
            if (tag == "dynamic")
            {
                float s = pathStartStep + i;
                m_Camera.transform.position = m_BasePos + fwd * (s * 0.004f) + right * (Mathf.Sin(s * 0.11f) * 0.08f);
            }
            else
            {
                m_Camera.transform.SetPositionAndRotation(m_BasePos, m_BaseRot);
            }
            yield return new WaitForEndOfFrame();
            Sample("Capture_" + tag, i, service, camId);
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            var pixels = tex.GetPixels32();
            int w = tex.width, h = tex.height;
            var rgb = new byte[w * h * 3];
            for (int p = 0; p < pixels.Length; ++p)
            {
                rgb[3 * p] = pixels[p].r; rgb[3 * p + 1] = pixels[p].g; rgb[3 * p + 2] = pixels[p].b;
            }
            buffers.Add(rgb);
            if (i == 0 || i == 15 || i == 31 || i == count - 1)
            {
                var png = ImageConversion.EncodeToPNG(tex);
                File.WriteAllBytes(Path.Combine(m_OutDir, $"{tag}_{i:D2}_{w}x{h}.png"), png);
            }
            Destroy(tex);
        }
        // Write raw RGB files after loop so disk IO does not perturb capture timing.
        for (int i = 0; i < buffers.Count; ++i)
            File.WriteAllBytes(Path.Combine(m_OutDir, $"{tag}_{i:D2}.raw"), buffers[i]);
        m_Notes.Add($"{tag} captured count={buffers.Count} bytesPerFrame={buffers[0].Length} pixels={buffers[0].Length / 3}");
    }

    void Sample(string segment, int localStep, IDlssRRRuntimeService service, int camId, List<double> wallList = null)
    {
        long now = Stopwatch.GetTimestamp();
        if (m_LastTick == 0) m_LastTick = now;
        double wallMs = (now - m_LastTick) * 1000.0 / Stopwatch.Frequency;
        m_LastTick = now;
        wallList?.Add(wallMs);

        var snap = service.GetCameraSnapshot(camId);
        bool hdRR = IsHD_RR();
        bool hostActive = HostProp<bool>("Active");
        string hostState = HostProp<string>("State");
        int hostSuccess = HostProp<int>("SuccessfulFrames");
        uint nf = 0, ne = 0;
        try
        {
            var dr = service as DLSSRRRuntimeService;
            if (dr?.EditorRegistration != null) (nf, ne) = dr.EditorRegistration.ExecutionCounts();
        }
        catch { }

        uint cf = (uint)m_GetCamFrameMethod.Invoke(HDCamera.GetOrCreate(m_Camera), null);
        int idx = ReadProbe(m_ProbeIdxField, m_ProbeIdxLegacyField, -999);
        int dim = ReadProbe(m_ProbeDimField);
        int sf = ReadProbe(m_ProbeShadowFrameField), ss = ReadProbe(m_ProbeShadowSamplesField);
        bool quarantined = SessionState.GetBool("Glx.DLSSRR.NativeSessionQuarantined", false);

        m_Rows.Add(string.Join(",",
            segment, localStep, Time.frameCount, cf, wallMs.ToString("F3", CultureInfo.InvariantCulture),
            Time.deltaTime.ToString("F5", CultureInfo.InvariantCulture),
            service.RequestedMode, snap.ActiveMode, snap.Availability, snap.LastExecutionOutcome, snap.FailureCode,
            hdRR ? 1 : 0, hostActive ? 1 : 0, hostState, hostSuccess, nf, ne, idx, dim, sf, ss, quarantined ? 1 : 0));
    }

    long m_LastTick;

    void WriteWallStats(string label, List<double> xs)
    {
        var sorted = xs.Skip(5).OrderBy(x => x).ToList();
        if (sorted.Count == 0) return;
        double Median() => sorted[sorted.Count / 2];
        double P95() => sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.95))];
        m_Notes.Add($"{label} wallMs mean={sorted.Average():F3} median={Median():F3} p95={P95():F3}");
    }

    static (uint frames, uint evaluates) NativeCounts(IDlssRRRuntimeService service)
    {
        try
        {
            var dr = service as DLSSRRRuntimeService;
            if (dr?.EditorRegistration != null) return dr.EditorRegistration.ExecutionCounts();
        }
        catch { }
        return (0, 0);
    }

    void Finish(int code)
    {
        if (m_Finished) return;
        m_Finished = true;
        DisableProbe();
        Application.logMessageReceived -= OnLog;
        try
        {
            File.WriteAllLines(Path.Combine(m_OutDir, "telemetry.csv"), m_Rows, Encoding.UTF8);
            File.WriteAllLines(Path.Combine(m_OutDir, "captured-logs.txt"), m_Logs, Encoding.UTF8);
            var sb = new StringBuilder();
            sb.AppendLine("result=" + (m_Failures.Count == 0 ? "PASS" : "FAIL"));
            foreach (var n in m_Notes) sb.AppendLine("note: " + n);
            foreach (var f in m_Failures) sb.AppendLine("failure: " + f);
            File.WriteAllText(Path.Combine(m_OutDir, "b4-summary.txt"), sb.ToString(), Encoding.UTF8);
            Debug.Log("[BNB4] Finished code=" + code + " " + sb.ToString());
        }
        catch (Exception ex)
        {
            Debug.LogError("[BNB4] Summary write failed: " + ex);
        }
        BNB4LiveDriver.Finish(code);
    }
}
