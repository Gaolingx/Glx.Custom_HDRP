#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Debug = UnityEngine.Debug;

public sealed class GlxRREditorHostControl : EditorWindow
{
    const string Dll = "GlxDLSSRREditorHost";
    const string Title = "GLX HDRP Editor Host Control";
    const string Scene = "Assets/Art/ClassicSponza/Scenes/Sponza_2.unity";
    const string Asset = "Assets/Art/ClassicSponza/Settings/HDRP/HDRenderPipelineAsset.asset";
    const string Key = "GLX.EditorHostControl.Pending";
    const string RegisterFlag = "-glxRRRegisterProductionResources";
    const string AllocateFlag = "-glxRRAllocateProductionResources";
    const string FrameControlFlag = "-glxRRFrameHandoffDryRun";
    static bool FrameControl => Array.IndexOf(Environment.GetCommandLineArgs(), FrameControlFlag) >= 0;
    const string NoisyFlag = "-glxRRNoisyAllocationControl";
    static bool NoisyControl => Array.IndexOf(Environment.GetCommandLineArgs(), NoisyFlag) >= 0;
    static bool CancelControl => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRCancelAllocationControl") >= 0;
    static bool UnknownControl => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRUnknownAllocationHandoffControl") >= 0;
    static bool RebuildControl => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRResizeAllocationControl") >= 0;
    const BindingFlags ProbeFields = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Pending = 8;
    static string s_Dir;
    static IEnumerator s_Run;
    static GlxRREditorHostControl s_Window;
    static Camera s_Camera;
    static RenderTexture s_Target;
    const string RenderBudgetFile = "RenderBudget.jsonl";
    static RenderLedger s_RenderLedger;
    static int s_Frames => s_RenderLedger?.CameraFrames ?? 0;
    static int s_FinishStarted;
    static double s_Deadline;

    internal sealed class RenderLedger : IDisposable
    {
        internal enum Lane { Classic, Noisy, RR }

        readonly string m_Session = Guid.NewGuid().ToString("N");
        readonly StreamWriter m_Writer;
        readonly DlssRREditorRegistrationBackend.ExecutionStage? m_Stage;
        readonly int m_FrameLimit;
        readonly string m_EvidenceDirectory;
        readonly List<uint> m_PreBootFrames = new List<uint>();
        DlssRREditorRegistrationBackend m_Backend;
        ExecutionPixels m_Pixels;
        uint m_RrViewport, m_EvaluateCalls;
        int m_LastUnityFrame = -1;
        Lane m_LastLane;
        bool m_Closed;
        public int CameraFrames { get; private set; }

        public RenderLedger(string path, DlssRREditorRegistrationBackend.ExecutionStage? stage = null)
        {
            m_Stage = stage;
            var (name, frameLimit) = stage switch
            {
                null => ("editor-control", 96),
                DlssRREditorRegistrationBackend.ExecutionStage.R5b => ("r5b", 128),
                DlssRREditorRegistrationBackend.ExecutionStage.B2 => ("b2", 2100),
                _ => throw new ArgumentOutOfRangeException(nameof(stage))
            };
            m_FrameLimit = frameLimit;
            m_EvidenceDirectory = Path.GetDirectoryName(Path.GetFullPath(path));
            m_Writer = CreateEvidenceWriter(path);
            try { Write("begin", $"\"stage\":\"{name}\",\"dryRun\":{JsonBool(!stage.HasValue)}"); }
            catch { m_Writer.Dispose(); throw; }
        }

        public void BindExecution(DlssRREditorRegistrationBackend backend)
        {
            Require(!m_Closed && m_Stage.HasValue && m_Backend == null && backend.BoundExecutionStage == m_Stage &&
                backend.ExecutionReadback == null && backend.ExecutionCounts() == (0u, 0u), "Live ledger requires a fresh matching Native session.");
            // Present startup can render before Native accepts execution admissions.
            for (int i = 0; i < m_PreBootFrames.Count; ++i)
                backend.AdmitExecutionRender((uint)i + 1, m_PreBootFrames[i], 0);
            m_PreBootFrames.Clear();
            m_Backend = backend;
        }

        public void AdmitRender(int unityFrame, Lane lane, uint rrViewport = 0)
        {
            Require(!m_Closed && m_Pixels == null && CameraFrames < m_FrameLimit, "Render budget exhausted, closed, or an RR frame is pending.");
            Require(unityFrame >= (m_Stage.HasValue ? 1 : 0) && unityFrame >= m_LastUnityFrame &&
                (unityFrame != m_LastUnityFrame || (lane == m_LastLane && lane != Lane.RR)),
                "Unity frame went backwards or was reused across lanes or RR admissions.");
            Require((lane == Lane.Classic || lane == Lane.Noisy) ? rrViewport == 0 :
                lane == Lane.RR && m_Backend != null && rrViewport != 0, "Lane and Native viewport do not match.");
            var frame = CameraFrames + 1;
            if (m_Backend != null)
                m_Backend.AdmitExecutionRender((uint)frame, (uint)unityFrame, rrViewport);
            else if (m_Stage.HasValue)
                m_PreBootFrames.Add((uint)unityFrame);
            Write("cameraFrame", FormattableString.Invariant($"\"frame\":{frame},\"unityFrame\":{unityFrame},\"lane\":\"{lane}\""));
            CameraFrames = frame;
            m_LastUnityFrame = unityFrame;
            m_LastLane = lane;
            if (lane != Lane.RR) return;
            m_RrViewport = rrViewport;
            m_Pixels = new ExecutionPixels((uint)unityFrame);
            m_Backend.ExecutionReadback = m_Pixels.Observe;
        }

        public bool TryFinishRrFrame(bool recordIncompleteReadbacks = false)
        {
            Require(!m_Closed && m_Pixels != null, "No admitted RR camera frame to finish.");
            if (!m_Backend.ExecutionAwaitingReceipt)
            {
                CheckCounts(m_EvaluateCalls);
                CloseRrFrame();
                return true;
            }
            if (m_Backend.ExecutionAwaitingReadbacks && !m_Pixels.AllArrived && !recordIncompleteReadbacks) return false;
            if (!m_Backend.TryFinishExecution(out var receipt)) return false;
            Require(receipt.ordinal == CameraFrames && receipt.frame == m_LastUnityFrame && receipt.viewport == m_RrViewport,
                "Native execution receipt does not belong to the current camera admission.");
            var count = m_EvaluateCalls + (receipt.sdkResult.HasValue ? 1u : 0u);
            CheckCounts(count);
            var folder = receipt.sdkResult.HasValue ? "execution" : "execution-diagnostics";
            var path = Path.Combine(m_EvidenceDirectory, folder, CameraFrames.ToString(CultureInfo.InvariantCulture));
            var (pixels, size, complete) = m_Pixels.Save(path);
            var fields = FormattableString.Invariant($"\"unityFrame\":{receipt.frame},\"handoffAccepted\":{JsonBool(receipt.handoffAccepted)},\"handoffEntries\":{receipt.handoffEntries},\"deviceGeneration\":{receipt.deviceGeneration},\"resourceGeneration\":{receipt.generation},\"viewport\":{receipt.viewport},\"handle\":{receipt.handle},\"target\":{receipt.target},\"boundary\":{receipt.boundary},\"completed\":{receipt.completed},\"create\":{receipt.create},\"allocate\":{receipt.allocate},\"failure\":{receipt.failure},\"outcome\":\"{receipt.outcome}\",\"format\":\"R16G16B16A16_SFloat\",\"size\":[{size.x},{size.y}],\"readbacksComplete\":{JsonBool(complete)},\"pixels\":{pixels}");
            if (receipt.sdkResult is int result)
                Write("evaluateCall", FormattableString.Invariant($"\"frame\":{receipt.ordinal},\"ticket\":{receipt.evaluate},\"sdkResult\":{result},\"receipt\":{{{fields}}}"));
            else
            {
                Directory.CreateDirectory(path);
                using var diagnostic = CreateEvidenceWriter(Path.Combine(path, "NoEvaluate.json"));
                diagnostic.WriteLine(FormattableString.Invariant($"{{\"session\":\"{m_Session}\",\"frame\":{receipt.ordinal},\"ticket\":{receipt.evaluate},\"sdkResult\":null,\"receipt\":{{{fields}}}}}"));
            }
            m_EvaluateCalls = count;
            CloseRrFrame();
            return true;
        }

        void CheckCounts(uint expectedCalls)
        {
            Require(m_Backend.ExecutionCounts() == ((uint)CameraFrames, expectedCalls), "Native and JSONL frame/evaluate counters disagree.");
        }

        void CloseRrFrame()
        {
            if (m_Pixels == null) return;
            m_Pixels.Closed = true;
            m_Pixels = null;
            m_Backend.ExecutionReadback = null;
        }

        public void Complete()
        {
            Require(!m_Closed && CameraFrames > 0 && m_Pixels == null, "Render ledger cannot be sealed.");
            if (m_Stage.HasValue)
            {
                Require(m_Backend != null && m_EvaluateCalls > 0, "A live run cannot be sealed without a recorded SDK call.");
                CheckCounts(m_EvaluateCalls);
            }
            Write("end", FormattableString.Invariant($"\"cameraFrames\":{CameraFrames},\"nativeEvaluateCalls\":{m_EvaluateCalls}"));
            m_Closed = true;
        }

        void Write(string kind, string fields)
        {
            m_Writer.WriteLine($"{{\"event\":\"{kind}\",\"session\":\"{m_Session}\",{fields}}}");
            m_Writer.Flush();
        }

        static string JsonBool(bool value) => value ? "true" : "false";

        static StreamWriter CreateEvidenceWriter(string path) =>
            new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));

        public void Dispose()
        {
            CloseRrFrame();
            m_Closed = true;
            m_Writer.Dispose();
        }

        sealed class ExecutionPixels
        {
            static readonly string[] Names = { "BeforeNative", "Fallback", "NativeOutput", "BeforePost", "UberInput" };
            readonly uint m_Frame;
            readonly Dictionary<string, (int texture, Vector2Int size, byte[] bytes)> m_Reads =
                new Dictionary<string, (int, Vector2Int, byte[])>();
            bool m_Invalid;
            internal bool Closed { get; set; }
            internal bool AllArrived => m_Invalid || m_Reads.Count == Names.Length;

            internal ExecutionPixels(uint frame) => m_Frame = frame;

            internal void Observe(uint frame, string name, int texture, Vector2Int size, byte[] bytes)
            {
                if (Closed) return;
                if (frame != m_Frame || Array.IndexOf(Names, name) < 0 || m_Reads.ContainsKey(name))
                {
                    m_Invalid = true;
                    return;
                }
                m_Reads.Add(name, (texture, size, bytes));
            }

            internal (string json, Vector2Int size, bool complete) Save(string folder)
            {
                var json = new StringBuilder("{");
                Vector2Int size = default;
                int written = 0;
                using var sha = SHA256.Create();
                if (!m_Invalid)
                    foreach (var name in Names)
                    {
                        if (!m_Reads.TryGetValue(name, out var sample) || sample.texture == 0 || sample.bytes == null ||
                            sample.size.x <= 0 || sample.size.y <= 0 || sample.size.x > 16384 || sample.size.y > 16384 ||
                            sample.bytes.LongLength != (long)sample.size.x * sample.size.y * 8) continue;
                        if (written == 0) size = sample.size;
                        if (sample.size != size) continue;
                        Directory.CreateDirectory(folder);
                        using (var raw = new FileStream(Path.Combine(folder, name + ".rgba16f"), FileMode.CreateNew, FileAccess.Write))
                            raw.Write(sample.bytes, 0, sample.bytes.Length);
                        var digest = BitConverter.ToString(sha.ComputeHash(sample.bytes)).Replace("-", "").ToLowerInvariant();
                        if (written++ != 0) json.Append(',');
                        json.Append(FormattableString.Invariant($"\"{name}\":{{\"unityFrame\":{m_Frame},\"texture\":{sample.texture},\"size\":[{size.x},{size.y}],\"sha256\":\"{digest}\"}}"));
                    }
                return (json.Append('}').ToString(), size, written == Names.Length);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    struct InitDesc
    {
        public uint size;
        public IntPtr plugins, logs, app, engine;
        public uint logLevel, flags;
    }

    delegate bool WindowVisitor(IntPtr window, IntPtr data);
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long value);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);
    [DllImport(Dll)] static extern IntPtr glx_rr_editor_host_observation_event(out int id, out ulong generation);
    [DllImport(Dll)] static extern int glx_rr_get_host_device_generation(out ulong generation);
    [DllImport(Dll)] static extern IntPtr glx_rr_get_render_event_func();
    [DllImport(Dll)] static extern int glx_rr_editor_host_present_observe(ulong generation, IntPtr window, [MarshalAs(UnmanagedType.LPWStr)] string path);
    [DllImport(Dll)] static extern int glx_rr_editor_host_present_candidate(ulong generation);
    [DllImport(Dll)] static extern int glx_rr_editor_host_present_stop();
    [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_start(ulong generation, in InitDesc config, out int id, out IntPtr callback);
    [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_stop(ulong generation, out int id, out IntPtr callback);
    [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_result(ulong generation, int id, out ulong target, out ulong completed);
    [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_unload_result(ulong generation, int id);
    [DllImport(Dll)] static extern int glx_rr_get_last_error([Out] byte[] buffer, uint size);

    public static void Start()
    {
        s_Dir = Environment.GetEnvironmentVariable("GLX_RR_EDITOR_CONTROL_EVIDENCE");
        var expected = Environment.GetEnvironmentVariable("GLX_RR_EDITOR_CONTROL_PROJECT");
        try
        {
            Require(Directory.Exists(s_Dir) && !File.Exists(Path.Combine(s_Dir, "Control.xml")), "Fresh evidence directory required.");
            Require(!Application.isBatchMode && Application.unityVersion == "2022.3.62f1" &&
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12 &&
                Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRLocalEditorHost") >= 0 &&
                string.Equals(Path.GetFullPath(expected), Path.GetFullPath(Path.Combine(Application.dataPath, "..")),
                    StringComparison.OrdinalIgnoreCase), "Requires the explicit isolated D3D12 Editor launch.");
            var args = Environment.GetCommandLineArgs();
            Require(Array.IndexOf(args, "-glxRRLiveEvaluation") < 0, "This diagnostic entrypoint does not run formal RR scenarios.");
            int allocationControls = (NoisyControl ? 1 : 0) + (CancelControl ? 1 : 0) + (UnknownControl ? 1 : 0) + (RebuildControl ? 1 : 0);
            Require(allocationControls == 0 || Array.IndexOf(args, AllocateFlag) >= 0, "Control requires the dedicated allocation-only launch.");
            Require(allocationControls <= 1, "Allocation controls are mutually exclusive.");
            if (FrameControl)
                Require(allocationControls == 0 && Array.IndexOf(args, AllocateFlag) < 0, "Three-ticket dry run is a separate control.");
            if (FrameControl || Array.IndexOf(args, AllocateFlag) >= 0)
            {
                Require(Array.IndexOf(args, RegisterFlag) < 0,
                    "Production registration and frame controls are mutually exclusive.");
                Require(!File.Exists(Path.Combine(s_Dir, "Allocation.xml")), "Fresh allocation evidence required.");
            }
            EditorSceneManager.OpenScene(Scene);
            SessionState.SetBool(Key, true);
            EditorApplication.EnterPlaymode();
        }
        catch (Exception error) { Finish(error); }
    }

    [InitializeOnLoadMethod]
    static void Register()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.EraseBool(Key);
            s_Dir = Environment.GetEnvironmentVariable("GLX_RR_EDITOR_CONTROL_EVIDENCE");
            s_Deadline = EditorApplication.timeSinceStartup + 90;
            s_Run = Run();
            EditorApplication.update += Tick;
        };
    }

    static void Tick()
    {
        try
        {
            Require(EditorApplication.timeSinceStartup < s_Deadline, "No lifecycle completion before deadline.");
            if (s_Window) s_Window.Repaint();
            if (s_Run.MoveNext()) return;
            Finish(null);
        }
        catch (Exception error) { Finish(error); }
    }

    static void Finish(Exception error)
    {
        if (System.Threading.Interlocked.Exchange(ref s_FinishStarted, 1) != 0) return;
        EditorApplication.update -= Tick;
        var run = s_Run;
        s_Run = null;
        try { (run as IDisposable)?.Dispose(); }
        catch (Exception cleanup) { error = error == null ? cleanup : new AggregateException(error, cleanup); }
        try { s_RenderLedger?.Dispose(); }
        catch (Exception cleanup) { error = error == null ? cleanup : new AggregateException(error, cleanup); }
        try
        {
            if (error != null) Debug.LogException(error);
            if (Directory.Exists(s_Dir))
                new XElement("editor-host-control", new XAttribute("result", error == null ? "Completed" : "Incomplete"),
                    new XAttribute("cameraRenders", s_Frames), new XAttribute("evaluate", 0),
                    error == null ? null : new XElement("error", error.ToString())).Save(Path.Combine(s_Dir, "Control.xml"));
        }
        catch (Exception evidenceError)
        {
            error = evidenceError;
            Debug.LogException(evidenceError);
        }
        finally { EditorApplication.Exit(error == null ? 0 : 1); }
    }

    void OnGUI()
    {
        if (s_Target) GUI.DrawTexture(new Rect(0, 0, position.width, position.height), s_Target, ScaleMode.ScaleToFit, false);
    }

    static IntPtr FindTargetWindow()
    {
        using var process = Process.GetCurrentProcess();
        var hwnd = IntPtr.Zero;
        var count = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != (uint)process.Id) return true;
            var title = new StringBuilder(160);
            GetWindowText(window, title, title.Capacity);
            if (title.ToString() == Title) { hwnd = window; ++count; }
            return true;
        }, IntPtr.Zero);
        Require(count == 1, "Expected one target utility window.");
        return hwnd;
    }

    static IEnumerator Run()
    {
        s_RenderLedger = new RenderLedger(Path.Combine(s_Dir, RenderBudgetFile));
        Application.runInBackground = true;
        s_Camera = Camera.main;
        Require(s_Camera && s_Camera.gameObject.scene.path == Scene, "Sponza camera missing.");
        foreach (var camera in FindObjectsOfType<Camera>()) camera.enabled = false;
        foreach (var behaviour in s_Camera.GetComponents<MonoBehaviour>())
            if (behaviour && !(behaviour is HDAdditionalCameraData) && !(behaviour is DlssRRCameraBinding))
                behaviour.enabled = false;
        var hd = s_Camera.GetComponent<HDAdditionalCameraData>();
        hd.xrRendering = hd.allowDynamicResolution = hd.allowDeepLearningSuperSampling = false;
        QualitySettings.renderPipeline = Instantiate(AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(Asset));
        s_Target = new RenderTexture(640, 360, 0, RenderTextureFormat.ARGBHalf);
        Require(s_Target.Create(), "Sponza target could not be created.");
        s_Camera.targetTexture = s_Target;
        s_Window = CreateInstance<GlxRREditorHostControl>();
        s_Window.titleContent = new GUIContent(Title);
        s_Window.ShowUtility();
        s_Window.position = new Rect(70, 100, 740, 480);
        for (var i = 0; i < 8; ++i) { Render(); yield return null; }
        Require(RenderPipelineManager.currentPipeline is HDRenderPipeline, "Sponza did not use HDRP.");

        var observation = glx_rr_editor_host_observation_event(out var id, out var generation);
        Require(observation != IntPtr.Zero && generation != 0 && id >= 0, "Native Unity device observation unavailable.");
        Issue(observation, id, generation);
        int status;
        ulong observed;
        while ((status = glx_rr_get_host_device_generation(out observed)) == Pending || status == 2)
        { Render(); yield return null; }
        Check(status, "device observation fence");
        Require(observed == generation, "Unity changed device generation.");
        var hwnd = FindTargetWindow();
        Check(glx_rr_editor_host_present_observe(generation, hwnd, Path.Combine(s_Dir, "Dxgi.csv")), "arm target observation");
        while ((status = glx_rr_editor_host_present_candidate(generation)) == Pending) { Render(); yield return null; }
        Check(status, "target Present candidate");
        Log("candidate", id, generation, 0, 0);

        var sdk = Environment.GetEnvironmentVariable("GLX_RR_EDITOR_CONTROL_SDK");
        Require(Directory.Exists(sdk), "Pinned external SDK directory missing.");
        var modules = new XElement("dlssd-module-residency", new XAttribute("sdkDirectory", sdk));
        SnapshotDlssdModules(modules, "before-start", generation);
        var config = new InitDesc { size = (uint)Marshal.SizeOf<InitDesc>(), logLevel = 2 };
        IntPtr start;
        try
        {
            config.plugins = Marshal.StringToCoTaskMemUTF8(sdk);
            config.logs = Marshal.StringToCoTaskMemUTF8(s_Dir);
            config.app = Marshal.StringToCoTaskMemUTF8("0");
            config.engine = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
            Check(glx_rr_editor_host_stage_sdk_start(generation, config, out id, out start), "stage SDK start");
        }
        finally
        {
            Marshal.FreeCoTaskMem(config.plugins);
            Marshal.FreeCoTaskMem(config.logs);
            Marshal.FreeCoTaskMem(config.app);
            Marshal.FreeCoTaskMem(config.engine);
        }
        Issue(start, id, generation);
        ulong target, completed;
        while ((status = glx_rr_editor_host_sdk_result(generation, id, out target, out completed)) == Pending)
        { Render(); yield return null; }
        Check(status, "SDK start fence");
        Require(target != 0 && completed >= target && completed != ulong.MaxValue, "Invalid SDK start fence.");
        Log("open", id, generation, target, completed);
        SnapshotDlssdModules(modules, "after-start-fence", generation);
        for (var i = 0; i < 8; ++i) { Render(); yield return null; }
        s_Window.position = new Rect(70, 100, 900, 560);
        Log("resize-request", id, generation, target, completed);
        for (var i = 0; i < 12; ++i) { Render(); yield return null; }
        Check(glx_rr_editor_host_present_candidate(generation), "same target after resize");
        Require(FindTargetWindow() == hwnd, "Target window changed after resize.");
        var args = Environment.GetCommandLineArgs();
        XElement AllocationReceipt() => new XElement("editor-resource-allocation", new XAttribute("result", "Incomplete"),
            new XAttribute("evaluate", 0));
        var allocation = FrameControl || Array.IndexOf(args, AllocateFlag) >= 0 ? AllocationReceipt() : null;
        if (FrameControl) allocation.SetAttributeValue("control", "ThreeTicketDryRun");
        var rebuilt = RebuildControl ? AllocationReceipt() : null;
        if (allocation != null || Array.IndexOf(args, RegisterFlag) >= 0)
        {
            using var production = RegisterProductionResources(generation, allocation, rebuilt);
            while (production.MoveNext()) yield return null;
        }
        var startTarget = target;
        Check(glx_rr_editor_host_stage_sdk_stop(generation, out id, out var stop), "stage SDK stop");
        Issue(stop, id, generation);
        var stopFenceObserved = false;
        while (true)
        {
            status = glx_rr_editor_host_sdk_result(generation, id, out target, out completed);
            if (!stopFenceObserved && target > startTarget && completed >= target && completed != ulong.MaxValue)
            {
                Log("stop-fence", id, generation, target, completed);
                stopFenceObserved = true;
            }
            if (status != Pending) break;
            if (!stopFenceObserved) Render();
            yield return null;
        }
        SnapshotDlssdModules(modules, status == 0 && stopFenceObserved ? "after-shutdown-stop-fence" : "stop-incomplete", generation);
        Check(status, "SDK shutdown and stop fence");
        Require(stopFenceObserved, "Invalid SDK stop fence.");
        var unload = new XElement("editor-sdk-stop", new XAttribute("deviceGeneration", generation),
            new XAttribute("ticket", id), new XAttribute("shutdownResult", status),
            new XAttribute("target", target), new XAttribute("completed", completed));
        while ((status = glx_rr_editor_host_sdk_unload_result(generation, id)) == Pending) yield return null;
        var unloadError = status == 0 ? null : SdkError(status, "SDK module unload");
        if (status == 0) Log("close", id, generation, target, completed);
        var restore = glx_rr_editor_host_present_stop();
        var restoreError = restore == 0 ? null : SdkError(restore, "restore native Present entrypoints");
        if (restore == 0) Log(status == 0 ? "restore" : "restore-after-unload-unverified", id, generation, target, completed);
        SnapshotDlssdModules(modules, "after-unload-check-and-restore", generation);
        unload.SetAttributeValue("unloadResult", status);
        unload.SetAttributeValue("presentRestoreResult", restore);
        if (unloadError != null) unload.SetAttributeValue("unloadError", unloadError.Message);
        if (restoreError != null) unload.SetAttributeValue("presentRestoreError", restoreError.Message);
        unload.Save(Path.Combine(s_Dir, "SdkStop.xml"));
        if (restore == 0) s_RenderLedger.Complete();
        if (unloadError != null && restoreError != null) throw new AggregateException(unloadError, restoreError);
        if (unloadError != null) throw unloadError;
        if (restoreError != null) throw restoreError;
        foreach (var attempt in new[] { allocation, rebuilt })
            if (attempt != null && (string)attempt.Attribute("result") != "Completed")
            {
                var receipt = attempt.Element("allocation");
                throw new InvalidOperationException($"Production allocation SDK failure: result={receipt?.Attribute("sdkResult")?.Value}, code={receipt?.Attribute("sdkCode")?.Value}.");
            }
    }

    static void SnapshotDlssdModules(XElement evidence, string phase, ulong generation)
    {
        QueryPerformanceCounter(out var qpc);
        var snapshot = new XElement("snapshot", new XAttribute("phase", phase),
            new XAttribute("generation", generation), new XAttribute("qpc", qpc));
        try
        {
            using var process = Process.GetCurrentProcess();
            foreach (ProcessModule module in process.Modules)
                if (string.Equals(module.ModuleName, "nvngx_dlssd.dll", StringComparison.OrdinalIgnoreCase))
                    snapshot.Add(new XElement("module", new XAttribute("path", module.FileName),
                        new XAttribute("base", $"0x{module.BaseAddress.ToInt64():X}")));
            snapshot.SetAttributeValue("enumerated", true);
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            snapshot.SetAttributeValue("enumerated", false);
            snapshot.SetAttributeValue("win32Error", error.NativeErrorCode);
        }
        evidence.Add(snapshot);
        evidence.Save(Path.Combine(s_Dir, "DlssdModules.xml"));
    }

    static System.Collections.Generic.IEnumerator<object> RegisterProductionResources(ulong deviceGeneration, XElement allocation, XElement rebuilt)
    {
        var camera = s_Camera;
        var data = camera.GetComponent<HDAdditionalCameraData>();
        var binding = camera.GetComponent<DlssRRCameraBinding>();
        Require(camera.name == "Camera_1" && binding && binding.profile && binding.profile.certified, "Signed Sponza Camera_1 profile missing.");
        var previousService = DlssRRServiceRegistry.Service;
        var pipeline = (HDRenderPipelineAsset)QualitySettings.renderPipeline;
        var originalSettings = pipeline.currentPlatformRenderPipelineSettings;
        Require(!originalSettings.allowDLSSRayReconstruction, "Default RR setting must remain closed.");
        var settings = originalSettings;
        settings.allowDLSSRayReconstruction = true;
        if (allocation != null)
        {
            Require(!EditorUtility.IsPersistent(pipeline), "Allocation requires a cloned HDRP asset.");
            settings.colorBufferFormat = RenderPipelineSettings.ColorBufferFormat.R16G16B16A16;
            if (NoisyControl) settings.postProcessSettings.bufferFormat = PostProcessBufferFormat.R16G16B16A16;
        }
        pipeline.currentPlatformRenderPipelineSettings = settings;
        if (allocation != null)
        {
            var colorFormat = pipeline.currentPlatformRenderPipelineSettings.colorBufferFormat;
            Require(colorFormat == RenderPipelineSettings.ColorBufferFormat.R16G16B16A16, "Allocation requires an FP16 HDRP color buffer.");
            allocation.SetAttributeValue("colorBufferFormat", colorFormat);
            data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
            foreach (var field in new[] { FrameSettingsField.DepthOfField, FrameSettingsField.MotionBlur,
                FrameSettingsField.PaniniProjection, FrameSettingsField.LensFlareDataDriven,
                FrameSettingsField.CustomPostProcess, FrameSettingsField.ColorGrading })
            {
                data.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.ColorGrading);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
            }
        }
        var volumeObject = new GameObject("GLX Resource Registration Configuration");
        var volume = volumeObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 10000;
        var profile = volume.profile;
        var reflections = profile.Add<ScreenSpaceReflection>(true);
        reflections.enabled.Override(true);
        reflections.tracing.Override(RayCastingMode.RayTracing);
        reflections.mode.Override(UnityEngine.Rendering.HighDefinition.RayTracingMode.Performance);
        reflections.quality.levelAndOverride = (0, true);
        reflections.fullResolution = true;
        if (NoisyControl)
        {
            var ao = profile.Add<ScreenSpaceAmbientOcclusion>(true);
            ao.intensity.Override(1f);
            ao.rayTracing.Override(true);
            ao.quality.levelAndOverride = (0, true);
            data.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SSAO, true);
            data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SSAO] = true;
        }
        profile.Add<SubSurfaceScattering>(true).rayTracing.Override(false);
        var exposure = profile.Add<Exposure>(true);
        exposure.mode.Override(ExposureMode.Fixed);
        exposure.fixedExposure.Override(2f);
        exposure.compensation.Override(0f);
        camera.stereoTargetEye = StereoTargetEyeMask.None;
        data.customRenderingSettings = true;
        foreach (var field in new[] { FrameSettingsField.Postprocess, FrameSettingsField.MotionVectors,
            FrameSettingsField.ObjectMotionVectors, FrameSettingsField.RayTracing, FrameSettingsField.SSR,
            FrameSettingsField.SubsurfaceScattering, FrameSettingsField.ExposureControl, FrameSettingsField.SSGI })
        {
            data.renderingPathCustomFrameSettings.SetEnabled(field, field != FrameSettingsField.SSGI);
            data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
        }

        DlssRRServiceRegistry.Unregister(previousService);
        try
        {
            using (var first = RegisterAndAllocate(deviceGeneration, allocation, string.Empty, camera, binding))
                while (first.MoveNext()) yield return null;
            if (rebuilt != null && (string)allocation.Attribute("result") == "Completed")
            {
                var livePipeline = RenderPipelineManager.currentPipeline;
                var originalTarget = s_Target;
                Require(camera.targetTexture == originalTarget, "Wrong pre-resize camera target.");
                var resizedTarget = new RenderTexture(768, 432, 0, RenderTextureFormat.ARGBHalf);
                Require(resizedTarget.Create(), "Resized Sponza target could not be created.");
                s_Target = camera.targetTexture = resizedTarget;
                rebuilt.SetAttributeValue("colorBufferFormat", allocation.Attribute("colorBufferFormat").Value);
                try
                {
                    using var next = RegisterAndAllocate(deviceGeneration, rebuilt, "Rebuilt-", camera, binding);
                    while (next.MoveNext()) yield return null;
                    Require(ReferenceEquals(livePipeline, RenderPipelineManager.currentPipeline), "Resize recreated the HDRP instance.");
                    rebuilt.SetAttributeValue("samePipeline", true);
                    rebuilt.Save(Path.Combine(s_Dir, "Rebuilt-Allocation.xml"));
                }
                finally { Destroy(originalTarget); }
            }
        }
        finally
        {
            if (previousService != null) DlssRRServiceRegistry.Register(previousService);
            pipeline.currentPlatformRenderPipelineSettings = originalSettings;
            Destroy(volumeObject);
            Destroy(profile);
        }
    }

    static System.Collections.Generic.IEnumerator<object> RegisterAndAllocate(ulong deviceGeneration, XElement allocation,
        string prefix, Camera camera, DlssRRCameraBinding binding)
    {
        var backend = new DlssRREditorRegistrationBackend(deviceGeneration, allocation != null, FrameControl);
        using var service = new DLSSRRRuntimeService(backend) { RequestedQuality = DlssRRQualityMode.DLAA };
        service.Register();
        var cameraId = camera.GetInstanceID();
        binding.Rebind();
        Require(binding.CertifyContent(Array.Empty<ulong>()), "Could not certify signed production content.");
        Require(service.QuerySupport(out var supportCode, out var supportReason), $"SDK support: {supportCode} {supportReason}");
        service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
        ulong generation = 0, target = 0, completed = 0;
        int ticket = 0;
        bool registered = false;
        for (int i = 0; i < 20 && !registered; ++i)
        {
            RenderEligibleProductionCamera(camera);
            yield return null;
            registered = backend.TryFinishRegistration(out generation, out ticket, out target, out completed);
        }
        var state = service.GetCameraSnapshot(cameraId);
        Require(registered, $"Production registration did not complete: {state.Availability}/{state.FailureReason}");
        if (allocation != null)
        {
            if (RebuildControl)
            {
                Require(camera.targetTexture == s_Target, "Camera did not use the expected output target.");
                allocation.SetAttributeValue("outputTargetId", camera.targetTexture.GetInstanceID());
                allocation.SetAttributeValue("registrationCameraRender", s_Frames);
            }
            using var receipt = AllocateAndRetire(backend, service, camera, cameraId,
                deviceGeneration, generation, ticket, target, completed, allocation, prefix);
            while (receipt.MoveNext()) yield return null;
            yield break;
        }
        Require(state.ActiveMode == DlssRRActiveMode.Off && state.LastExecutionOutcome == DlssRRExecutionOutcome.NotSubmitted &&
            state.FailureReason == "RR fallback copy/state restore not validated.", "Registration must not open the fallback gate.");
        new XElement("editor-resource-registration", new XAttribute("deviceGeneration", deviceGeneration),
            new XAttribute("resourceGeneration", generation), new XAttribute("ticket", ticket),
            new XAttribute("target", target), new XAttribute("completed", completed),
            new XAttribute("cameraRenders", s_Frames), new XAttribute("active", state.ActiveMode),
            new XAttribute("outcome", state.LastExecutionOutcome), new XAttribute("evaluate", 0))
            .Save(Path.Combine(s_Dir, "Registration.xml"));
    }

    static System.Collections.Generic.IEnumerator<object> AllocateAndRetire(DlssRREditorRegistrationBackend backend,
        DLSSRRRuntimeService service, Camera camera, int cameraId, ulong deviceGeneration, ulong resourceGeneration,
        int registrationTicket, ulong registrationTarget, ulong registrationCompleted, XElement evidence, string prefix)
    {
        var path = Path.Combine(s_Dir, prefix + (CancelControl ? "CancelledAllocation.xml" : "Allocation.xml"));
        var reads = new System.Collections.Generic.Dictionary<string, byte[]>();
        backend.AllocationReadback = (name, bytes) => reads.Add(name, bytes);
        void SaveEvidence()
        {
            var state = service.GetCameraSnapshot(cameraId);
            evidence.SetAttributeValue("cameraRenders", s_Frames);
            evidence.SetAttributeValue("active", state.ActiveMode);
            evidence.SetAttributeValue("outcome", state.LastExecutionOutcome);
            evidence.Save(path);
        }

        RequireAllocationInactive(service, cameraId);
        evidence.Add(new XElement("registration", new XAttribute("deviceGeneration", deviceGeneration),
            new XAttribute("viewportId", unchecked((uint)cameraId)), new XAttribute("resourceGeneration", resourceGeneration),
            new XAttribute("ticket", registrationTicket), new XAttribute("target", registrationTarget),
            new XAttribute("completed", registrationCompleted)));
        SaveEvidence();

        var capture = typeof(HDRenderPipeline).Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRGuideCapture", true);
        const BindingFlags hookFlags = BindingFlags.Static | BindingFlags.NonPublic;
        var beforePostHook = capture.GetField("BeforePostOperands", hookFlags);
        var uberHook = capture.GetField("UberInput", hookFlags);
        Require(beforePostHook != null && uberHook != null && beforePostHook.GetValue(null) == null && uberHook.GetValue(null) == null,
            "Allocation Uber witness requires exclusive HDRP observation hooks.");

        bool rendering = false;
        int captureRender = 0, beforePostFrame = -1, uberFrame = -1, beforePostCalls = 0, uberCalls = 0;
        int nativeTextureId = 0, postTextureId = 0, uberTextureId = 0;
        Texture nativeOutput = null, postSource = null;
        Vector2Int uberViewport = default;
        string uberFormat = null;
        void ObserveBeforePost(Texture input, Texture fallback, Texture output, Texture source)
        {
            if (!rendering || backend.WantsAllocation) return;
            ++beforePostCalls;
            captureRender = s_Frames;
            beforePostFrame = Time.frameCount;
            nativeOutput = output;
            postSource = source;
            nativeTextureId = output.GetInstanceID();
            postTextureId = source.GetInstanceID();
        }
        void ObserveUber(int id, Texture source, Vector2Int viewport, CommandBuffer commands)
        {
            if (!rendering || id != cameraId || captureRender != s_Frames) return;
            ++uberCalls;
            uberFrame = Time.frameCount;
            uberTextureId = source.GetInstanceID();
            uberViewport = viewport;
            if (source is RenderTexture texture) uberFormat = texture.graphicsFormat.ToString();
            if (uberCalls == 1 && ReferenceEquals(postSource, source) && !ReferenceEquals(nativeOutput, source) &&
                uberFormat == "R16G16B16A16_SFloat" && viewport.x == s_Target.width && viewport.y == s_Target.height)
                commands.RequestAsyncReadback(source, 0, 0, viewport.x, 0, viewport.y, 0, 1,
                    result => reads.Add("UberInput", result.hasError ? null : result.GetData<byte>().ToArray()));
        }

        var probeType = NoisyControl ? capture.Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRBranchProbe", true) : null;
        var currentProbe = probeType?.GetField("current", hookFlags);
        var inputHook = NoisyControl ? capture.GetField("AllocationInputObserved", hookFlags) : null;
        if (NoisyControl)
            Require(currentProbe != null && inputHook != null && currentProbe.GetValue(null) == null && inputHook.GetValue(null) == null,
                "Noisy control requires exclusive HDRP observation hooks.");
        const string fp16 = "R16G16B16A16_SFloat";
        int inputFrame = -1, inputRender = 0, inputCalls = 0, hdrId = 0, inputId = 0;
        Vector2Int inputViewport = default;
        string hdrFormat = "missing", inputFormat = "missing";
        void ObserveInput(Texture source, Texture input, Vector2Int viewport)
        {
            if (!rendering) return;
            ++inputCalls;
            inputFrame = Time.frameCount;
            inputRender = s_Frames;
            hdrId = source.GetInstanceID();
            inputId = input.GetInstanceID();
            inputViewport = viewport;
            hdrFormat = ((RenderTexture)source).graphicsFormat.ToString();
            inputFormat = ((RenderTexture)input).graphicsFormat.ToString();
        }
        object noisyProbe = null;
        XElement classicBranches = null;
        uint handle;
        int createTicket, allocationTicket, sdkResult, sdkCode;
        ulong target, boundary, completed;
        bool cancelBoundarySubmitted = false;
        uint viewport = unchecked((uint)cameraId);
        (uint handle, int create, int allocate) original = default;
        int unknownRender = 0, unknownFrame = -1;
        try
        {
            inputHook?.SetValue(null, (Action<Texture, Texture, Vector2Int>)ObserveInput);
            beforePostHook.SetValue(null, (Action<Texture, Texture, Texture, Texture>)ObserveBeforePost);
            uberHook.SetValue(null, (Action<int, Texture, Vector2Int, CommandBuffer>)ObserveUber);
            for (var i = 0; ; ++i)
            {
                if (CancelControl)
                {
                    boundary = 0;
                    sdkResult = sdkCode = 0;
                    if (cancelBoundarySubmitted && backend.TryFinishCancelledAllocation(out handle, out createTicket,
                        out allocationTicket, out target, out completed)) break;
                    handle = 0;
                    createTicket = allocationTicket = 0;
                    target = completed = 0;
                }
                else if (backend.TryFinishAllocation(out handle, out createTicket, out allocationTicket,
                    out target, out boundary, out completed, out sdkResult, out sdkCode) && completed >= boundary)
                    break;
                Require(i < 20, "Production allocation did not complete its post-command-list boundary fence.");
                rendering = backend.WantsAllocation;
                var probe = NoisyControl && rendering ? CreateBranchProbes(probeType, camera, true) : null;
                currentProbe?.SetValue(null, probe);
                try { RenderEligibleProductionCamera(camera, noisy: probe != null); }
                finally
                {
                    rendering = false;
                    currentProbe?.SetValue(null, null);
                }
                if (probe != null && !backend.WantsAllocation) noisyProbe = probe;
                if (UnknownControl && unknownRender == 0 && !backend.WantsAllocation)
                {
                    Require(backend.AllocationHandoffUnknown && backend.AllocationHandoffEntries == 1 &&
                        backend.OwnsAllocationLeaseWithoutCapture(viewport, unchecked((uint)Time.frameCount)) && !backend.TrySubmitRelease() &&
                        !backend.TrySubmitCancelledAllocationBoundary(), "Unknown handoff must pin the original lease and reject early retirement.");
                    original = backend.AllocationHandoffIdentity;
                    unknownRender = s_Frames;
                    unknownFrame = Time.frameCount;
                }
                if (CancelControl && !cancelBoundarySubmitted && !backend.WantsAllocation)
                {
                    Require(backend.TrySubmitCancelledAllocationBoundary(), "Missing cancelled allocation fallback boundary.");
                    cancelBoundarySubmitted = true;
                }
                RequireAllocationInactive(service, cameraId);
                yield return null;
            }
        }
        finally
        {
            beforePostHook.SetValue(null, null);
            uberHook.SetValue(null, null);
            inputHook?.SetValue(null, null);
        }
        if (CancelControl)
        {
            Require(handle != 0 && createTicket > 0 && allocationTicket > createTicket && target > registrationCompleted &&
                completed >= target && completed != ulong.MaxValue && !backend.TrySubmitRelease() &&
                !backend.TrySubmitCancelledAllocationBoundary(), "Cancel path did not retire the unpublished batch exactly once.");
            for (var i = 0; i < 8 && reads.Count < 5; ++i) yield return null;
            int bytes = checked(s_Target.width * s_Target.height * 8);
            foreach (var name in new[] { "BeforeNative", "Fallback", "ManagedOutput", "BeforePost", "UberInput" })
            {
                Require(reads.TryGetValue(name, out var raw) && raw?.Length == bytes, $"Invalid {name} readback.");
                File.WriteAllBytes(Path.Combine(s_Dir, name + ".rgba16f"), raw);
            }
            Require(!reads.ContainsKey("NativeOutput") && beforePostCalls == 1 && uberCalls == 1 && captureRender > 0 &&
                beforePostFrame == uberFrame && postTextureId != 0 && postTextureId == uberTextureId && nativeTextureId != postTextureId,
                "Cancellation did not take the same-frame managed fallback through Uber.");
            evidence.Add(new XElement("cancelled", new XAttribute("handle", handle), new XAttribute("createTicket", createTicket),
                new XAttribute("allocationTicket", allocationTicket), new XAttribute("target", target), new XAttribute("completed", completed),
                new XAttribute("cameraRender", captureRender), new XAttribute("beforePostFrame", beforePostFrame), new XAttribute("uberFrame", uberFrame),
                new XAttribute("beforePostCalls", beforePostCalls), new XAttribute("uberCalls", uberCalls),
                new XAttribute("outputId", nativeTextureId), new XAttribute("postId", postTextureId), new XAttribute("uberId", uberTextureId),
                new XAttribute("width", uberViewport.x), new XAttribute("height", uberViewport.y), new XAttribute("format", uberFormat)));
            evidence.SetAttributeValue("result", "CancelledNeverHanded");
            SaveEvidence();
            yield break;
        }
        Require(handle != 0 && createTicket > 0 && allocationTicket > 0 && createTicket != allocationTicket &&
            target > registrationTarget && boundary >= target && completed != ulong.MaxValue,
            "Invalid allocation identity or post-command-list boundary fence.");
        evidence.Add(new XElement("allocation", new XAttribute("handle", handle), new XAttribute("createTicket", createTicket),
            new XAttribute("ticket", allocationTicket), new XAttribute("target", target), new XAttribute("boundary", boundary),
            new XAttribute("completed", completed), new XAttribute("sdkResult", sdkResult), new XAttribute("sdkCode", sdkCode)));
        if (UnknownControl)
            Require(unknownRender > 0 && original == (handle, createTicket, allocationTicket) &&
                !backend.AllocationHandoffUnknown && backend.AllocationHandoffEntries == 1 &&
                backend.OwnsAllocationLeaseWithoutCapture(viewport, unchecked((uint)Time.frameCount)), "Original completion fence did not resolve the unknown handoff.");
        var sdkSucceeded = sdkResult == 0 && sdkCode == 0;
        if (!sdkSucceeded && !FrameControl) evidence.SetAttributeValue("result", "SdkFailed");
        SaveEvidence();

        // A fenced SDK failure can still have a native release obligation.
        RequireAllocationInactive(service, cameraId);
        Require(backend.TrySubmitRelease(), "Production allocation RELEASE was not submitted.");
        int releaseTicket;
        ulong lastWork, releaseTarget, releaseCompleted;
        const int releaseRenders = 8, destroyFrames = 6;
        for (var i = 0; !backend.TryFinishRetirement(out releaseTicket, out lastWork, out releaseTarget, out releaseCompleted); ++i)
        {
            Require(i < releaseRenders + destroyFrames, "Production RELEASE fence, Unity destroy or Native ack did not complete.");
            // Drive the fence without re-entering the eligible production-capture path.
            if (i < releaseRenders) Render();
            yield return null;
        }
        Require(releaseTicket > 0 && releaseTicket != createTicket && releaseTicket != allocationTicket &&
            lastWork == target && releaseTarget > boundary && releaseCompleted >= releaseTarget && releaseCompleted != ulong.MaxValue,
            "Invalid production RELEASE identity or fence.");
        RequireAllocationInactive(service, cameraId);
        if (RebuildControl) evidence.SetAttributeValue("hostAckCameraRender", s_Frames);
        evidence.Add(new XElement("release", new XAttribute("handle", handle), new XAttribute("ticket", releaseTicket),
            new XAttribute("lastWork", lastWork), new XAttribute("target", releaseTarget), new XAttribute("completed", releaseCompleted)));
        SaveEvidence();
        if (NoisyControl)
        {
            var classicProbe = CreateBranchProbes(probeType, camera, false);
            currentProbe.SetValue(null, classicProbe);
            try { RenderEligibleProductionCamera(camera); }
            finally { currentProbe.SetValue(null, null); }
            RequireAllocationInactive(service, cameraId);
            classicBranches = RecordBranchProbes(classicProbe, "Classic", s_Frames, Time.frameCount);
        }
        for (var i = 0; i < 8 && reads.Count < (NoisyControl ? 7 : 5); ++i) yield return null;
        var expectedBytes = checked(s_Target.width * s_Target.height * 8);
        void SaveReadback(string name)
        {
            Require(reads.TryGetValue(name, out var bytes) && bytes?.Length == expectedBytes, $"Missing or invalid {name} FP16 readback.");
            File.WriteAllBytes(Path.Combine(s_Dir, prefix + name + ".rgba16f"), bytes);
        }
        foreach (var name in new[] { "BeforeNative", "Fallback", "NativeOutput", "BeforePost" }) SaveReadback(name);
        evidence.Add(new XElement("copyReadback", new XAttribute("width", s_Target.width), new XAttribute("height", s_Target.height)));
        evidence.Add(new XElement("uberInput", new XAttribute("viewportId", unchecked((uint)cameraId)),
            new XAttribute("resourceGeneration", resourceGeneration), new XAttribute("allocationTicket", allocationTicket),
            new XAttribute("cameraRender", captureRender), new XAttribute("beforePostFrame", beforePostFrame),
            new XAttribute("uberFrame", uberFrame), new XAttribute("beforePostCalls", beforePostCalls), new XAttribute("uberCalls", uberCalls),
            new XAttribute("nativeTextureId", nativeTextureId), new XAttribute("postTextureId", postTextureId),
            new XAttribute("uberTextureId", uberTextureId), new XAttribute("format", uberFormat ?? "missing"),
            new XAttribute("width", uberViewport.x), new XAttribute("height", uberViewport.y)));
        SaveEvidence();
        Require(captureRender > 0 && beforePostFrame >= 0 && beforePostFrame == uberFrame && beforePostCalls == 1 && uberCalls == 1 &&
            nativeTextureId != 0 && postTextureId != 0 && nativeTextureId != postTextureId && postTextureId == uberTextureId,
            "Actual Uber input did not match the allocation frame's HDRP post source.");
        SaveReadback("UberInput");
        if (UnknownControl)
        {
            Require(unknownRender == captureRender && unknownFrame == beforePostFrame && !reads.ContainsKey("ManagedOutput") &&
                backend.AllocationHandoffEntries == 1 && !backend.OwnsAllocationLeaseWithoutCapture(viewport, unchecked((uint)Time.frameCount)),
                "Unknown handoff replayed, overwrote Native work, or failed to unpin after RELEASE and ack.");
            evidence.Add(new XElement("unknownHandoff", new XAttribute("control", "SuppressManagedAcknowledgment"),
                new XAttribute("entries", backend.AllocationHandoffEntries), new XAttribute("handle", original.handle),
                new XAttribute("createTicket", original.create), new XAttribute("allocationTicket", original.allocate),
                new XAttribute("viewportId", viewport), new XAttribute("resourceGeneration", resourceGeneration),
                new XAttribute("cameraRender", unknownRender), new XAttribute("unityFrame", unknownFrame),
                new XAttribute("preFence", "UnknownPinnedReleaseRejected"), new XAttribute("postFence", "FencedPinned"),
                new XAttribute("retirement", "ReleaseAcknowledgedUnpinned"), new XAttribute("releaseTicket", releaseTicket)));
        }
        if (NoisyControl)
        {
            Require(noisyProbe != null && inputFrame == beforePostFrame && inputRender == captureRender && inputCalls == 1 &&
                hdrId != 0 && inputId != 0 && hdrId != inputId && hdrFormat == fp16 && inputFormat == fp16 &&
                inputViewport == uberViewport, $"Invalid noisy input receipt: probe={noisyProbe != null}, calls={inputCalls}, " +
                $"frame={inputFrame}/{beforePostFrame}, render={inputRender}/{captureRender}, " +
                $"source={hdrId}/{hdrFormat}, input={inputId}/{inputFormat}, ROI={inputViewport}/{uberViewport}.");
            SaveReadback("HdrCompositeSource");
            SaveReadback("InputColor");
            evidence.Add(new XElement("noisyInput", new XAttribute("viewportId", unchecked((uint)cameraId)),
                new XAttribute("resourceGeneration", resourceGeneration), new XAttribute("allocationTicket", allocationTicket),
                new XAttribute("cameraRender", inputRender), new XAttribute("unityFrame", inputFrame), new XAttribute("calls", inputCalls),
                new XAttribute("sourceId", hdrId), new XAttribute("inputId", inputId),
                new XAttribute("sourceFormat", hdrFormat), new XAttribute("inputFormat", inputFormat),
                new XAttribute("width", inputViewport.x), new XAttribute("height", inputViewport.y),
                RecordBranchProbes(noisyProbe, "NoisyCaptureOverride", inputRender, inputFrame), classicBranches));
        }
        if (FrameControl)
        {
            Require(allocateTicketOrder(), "Three-ticket dry run did not reach actual Uber via one Native handoff.");
            evidence.Add(new XElement("frameControl", new XAttribute("evaluateTicket", backend.FrameControlTicket),
                new XAttribute("frameIndex", backend.FrameControlIndex), new XAttribute("unityFrame", uberFrame),
                new XAttribute("entries", backend.AllocationHandoffEntries), new XAttribute("sdkCalled", 0),
                new XAttribute("nativeOutcome", DlssRRExecutionOutcome.SpatialFallback)));
            evidence.SetAttributeValue("result", "Completed");
        }
        else if (sdkSucceeded) evidence.SetAttributeValue("result", "Completed");
        SaveEvidence();

        bool allocateTicketOrder() => allocationTicket < backend.FrameControlTicket && backend.FrameControlTicket < releaseTicket &&
            backend.FrameControlIndex > 0 && backend.AllocationHandoffEntries == 1 && !reads.ContainsKey("ManagedOutput");
    }

    static object CreateBranchProbes(Type type, Camera camera, bool noisy)
    {
        object first = null;
        foreach (var branch in new[] { "AreaShadow", "PunctualShadow", "Shadow", "RTSSS", "RTGI", "SSGI", "RTAO", "RTR" })
        {
            var probe = Activator.CreateInstance(type, true);
            type.GetField("camera", ProbeFields).SetValue(probe, camera);
            type.GetField("branch", ProbeFields).SetValue(probe, branch);
            type.GetField("noisy", ProbeFields).SetValue(probe, noisy && branch != "SSGI" && branch != "AreaShadow");
            type.GetField("countersOnly", ProbeFields).SetValue(probe, true);
            type.GetField("paired", ProbeFields).SetValue(probe, first);
            first = probe;
        }
        return first;
    }

    static XElement RecordBranchProbes(object head, string mode, int render, int frame)
    {
        var type = head.GetType();
        object Get(object probe, string field) => type.GetField(field, ProbeFields).GetValue(probe);
        var receipt = new XElement("branches", new XAttribute("mode", mode),
            new XAttribute("cameraRender", render), new XAttribute("unityFrame", frame));
        for (var probe = head; probe != null; probe = Get(probe, "paired"))
        {
            var branch = (string)Get(probe, "branch");
            var observed = new XElement(branch);
            foreach (var field in new[] { "noisy", "dispatches", "denoiseCalls", "upscaleCalls", "temporalDispatches",
                "historyCopyDispatches", "diffuseDispatches" })
                observed.SetAttributeValue(field, Get(probe, field));
            var details = branch switch
            {
                "RTR" => new[] { "rtrAdjustWeightDispatches", "rtrTemporalDispatches", "rtrHistoryCopyDispatches", "rtrUpscaleDispatches" },
                "RTAO" => new[] { "rtaoComposeDispatches" },
                "SSGI" => new[] { "indirectDiffuseSelections", "indirectDiffuseRoute", "predictedIndirectDiffuseRoute", "antialiasing" },
                "RTGI" => new[] { "rtgiTraceDispatches", "rtgiLightDispatches", "rtgiUpscaleDispatches" },
                "RTSSS" => new[] { "rtsssTraceDispatches", "rtsssCombineDispatches", "rtsssCompositeDraws" },
                "AreaShadow" => new[] { "shadowWrites", "areaResolves", "areaHistoryWrites" },
                _ => new[] { "shadowWrites" },
            };
            foreach (var field in details) observed.SetAttributeValue(field, Get(probe, field) ?? "unobserved");
            receipt.Add(observed);
        }
        return receipt;
    }

    static void RequireAllocationInactive(DLSSRRRuntimeService service, int cameraId)
    {
        var state = service.GetCameraSnapshot(cameraId);
        Require(state.ActiveMode == DlssRRActiveMode.Off && state.LastExecutionOutcome == DlssRRExecutionOutcome.NotSubmitted &&
            glx_rr_get_render_event_func() == IntPtr.Zero, "Allocation must remain Off/NotSubmitted with no RR business callback.");
    }

    static void RenderEligibleProductionCamera(Camera camera, bool noisy = false)
    {
        camera.enabled = true;
        try
        {
            Require(Camera.main == camera && camera.cameraType == CameraType.Game && !UnityEngine.FrameDebugger.enabled &&
                CoreUtils.ArePostProcessesEnabled(camera), "The manual render does not have an eligible primary Game camera.");
            Render(noisy);
        }
        finally { camera.enabled = false; }
    }

    static void Render(bool noisy = false) => Render(noisy ? RenderLedger.Lane.Noisy : RenderLedger.Lane.Classic);

    static void Render(RenderLedger.Lane lane)
    {
        Require(glx_rr_get_render_event_func() == IntPtr.Zero, "RR business callback must remain unavailable.");
        var viewport = lane == RenderLedger.Lane.RR ? unchecked((uint)s_Camera.GetInstanceID()) : 0;
        s_RenderLedger.AdmitRender(Time.frameCount, lane, viewport);
        s_Camera.Render();
    }

    static void Issue(IntPtr function, int id, ulong generation)
    {
        Require(function != IntPtr.Zero && id >= 0, "Invalid Unity render event.");
        using var commands = new CommandBuffer { name = "GLX Editor host lifecycle" };
        commands.IssuePluginEventAndData(function, id, new IntPtr(checked((long)generation)));
        Graphics.ExecuteCommandBuffer(commands);
    }

    static void Log(string op, int id, ulong generation, ulong target, ulong completed)
    {
        Require(QueryPerformanceCounter(out var qpc), "Could not sample the native evidence clock.");
        File.AppendAllText(Path.Combine(s_Dir, "Lifecycle.csv"), $"{qpc},{op},{id},{generation},{target},{completed},{s_Frames}\n");
    }

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Check(int status, string stage)
    {
        if (status != 0) throw SdkError(status, stage);
    }

    static InvalidOperationException SdkError(int status, string stage)
    {
        var text = new byte[512];
        glx_rr_get_last_error(text, (uint)text.Length);
        return new InvalidOperationException($"{stage}: {status} {Encoding.UTF8.GetString(text).TrimEnd('\0')}");
    }
}
#endif
