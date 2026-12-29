#if UNITY_EDITOR_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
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
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;
using GuideSlot = Glx.DLSSRR.Contracts.DlssRRResourceSemantic;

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
    static bool ScenarioDryRun => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRScenarioDryRun") >= 0;
    static bool MotionScenario => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRScenarioMotionDryRun") >= 0;
    static bool SignedGuideControl => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRSignedGuideControl") >= 0;
    static bool RefractionControl => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRRefractionControl") >= 0;
    static bool StackLitControl => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRStackLitControl") >= 0;
    static bool ColorFormatControl => Environment.GetCommandLineArgs().Contains("-glxRRColorFormatControl");
    static bool GuideControl => SignedGuideControl || RefractionControl || StackLitControl || ColorFormatControl;
    static bool RigidScenario => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRScenarioRigidDryRun") >= 0;
    static bool LiveEvaluationFlag => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRLiveEvaluation") >= 0;
    static bool B2Capture => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRB2Capture") >= 0;
    static bool B2Smoke => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRB2Smoke") >= 0;
    static bool FailEvalLive => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRFailEvalLive") >= 0;
    static bool B2Rigid => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRB2Rigid") >= 0;
    static bool Item5Capture => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRItem5Capture") >= 0;
    static bool Item5Particles => Item5Capture && Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRItem5Particles") >= 0;
    static bool Item5Sss => Item5Capture && Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRItem5Sss") >= 0;
    static bool DofUi => B2Capture && LiveEvaluationFlag && Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRDofUi") >= 0;
    static bool SrMutual => B2Capture && LiveEvaluationFlag && Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRSrMutual") >= 0;
    static bool PerfCapture => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRPerfCapture") >= 0;
    static bool B2Live => B2Capture && LiveEvaluationFlag;
    static bool R5bLive => LiveEvaluationFlag && !B2Capture;
    static bool R5bRehearsal => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRR5bRehearsal") >= 0;
    static bool R5bBeforeEvaluate => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRBeforeEvaluateProof") >= 0;
    static bool R5bFixedProof => Environment.GetCommandLineArgs().Contains("-glxRRFixedBeforeEvaluateProof");
    static bool CancelExecutionProof => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRCancelExecutionProof") >= 0;
    static bool UnknownExecutionProof => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRUnknownExecutionProof") >= 0;
    static bool R5bExecution => R5bLive || R5bBeforeEvaluate;
    static bool R5bScene => R5bExecution || R5bRehearsal;
    static bool LiveExecution => R5bExecution || B2Live;
    static bool LiveScene => R5bScene || B2Live;
    static DlssRREditorRegistrationBackend.ExecutionStage R5bStage => R5bBeforeEvaluate ?
        DlssRREditorRegistrationBackend.ExecutionStage.BeforeEvaluate : DlssRREditorRegistrationBackend.ExecutionStage.R5b;
    static bool R5bMeteringProbe => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRR5bMeteringProbe") >= 0;
    static bool R5bHoldRasterPhase => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRR5bHoldRasterPhase") >= 0;
    static bool R5bWarmFreshMetering => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRR5bWarmFreshMetering") >= 0;
    static bool R5bProgressiveMetering => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRR5bProgressiveMetering") >= 0;
    static bool R5bStableMetering => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRR5bStableMetering") >= 0;
    static bool R5bGuideJoin => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRR5bGuideJoin") >= 0;
    static bool FullRigidScenario => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRScenarioFullRigidDryRun") >= 0;
    static int MotionFirst => FullRigidScenario ? 0 : 32;
    static int MotionLast => FullRigidScenario ? 149 : 41;
    static string SceneSegment => B2Rigid ? "rigid" : FullRigidScenario ? "fixed-rigid-motion-rehearsal" :
        RigidScenario ? "fixed-rigid-motion-control" : MotionScenario ? "fixed-camera-motion-control" : "fixed-static-control";
    static Vector3 s_TrackOrigin, s_TrackRight;
    static RigidReplay s_RigidReplay;
    static bool s_RigidCameraPending;
    static GameObject s_ParticleFixture;
    static Material s_SssFixtureMaterial;
    static DiffusionProfileSettings s_SssBaseProfile, s_SssProfile;
    static GameObject s_DofUiFixture;
    static GameObject s_DofProbeRoot;
    static Camera s_DofUiCamera;
    static RenderTexture s_DofUiTarget;
    static Material s_DofUiCompositeMaterial;
    static float s_DofFocusDistance;
    static FieldInfo s_PerfSuppressHook;

    static void ApplyMotionSample(int ordinal)
    {
        float progress = Mathf.Max(0, ordinal - 29) / 120f;
        s_Camera.transform.position = s_TrackOrigin + s_TrackRight * (.42f * progress);
        s_RigidReplay?.Move(progress);
    }

    sealed class RigidReplay : IDisposable
    {
        static readonly ulong[] Keys = { 29501, 29502 };
        readonly Camera camera;
        readonly DlssRRCameraBinding binding;
        readonly DlssRRContentProfile original, fixture;
        readonly Material material;
        readonly MeshRenderer[] renderers = new MeshRenderer[2];
        readonly Vector3 movingOrigin;
        readonly XElement archive;
        readonly string path = Path.Combine(s_Dir, "RigidReplay.xml");

        internal RigidReplay(Camera camera, DlssRRCameraBinding binding)
        {
            this.camera = camera;
            this.binding = binding;
            original = binding.profile;
            material = new Material(Shader.Find("HDRP/Lit"));
            Require(HDMaterial.ValidateMaterial(material), "Could not validate the rigid probe material.");
            material.SetShaderPassEnabled("MotionVectors", true);
            Require(material.GetFloat("_SurfaceType") == 0 &&
                material.FindPass("GBuffer") >= 0 && material.GetShaderPassEnabled("GBuffer") &&
                material.FindPass("MotionVectors") >= 0 && material.GetShaderPassEnabled("MotionVectors"),
                "Rigid fixture requires opaque HDRP/Lit GBuffer and MotionVectors passes.");
            fixture = Instantiate(original);
            fixture.profileId = 295;
            binding.InvalidateContent();
            binding.profile = fixture;
            archive = new XElement("rigid-replay", new XAttribute("profile", fixture.profileId),
                new XAttribute("productionProfile", original.profileId), new XAttribute("scope", "isolated-zero-call"),
                new XAttribute("uvStartsAtTop", SystemInfo.graphicsUVStartsAtTop));
            for (int i = 0; i < renderers.Length; ++i)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = i == 0 ? "CVAL stationary probe" : "CVAL moving probe";
                go.transform.SetPositionAndRotation(camera.ViewportToWorldPoint(new Vector3(i == 0 ? .74f : .30f, .5f, 2)), camera.transform.rotation);
                go.transform.localScale = new Vector3(.34f, .34f, .06f);
                var renderer = renderers[i] = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.motionVectorGenerationMode = i == 0 ? MotionVectorGenerationMode.Camera : MotionVectorGenerationMode.Object;
                archive.Add(new XElement("slot", new XAttribute("key", Keys[i]), new XAttribute("renderer", go.name),
                    new XAttribute("index", 0), new XAttribute("class", DlssRRRenderableClass.DeferredLit),
                    new XAttribute("material", material.shader.name), new XAttribute("crc", unchecked((uint)material.ComputeCRC())),
                    new XAttribute("mode", renderer.motionVectorGenerationMode)));
            }
            movingOrigin = renderers[1].transform.position;
            archive.Save(path);
        }

        internal void Move(float progress) => renderers[1].transform.position = movingOrigin + s_TrackRight * (.99f * progress);

        internal bool Certify(DLSSRRRuntimeService service)
        {
            int id = camera.GetInstanceID();
            return renderers.Select((renderer, i) => service.RegisterDynamic(id, Keys[i], renderer, 0,
                DlssRRRenderableClass.DeferredLit, true)).All(registered => registered) && binding.CertifyContent(Keys);
        }

        internal void Save(RenderLedger.Lane lane, int ordinal, int admission, int unityFrame, Vector2Int input,
            byte[] depth, byte[] motion, Vector2 rasterOffset)
        {
            Require(depth?.Length == checked(input.x * input.y * 4) && motion?.Length == depth.Length,
                "Missing same-frame R32 depth or RG16F motion readback.");
            var row = new XElement("sample", new XAttribute("lane", lane), new XAttribute("ordinal", ordinal),
                new XAttribute("cameraRender", admission), new XAttribute("unityFrame", unityFrame),
                new XAttribute("rasterOffset", FormattableString.Invariant($"{rasterOffset.x:R},{rasterOffset.y:R}")));
            var vp = GL.GetGPUProjectionMatrix(camera.nonJitteredProjectionMatrix, true) * camera.worldToCameraMatrix;
            string Csv(Vector3 v) => FormattableString.Invariant($"{v.x:R},{v.y:R},{v.z:R}");
            Vector3 Project(Vector3 p)
            {
                var clip = vp * new Vector4(p.x, p.y, p.z, 1);
                return new Vector3(clip.x / clip.w * .5f + .5f, clip.y / clip.w * .5f + .5f, clip.z / clip.w);
            }
            foreach (var renderer in renderers)
            {
                var t = renderer.transform;
                row.Add(new XElement("probe", new XAttribute("name", renderer.name), new XAttribute("world", Csv(t.position)),
                    new XAttribute("center", Csv(Project(t.TransformPoint(0, 0, -.5f)))),
                    new XAttribute("low", Csv(Project(t.TransformPoint(-.5f, -.5f, -.5f)))),
                    new XAttribute("high", Csv(Project(t.TransformPoint(.5f, .5f, -.5f))))));
            }
            using var sha = SHA256.Create();
            foreach (var (name, raw) in new[] { ("Depth", depth), ("MV", motion) })
            {
                var folder = Path.Combine(s_Dir, "captures", SceneSegment, lane.ToString().ToLowerInvariant());
                var fileName = $"{ordinal:D3}-{name}.raw";
                using var file = new FileStream(Path.Combine(folder, fileName), FileMode.CreateNew);
                file.Write(raw, 0, raw.Length);
                row.SetAttributeValue(name + "Hash", BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "").ToLowerInvariant());
            }
            archive.Add(row);
            archive.Save(path);
        }

        public void Dispose()
        {
            binding.InvalidateContent();
            binding.profile = original;
            foreach (var renderer in renderers)
            {
                renderer.gameObject.SetActive(false);
                Destroy(renderer.gameObject);
            }
            Destroy(material);
            Destroy(fixture);
        }
    }
    static bool AutomaticExposureControl => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRAutomaticExposureControl") >= 0;
    static bool InheritedExposureControl => Array.IndexOf(Environment.GetCommandLineArgs(), "-glxRRInheritedExposureControl") >= 0;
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
        readonly bool m_ScenarioDryRun;
        readonly string m_EvidenceDirectory;
        readonly List<uint> m_PreBootFrames = new List<uint>();
        DlssRREditorRegistrationBackend m_Backend;
        ExecutionPixels m_Pixels;
        uint m_RrViewport, m_EvaluateCalls;
        int m_LastUnityFrame = -1;
        Lane m_LastLane;
        bool m_Closed;
        public int CameraFrames { get; private set; }
        internal uint EvaluateCalls => m_EvaluateCalls;
        internal bool LastRrValidated { get; private set; }
        internal bool LastRrSdkSuccess { get; private set; }
        internal bool LastRrReset { get; private set; }
        internal bool LastRrBeforeEvaluateProven { get; private set; }
        internal bool LastExecutionCancelled { get; private set; }
        internal DlssRRExecutionOutcome LastRrOutcome { get; private set; }
        internal int LastRrFailure { get; private set; }
        internal int? LastRrSdkResult { get; private set; }
        internal bool LastRrFallbackProven { get; private set; }
        internal ulong LastRrWork { get; private set; }
        internal ulong LastRrBoundary { get; private set; }
        byte[] m_RrLdr;
        Vector2Int m_RrLdrSize;
        float m_RrBoundExposure;
        int m_RrSample;
        internal bool AlreadyRendered(int unityFrame) => unityFrame == m_LastUnityFrame;

        public RenderLedger(string path, DlssRREditorRegistrationBackend.ExecutionStage? stage = null, bool scenarioDryRun = false)
        {
            Require(!scenarioDryRun || stage == null, "Scenario dry run cannot open a live session.");
            m_Stage = stage;
            m_ScenarioDryRun = scenarioDryRun;
            var (name, frameLimit) = stage switch
            {
                null => R5bRehearsal ? ("editor-r5b-rehearsal", 128) :
                    FullRigidScenario ? ("editor-rigid-rehearsal", 512) : RigidScenario ? ("editor-rigid-scenario", 208) :
                    (scenarioDryRun ? "editor-scenario" : "editor-control", 96),
                DlssRREditorRegistrationBackend.ExecutionStage.R5b => ("r5b", 128),
                DlssRREditorRegistrationBackend.ExecutionStage.B2 => ("b2", 2100),
                DlssRREditorRegistrationBackend.ExecutionStage.BeforeEvaluate => ("editor-before-evaluate", 128),
                _ => throw new ArgumentOutOfRangeException(nameof(stage))
            };
            m_FrameLimit = frameLimit;
            m_EvidenceDirectory = Path.GetDirectoryName(Path.GetFullPath(path));
            m_Writer = CreateEvidenceWriter(path);
            try { Write("begin", $"\"stage\":\"{name}\",\"dryRun\":{JsonBool(!stage.HasValue || stage == DlssRREditorRegistrationBackend.ExecutionStage.BeforeEvaluate)}"); }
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
                (unityFrame != m_LastUnityFrame || (!m_ScenarioDryRun && lane == m_LastLane && lane != Lane.RR)),
                "Unity frame went backwards or was reused across lanes or RR admissions.");
            Require((lane == Lane.Classic || lane == Lane.Noisy || m_ScenarioDryRun) ? rrViewport == 0 :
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
            if (lane != Lane.RR || m_ScenarioDryRun) return;
            m_RrViewport = rrViewport;
            LastRrValidated = LastRrSdkSuccess = LastRrReset = LastRrBeforeEvaluateProven = LastExecutionCancelled = false;
            LastRrOutcome = DlssRRExecutionOutcome.NotSubmitted;
            LastRrFailure = 0;
            LastRrSdkResult = null;
            LastRrFallbackProven = false;
            m_RrLdr = null;
            m_Pixels = new ExecutionPixels((uint)unityFrame, CancelExecutionProof);
            m_Backend.ExecutionReadback = m_Pixels.Observe;
        }

        public void RecordCapture(int renderedCamera, int unityFrame, Lane lane, string segment, int sample,
            Vector2Int input, Vector2Int size, Vector3 position, Quaternion rotation, float exposure, byte[] rgba)
        {
            Require(!m_Closed && renderedCamera == CameraFrames && unityFrame == m_LastUnityFrame && lane == m_LastLane &&
                input.x > 0 && input.y > 0 && size.x > 0 && size.y > 0 && exposure > 0 && !float.IsInfinity(exposure) &&
                rgba.LongLength == (long)size.x * size.y * 4, "Capture does not match its rendered camera frame.");
            if (lane == Lane.RR && m_Stage.HasValue)
            {
                Require(m_Pixels != null && m_RrLdr == null, "Final color must belong to the pending RR admission.");
                m_RrLdr = rgba;
                m_RrLdrSize = size;
                m_RrBoundExposure = exposure;
                m_RrSample = sample;
            }
            var folder = Path.Combine(m_EvidenceDirectory, "captures", segment, lane.ToString().ToLowerInvariant());
            Directory.CreateDirectory(folder);
            using (var file = new FileStream(Path.Combine(folder, sample.ToString("D3", CultureInfo.InvariantCulture) + "-LDR.raw"), FileMode.CreateNew))
                file.Write(rgba, 0, rgba.Length);
            using var sha = SHA256.Create();
            var digest = BitConverter.ToString(sha.ComputeHash(rgba)).Replace("-", "").ToLowerInvariant();
            Write("capture", FormattableString.Invariant($"\"frame\":{renderedCamera},\"unityFrame\":{unityFrame},\"lane\":\"{lane}\",\"capture\":{{\"segment\":\"{segment}\",\"ordinal\":{sample},\"inputSize\":[{input.x},{input.y}],\"size\":[{size.x},{size.y}],\"roi\":[0,0,{size.x},{size.y}],\"pose\":[{position.x:R},{position.y:R},{position.z:R},{rotation.x:R},{rotation.y:R},{rotation.z:R},{rotation.w:R}],\"exposure\":{exposure:R},\"exposureSource\":\"HDRP-bound-texture\",\"sha256\":\"{digest}\"}}"));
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
            fields += FormattableString.Invariant($",\"reset\":{JsonBool(receipt.reset)},\"preExposure\":{receipt.preExposure:R},\"exposureScale\":{receipt.exposureScale:R}");
            if (receipt.sdkResult is int result)
                Write("evaluateCall", FormattableString.Invariant($"\"frame\":{receipt.ordinal},\"ticket\":{receipt.evaluate},\"sdkResult\":{result},\"receipt\":{{{fields}}}"));
            else
            {
                Directory.CreateDirectory(path);
                using var diagnostic = CreateEvidenceWriter(Path.Combine(path, "NoEvaluate.json"));
                diagnostic.WriteLine(FormattableString.Invariant($"{{\"session\":\"{m_Session}\",\"frame\":{receipt.ordinal},\"ticket\":{receipt.evaluate},\"sdkResult\":null,\"receipt\":{{{fields}}}}}"));
            }
            m_EvaluateCalls = count;
            LastRrWork = receipt.target;
            LastRrBoundary = receipt.boundary;
            LastRrReset = receipt.reset;
            bool r5bInputMatches = !R5bExecution || (receipt.reset == (m_RrSample == 0) && receipt.exposureScale == 1 &&
                Mathf.Abs(receipt.preExposure - m_RrBoundExposure) <= m_RrBoundExposure * 1e-7f);
            LastExecutionCancelled = receipt.outcome == DlssRRExecutionOutcome.QueueFailed && receipt.create > 0;
            LastRrOutcome = receipt.outcome;
            LastRrFailure = receipt.failure;
            LastRrSdkResult = receipt.sdkResult;
            LastRrFallbackProven = receipt.outcome == DlssRRExecutionOutcome.SpatialFallback &&
                receipt.sdkResult is int failedSdk && failedSdk != 0 && receipt.handoffAccepted && receipt.handoffEntries == 1 &&
                complete && m_Pixels.ProvesUberOutput(spatialFallback: true) && m_RrLdr != null && m_RrLdrSize == size &&
                m_RrLdr.Any(channel => channel != 0);
            bool expectedHandoff = CancelExecutionProof ? LastExecutionCancelled && !receipt.handoffAccepted && receipt.handoffEntries == 0 :
                receipt.outcome == DlssRRExecutionOutcome.SpatialFallback && receipt.handoffAccepted != UnknownExecutionProof && receipt.handoffEntries == 1;
            LastRrBeforeEvaluateProven = R5bBeforeEvaluate && r5bInputMatches && receipt.sdkResult == null && expectedHandoff &&
                complete && m_Pixels.ProvesUberOutput(spatialFallback: true) && m_RrLdr != null && m_RrLdrSize == size;
            LastRrSdkSuccess = receipt.sdkResult == 0 && receipt.outcome == DlssRRExecutionOutcome.Success &&
                receipt.handoffAccepted && receipt.handoffEntries == 1;
            LastRrValidated = r5bInputMatches && receipt.sdkResult == 0 && receipt.outcome == DlssRRExecutionOutcome.Success &&
                receipt.handoffAccepted && receipt.handoffEntries == 1 && complete && m_Pixels.ProvesUberOutput() &&
                m_RrLdr != null && m_RrLdrSize == size && Enumerable.Range(0, m_RrLdr.Length / 4).Any(i =>
                    m_RrLdr[4 * i] != 0 || m_RrLdr[4 * i + 1] != 0 || m_RrLdr[4 * i + 2] != 0);
            if (LastRrValidated)
            {
                SaveRgbaPng(Path.Combine(path, "Final.png"), m_RrLdrSize, m_RrLdr);
                if (!File.Exists(Path.Combine(m_EvidenceDirectory, "FirstRR.png")))
                {
                    File.Copy(Path.Combine(path, "Final.png"), Path.Combine(m_EvidenceDirectory, "FirstRR.png"));
                    new XElement("first-rr", new XAttribute("session", m_Session), new XAttribute("admission", receipt.ordinal),
                        new XAttribute("unityFrame", receipt.frame), new XAttribute("ticket", receipt.evaluate),
                        new XAttribute("boundary", receipt.boundary), new XAttribute("completed", receipt.completed),
                        new XAttribute("sdkResult", receipt.sdkResult.Value), new XAttribute("reset", receipt.reset))
                        .Save(Path.Combine(m_EvidenceDirectory, "FirstRR.xml"));
                }
            }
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

        public void Complete(bool failed)
        {
            bool proof = m_Stage == DlssRREditorRegistrationBackend.ExecutionStage.BeforeEvaluate;
            if (failed && m_Stage.HasValue && (m_Pixels != null || !proof && m_EvaluateCalls == 0)) return;
            Require(!m_Closed && CameraFrames > 0 && m_Pixels == null, "Render ledger cannot be sealed.");
            if (m_Stage.HasValue)
            {
                Require(proof ? m_EvaluateCalls == 0 : m_EvaluateCalls != 0, "Execution ledger disagrees with its SDK call policy.");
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
            readonly string[] m_Names;
            readonly uint m_Frame;
            readonly Dictionary<string, (int texture, Vector2Int size, byte[] bytes)> m_Reads =
                new Dictionary<string, (int, Vector2Int, byte[])>();
            bool m_Invalid;
            internal bool Closed { get; set; }
            internal bool AllArrived => m_Invalid || m_Reads.Count == m_Names.Length;

            internal ExecutionPixels(uint frame, bool managedFallback)
            {
                m_Frame = frame;
                m_Names = new[] { "BeforeNative", "Fallback", managedFallback ? "ManagedOutput" : "NativeOutput", "BeforePost", "PostChainInput" };
            }

            internal void Observe(uint frame, string name, int texture, Vector2Int size, byte[] bytes)
            {
                if (Closed) return;
                if (frame != m_Frame || Array.IndexOf(m_Names, name) < 0 || m_Reads.ContainsKey(name))
                {
                    m_Invalid = true;
                    return;
                }
                m_Reads.Add(name, (texture, size, bytes));
            }

            internal bool ProvesUberOutput(bool spatialFallback = false)
            {
                var before = m_Reads["BeforeNative"];
                var fallback = m_Reads["Fallback"];
                var output = m_Reads[m_Names[2]];
                var post = m_Reads["BeforePost"];
                var uber = m_Reads["PostChainInput"];
                if (before.texture != output.texture || post.texture != uber.texture ||
                    new HashSet<int> { fallback.texture, output.texture, post.texture }.Count != 3 ||
                    !output.bytes.SequenceEqual(post.bytes) || !post.bytes.SequenceEqual(uber.bytes)) return false;
                foreach (var sample in m_Reads.Values)
                    for (int i = 1; i < sample.bytes.Length; i += 2)
                        if ((sample.bytes[i] & 0x7c) == 0x7c) return false;
                bool varying = false, fallbackVarying = false, different = false;
                for (int i = 0; i < output.bytes.Length; i += 8)
                {
                    for (int channel = 0; channel < 8; ++channel)
                        if (before.bytes[i + channel] != 0) return false;
                    for (int channel = 0; channel < 6; ++channel)
                    {
                        varying |= output.bytes[i + channel] != output.bytes[channel];
                        fallbackVarying |= fallback.bytes[i + channel] != fallback.bytes[channel];
                        different |= output.bytes[i + channel] != fallback.bytes[i + channel];
                    }
                }
                return varying && fallbackVarying && (spatialFallback ? output.bytes.SequenceEqual(fallback.bytes) : different);
            }

            internal (string json, Vector2Int size, bool complete) Save(string folder)
            {
                var json = new StringBuilder("{");
                Vector2Int size = default;
                int written = 0;
                using var sha = SHA256.Create();
                if (!m_Invalid)
                    foreach (var name in m_Names)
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
                return (json.Append('}').ToString(), size, written == m_Names.Length);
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
    [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_start_v2(ulong generation, in InitDesc config, out int eventId, out int startTicket, out IntPtr callback);
    [DllImport(Dll)] static extern int glx_rr_editor_host_stage_sdk_stop_v2(ulong generation, int startTicket, out int eventId, out int stopTicket, out IntPtr callback);
    [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_result_v2(ulong generation, int ticket, out ulong target, out ulong completed);
    [DllImport(Dll)] static extern int glx_rr_editor_host_sdk_unload_result_v2(ulong generation, int stopTicket);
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
            Require(!(CancelExecutionProof || UnknownExecutionProof) || R5bBeforeEvaluate && CancelExecutionProof != UnknownExecutionProof,
                "Execution handoff fault proofs require an exclusive before-evaluate diagnostic session.");
            Require(!R5bFixedProof || R5bBeforeEvaluate && !R5bLive && !CancelExecutionProof && !UnknownExecutionProof,
                "Fixed-exposure proof requires an exclusive zero-evaluate execution session.");
            Require(!args.Contains("-glxRRTagStateRoundTripProof") || R5bFixedProof,
                "Tag-state round trip requires the zero-evaluate fixed-exposure execution proof.");
            Require((!(R5bMeteringProbe || R5bGuideJoin) || R5bRehearsal && !R5bLive) &&
                (!(R5bHoldRasterPhase || R5bWarmFreshMetering || R5bProgressiveMetering) || R5bMeteringProbe) &&
                (!R5bProgressiveMetering || R5bWarmFreshMetering && !R5bHoldRasterPhase) && (!R5bStableMetering || R5bProgressiveMetering),
                "Guide, histogram and adaptation controls require the R5b zero-evaluate rehearsal.");
            if (B2Capture)
                Require(B2Live && !R5bBeforeEvaluate && !R5bRehearsal && !ScenarioDryRun && !RigidScenario &&
                    !AutomaticExposureControl && !GuideControl && !FrameControl && !NoisyControl && !CancelControl &&
                    !UnknownControl && !RebuildControl && !InheritedExposureControl && !args.Contains(RegisterFlag) &&
                    !args.Contains(AllocateFlag) && !args.Contains("-glxRRFormalR5bD10") &&
                    !args.Contains("-glxRRExposureFenceDryRun") && !args.Contains("-glxRRBeforeEvaluateProof"),
                    "B2 capture requires the explicit live three-lane launch.");
            if (B2Rigid)
                Require(B2Live && !B2Smoke && !Item5Capture && !args.Contains("-glxRRScenarioRigidDryRun") &&
                    !File.Exists(Path.Combine(s_Dir, "RigidReplay.xml")),
                    "B2 rigid live requires the explicit live B2 launch and fresh fixture evidence.");
            if (Item5Capture)
                Require(B2Live && !B2Smoke && !R5bBeforeEvaluate && !R5bRehearsal && !ScenarioDryRun && !RigidScenario &&
                    !AutomaticExposureControl && !GuideControl && !FrameControl && !NoisyControl && !CancelControl &&
                    !UnknownControl && !RebuildControl && !InheritedExposureControl && !args.Contains(RegisterFlag) &&
                    !args.Contains(AllocateFlag) && !args.Contains("-glxRRFormalR5bD10") &&
                    !args.Contains("-glxRRExposureFenceDryRun"),
                    "Item5 capture requires the explicit live three-lane launch.");
            Require(!args.Contains("-glxRRItem5Particles") || Item5Capture,
                "Item5 particle probe requires the explicit Item5 capture launch.");
            Require(!args.Contains("-glxRRItem5Sss") || (Item5Sss && !Item5Particles),
                "Item5 SSS probe requires the explicit Item5 capture launch without the particle fixture.");
            Require(!args.Contains("-glxRRDofUi") || (DofUi && !Item5Capture && !PerfCapture && !B2Rigid),
                "DoF/UI probe requires the explicit live three-lane B2 launch.");
            Require(!args.Contains("-glxRRSrMutual") || (SrMutual && !DofUi && !Item5Capture && !PerfCapture && !B2Rigid),
                "SR mutual probe requires the explicit live B2 launch without other fixtures.");
            Require(!FailEvalLive || (B2Live && B2Smoke && args.Contains("-glxRRFailEvaluateOnce") &&
                !Item5Capture && !PerfCapture && !B2Rigid && !DofUi && !SrMutual && !R5bBeforeEvaluate && !R5bRehearsal &&
                !ScenarioDryRun && !RigidScenario && !AutomaticExposureControl && !GuideControl && !FrameControl &&
                !NoisyControl && !CancelControl && !UnknownControl && !RebuildControl && !InheritedExposureControl &&
                !args.Contains(RegisterFlag) && !args.Contains(AllocateFlag)),
                "Fail-eval probe requires the explicit live B2 smoke launch and native fail-evaluate injection.");
            if (PerfCapture)
                Require(B2Live && !B2Smoke && !Item5Capture && !B2Rigid && !R5bBeforeEvaluate && !R5bRehearsal &&
                    !ScenarioDryRun && !RigidScenario && !AutomaticExposureControl && !GuideControl && !FrameControl &&
                    !NoisyControl && !CancelControl && !UnknownControl && !RebuildControl && !InheritedExposureControl &&
                    !args.Contains(RegisterFlag) && !args.Contains(AllocateFlag) && !args.Contains("-glxRRFormalR5bD10") &&
                    !args.Contains("-glxRRExposureFenceDryRun") && !File.Exists(Path.Combine(s_Dir, "PerfCapture.xml")),
                    "Perf capture requires the explicit live perf launch and fresh evidence.");
            if (R5bScene)
            {
                Require(!ScenarioDryRun && !RigidScenario && !AutomaticExposureControl && !GuideControl &&
                    !args.Contains(RegisterFlag) && !args.Contains(AllocateFlag) && !(R5bExecution && R5bRehearsal) && !(R5bBeforeEvaluate && R5bLive),
                    "R5b and its rehearsal are exclusive of all other scenario controls.");
                Require(R5bExecution
                    ? args.Contains("-glxRRFormalR5bD10") == R5bLive && args.Contains("-glxRRLiveExposureFence") &&
                        !FrameControl && !MotionScenario && !args.Contains("-glxRRExposureFenceDryRun")
                    : FrameControl && MotionScenario && args.Contains("-glxRRExposureFenceDryRun"),
                    "Use the explicit R5b/D10 launch or the zero-call three-ticket rehearsal, never both.");
            }
            int allocationControls = (NoisyControl ? 1 : 0) + (CancelControl ? 1 : 0) + (UnknownControl ? 1 : 0) + (RebuildControl ? 1 : 0);
            Require(allocationControls == 0 || Array.IndexOf(args, AllocateFlag) >= 0, "Control requires the dedicated allocation-only launch.");
            Require(allocationControls <= 1, "Allocation controls are mutually exclusive.");
            Require(!args.Contains("-glxRRAllocationTagClearProbe") || args.Contains(AllocateFlag) && allocationControls == 0 &&
                !FrameControl && !R5bScene && !GuideControl && args.Contains("-glxRRReleaseInfoQueueProbe"),
                "Bootstrap tag cleanup probe is restricted to the observed allocation-only control.");
            if (FrameControl)
                Require(allocationControls == 0 && Array.IndexOf(args, AllocateFlag) < 0, "Three-ticket dry run is a separate control.");
            Require(!ScenarioDryRun || FrameControl, "Scenario dry run requires the Native zero-evaluate frame control.");
            Require(!FullRigidScenario || RigidScenario && MotionScenario && ScenarioDryRun && FrameControl && !R5bScene &&
                !GuideControl && !AutomaticExposureControl && !args.Contains(RegisterFlag) && !args.Contains(AllocateFlag),
                "Full rigid rehearsal requires the exclusive zero-evaluate motion path.");
            Require(!MotionScenario || ScenarioDryRun || R5bRehearsal, "Reusable motion tickets require a zero-evaluate scene driver.");
            Require(!RigidScenario || MotionScenario && !File.Exists(Path.Combine(s_Dir, "RigidReplay.xml")),
                "Rigid motion requires the zero-evaluate motion driver and fresh fixture evidence.");
            Require(!AutomaticExposureControl || (FrameControl && !ScenarioDryRun &&
                Array.IndexOf(args, "-glxRRExposureFenceDryRun") >= 0), "Automatic exposure requires its own zero-evaluate fence control.");
            Require(!InheritedExposureControl || AutomaticExposureControl, "Inherited exposure requires the automatic exposure control.");
            if (GuideControl)
                Require(new[] { SignedGuideControl, RefractionControl, StackLitControl, ColorFormatControl }.Count(enabled => enabled) == 1 &&
                    !FrameControl && Array.IndexOf(args, RegisterFlag) < 0 && Array.IndexOf(args, AllocateFlag) < 0 &&
                    !File.Exists(Path.Combine(s_Dir, ColorFormatControl ? "ColorFormat.xml" :
                        SignedGuideControl ? "SignedGuide.xml" : RefractionControl ? "Refraction.xml" : "StackLit.xml")),
                    "Guide controls require fresh evidence and no Native resource control.");
            if (FrameControl || Array.IndexOf(args, AllocateFlag) >= 0)
            {
                Require(Array.IndexOf(args, RegisterFlag) < 0,
                    "Production registration and frame controls are mutually exclusive.");
                Require(!File.Exists(Path.Combine(s_Dir, MotionScenario ? "MotionFallback.xml" : "Allocation.xml")),
                    "Fresh allocation evidence required.");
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
            s_Deadline = EditorApplication.timeSinceStartup + (B2Live ? 900 : FullRigidScenario ? 300 : 90);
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
            if ((ScenarioDryRun || AutomaticExposureControl || LiveScene) && !s_RigidCameraPending &&
                s_RenderLedger?.AlreadyRendered(Time.frameCount) == true) return;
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
                    new XAttribute("cameraRenders", s_Frames), new XAttribute("evaluate", s_RenderLedger?.EvaluateCalls ?? 0u),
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
        s_RenderLedger = new RenderLedger(Path.Combine(s_Dir, RenderBudgetFile),
            R5bExecution ? R5bStage : B2Live ? DlssRREditorRegistrationBackend.ExecutionStage.B2 :
                (DlssRREditorRegistrationBackend.ExecutionStage?)null,
            scenarioDryRun: ScenarioDryRun || R5bRehearsal);
        Application.runInBackground = true;
        s_Camera = Camera.main;
        Require(s_Camera && s_Camera.name == "Camera_1" && s_Camera.gameObject.scene.path == Scene, "Signed Sponza camera missing.");
        foreach (var camera in FindObjectsOfType<Camera>()) camera.enabled = false;
        foreach (var behaviour in s_Camera.GetComponents<MonoBehaviour>())
            if (behaviour && !(behaviour is HDAdditionalCameraData) && !(behaviour is DlssRRCameraBinding))
                behaviour.enabled = false;
        var hd = s_Camera.GetComponent<HDAdditionalCameraData>();
        hd.xrRendering = hd.allowDynamicResolution = hd.allowDeepLearningSuperSampling = false;
        QualitySettings.renderPipeline = Instantiate(AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(Asset));
        s_Target = ScenarioDryRun || RefractionControl || LiveScene ? new RenderTexture(640, 360, 0, GraphicsFormat.R8G8B8A8_SRGB) :
            new RenderTexture(640, 360, 0, RenderTextureFormat.ARGBHalf);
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
        int startTicket;
        IntPtr start;
        try
        {
            config.plugins = Marshal.StringToCoTaskMemUTF8(sdk);
            config.logs = Marshal.StringToCoTaskMemUTF8(s_Dir);
            config.app = Marshal.StringToCoTaskMemUTF8("0");
            config.engine = Marshal.StringToCoTaskMemUTF8(Application.unityVersion);
            Check(glx_rr_editor_host_stage_sdk_start_v2(generation, config, out id, out startTicket, out start), "stage SDK start");
        }
        finally
        {
            Marshal.FreeCoTaskMem(config.plugins);
            Marshal.FreeCoTaskMem(config.logs);
            Marshal.FreeCoTaskMem(config.app);
            Marshal.FreeCoTaskMem(config.engine);
        }
        Issue(start, id, (ulong)startTicket);
        ulong target, completed;
        while ((status = glx_rr_editor_host_sdk_result_v2(generation, startTicket, out target, out completed)) == Pending)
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
        Exception guideError = null;
        if (LiveScene || GuideControl || allocation != null || Array.IndexOf(args, RegisterFlag) >= 0)
        {
            using var production = RegisterProductionResources(generation, allocation, rebuilt);
            while (true)
            {
                try { if (!production.MoveNext()) break; }
                catch (Exception error) when (GuideControl || LiveScene) { guideError = error; break; }
                yield return null;
            }
        }
        var startTarget = target;
        int stopTicket;
        IntPtr stop;
        for (int attempt = 0; ; ++attempt)
        {
            status = glx_rr_editor_host_stage_sdk_stop_v2(generation, startTicket, out id, out stopTicket, out stop);
            if (status != Pending || !LiveScene || attempt == 59) break;
            yield return null;
        }
        if (status != 0 && guideError != null)
            throw new AggregateException(guideError, SdkError(status, "stage SDK stop; native lease retained"));
        Check(status, "stage SDK stop");
        Issue(stop, id, (ulong)stopTicket);
        var stopFenceObserved = false;
        while (true)
        {
            status = glx_rr_editor_host_sdk_result_v2(generation, stopTicket, out target, out completed);
            if (!stopFenceObserved && target > startTarget && completed >= target && completed != ulong.MaxValue)
            {
                Log("stop-fence", id, generation, target, completed);
                stopFenceObserved = true;
            }
            if (status != Pending) break;
            if (!stopFenceObserved && !LiveExecution) Render();
            yield return null;
        }
        SnapshotDlssdModules(modules, status == 0 && stopFenceObserved ? "after-shutdown-stop-fence" : "stop-incomplete", generation);
        Check(status, "SDK shutdown and stop fence");
        Require(stopFenceObserved, "Invalid SDK stop fence.");
        var unload = new XElement("editor-sdk-stop", new XAttribute("deviceGeneration", generation),
            new XAttribute("ticket", stopTicket), new XAttribute("shutdownResult", status),
            new XAttribute("target", target), new XAttribute("completed", completed));
        while ((status = glx_rr_editor_host_sdk_unload_result_v2(generation, stopTicket)) == Pending) yield return null;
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
        var errors = new List<Exception>();
        if (guideError != null) errors.Add(guideError);
        if (unloadError != null) errors.Add(unloadError);
        if (restoreError != null) errors.Add(restoreError);
        try { if (restore == 0) s_RenderLedger.Complete(failed: errors.Count != 0); }
        catch (Exception error) { errors.Add(error); }
        foreach (var attempt in new[] { allocation, rebuilt })
            if (attempt != null && (string)attempt.Attribute("result") != "Completed")
            {
                var receipt = attempt.Element("allocation");
                errors.Add(new InvalidOperationException($"Production allocation control: {attempt.Attribute("result").Value}, " +
                    $"SDK result={receipt?.Attribute("sdkResult")?.Value}, code={receipt?.Attribute("sdkCode")?.Value}."));
            }
        if (errors.Count == 1) throw errors[0];
        if (errors.Count > 1) throw new AggregateException(errors);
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
        if (allocation != null || LiveScene || ColorFormatControl)
        {
            Require(!EditorUtility.IsPersistent(pipeline), "Allocation requires a cloned HDRP asset.");
            settings.colorBufferFormat = RenderPipelineSettings.ColorBufferFormat.R16G16B16A16;
            if (NoisyControl || RigidScenario || LiveScene) settings.postProcessSettings.bufferFormat = PostProcessBufferFormat.R16G16B16A16;
        }
        pipeline.currentPlatformRenderPipelineSettings = settings;
        if (allocation != null || LiveScene)
        {
            var colorFormat = pipeline.currentPlatformRenderPipelineSettings.colorBufferFormat;
            Require(colorFormat == RenderPipelineSettings.ColorBufferFormat.R16G16B16A16, "Allocation requires an FP16 HDRP color buffer.");
            allocation?.SetAttributeValue("colorBufferFormat", colorFormat);
            data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
            foreach (var field in new[] { FrameSettingsField.DepthOfField, FrameSettingsField.MotionBlur,
                FrameSettingsField.PaniniProjection, FrameSettingsField.LensFlareDataDriven,
                FrameSettingsField.CustomPostProcess, FrameSettingsField.ColorGrading })
            {
                data.renderingPathCustomFrameSettings.SetEnabled(field, field == FrameSettingsField.ColorGrading || (DofUi && field == FrameSettingsField.DepthOfField));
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
        if (SignedGuideControl || LiveScene || ColorFormatControl)
        {
            reflections.minSmoothness = 0f;
            reflections.smoothnessFadeStart = .05f;
            reflections.rayLength = 100f;
            reflections.layerMask.Override(-1);
        }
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
        if (Item5Sss)
        {
            DiffusionProfileSettings baseProfile = null;
            foreach (var candidate in new[]
            {
                "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipelineResources/defaultDiffusionProfile.asset",
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipelineResources/defaultDiffusionProfile.asset"
            })
            {
                baseProfile = AssetDatabase.LoadAssetAtPath<DiffusionProfileSettings>(candidate);
                if (baseProfile != null) break;
            }
            if (baseProfile == null)
            {
                var prop = typeof(HDRenderPipeline).GetProperty("defaultDiffusionProfile", BindingFlags.Instance | BindingFlags.NonPublic);
                baseProfile = prop?.GetValue(RenderPipelineManager.currentPipeline) as DiffusionProfileSettings;
            }
            Require(baseProfile != null, "Item5 SSS default diffusion profile missing.");
            s_SssBaseProfile = baseProfile;
            s_SssProfile = Instantiate(baseProfile);
            s_SssProfile.name = "GLX Item5 SSS Profile";
            s_SssProfile.scatteringDistance = baseProfile.scatteringDistance;
            s_SssProfile.transmissionTint = baseProfile.transmissionTint;
            s_SssProfile.worldScale = baseProfile.worldScale;
            s_SssProfile.indexOfRefraction = baseProfile.indexOfRefraction;
            var profiles = profile.Add<DiffusionProfileList>(true);
            profiles.diffusionProfiles.Override(new[] { s_SssProfile });
        }
        var exposure = profile.Add<Exposure>(true);
        exposure.mode.Override(AutomaticExposureControl ? ExposureMode.AutomaticHistogram : ExposureMode.Fixed);
        exposure.fixedExposure.Override(2f);
        exposure.compensation.Override(0f);
        if (DofUi)
        {
            s_DofFocusDistance = Mathf.Max(camera.nearClipPlane + 0.15f, 0.25f);
            var dof = profile.Add<DepthOfField>(true);
            dof.focusMode.Override(DepthOfFieldMode.Manual);
            dof.focusDistance.Override(s_DofFocusDistance);
            dof.nearFocusStart.Override(0f);
            dof.nearFocusEnd.Override(s_DofFocusDistance * 0.5f);
            dof.farFocusStart.Override(s_DofFocusDistance + 0.05f);
            dof.farFocusEnd.Override(s_DofFocusDistance + 0.45f);
            dof.quality.levelAndOverride = (2, true);
        }
        if (ScenarioDryRun || LiveScene)
        {
            profile.Add<Tonemapping>(true).mode.Override(TonemappingMode.Neutral);
            foreach (var field in new[] { FrameSettingsField.Antialiasing, FrameSettingsField.Dithering,
                         FrameSettingsField.FilmGrain, FrameSettingsField.Bloom })
            {
                data.renderingPathCustomFrameSettings.SetEnabled(field, false);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
            }
        }
        camera.stereoTargetEye = StereoTargetEyeMask.None;
        if (AutomaticExposureControl || LiveScene) data.hasPersistentHistory = true;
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
            if (B2Live)
            {
                s_TrackOrigin = camera.transform.position;
                s_TrackRight = camera.transform.right;
                using var b2 = RunB2(deviceGeneration, camera, binding, exposure);
                while (b2.MoveNext()) yield return null;
                if (allocation != null) allocation.SetAttributeValue("result", "Completed");
                yield break;
            }
            if (R5bScene)
            {
                bool stable = R5bExecution || R5bStableMetering;
                float captureDeltaTime = Time.captureDeltaTime;
                try
                {
                    if (stable) Time.captureDeltaTime = 1f / 60f;
                    using var run = RunR5b(deviceGeneration, camera, binding, exposure, stable);
                    while (run.MoveNext()) yield return null;
                }
                finally { if (stable) Time.captureDeltaTime = captureDeltaTime; }
                if (allocation != null) allocation.SetAttributeValue("result", "Completed");
                yield break;
            }
            if (ScenarioDryRun)
            {
                var branchProbe = typeof(HDRenderPipeline).Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRBranchProbe", true);
                var current = branchProbe.GetField("current", BindingFlags.NonPublic | BindingFlags.Static);
                Require(current != null && current.GetValue(null) == null, "Scene measurement requires exclusive branch probes.");
                s_TrackOrigin = camera.transform.position;
                s_TrackRight = camera.transform.right;
                if (RigidScenario) s_RigidReplay = new RigidReplay(camera, binding);
                foreach (var lane in new[] { RenderLedger.Lane.Classic, RenderLedger.Lane.Noisy })
                {
                    var witnesses = new XElement("samples");
                    if (RigidScenario) ResetRigidReplay(camera);
                    for (int sample = RigidScenario ? 0 : MotionScenario ? MotionFirst : 0; sample <= (MotionScenario ? MotionLast : 0); ++sample)
                    {
                        if (!RigidScenario || sample == 0) yield return null;
                        if (MotionScenario) ApplyMotionSample(sample);
                        var probe = CreateBranchProbes(branchProbe, camera, lane == RenderLedger.Lane.Noisy);
                        int frame = -1;
                        void Observe(int actual) => frame = actual;
                        current.SetValue(null, probe);
                        try
                        {
                            using var render = RigidScenario && sample < MotionFirst ? RenderSampleCamera(camera, lane, sample, Observe) :
                                RenderSceneSample(lane, sample: sample, arm: Observe);
                            while (render.MoveNext()) yield return null;
                        }
                        finally { current.SetValue(null, null); }
                        var branches = RecordBranchProbes(probe, lane.ToString(), s_Frames, frame);
                        var rtr = branches.Element("RTR");
                        Require((int)rtr.Attribute("dispatches") == 1 &&
                            (int)rtr.Attribute("denoiseCalls") == (lane == RenderLedger.Lane.Classic ? 1 : 0),
                            $"{lane} was not rendered through its intended RTR path.");
                        witnesses.Add(branches);
                    }
                    (MotionScenario ? witnesses : witnesses.Elements().Single()).Save(Path.Combine(s_Dir, lane + "-Branches.xml"));
                }
                if (MotionScenario) ApplyMotionSample(0);
                yield return null;
            }
            if (GuideControl)
            {
                using var guides = ColorFormatControl ? CaptureColorFormatChange(deviceGeneration, camera, binding, pipeline) :
                    SignedGuideControl ? CaptureSignedGuides(deviceGeneration, camera, binding) :
                    RefractionControl ? CaptureRefractionRejection(deviceGeneration, camera, binding) :
                    CaptureMixedStackLit(deviceGeneration, camera, binding);
                while (guides.MoveNext()) yield return null;
                yield break;
            }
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
            s_RigidReplay?.Dispose();
            s_RigidReplay = null;
            if (s_ParticleFixture != null) Destroy(s_ParticleFixture);
            s_ParticleFixture = null;
            if (s_SssFixtureMaterial != null) Destroy(s_SssFixtureMaterial);
            s_SssFixtureMaterial = null;
            if (s_DofUiFixture != null) Destroy(s_DofUiFixture);
            s_DofUiFixture = null;
            s_DofProbeRoot = null;
            s_DofUiCamera = null;
            if (s_DofUiTarget != null) { s_DofUiTarget.Release(); Destroy(s_DofUiTarget); }
            s_DofUiTarget = null;
            if (s_DofUiCompositeMaterial != null) Destroy(s_DofUiCompositeMaterial);
            s_DofUiCompositeMaterial = null;
            s_PerfSuppressHook?.SetValue(null, false);
            s_PerfSuppressHook = null;
            if (previousService != null) DlssRRServiceRegistry.Register(previousService);
            pipeline.currentPlatformRenderPipelineSettings = originalSettings;
            Destroy(volumeObject);
            Destroy(profile);
            if (s_SssProfile != null) Destroy(s_SssProfile);
            s_SssProfile = null;
            s_SssBaseProfile = null;
        }
    }

    sealed class GuideControlBackend : IDlssRRBackend
    {
        readonly DlssRREditorRegistrationBackend support;
        public int SubmissionAttempts { get; private set; }

        public GuideControlBackend(ulong generation) => support = new DlssRREditorRegistrationBackend(generation);
        public bool TryInitialize(out int code, out string reason) => support.TryInitialize(out code, out reason);
        public bool QuerySupport(out int code, out string reason) => support.QuerySupport(out code, out reason);
        public bool TryGetOptimalSettings(uint width, uint height, DlssRRQualityMode mode,
            out uint renderWidth, out uint renderHeight, out int code, out string reason) =>
            support.TryGetOptimalSettings(width, height, mode, out renderWidth, out renderHeight, out code, out reason);
        public bool TryGetVram(int camera, out ulong bytes, out int code, out string reason) =>
            support.TryGetVram(camera, out bytes, out code, out reason);
        public bool TryQueueViewportCommand(DlssRRViewportCommand command, uint camera, DlssRRViewportDesc viewport,
            out DlssRRRenderEventTicket ticket, out int code, out string reason) => throw UnexpectedSubmission();
        public bool TryQueueFrame(DlssRRFrameSubmission submission, out DlssRRRenderEventTicket ticket,
            out int code, out string reason) => throw UnexpectedSubmission();
        public bool TryGetSubmissionResult(int id, out DlssRRExecutionOutcome outcome, out int code, out string reason) =>
            throw UnexpectedSubmission();

        InvalidOperationException UnexpectedSubmission()
        {
            ++SubmissionAttempts;
            return new InvalidOperationException("Signed Guide control cannot submit Native work.");
        }
    }

    static readonly GuideSlot[] ColorSlots = { GuideSlot.InputColor, GuideSlot.ColorBeforeTransparency,
        GuideSlot.FallbackColor, GuideSlot.OutputColor };

    static XElement SaveColorReadback(string prefix, GuideSlot slot, uint dxgi, byte[] data, SHA256 sha)
    {
        var file = prefix + "-" + slot + ".raw";
        using (var stream = new FileStream(Path.Combine(s_Dir, file), FileMode.CreateNew))
            stream.Write(data, 0, data.Length);
        return new XElement("resource", new XAttribute("slot", slot), new XAttribute("dxgi", dxgi),
            new XAttribute("file", file), new XAttribute("bytes", data.Length),
            new XAttribute("sha256", BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant()));
    }

    static XElement VerifyColorLease(Assembly hdrp, Vector2Int size)
    {
        const string ns = "UnityEngine.Rendering.HighDefinition.";
        var type = hdrp.GetType(ns + "RRGuideResources", true);
        var layoutType = hdrp.GetType(ns + "RRInputCapture", true);
        var constructor = layoutType.GetConstructor(ProbeFields, null,
            new[] { typeof(Vector2Int), typeof(Vector2Int), typeof(GraphicsFormat), typeof(bool) }, null);
        object Layout(GraphicsFormat format) => constructor.Invoke(new object[] { size, size, format, true });
        var fp16 = Layout(GraphicsFormat.R16G16B16A16_SFloat);
        var packed = Layout(GraphicsFormat.B10G11R11_UFloatPack32);
        using var resources = (IDisposable)Activator.CreateInstance(type, true);
        object Call(string method, params object[] args) => type.GetMethod(method, ProbeFields).Invoke(resources, args);
        bool Acquire(object layout, out ulong lease)
        {
            var args = new object[] { layout, 0ul };
            var acquired = (bool)Call("TryAcquire", args);
            lease = (ulong)args[1];
            return acquired;
        }
        var evidence = new XElement("unpublished-lease", new XAttribute("width", size.x), new XAttribute("height", size.y));
        ulong previousGeneration = 0, previousLease = 0;
        foreach (var layout in new[] { fp16, packed })
        {
            bool isPacked = ReferenceEquals(layout, packed);
            var format = isPacked ? GraphicsFormat.B10G11R11_UFloatPack32 : GraphicsFormat.R16G16B16A16_SFloat;
            uint dxgi = isPacked ? 26u : 10u;
            Require(Acquire(layout, out var lease) && lease > previousLease, "Expected a fresh same-size color lease.");
            ulong generation = (ulong)Call("HoldNativeLease", lease);
            bool finished = false;
            try
            {
                Require(generation > previousGeneration, "Color format did not recreate the resource generation.");
                if (isPacked)
                {
                    bool stale = false;
                    try { Call("Describe", previousLease, GuideSlot.InputColor, 0); }
                    catch (TargetInvocationException error) when (error.InnerException is InvalidOperationException) { stale = true; }
                    Require(stale, "Previous format lease still describes a resource.");
                    evidence.SetAttributeValue("staleLeaseRejected", stale);
                }
                var item = new XElement("generation", new XAttribute("value", generation), new XAttribute("lease", lease),
                    new XAttribute("format", format), new XAttribute("dxgi", dxgi));
                var targets = ColorSlots.Select(slot =>
                {
                    var target = ((RTHandle)Call("Get", lease, slot)).rt;
                    var descriptor = (DlssRRResourceDesc)Call("Describe", lease, slot, 0);
                    Require(target.IsCreated() && target.graphicsFormat == format && target.width == size.x && target.height == size.y &&
                        descriptor.Semantic == slot && descriptor.ResourceGeneration == generation && descriptor.DxgiFormat == dxgi &&
                        descriptor.Width == size.x && descriptor.Height == size.y && descriptor.NativeResource != IntPtr.Zero &&
                        descriptor.NativeResource == target.GetNativeTexturePtr(), "Color descriptor does not identify the actual D3D12 texture.");
                    return target;
                }).ToArray();
                using var cmd = new CommandBuffer { name = "RR pinned color format control" };
                cmd.SetRenderTarget(targets[0]);
                cmd.ClearRenderTarget(false, true, new Color(.5f, .25f, .125f, 1f));
                foreach (var target in targets.Skip(1)) cmd.CopyTexture(targets[0], target);
                Graphics.ExecuteCommandBuffer(cmd);
                var requests = targets.Select(target => AsyncGPUReadback.Request(target)).ToArray();
                bool rejected = !isPacked && !Acquire(packed, out var denied) && denied == 0;
                for (int i = 0; i < requests.Length; ++i) requests[i].WaitForCompletion();
                finished = requests.All(request => request.done && !request.hasError);
                Require(finished && (isPacked || rejected), "A format-only change must not replace an unpublished pinned lease.");
                if (!isPacked) evidence.SetAttributeValue("formatRejectedWhilePinned", rejected);
                ulong pixel = isPacked ? 0x601A0380ul : 0x3C00300034003800ul;
                int stride = isPacked ? 4 : 8;
                using var sha = SHA256.Create();
                for (int i = 0; i < requests.Length; ++i)
                {
                    var bytes = requests[i].GetData<byte>().ToArray();
                    Require(bytes.Length == size.x * size.y * stride, "Unexpected pinned readback size.");
                    for (int b = 0; b < bytes.Length; ++b)
                        Require(bytes[b] == (byte)(pixel >> (8 * (b % stride))), "Incorrect D3D12 clear/copy data after format selection.");
                    item.Add(SaveColorReadback(isPacked ? "Lease-Packed" : "Lease-FP16", ColorSlots[i], dxgi, bytes, sha));
                }
                item.SetAttributeValue("matchedPixelsPerSlot", size.x * size.y);
                item.SetAttributeValue("readbackCompleted", finished);
                evidence.Add(item);
                previousGeneration = generation;
                previousLease = lease;
            }
            finally
            {
                if (finished) Call("ReturnUnpublishedNativeLease", lease, generation);
            }
        }
        return evidence;
    }

    static IEnumerator<object> CaptureColorFormatChange(ulong deviceGeneration, Camera camera, DlssRRCameraBinding binding,
        HDRenderPipelineAsset asset)
    {
        const BindingFlags hooks = BindingFlags.Static | BindingFlags.NonPublic;
        var hdrp = typeof(HDRenderPipeline).Assembly;
        var type = hdrp.GetType("UnityEngine.Rendering.HighDefinition.RRGuideCapture", true);
        var fields = new[] { "ProductionBatchWitnessCamera", "ProductionBatchWitness", "ProductionFallbackWitnessCamera",
            "ProductionReadback", "BeforePostOperands" }.Select(name => type.GetField(name, hooks)).ToArray();
        Require(fields.All(field => field != null && field.GetValue(null) == null), "Format control requires exclusive Guide hooks.");
        int id = camera.GetInstanceID();
        var size = new Vector2Int(s_Target.width, s_Target.height);
        var path = Path.Combine(s_Dir, "ColorFormat.xml");
        var evidence = new XElement("color-format-control", new XAttribute("result", "Incomplete"), new XAttribute("scene", Scene),
            new XAttribute("camera", camera.name), new XAttribute("cameraId", id), new XAttribute("deviceGeneration", deviceGeneration));
        evidence.Save(path);
        var backend = new GuideControlBackend(deviceGeneration);
        using var service = new DLSSRRRuntimeService(backend) { RequestedQuality = DlssRRQualityMode.DLAA };
        service.Register();
        binding.Rebind();
        Require(binding.CertifyContent(Array.Empty<ulong>()), "Signed content could not be certified for the format control.");
        Require(service.QuerySupport(out var code, out var reason), $"SDK support: {code} {reason}");
        service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
        var raw = new Dictionary<GuideSlot, byte[]>();
        var operands = Array.Empty<GraphicsFormat>();
        int candidates = 0, observedOperands = 0;
        string readError = null;
        DlssRRFrameSubmission frame = default;
        DlssRRViewportDesc view = default;
        try
        {
            fields[0].SetValue(null, camera);
            fields[1].SetValue(null, (Action<HDCamera, DlssRRViewportDesc, DlssRRFrameSubmission>)((hd, viewport, candidate) =>
            {
                if (hd.camera != camera) return;
                ++candidates;
                frame = candidate;
                view = viewport;
            }));
            fields[2].SetValue(null, camera);
            fields[3].SetValue(null, (Action<GuideSlot, AsyncGPUReadbackRequest>)((slot, result) =>
            {
                if (!ColorSlots.Contains(slot)) return;
                if (result.hasError || result.width != size.x || result.height != size.y || raw.ContainsKey(slot))
                    readError = $"Invalid format readback: {slot}";
                else raw.Add(slot, result.GetData<byte>().ToArray());
            }));
            fields[4].SetValue(null, (Action<Texture, Texture, Texture, Texture>)((input, fallback, output, post) =>
            {
                ++observedOperands;
                operands = new[] { input.graphicsFormat, fallback.graphicsFormat, output.graphicsFormat, post.graphicsFormat };
            }));
            ulong generation = 0;
            RenderPipeline previous = null;
            DlssRRResourceDesc previousInput = default;
            foreach (var format in new[] { RenderPipelineSettings.ColorBufferFormat.R16G16B16A16, RenderPipelineSettings.ColorBufferFormat.R11G11B10 })
            {
                bool packed = format == RenderPipelineSettings.ColorBufferFormat.R11G11B10;
                if (packed)
                {
                    var settings = asset.currentPlatformRenderPipelineSettings;
                    settings.colorBufferFormat = format;
                    asset.currentPlatformRenderPipelineSettings = settings;
                    yield return null;
                }
                raw.Clear();
                candidates = observedOperands = 0;
                service.RequestRetry(id);
                int unityFrame = Time.frameCount;
                RenderEligibleProductionCamera(camera);
                AsyncGPUReadback.WaitAllRequests();
                Require(readError == null, readError);
                RequireAllocationInactive(service, id);
                Require(RenderPipelineManager.currentPipeline is HDRenderPipeline && (!packed || !ReferenceEquals(previous, RenderPipelineManager.currentPipeline)) &&
                    candidates == 1 && observedOperands == 1 && operands.All(value => value == (GraphicsFormat)format) &&
                    view.ViewportId == unchecked((uint)id) && frame.FrameIndex == unityFrame && view.InputWidth == size.x && view.InputHeight == size.y &&
                    view.OutputWidth == size.x && view.OutputHeight == size.y && raw.Count == ColorSlots.Length && backend.SubmissionAttempts == 0,
                    "Format control did not capture the same signed camera and a fresh pipeline in the selected format.");
                uint dxgi = packed ? 26u : 10u;
                ulong next = frame.RrOutput.ResourceGeneration;
                Require(next > generation, "Expected a fresh generation on the signed camera.");
                var descriptors = frame.Resources.Concat(new[] { frame.FallbackColor, frame.RrOutput }).ToArray();
                var receipt = new XElement("camera-frame", new XAttribute("cameraRender", s_Frames), new XAttribute("unityFrame", unityFrame),
                    new XAttribute("format", (GraphicsFormat)format), new XAttribute("generation", next),
                    new XAttribute("width", size.x), new XAttribute("height", size.y), new XAttribute("viewport", view.ViewportId),
                    new XAttribute("pipelineRebuilt", packed));
                var validate = typeof(DlssRRFrameSubmission).GetMethod("MatchesResourceTopology", ProbeFields);
                var dimensions = new object[] { view.InputWidth, view.InputHeight, view.OutputWidth, view.OutputHeight };
                Require((bool)validate.Invoke(frame, dimensions), "Current color topology was rejected.");
                if (packed)
                {
                    var stale = frame.Resources.Select(resource => resource.Semantic == GuideSlot.InputColor ? previousInput : resource).ToArray();
                    var mixed = new DlssRRFrameSubmission(frame.ViewportId, frame.FrameIndex, frame.PreExposure, frame.ExposureScale,
                        frame.Constants, stale, frame.FallbackColor, frame.RrOutput);
                    Require(!(bool)validate.Invoke(mixed, dimensions), "Old FP16 descriptor accepted in the packed generation.");
                    receipt.SetAttributeValue("staleDescriptorRejected", true);
                }
                using var sha = SHA256.Create();
                foreach (var slot in ColorSlots)
                {
                    var descriptor = descriptors.Single(value => value.Semantic == slot);
                    var bytes = raw[slot];
                    Require(descriptor.ResourceGeneration == next && descriptor.DxgiFormat == dxgi && descriptor.Width == size.x &&
                        descriptor.Height == size.y && descriptor.NativeResource != IntPtr.Zero && bytes.Length == size.x * size.y * (packed ? 4 : 8) &&
                        bytes.Any(value => value != 0), $"Invalid actual color resource or readback: {slot}.");
                    receipt.Add(SaveColorReadback(packed ? "Packed" : "FP16", slot, dxgi, bytes, sha));
                }
                Require(raw[GuideSlot.FallbackColor].SequenceEqual(raw[GuideSlot.OutputColor]), "Fallback was not copied to the actual output.");
                previousInput = descriptors.Single(value => value.Semantic == GuideSlot.InputColor);
                generation = next;
                previous = RenderPipelineManager.currentPipeline;
                evidence.Add(receipt);
                evidence.Save(path);
            }
            evidence.Add(VerifyColorLease(hdrp, size));
            evidence.SetAttributeValue("submissionAttempts", backend.SubmissionAttempts);
            evidence.SetAttributeValue("evaluate", s_RenderLedger.EvaluateCalls);
            evidence.SetAttributeValue("result", "Completed");
            evidence.Save(path);
        }
        finally
        {
            foreach (var field in fields) field.SetValue(null, null);
        }
    }

    static IEnumerator<object> CaptureMixedStackLit(ulong deviceGeneration, Camera camera, DlssRRCameraBinding binding)
    {
        const int layer = 28;
        const string graph = "Assets/RRStack.shadergraph";
        const string unsupported = "Dynamic StackLit slot lacks a supported opaque ForwardOnly RRStackLitGuide";
        Require(!FindObjectsOfType<Renderer>().Any(r => r.gameObject.layer == layer), "Mixed Guide fixture needs its own layer.");
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(graph);
        Require(shader && shader.isSupported && !ShaderUtil.ShaderHasError(shader), "Import the original StackLit fixture graph into the isolated project.");
        var stack = new Material(shader);
        var lit = new Material(Shader.Find("HDRP/Lit"));
        var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
        var originalProfile = binding.profile;
        var data = camera.GetComponent<HDAdditionalCameraData>();
        var settings = data.renderingPathCustomFrameSettings;
        var overrides = data.renderingPathCustomFrameSettingsOverrideMask;
        var aa = data.antialiasing;
        var mask = camera.cullingMask;
        var projection = (camera.orthographic, camera.orthographicSize, camera.nearClipPlane, camera.farClipPlane);
        const BindingFlags hooks = BindingFlags.Static | BindingFlags.NonPublic;
        const string ns = "UnityEngine.Rendering.HighDefinition.";
        var hdrp = typeof(HDRenderPipeline).Assembly;
        var type = hdrp.GetType(ns + "RRGuideCapture", true);
        var coverageHook = hdrp.GetType(ns + "RRPreflight", true).GetField("CoverageObserved", hooks);
        var observedHook = type.GetField("ProductionObserved", hooks);
        var rawHook = type.GetField("ProductionReadback", hooks);
        var maskHook = type.GetField("ProductionCoverage", hooks);
        var sourceHook = type.GetField("ProductionReference", hooks);
        var fields = new[] { coverageHook, observedHook, rawHook, maskHook, sourceHook };
        Require(fields.All(f => f != null && f.GetValue(null) == null), "Mixed Guide fixture has conflicting hooks.");
        var raw = new Dictionary<string, byte[]>();
        var surfaceSlots = new[] { GuideSlot.Depth, GuideSlot.Albedo, GuideSlot.SpecularAlbedo, GuideSlot.NormalRoughness };
        object observed = null;
        DlssRRGuideCoverageReport report = default;
        int reports = 0;
        bool readError = false;
        void Read(string name, AsyncGPUReadbackRequest request)
        {
            if (request.hasError || raw.ContainsKey(name)) readError = true;
            else raw.Add(name, request.GetData<byte>().ToArray());
        }
        GameObject Cube(float z, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.layer = layer;
            go.transform.SetParent(camera.transform, false);
            go.transform.localPosition = new Vector3(0, 0, z);
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }
        GameObject back = null, front = null;
        int id = camera.GetInstanceID();
        var backend = new GuideControlBackend(deviceGeneration);
        using var service = new DLSSRRRuntimeService(backend) { RequestedQuality = DlssRRQualityMode.DLAA };
        service.Register();
        try
        {
            binding.InvalidateContent();
            camera.cullingMask = 1 << layer;
            camera.orthographic = true;
            camera.orthographicSize = 2;
            camera.nearClipPlane = .3f;
            camera.farClipPlane = 20f;
            data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
            foreach (var field in new[] { FrameSettingsField.SubsurfaceScattering, FrameSettingsField.TransparentObjects,
                FrameSettingsField.Antialiasing, FrameSettingsField.Dithering, FrameSettingsField.Bloom, FrameSettingsField.DepthOfField })
            {
                data.renderingPathCustomFrameSettings.SetEnabled(field, false);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
            }
            lit.SetColor("_BaseColor", new Color(.12f, .27f, .61f, 1));
            Require(HDMaterial.ValidateMaterial(lit), "Could not create the Deferred Lit reference.");
            back = Cube(6, new Vector3(4, 3, .1f), lit);
            front = Cube(2, new Vector3(1.2f, 1.2f, .1f), stack);
            profile.certified = profile.specularHitDistanceExpected = true;
            profile.profileId = 294;
            profile.version = 1;
            profile.producerVersion = originalProfile.producerVersion;
            binding.profile = profile;
            Require(service.QuerySupport(out var code, out var reason), $"SDK support: {code} {reason}");
            service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
            coverageHook.SetValue(null, (Action<int, DlssRRGuideCoverageReport>)((cameraId, value) =>
            { if (cameraId == id) { report = value; ++reports; } }));
            observedHook.SetValue(null, (Action<HDCamera, object>)((hd, value) => { if (hd.camera == camera) observed = value; }));
            rawHook.SetValue(null, (Action<GuideSlot, AsyncGPUReadbackRequest>)((slot, request) =>
            { if (surfaceSlots.Contains(slot)) Read(slot.ToString(), request); }));
            maskHook.SetValue(null, (Action<GuideSlot, AsyncGPUReadbackRequest>)((slot, request) =>
            { if (slot == GuideSlot.Albedo) Read("coverage", request); }));
            sourceHook.SetValue(null, (Action<string, AsyncGPUReadbackRequest>)((name, request) =>
            { if (name == "stencil") Read(name, request); }));
            int w = s_Target.width, h = s_Target.height, pixels = w * h;
            float expectedDepth = GL.GetGPUProjectionMatrix(camera.projectionMatrix, true).MultiplyPoint(new Vector3(0, 0, -1.95f)).z;
            var archive = new XElement("mixed-stacklit", new XAttribute("scene", Scene), new XAttribute("camera", camera.name),
                new XAttribute("width", w), new XAttribute("height", h), new XAttribute("expectedNearDepth", expectedDepth),
                new XAttribute("result", "Incomplete"), new XAttribute("evaluate", 0));
            string path = Path.Combine(s_Dir, "StackLit.xml");
            archive.Save(path);
            foreach (var (label, visible, pass, classification) in new[] {
                ("deferred", false, true, DlssRRRenderableClass.StackLit),
                ("disabled", true, false, DlssRRRenderableClass.StackLit),
                ("mislabeled", true, true, DlssRRRenderableClass.DeferredLit),
                ("mixed", true, true, DlssRRRenderableClass.StackLit) })
            {
                yield return null;
                binding.InvalidateContent();
                profile.supportedClasses = DlssRRRenderableClass.DeferredLit | (visible ? DlssRRRenderableClass.StackLit : 0);
                binding.Rebind();
                front.SetActive(visible);
                stack.SetShaderPassEnabled("RRStackLitGuide", pass);
                stack.SetShaderPassEnabled("MotionVectors", true);
                Require(service.RegisterDynamic(id, 1, back.GetComponent<Renderer>(), 0, DlssRRRenderableClass.DeferredLit, true) &&
                    (!visible || service.RegisterDynamic(id, 2, front.GetComponent<Renderer>(), 0, classification, true)), "Mixed Guide slots were not inventoried.");
                bool certified = binding.CertifyContent(visible ? new[] { 1UL, 2UL } : new[] { 1UL });
                bool expected = label == "deferred" || label == "mixed";
                Require(certified == expected, $"Unexpected certification for {label}: " +
                    (service.TryGetCoverageProfile(id, out _, out _, out var failure) ? "valid" : failure));
                raw.Clear(); observed = null; reports = 0;
                service.RequestRetry(id);
                int frame = Time.frameCount;
                RenderEligibleProductionCamera(camera);
                AsyncGPUReadback.WaitAllRequests();
                RequireAllocationInactive(service, id);
                Require(!readError && reports == 1 && report.FrameIndex == (uint)frame && backend.SubmissionAttempts == 0 &&
                    HDCamera.GetOrCreate(camera).frameSettings.litShaderMode == LitShaderMode.Deferred, "Mixed Guide receipt did not match its Deferred camera frame.");
                uint scheduled = observed == null ? 0 : Convert.ToUInt32(type.GetProperty("scheduled", ProbeFields).GetValue(observed));
                var row = new XElement("sample", new XAttribute("name", label), new XAttribute("frame", frame), new XAttribute("cameraRender", s_Frames),
                    new XAttribute("certified", certified), new XAttribute("failureCode", report.FailureCode), new XAttribute("reason", report.FailureReason),
                    new XAttribute("required", report.RequiredProducerMask), new XAttribute("ready", report.ReadyProducerMask), new XAttribute("scheduled", scheduled));
                archive.Add(row);
                archive.Save(path);
                uint required = label == "mixed" ? 0xCFu : 0x4Fu;
                Require(expected ? report.FailureCode == 0 && report.RequiredProducerMask == required && report.ReadyProducerMask == required &&
                    scheduled == required && raw.Count == 6 : report.FailureCode != 0 && report.FailureReason == unsupported && scheduled == 0 && raw.Count == 0,
                    $"Incorrect mixed Guide Report or readback count for {label}: {report.FailureReason}");
                using var sha = SHA256.Create();
                foreach (var (name, bytes) in raw)
                {
                    Require(bytes.Length == pixels * (name == "Albedo" || name == "SpecularAlbedo" || name == "NormalRoughness" ? 8 : 4), $"Wrong {name} size.");
                    string file = label + "-" + name + ".raw";
                    File.WriteAllBytes(Path.Combine(s_Dir, file), bytes);
                    row.Add(new XElement("readback", new XAttribute("file", file), new XAttribute("bytes", bytes.Length),
                        new XAttribute("sha256", BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant())));
                }
                archive.Save(path);
            }
            archive.SetAttributeValue("result", "Completed");
            archive.Save(path);
        }
        finally
        {
            foreach (var field in fields) field.SetValue(null, null);
            binding.InvalidateContent();
            if (front) front.SetActive(false);
            if (back) back.SetActive(false);
            camera.cullingMask = mask;
            (camera.orthographic, camera.orthographicSize, camera.nearClipPlane, camera.farClipPlane) = projection;
            data.renderingPathCustomFrameSettings = settings;
            data.renderingPathCustomFrameSettingsOverrideMask = overrides;
            data.antialiasing = aa;
            binding.profile = originalProfile;
            binding.Rebind();
            Destroy(back); Destroy(front); Destroy(lit); Destroy(stack); Destroy(profile);
        }
    }

    static IEnumerator<object> CaptureRefractionRejection(ulong deviceGeneration, Camera camera, DlssRRCameraBinding binding)
    {
        const int layer = 28;
        const string rejectedReason = "Dynamic HDRP refraction lacks a supported RR guide contract";
        Require(!FindObjectsOfType<Renderer>().Any(r => r.gameObject.layer == layer), "Refraction fixture layer must not contain scene renderers.");
        const BindingFlags hooks = BindingFlags.Static | BindingFlags.NonPublic;
        const string ns = "UnityEngine.Rendering.HighDefinition.";
        var hdrp = typeof(HDRenderPipeline).Assembly;
        var preflight = hdrp.GetType(ns + "RRPreflight", true).GetField("CoverageObserved", hooks);
        var capture = hdrp.GetType(ns + "RRGuideCapture", true).GetField("ProductionObserved", hooks);
        var branchType = hdrp.GetType(ns + "RRBranchProbe", true);
        var branchHook = branchType.GetField("current", hooks);
        Require(new[] { preflight, capture, branchHook }.All(field => field != null && field.GetValue(null) == null),
            "Refraction fixture requires exclusive observation hooks.");
        int id = camera.GetInstanceID(), originalMask = camera.cullingMask;
        var data = camera.GetComponent<HDAdditionalCameraData>();
        var originalSettings = data.renderingPathCustomFrameSettings;
        var originalOverrides = data.renderingPathCustomFrameSettingsOverrideMask;
        var originalAa = data.antialiasing;
        var originalProfile = binding.profile;
        var profile = ScriptableObject.CreateInstance<DlssRRContentProfile>();
        var glass = new Material(Shader.Find("HDRP/Lit"));
        var background = new Material(glass);
        var pattern = new Texture2D(32, 16, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point };
        GameObject pane = null, backdrop = null;
        DlssRRGuideCoverageReport report = default;
        int reports = 0, captures = 0;
        void Observe(int cameraId, DlssRRGuideCoverageReport value)
        {
            if (cameraId != id) return;
            ++reports;
            report = value;
        }
        void Capture(HDCamera hd, object value)
        {
            if (hd.camera == camera) ++captures;
        }
        void Set(FrameSettingsField field, bool enabled)
        {
            data.renderingPathCustomFrameSettings.SetEnabled(field, enabled);
            data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
        }
        GameObject Shape(PrimitiveType primitive, float depth, Vector3 scale, Material material)
        {
            var go = GameObject.CreatePrimitive(primitive);
            go.layer = layer;
            go.transform.SetParent(camera.transform, false);
            go.transform.localPosition = new Vector3(0, 0, depth);
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }

        var backend = new GuideControlBackend(deviceGeneration);
        using var service = new DLSSRRRuntimeService(backend) { RequestedQuality = DlssRRQualityMode.DLAA };
        service.Register();
        try
        {
            binding.InvalidateContent();
            camera.cullingMask = 1 << layer;
            data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
            foreach (var field in new[] { FrameSettingsField.Antialiasing, FrameSettingsField.Dithering, FrameSettingsField.Bloom,
                         FrameSettingsField.FilmGrain, FrameSettingsField.LowResTransparent, FrameSettingsField.Distortion,
                         FrameSettingsField.DepthOfField, FrameSettingsField.MotionBlur, FrameSettingsField.SubsurfaceScattering }) Set(field, false);
            Set(FrameSettingsField.TransparentObjects, true);
            Set(FrameSettingsField.OpaqueObjects, true);
            Set(FrameSettingsField.Refraction, true);
            for (int y = 0; y < pattern.height; ++y)
                for (int x = 0; x < pattern.width; ++x)
                    pattern.SetPixel(x, y, (x + y) % 2 == 0 ? new Color(1, .05f, .025f) : new Color(.025f, .8f, 1));
            pattern.Apply(false);
            background.SetColor("_BaseColor", Color.black);
            background.SetTexture("_EmissiveColorMap", pattern);
            background.SetColor("_EmissiveColor", Color.white * 4f);
            Require(HDMaterial.ValidateMaterial(background), "Invalid HDRP patterned background material.");
            HDMaterial.SetSurfaceType(glass, true);
            HDMaterial.SetRenderingPass(glass, HDMaterial.RenderingPass.Default);
            glass.SetColor("_BaseColor", new Color(1, 1, 1, .05f));
            glass.SetFloat("_Smoothness", .95f);
            glass.SetFloat("_Ior", 1.6f);
            glass.SetFloat("_Thickness", .65f);
            backdrop = Shape(PrimitiveType.Quad, 5f, new Vector3(10, 6, 1), background);
            pane = Shape(PrimitiveType.Sphere, 2.5f, Vector3.one, glass);
            var backgroundRenderer = backdrop.GetComponent<Renderer>();
            var glassRenderer = pane.GetComponent<Renderer>();
            profile.profileId = 293;
            profile.version = 1;
            profile.producerVersion = originalProfile.producerVersion;
            profile.certified = profile.specularHitDistanceExpected = true;
            profile.supportedClasses = DlssRRRenderableClass.DeferredLit | DlssRRRenderableClass.Transparent;
            profile.transparencyPolicy = DlssRRTransparencyPolicy.ColorBeforeTransparency;
            binding.profile = profile;
            binding.Rebind();
            Require(service.QuerySupport(out var code, out var reason), $"SDK support: {code} {reason}");
            service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
            preflight.SetValue(null, (Action<int, DlssRRGuideCoverageReport>)Observe);
            capture.SetValue(null, (Action<HDCamera, object>)Capture);
            var rows = new XElement("refraction-control", new XAttribute("scene", Scene), new XAttribute("camera", camera.name),
                new XAttribute("fixtureProfile", profile.profileId), new XAttribute("width", s_Target.width), new XAttribute("height", s_Target.height),
                new XAttribute("result", "Incomplete"), new XAttribute("evaluate", 0));
            string path = Path.Combine(s_Dir, "Refraction.xml");
            rows.Save(path);
            foreach (var (name, model, refraction) in new[] { ("plain", 0f, true), ("sphere-disabled", 2f, false),
                         ("sphere-enabled", 2f, true), ("plain-restored", 0f, true) })
            {
                yield return null;
                binding.InvalidateContent();
                Set(FrameSettingsField.Refraction, refraction);
                glass.SetFloat("_RefractionModel", model);
                Require(HDMaterial.ValidateMaterial(glass) && glass.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") &&
                    glass.IsKeywordEnabled("_REFRACTION_SPHERE") == (model != 0), "HDRP did not select the expected transparent shader variant.");
                Require(service.RegisterDynamic(id, 1, backgroundRenderer, 0, DlssRRRenderableClass.DeferredLit, true) &&
                    service.RegisterDynamic(id, 2, glassRenderer, 0, DlssRRRenderableClass.Transparent, true), "Refraction fixture inventory could not be registered.");
                bool certified = binding.CertifyContent(new[] { 1UL, 2UL });
                Require(certified == (model == 0), "Incorrect refraction certification result.");
                service.RequestRetry(id);
                reports = captures = 0;
                var probe = CreateBranchProbes(branchType, camera, false);
                branchHook.SetValue(null, probe);
                int frame = Time.frameCount;
                RenderEligibleProductionCamera(camera);
                var read = AsyncGPUReadback.Request(s_Target);
                read.WaitForCompletion();
                Require(!read.hasError && reports == 1 && report.FrameIndex == (uint)frame &&
                    HDCamera.GetOrCreate(camera).frameSettings.IsEnabled(FrameSettingsField.Refraction) == refraction,
                    "Missing same-frame GPU refraction control or CoverageReport.");
                RequireAllocationInactive(service, id);
                var state = service.GetCameraSnapshot(id);
                var rtr = RecordBranchProbes(probe, "Classic", s_Frames, frame).Element("RTR");
                Require(backend.SubmissionAttempts == 0 && (int)rtr.Attribute("dispatches") == 1 && (int)rtr.Attribute("denoiseCalls") == 1,
                    "Refraction control did not render Classic RTR or attempted Native work.");
                Require(model == 0 ? report.FailureCode == 0 && captures == 1 && report.ReadyProducerMask == report.RequiredProducerMask :
                    report.FailureCode != 0 && report.ReadyProducerMask == 0 && report.FailureReason == rejectedReason &&
                    state.FailureReason == rejectedReason && captures == 0, "Unsupported refraction did not reject before Guide capture.");
                var bytes = read.GetData<byte>().ToArray();
                using var hash = SHA256.Create();
                using (var file = new FileStream(Path.Combine(s_Dir, name + ".rgba8"), FileMode.CreateNew))
                    file.Write(bytes, 0, bytes.Length);
                rows.Add(new XElement("sample", new XAttribute("name", name), new XAttribute("frame", frame), new XAttribute("cameraRender", s_Frames),
                    new XAttribute("refractionFrameSetting", refraction), new XAttribute("sphereKeyword", model != 0), new XAttribute("certified", certified),
                    new XAttribute("captures", captures), new XAttribute("required", report.RequiredProducerMask), new XAttribute("ready", report.ReadyProducerMask),
                    new XAttribute("failureCode", report.FailureCode), new XAttribute("reason", state.FailureReason ?? string.Empty),
                    new XAttribute("active", state.ActiveMode), new XAttribute("outcome", state.LastExecutionOutcome),
                    new XAttribute("sha256", BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant()), rtr));
                rows.Save(path);
            }
            rows.SetAttributeValue("result", "Completed");
            rows.SetAttributeValue("submissionAttempts", backend.SubmissionAttempts);
            rows.Save(path);
        }
        finally
        {
            preflight.SetValue(null, null);
            capture.SetValue(null, null);
            branchHook.SetValue(null, null);
            binding.InvalidateContent();
            if (pane) pane.SetActive(false);
            if (backdrop) backdrop.SetActive(false);
            camera.cullingMask = originalMask;
            data.renderingPathCustomFrameSettings = originalSettings;
            data.renderingPathCustomFrameSettingsOverrideMask = originalOverrides;
            data.antialiasing = originalAa;
            binding.profile = originalProfile;
            binding.Rebind();
            Destroy(pane);
            Destroy(backdrop);
            Destroy(glass);
            Destroy(background);
            Destroy(pattern);
            Destroy(profile);
        }
    }

    static IEnumerator<object> CaptureSignedGuides(ulong deviceGeneration, Camera camera, DlssRRCameraBinding binding)
    {
        const BindingFlags hooks = BindingFlags.Static | BindingFlags.NonPublic;
        var hdrp = typeof(HDRenderPipeline).Assembly;
        const string ns = "UnityEngine.Rendering.HighDefinition.";
        var captureType = hdrp.GetType(ns + "RRGuideCapture", true);
        var preflightType = hdrp.GetType(ns + "RRPreflight", true);
        var branchType = hdrp.GetType(ns + "RRBranchProbe", true);
        var coverageHook = preflightType.GetField("CoverageObserved", hooks);
        var exposureHook = preflightType.GetField("ExposureObserved", hooks);
        var observedHook = captureType.GetField("ProductionObserved", hooks);
        var rawHook = captureType.GetField("ProductionReadback", hooks);
        var maskHook = captureType.GetField("ProductionCoverage", hooks);
        var referenceHook = captureType.GetField("ProductionReference", hooks);
        var branchHook = branchType.GetField("current", hooks);
        var fields = new[] { coverageHook, exposureHook, observedHook, rawHook, maskHook, referenceHook, branchHook };
        Require(fields.All(field => field != null && field.GetValue(null) == null), "Signed Guide control requires exclusive production readback hooks.");

        int id = camera.GetInstanceID();
        var backend = new GuideControlBackend(deviceGeneration);
        using var service = new DLSSRRRuntimeService(backend) { RequestedQuality = DlssRRQualityMode.DLAA };
        service.Register();
        binding.Rebind();
        Require(binding.CertifyContent(Array.Empty<ulong>()), "Signed static content could not be certified.");
        Require(service.QuerySupport(out var supportCode, out var supportReason), $"SDK support: {supportCode} {supportReason}");
        service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
        var path = Path.Combine(s_Dir, "SignedGuide.xml");
        var evidence = new XElement("signed-guide-control", new XAttribute("scene", Scene), new XAttribute("camera", camera.name),
            new XAttribute("cameraId", id), new XAttribute("deviceGeneration", deviceGeneration), new XAttribute("evaluate", 0),
            new XAttribute("result", "Incomplete"));
        evidence.Save(path);
        var raw = new Dictionary<GuideSlot, byte[]>();
        var masks = new Dictionary<GuideSlot, uint[]>();
        var references = new Dictionary<string, byte[]>();
        var referenceSizes = new Dictionary<string, Vector2Int>();
        string readError = null;
        int coverages = 0, captures = 0, observedFrame = 0, exposureCalls = 0;
        object observed = null;
        float preExposure = 0f, exposureScale = 0f;
        bool exposureResolved = false;
        DlssRRGuideCoverageReport report = default;
        var guideSlots = new[] { GuideSlot.Depth, GuideSlot.MotionVectors, GuideSlot.Albedo, GuideSlot.SpecularAlbedo,
            GuideSlot.NormalRoughness, GuideSlot.SpecularHitDistance, GuideSlot.ColorBeforeTransparency, GuideSlot.SubsurfaceScattering, GuideSlot.InputColor };
        var maskSlots = new[] { GuideSlot.MotionVectors, GuideSlot.Albedo, GuideSlot.SpecularHitDistance, GuideSlot.ColorBeforeTransparency,
            GuideSlot.SubsurfaceScattering, GuideSlot.InputColor };

        void ObserveCoverage(int cameraId, DlssRRGuideCoverageReport value)
        {
            if (cameraId != id) return;
            ++coverages;
            report = value;
        }
        void ObserveExposure(int cameraId, float multiplier, float scale, bool resolved, bool reset)
        {
            if (cameraId != id) return;
            ++exposureCalls;
            preExposure = multiplier;
            exposureScale = scale;
            exposureResolved = resolved;
        }
        void ObserveCapture(HDCamera hd, object capture)
        {
            if (hd.camera != camera) return;
            ++captures;
            observed = capture;
            observedFrame = Time.frameCount;
        }
        void Read<TKey, T>(Dictionary<TKey, T[]> destination, TKey key, AsyncGPUReadbackRequest request) where T : struct
        {
            if (request.hasError || destination.ContainsKey(key)) readError = $"Guide GPU readback failed or repeated: {key}";
            else destination.Add(key, request.GetData<T>().ToArray());
        }
        XElement RenderWitness(string name)
        {
            coverages = captures = exposureCalls = observedFrame = 0;
            observed = null;
            var branch = CreateBranchProbes(branchType, camera, false);
            branchHook.SetValue(null, branch);
            service.RequestRetry(id);
            int frame = Time.frameCount;
            RenderEligibleProductionCamera(camera);
            AsyncGPUReadback.WaitAllRequests();
            Require(readError == null, readError);
            var branches = RecordBranchProbes(branch, "Classic", s_Frames, frame);
            var rtr = branches.Element("RTR");
            var state = service.GetCameraSnapshot(id);
            RequireAllocationInactive(service, id);
            Require(backend.SubmissionAttempts == 0 && state.LastCompletedFrame == 0 && coverages == 1 && report.FrameIndex == (uint)frame &&
                (int)rtr.Attribute("dispatches") == 1 && (int)rtr.Attribute("denoiseCalls") == 1,
                "Expected one current camera CoverageReport, no Native submission and Classic RTR denoising.");
            return new XElement(name, new XAttribute("cameraRender", s_Frames), new XAttribute("unityFrame", frame),
                new XAttribute("captureCalls", captures), new XAttribute("profile", report.ProfileId), new XAttribute("version", report.ProfileVersion),
                new XAttribute("visible", report.VisibleClasses), new XAttribute("unsupported", report.UnsupportedClasses),
                new XAttribute("unknown", report.UnknownRendererCount), new XAttribute("unsupportedMaterials", report.UnsupportedMaterialCount),
                new XAttribute("required", report.RequiredProducerMask), new XAttribute("ready", report.ReadyProducerMask),
                new XAttribute("failureCode", report.FailureCode), new XAttribute("reason", state.FailureReason ?? string.Empty),
                new XAttribute("active", state.ActiveMode), new XAttribute("outcome", state.LastExecutionOutcome), branches);
        }

        try
        {
            coverageHook.SetValue(null, (Action<int, DlssRRGuideCoverageReport>)ObserveCoverage);
            exposureHook.SetValue(null, (Action<int, float, float, bool, bool>)ObserveExposure);
            observedHook.SetValue(null, (Action<HDCamera, object>)ObserveCapture);
            rawHook.SetValue(null, (Action<GuideSlot, AsyncGPUReadbackRequest>)((slot, read) => Read(raw, slot, read)));
            maskHook.SetValue(null, (Action<GuideSlot, AsyncGPUReadbackRequest>)((slot, read) => Read(masks, slot, read)));
            referenceHook.SetValue(null, (Action<string, AsyncGPUReadbackRequest>)((source, read) =>
            {
                Read(references, source, read);
                if (readError == null) referenceSizes.Add(source, new Vector2Int(read.width, read.height));
            }));

            var accepted = RenderWitness("accepted");
            evidence.Add(accepted);
            evidence.Save(path);
            const uint signedProducers = 0x5F;
            Require(report.ProfileId == binding.profile.profileId && report.ProfileVersion == binding.profile.version &&
                report.VisibleClasses == 0xB1 && report.UnsupportedClasses == 0 && report.UnknownRendererCount == 0 &&
                report.UnsupportedMaterialCount == 0 && report.FailureCode == 0 && string.IsNullOrEmpty(report.FailureReason) &&
                report.RequiredProducerMask == signedProducers && (report.ReadyProducerMask & signedProducers) == signedProducers &&
                captures == 1 && observed != null && observedFrame == report.FrameIndex &&
                (string)accepted.Attribute("reason") == "RR fallback copy/state restore not validated.",
                "The signed camera report and its production Guide capture did not pass on the same frame.");
            var scheduled = Convert.ToUInt32(captureType.GetProperty("scheduled", ProbeFields).GetValue(observed));
            Require(scheduled == signedProducers && raw.Keys.ToHashSet().SetEquals(guideSlots) && masks.Keys.ToHashSet().SetEquals(maskSlots),
                "The signed frame did not schedule and read back all nine guides and six masks.");
            var layout = captureType.GetProperty("Layout", ProbeFields).GetValue(observed);
            var layoutType = layout.GetType();
            var input = (Vector2Int)layoutType.GetField("input", ProbeFields).GetValue(layout);
            var output = (Vector2Int)layoutType.GetField("output", ProbeFields).GetValue(layout);
            Require(input == output && output == new Vector2Int(s_Target.width, s_Target.height) &&
                (bool)layoutType.GetField("sss", ProbeFields).GetValue(layout), "Unexpected signed layout or SSS route.");
            accepted.SetAttributeValue("width", input.x);
            accepted.SetAttributeValue("height", input.y);
            accepted.SetAttributeValue("scheduled", scheduled);
            Require(exposureCalls == 1 && exposureResolved && exposureScale == 1f && preExposure > 0 && !float.IsInfinity(preExposure) &&
                references.TryGetValue("exposureTexture", out var texel) && texel.Length == 8 &&
                BitConverter.ToInt32(texel, 0) == BitConverter.SingleToInt32Bits(preExposure),
                "The signed frame's frozen exposure does not equal the actual HDRP GPU texel.");
            accepted.SetAttributeValue("preExposure", preExposure);
            accepted.SetAttributeValue("exposureScale", exposureScale);
            var pipeline = (HDRenderPipeline)RenderPipelineManager.currentPipeline;
            var table = (Vector4[])typeof(HDRenderPipeline).GetField("m_SSSTransmissionTintsAndFresnel0", ProbeFields).GetValue(pipeline);
            int profiles = (int)typeof(HDRenderPipeline).GetField("m_SSSActiveDiffusionProfileCount", ProbeFields).GetValue(pipeline);
            object ReadProperty(string name) => captureType.GetProperty(name, ProbeFields).GetValue(observed);
            var view = (float[])ReadProperty("referencePixelToViewDirWS");
            Require(profiles > 0 && profiles <= table.Length && view?.Length == 16, "Missing same-frame material reference constants.");
            string Floats(IEnumerable<float> values) => string.Join(",", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
            accepted.Add(new XElement("referenceConstants", new XAttribute("activeProfiles", profiles),
                new XAttribute("fresnel0", Floats(table.Take(profiles).Select(p => p.w))), new XAttribute("view", Floats(view)),
                new XAttribute("color", layoutType.GetField("color", ProbeFields).GetValue(layout)),
                new XAttribute("g0", ReadProperty("referenceG0Format")), new XAttribute("g1", ReadProperty("referenceG1Format")),
                new XAttribute("g2", ReadProperty("referenceG2Format")), new XAttribute("hit", ReadProperty("referenceHitFormat")),
                new XAttribute("direction", ReadProperty("referenceDirectionFormat")), new XAttribute("depth", ReadProperty("sourceDepthFormat")),
                new XAttribute("motion", ReadProperty("sourceMotionFormat"))));
            int pixels = checked(input.x * input.y);
            using var sha = SHA256.Create();
            void Save(string name, byte[] bytes, string format, Vector2Int size)
            {
                using var file = new FileStream(Path.Combine(s_Dir, name), FileMode.CreateNew);
                file.Write(bytes, 0, bytes.Length);
                accepted.Add(new XElement("readback", new XAttribute("file", name), new XAttribute("format", format),
                    new XAttribute("width", size.x), new XAttribute("height", size.y), new XAttribute("bytes", bytes.Length),
                    new XAttribute("sha256", BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant())));
            }
            var layoutFormat = layoutType.GetMethod("Format", ProbeFields);
            foreach (var slot in guideSlots)
            {
                var format = slot == GuideSlot.Depth ? GraphicsFormat.R32_SFloat : (GraphicsFormat)layoutFormat.Invoke(layout, new object[] { slot });
                Require(raw[slot].Length == pixels * (int)GraphicsFormatUtility.GetBlockSize(format), $"Wrong full-frame GPU readback size for {slot}.");
                Save(slot + ".raw", raw[slot], format.ToString(), input);
            }
            foreach (var slot in maskSlots)
            {
                var mask = masks[slot];
                Require(mask.Length == pixels && mask.All(value => (value & 2) != 0 && value <= 7), $"Invalid or unwritten production mask: {slot}.");
                Save(slot + ".mask", mask.Select(value => (byte)value).ToArray(), "UInt8", input);
            }
            Require(masks[GuideSlot.Albedo].Any(value => value == 3), "No applicable material Guide pixel was recorded.");
            foreach (var source in references.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                Save(source.Key + ".source", source.Value, "SourceBytes", referenceSizes[source.Key]);
            evidence.Save(path);

            yield return null;
            binding.InvalidateContent();
            raw.Clear();
            masks.Clear();
            references.Clear();
            referenceSizes.Clear();
            var revoked = RenderWitness("revoked");
            const string uncertified = "RR camera content inventory missing or stale; owner certification required";
            Require((uint)accepted.Attribute("unityFrame") < report.FrameIndex && report.FailureCode != 0 && report.ReadyProducerMask == 0 &&
                report.UnknownRendererCount == uint.MaxValue && report.UnsupportedMaterialCount == uint.MaxValue &&
                report.FailureReason == uncertified && (string)revoked.Attribute("reason") == uncertified &&
                captures == 0 && raw.Count == 0 && masks.Count == 0 && references.Count == 0,
                "Revocation must keep Classic, with no Guide capture or Native work on the rejected frame.");
            evidence.Add(revoked);
            evidence.SetAttributeValue("submissionAttempts", backend.SubmissionAttempts);
            evidence.SetAttributeValue("result", "Completed");
            evidence.Save(path);
        }
        finally
        {
            foreach (var field in fields) field.SetValue(null, null);
        }
    }

    const int R5bWarmup = 6, R5bSamples = 4;

    sealed class R5bGuideWitness
    {
        readonly Type m_Type;
        readonly Camera m_Camera;
        readonly FieldInfo[] m_Hooks;
        readonly Dictionary<string, (byte[] raw, Vector2Int size)> m_Reads = new Dictionary<string, (byte[], Vector2Int)>();
        readonly Dictionary<string, byte[]> m_Chain = new Dictionary<string, byte[]>();
        DlssRRGuideCoverageReport m_Coverage;
        object m_Capture;
        Texture m_Post;
        int m_CoverageCalls, m_CaptureCalls, m_PostCalls, m_UberCalls, m_Admission, m_Frame;
        int[] m_Operands;

        internal R5bGuideWitness(Type captureType, Camera camera)
        {
            m_Type = captureType;
            m_Camera = camera;
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            m_Hooks = new[] { captureType.Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRPreflight", true).GetField("CoverageObserved", flags) }
                .Concat(new[] { "ProductionObserved", "ProductionReadback", "ProductionCoverage", "ProductionReference", "BeforePostOperands", "UberInput" }
                    .Select(name => captureType.GetField(name, flags))).ToArray();
        }

        internal void Attach(DlssRREditorRegistrationBackend backend, int frame, int admission)
        {
            Require(m_Hooks.All(hook => hook != null && hook.GetValue(null) == null) && backend.AllocationReadback == null,
                "Joined RR witness requires exclusive observers.");
            m_Reads.Clear();
            m_Chain.Clear();
            m_Capture = m_Post = null;
            m_CoverageCalls = m_CaptureCalls = m_PostCalls = m_UberCalls = 0;
            m_Frame = frame;
            m_Admission = admission;
            m_Hooks[0].SetValue(null, (Action<int, DlssRRGuideCoverageReport>)((id, value) =>
            {
                if (id != m_Camera.GetInstanceID()) return;
                ++m_CoverageCalls;
                m_Coverage = value;
            }));
            m_Hooks[1].SetValue(null, (Action<HDCamera, object>)((hd, capture) =>
            {
                if (hd.camera != m_Camera) return;
                ++m_CaptureCalls;
                m_Capture = capture;
            }));
            m_Hooks[2].SetValue(null, (Action<GuideSlot, AsyncGPUReadbackRequest>)((slot, request) => Record(slot + ".raw", request)));
            m_Hooks[3].SetValue(null, (Action<GuideSlot, AsyncGPUReadbackRequest>)((slot, request) => Record(slot + ".mask-u32", request)));
            m_Hooks[4].SetValue(null, (Action<string, AsyncGPUReadbackRequest>)((source, request) => Record(source + ".source", request)));
            m_Hooks[5].SetValue(null, (Action<Texture, Texture, Texture, Texture>)((input, fallback, output, post) =>
            {
                ++m_PostCalls;
                m_Post = post;
                m_Operands = new[] { input.GetInstanceID(), fallback.GetInstanceID(), output.GetInstanceID(), post.GetInstanceID() };
            }));
            m_Hooks[6].SetValue(null, (Action<int, Texture, Vector2Int, CommandBuffer>)((id, texture, viewport, commands) =>
            {
                if (id != m_Camera.GetInstanceID()) return;
                ++m_UberCalls;
                if (Time.frameCount == m_Frame && s_Frames == m_Admission && ReferenceEquals(texture, m_Post) &&
                    texture.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat && viewport == new Vector2Int(s_Target.width, s_Target.height))
                    commands.RequestAsyncReadback(texture, 0, 0, viewport.x, 0, viewport.y, 0, 1,
                        request => m_Chain.Add("UberInput", request.hasError ? null : request.GetData<byte>().ToArray()));
            }));
            backend.AllocationReadback = (name, bytes) => m_Chain.Add(name, bytes);
        }

        void Record(string name, AsyncGPUReadbackRequest request) =>
            m_Reads.Add(name, (request.hasError ? null : request.GetData<byte>().ToArray(), new Vector2Int(request.width, request.height)));

        internal void Detach(DlssRREditorRegistrationBackend backend)
        {
            foreach (var hook in m_Hooks) hook.SetValue(null, null);
            backend.AllocationReadback = null;
        }

        internal XElement Save(int admission, int frame, ulong device, ulong generation, int registration, int ticket,
            ulong target, ulong boundary, ulong completed, float exposure)
        {
            var expected = new[] { "HdrCompositeSource", "InputColor", "BeforeNative", "Fallback", "NativeOutput", "BeforePost", "UberInput" };
            var size = new Vector2Int(s_Target.width, s_Target.height);
            Require(admission == m_Admission && frame == m_Frame && m_CoverageCalls == 1 && m_CaptureCalls == 1 && m_Capture != null &&
                m_Coverage.FrameIndex == (uint)frame && m_Coverage.FailureCode == 0 && m_Coverage.VisibleClasses == 0xB1 &&
                m_Coverage.UnknownRendererCount == 0 && m_Coverage.UnsupportedMaterialCount == 0 && m_Coverage.UnsupportedClasses == 0 &&
                m_Coverage.RequiredProducerMask == 0x5F && m_Coverage.ReadyProducerMask == 0x5F &&
                m_PostCalls == 1 && m_UberCalls == 1 && m_Operands?.Distinct().Count() == 4 && m_Chain.Keys.ToHashSet().SetEquals(expected) &&
                m_Chain.Values.All(bytes => bytes?.LongLength == (long)size.x * size.y * 8), "Joined Guide, BeforePost or Uber witness is incomplete.");
            object Read(string name) => m_Type.GetProperty(name, ProbeFields).GetValue(m_Capture);
            var layout = Read("Layout");
            Type layoutType = layout.GetType();
            Require(Convert.ToUInt32(Read("scheduled")) == m_Coverage.ReadyProducerMask &&
                (Vector2Int)layoutType.GetField("input", ProbeFields).GetValue(layout) == size &&
                (Vector2Int)layoutType.GetField("output", ProbeFields).GetValue(layout) == size,
                "Joined Guide layout or actual producer schedule does not match the admitted regression.");
            var result = new XElement("guideJoin", new XAttribute("admission", admission), new XAttribute("unityFrame", frame),
                new XAttribute("device", device), new XAttribute("viewport", unchecked((uint)m_Camera.GetInstanceID())),
                new XAttribute("generation", generation), new XAttribute("registration", registration), new XAttribute("ticket", ticket),
                new XAttribute("target", target), new XAttribute("boundary", boundary), new XAttribute("completed", completed),
                new XAttribute("profile", m_Coverage.ProfileId), new XAttribute("version", m_Coverage.ProfileVersion),
                new XAttribute("visible", m_Coverage.VisibleClasses), new XAttribute("required", m_Coverage.RequiredProducerMask),
                new XAttribute("ready", m_Coverage.ReadyProducerMask), new XAttribute("scheduled", Convert.ToUInt32(Read("scheduled"))),
                new XAttribute("preExposure", exposure), new XAttribute("exposureScale", 1f),
                new XAttribute("color", layoutType.GetField("color", ProbeFields).GetValue(layout)),
                new XAttribute("operands", string.Join(" ", m_Operands)));
            var pipeline = (HDRenderPipeline)RenderPipelineManager.currentPipeline;
            var fresnel = (Vector4[])typeof(HDRenderPipeline).GetField("m_SSSTransmissionTintsAndFresnel0", ProbeFields).GetValue(pipeline);
            int profiles = (int)typeof(HDRenderPipeline).GetField("m_SSSActiveDiffusionProfileCount", ProbeFields).GetValue(pipeline);
            var view = (float[])Read("referencePixelToViewDirWS");
            Require(profiles > 0 && profiles <= fresnel.Length && view?.Length == 16, "Missing joined material reference constants.");
            string Floats(IEnumerable<float> values) => string.Join(",", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
            result.Add(new XElement("referenceConstants", new XAttribute("fresnel0", Floats(fresnel.Take(profiles).Select(p => p.w))),
                new XAttribute("view", Floats(view)), new XAttribute("g0", Read("referenceG0Format")),
                new XAttribute("g1", Read("referenceG1Format")), new XAttribute("g2", Read("referenceG2Format")),
                new XAttribute("hit", Read("referenceHitFormat")), new XAttribute("direction", Read("referenceDirectionFormat")),
                new XAttribute("depth", Read("sourceDepthFormat")), new XAttribute("motion", Read("sourceMotionFormat"))));
            string relativeFolder = "guide-join/" + admission.ToString(CultureInfo.InvariantCulture);
            string folder = Path.Combine(s_Dir, relativeFolder);
            Directory.CreateDirectory(folder);
            using var sha = SHA256.Create();
            void SaveRaw(string name, byte[] raw, Vector2Int dimensions, string format)
            {
                Require(raw != null && dimensions.x > 0 && dimensions.y > 0, $"Missing Guide readback: {name}.");
                using var file = new FileStream(Path.Combine(folder, name), FileMode.CreateNew);
                file.Write(raw, 0, raw.Length);
                result.Add(new XElement("readback", new XAttribute("file", relativeFolder + "/" + name), new XAttribute("format", format),
                    new XAttribute("width", dimensions.x), new XAttribute("height", dimensions.y), new XAttribute("bytes", raw.Length),
                    new XAttribute("sha256", BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "").ToLowerInvariant())));
            }
            var layoutFormat = layoutType.GetMethod("Format", ProbeFields);
            foreach (var item in m_Reads.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                string format = "SourceBytes";
                if (item.Key.EndsWith(".mask-u32", StringComparison.Ordinal)) format = "R32_UInt";
                else if (Enum.TryParse<GuideSlot>(Path.GetFileNameWithoutExtension(item.Key), out var slot))
                    format = slot == GuideSlot.Depth ? GraphicsFormat.R32_SFloat.ToString() : layoutFormat.Invoke(layout, new object[] { slot }).ToString();
                SaveRaw(item.Key, item.Value.raw, item.Value.size, format);
            }
            foreach (var item in m_Chain.OrderBy(p => p.Key, StringComparer.Ordinal))
                SaveRaw(item.Key + ".rgba16f", item.Value, size, "R16G16B16A16_SFloat");
            return result;
        }
    }

    static GameObject CreateParticleFixture(Camera camera, XElement receipt)
    {
        Material template = null;
        foreach (var candidate in new[]
        {
            "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipelineResources/Material/DefaultHDParticleMaterial.mat",
            "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/RenderPipelineResources/Material/DefaultHDParticleMaterial.mat"
        })
        {
            template = AssetDatabase.LoadAssetAtPath<Material>(candidate);
            if (template != null) break;
        }
        Material material;
        if (template != null)
            material = new Material(template);
        else
        {
            Shader shader = null;
            foreach (var candidate in new[]
            {
                "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Unlit/Unlit.shader",
                "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Material/Unlit/Unlit.shader"
            })
            {
                shader = AssetDatabase.LoadAssetAtPath<Shader>(candidate);
                if (shader != null) break;
            }
            if (shader == null) shader = Shader.Find("HDRP/Unlit");
            Require(shader != null && shader.isSupported, "Item5 HDRP particle shader missing.");
            material = new Material(shader);
        }
        material.name = "GLX Item5 Particle Fixture";
        Require(material.shader && material.shader.isSupported, "Item5 HDRP particle material unsupported.");
        var color = new Color(1f, 0.1f, 0.85f, 1f);
        material.SetFloat("_SurfaceType", 1f);
        material.SetFloat("_BlendMode", 0f);
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_AlphaSrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        material.SetFloat("_AlphaDstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.SetFloat("_ZTestDepthEqualForOpaque", 4f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.EnableKeyword("_BLENDMODE_ALPHA");
        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = (int)RenderQueue.Transparent;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_UnlitColor")) material.SetColor("_UnlitColor", color);
        if (material.HasProperty("_EmissiveColor")) material.SetColor("_EmissiveColor", color * 4f);
        var go = new GameObject("GLX Item5 Particle Fixture");
        go.transform.position = camera.transform.position + camera.transform.forward * 1.2f;
        go.transform.rotation = Quaternion.LookRotation(camera.transform.forward, camera.transform.up);
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = 100000f;
        main.startSpeed = 0f;
        main.startSize = 0.05f;
        main.startColor = color;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 16;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var emission = ps.emission;
        emission.enabled = false;
        var shape = ps.shape;
        shape.enabled = false;
        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.material = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.None;
        renderer.enabled = true;
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ps.Play(true);
        var right = camera.transform.right;
        var up = camera.transform.up;
        int emitted = 0;
        for (int i = 0; i < 12; ++i)
        {
            int cx = i % 4, cy = i / 4;
            var emit = new ParticleSystem.EmitParams
            {
                position = go.transform.position + right * ((cx - 1.5f) * 0.11f) + up * ((cy - 1f) * 0.11f),
                velocity = Vector3.zero,
                startLifetime = 100000f,
                startSize = 0.07f,
                startColor = color,
                rotation = 0f
            };
            ps.Emit(emit, 1);
            ++emitted;
        }
        Require(ps.isPlaying && ps.particleCount == emitted, "Item5 particle fixture did not retain its fixed particles.");
        receipt.Add(new XElement("particleFixture", new XAttribute("shader", material.shader.name),
            new XAttribute("particles", ps.particleCount), new XAttribute("emitted", emitted),
            new XAttribute("renderQueue", material.renderQueue),
            new XAttribute("srcBlend", material.GetFloat("_SrcBlend")),
            new XAttribute("dstBlend", material.GetFloat("_DstBlend")),
            new XAttribute("zWrite", material.GetFloat("_ZWrite")),
            new XAttribute("playing", ps.isPlaying),
            new XAttribute("rendererEnabled", renderer.enabled),
            new XAttribute("bounds", FormattableString.Invariant($"{renderer.bounds.center.x:R},{renderer.bounds.center.y:R},{renderer.bounds.center.z:R}/{renderer.bounds.size.x:R},{renderer.bounds.size.y:R},{renderer.bounds.size.z:R}")),
            new XAttribute("center", FormattableString.Invariant($"{go.transform.position.x:R},{go.transform.position.y:R},{go.transform.position.z:R}")),
            new XAttribute("spacing", 0.11f), new XAttribute("size", 0.07f)));
        receipt.Save(Path.Combine(s_Dir, "B2Capture.xml"));
        return go;
    }

    static GameObject CreateSssFixture(Camera camera, XElement receipt, string path)
    {
        var shader = Shader.Find("HDRP/Lit");
        Require(shader != null && shader.isSupported, "Item5 SSS HDRP/Lit shader missing.");
        var baseProfile = s_SssBaseProfile;
        Require(baseProfile != null && s_SssProfile != null, "Item5 SSS diffusion profile missing.");
        var material = new Material(shader) { name = "GLX Item5 SSS Fixture" };
        material.SetFloat("_SurfaceType", 0f);
        material.SetFloat("_BlendMode", 0f);
        material.SetFloat("_ZWrite", 1f);
        if (material.HasProperty("_MaterialID")) material.SetFloat("_MaterialID", 0f);
        material.SetOverrideTag("RenderType", "Opaque");
        material.EnableKeyword("_SURFACE_TYPE_OPAQUE");
        material.EnableKeyword("_MATERIAL_FEATURE_SUBSURFACE_SCATTERING");
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", new Color(0.85f, 0.32f, 0.28f, 1f));
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.35f);
        if (material.HasProperty("_Thickness")) material.SetFloat("_Thickness", 0.5f);
        if (material.HasProperty("_DoubleSidedEnable")) material.SetFloat("_DoubleSidedEnable", 0f);
        if (material.HasProperty("_TransmissionEnable")) material.SetFloat("_TransmissionEnable", 0f);
        var profileField = typeof(DiffusionProfileSettings).GetField("profile", BindingFlags.Instance | BindingFlags.NonPublic);
        var profileValue = profileField != null ? profileField.GetValue(baseProfile) : null;
        var hashField = profileValue?.GetType().GetField("hash", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Require(hashField != null, "Item5 SSS diffusion profile hash is unavailable.");
        uint profileHash = (uint)hashField.GetValue(profileValue);
        Require(profileHash != 0, "Item5 SSS diffusion profile hash is zero.");
        material.SetFloat("_DiffusionProfileHash", BitConverter.Int32BitsToSingle(unchecked((int)profileHash)));
        Require(HDMaterial.ValidateMaterial(material), "Item5 SSS material validation failed.");
        s_SssFixtureMaterial = material;
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.name = "GLX Item5 SSS Fixture";
        var collider = go.GetComponent<Collider>();
        if (collider != null) DestroyImmediate(collider);
        go.transform.position = camera.transform.position + camera.transform.forward * 1.2f + camera.transform.right * 0.18f;
        go.transform.localScale = Vector3.one * 0.55f;
        var renderer = go.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        material.renderQueue = 2000;
        receipt.Add(new XElement("sssFixture", new XAttribute("shader", shader.name),
            new XAttribute("keyword", material.IsKeywordEnabled("_MATERIAL_FEATURE_SUBSURFACE_SCATTERING")),
            new XAttribute("diffusionProfileHash", material.GetFloat("_DiffusionProfileHash")),
            new XAttribute("baseColor", "0.85,0.32,0.28,1"),
            new XAttribute("scale", 0.55f), new XAttribute("distance", 1.2f), new XAttribute("offset", 0.18f),
            new XAttribute("renderQueue", material.renderQueue),
            new XAttribute("sceneCamera", camera.name), new XAttribute("scene", Scene)));
        receipt.Save(path);
        return go;
    }

    static Material CreateDofProbeMaterial(Color color)
    {
        Shader shader = null;
        foreach (var candidate in new[]
        {
            "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/Unlit/Unlit.shader",
            "Packages/com.unity.render-pipelines.high-definition@14.0.12/Runtime/Material/Unlit/Unlit.shader"
        })
        {
            shader = AssetDatabase.LoadAssetAtPath<Shader>(candidate);
            if (shader != null) break;
        }
        if (shader == null) shader = Shader.Find("HDRP/Unlit");
        Require(shader != null && shader.isSupported, "DoF probe HDRP/Unlit shader missing.");
        var material = new Material(shader) { name = "GLX DoF Probe Opaque Unlit" };
        material.SetFloat("_SurfaceType", 0f);
        material.SetFloat("_BlendMode", 0f);
        material.SetFloat("_ZWrite", 1f);
        material.SetFloat("_ZTestDepthEqualForOpaque", 4f);
        material.EnableKeyword("_SURFACE_TYPE_OPAQUE");
        material.SetOverrideTag("RenderType", "Opaque");
        material.renderQueue = (int)RenderQueue.Geometry;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_UnlitColor")) material.SetColor("_UnlitColor", color);
        if (material.HasProperty("_EmissiveColor")) material.SetColor("_EmissiveColor", Color.black);
        return material;
    }

    static void CreateDofProbeBoard(string boardName, Transform parent, Camera camera, float depth,
        float uMin, float uMax, float vMin, float vMax, Material material, out string rect, out string depthInfo)
    {
        const int cells = 4;
        int w = s_Target.width, h = s_Target.height;
        Vector3 p00 = camera.ViewportToWorldPoint(new Vector3(uMin, vMin, depth));
        Vector3 p10 = camera.ViewportToWorldPoint(new Vector3(uMax, vMin, depth));
        Vector3 p01 = camera.ViewportToWorldPoint(new Vector3(uMin, vMax, depth));
        Vector3 p11 = camera.ViewportToWorldPoint(new Vector3(uMax, vMax, depth));
        Vector3 center = (p00 + p11) * 0.5f;
        Vector3 right = (p10 - p00).normalized;
        Vector3 up = (p01 - p00).normalized;
        float spanW = (p10 - p00).magnitude;
        float spanH = (p01 - p00).magnitude;
        float cellW = spanW / cells, cellH = spanH / cells;
        float thickness = Mathf.Max(0.002f, 0.01f * depth);
        for (int cy = 0; cy < cells; ++cy)
        {
            for (int cx = 0; cx < cells; ++cx)
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = $"GLX {boardName} Probe {cx},{cy}";
                var collider = cube.GetComponent<Collider>();
                if (collider != null) Destroy(collider);
                cube.transform.SetParent(parent, false);
                float du = (cx + 0.5f) / cells - 0.5f;
                float dv = (cy + 0.5f) / cells - 0.5f;
                cube.transform.position = center + right * (du * spanW) + up * (dv * spanH);
                cube.transform.rotation = camera.transform.rotation;
                cube.transform.localScale = new Vector3(cellW * 0.55f, cellH * 0.55f, thickness);
                var renderer = cube.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
                renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            }
        }
        int x0 = Mathf.RoundToInt(uMin * w), x1 = Mathf.RoundToInt(uMax * w) - 1;
        int y0 = Mathf.RoundToInt(vMin * h), y1 = Mathf.RoundToInt(vMax * h) - 1;
        rect = $"{x0},{y0},{x1},{y1}";
        depthInfo = FormattableString.Invariant($"{depth:R}");
    }

    static GameObject CreateDofUiFixture(Camera camera, XElement receipt, string path)
    {
        const int uiLayer = 30;
        if ((camera.cullingMask & (1 << uiLayer)) != 0)
            camera.cullingMask &= ~(1 << uiLayer);
        var root = new GameObject("GLX DoF UI Fixture");
        var probeRoot = new GameObject("GLX DoF Probe Root");
        probeRoot.transform.SetParent(root.transform, false);
        s_DofProbeRoot = probeRoot;
        var probeMaterial = CreateDofProbeMaterial(Color.black);
        float nearDepth = s_DofFocusDistance;
        float farDepth = s_DofFocusDistance + 0.90f;
        Require(nearDepth > camera.nearClipPlane + 0.02f && farDepth < camera.farClipPlane * 0.5f,
            "DoF probe depths must remain inside the camera clip range.");
        CreateDofProbeBoard("DoF Near Focus", probeRoot.transform, camera, nearDepth,
            0.55f, 0.78f, 0.10f, 0.38f, probeMaterial, out string nearRect, out string nearDepthText);
        CreateDofProbeBoard("DoF Far Blur", probeRoot.transform, camera, farDepth,
            0.55f, 0.78f, 0.58f, 0.86f, probeMaterial, out string farRect, out string farDepthText);
        var uiTarget = new RenderTexture(s_Target.width, s_Target.height, 0, GraphicsFormat.R8G8B8A8_SRGB)
        { name = "GLX Independent UI Target" };
        uiTarget.Create();
        s_DofUiTarget = uiTarget;
        var uiCameraGo = new GameObject("GLX Independent UI Camera");
        uiCameraGo.transform.SetParent(root.transform, false);
        var uiCamera = uiCameraGo.AddComponent<Camera>();
        uiCamera.enabled = false;
        uiCamera.depth = camera.depth + 100;
        uiCamera.clearFlags = CameraClearFlags.SolidColor;
        uiCamera.backgroundColor = new Color(0f, 0f, 0f, 0f);
        uiCamera.cullingMask = 1 << uiLayer;
        uiCamera.orthographic = true;
        uiCamera.orthographicSize = 1f;
        uiCamera.nearClipPlane = 0.1f;
        uiCamera.farClipPlane = 10f;
        uiCamera.targetTexture = uiTarget;
        uiCamera.allowHDR = false;
        uiCamera.allowMSAA = false;
        uiCamera.useOcclusionCulling = false;
        uiCamera.aspect = (float)s_Target.width / s_Target.height;
        var uiData = uiCameraGo.AddComponent<HDAdditionalCameraData>();
        uiData.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
        uiData.backgroundColorHDR = new Color(0f, 0f, 0f, 0f);
        uiData.clearDepth = true;
        uiData.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
        uiData.volumeLayerMask = 0;
        uiData.customRenderingSettings = true;
        foreach (var field in new[] { FrameSettingsField.Postprocess, FrameSettingsField.CustomPostProcess,
            FrameSettingsField.StopNaN, FrameSettingsField.DepthOfField, FrameSettingsField.MotionBlur,
            FrameSettingsField.PaniniProjection, FrameSettingsField.Bloom, FrameSettingsField.LensFlareDataDriven,
            FrameSettingsField.LensDistortion, FrameSettingsField.ChromaticAberration, FrameSettingsField.Vignette,
            FrameSettingsField.ColorGrading, FrameSettingsField.Tonemapping, FrameSettingsField.FilmGrain,
            FrameSettingsField.Dithering, FrameSettingsField.Antialiasing, FrameSettingsField.AfterPostprocess,
            FrameSettingsField.ExposureControl, FrameSettingsField.RayTracing, FrameSettingsField.SSR,
            FrameSettingsField.TransparentSSR, FrameSettingsField.SSGI, FrameSettingsField.SSAO,
            FrameSettingsField.SubsurfaceScattering, FrameSettingsField.ShadowMaps,
            FrameSettingsField.ContactShadows, FrameSettingsField.ScreenSpaceShadows,
            FrameSettingsField.VolumetricClouds, FrameSettingsField.FullResolutionCloudsForSky,
            FrameSettingsField.AtmosphericScattering, FrameSettingsField.Volumetrics,
            FrameSettingsField.ReprojectionForVolumetrics, FrameSettingsField.SkyReflection,
            FrameSettingsField.Decals, FrameSettingsField.DecalLayers, FrameSettingsField.TransparentPrepass,
            FrameSettingsField.TransparentPostpass, FrameSettingsField.LowResTransparent,
            FrameSettingsField.MotionVectors, FrameSettingsField.ObjectMotionVectors,
            FrameSettingsField.TransparentsWriteMotionVector, FrameSettingsField.Refraction,
            FrameSettingsField.Distortion, FrameSettingsField.CustomPass, FrameSettingsField.ReflectionProbe,
            FrameSettingsField.PlanarProbe, FrameSettingsField.ProbeVolume, FrameSettingsField.Transmission })
        {
            uiData.renderingPathCustomFrameSettings.SetEnabled(field, false);
            uiData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
        }
        foreach (var field in new[] { FrameSettingsField.OpaqueObjects, FrameSettingsField.TransparentObjects })
        {
            uiData.renderingPathCustomFrameSettings.SetEnabled(field, true);
            uiData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
        }
        var canvasGo = new GameObject("GLX Independent UI Canvas", typeof(RectTransform));
        canvasGo.layer = uiLayer;
        canvasGo.transform.SetParent(root.transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = uiCamera;
        canvas.planeDistance = 1f;
        canvas.sortingOrder = 100;
        canvas.pixelPerfect = false;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1f;
        var imageGo = new GameObject("GLX Independent UI Marker", typeof(RectTransform));
        imageGo.layer = uiLayer;
        imageGo.transform.SetParent(canvasGo.transform, false);
        var rect = imageGo.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(24f, -24f);
        rect.sizeDelta = new Vector2(96f, 64f);
        var image = imageGo.AddComponent<Image>();
        image.color = new Color(1f, 0f, 1f, 1f);
        image.raycastTarget = false;
        s_DofUiCamera = uiCamera;
        var compositeShader = Shader.Find("Sprites/Default");
        Require(compositeShader != null, "Could not resolve the independent UI alpha-over composite shader.");
        s_DofUiCompositeMaterial = new Material(compositeShader) { name = "GLX Independent UI AlphaOver" };
        receipt.Add(new XElement("dofUiFixture",
            new XAttribute("canvasRenderMode", canvas.renderMode.ToString()),
            new XAttribute("canvasLayer", uiLayer),
            new XAttribute("uiCameraDepth", uiCamera.depth),
            new XAttribute("uiClear", uiCamera.clearFlags.ToString()),
            new XAttribute("uiClearColorMode", uiData.clearColorMode.ToString()),
            new XAttribute("uiBackgroundColor", FormattableString.Invariant($"{uiCamera.backgroundColor.r:R},{uiCamera.backgroundColor.g:R},{uiCamera.backgroundColor.b:R},{uiCamera.backgroundColor.a:R}")),
            new XAttribute("uiComposite", "AlphaOverAfterDof"),
            new XAttribute("uiTargetWidth", uiTarget.width), new XAttribute("uiTargetHeight", uiTarget.height),
            new XAttribute("uiVolumeLayerMask", uiData.volumeLayerMask.value),
            new XAttribute("uiCullingMask", uiCamera.cullingMask),
            new XAttribute("uiCameraPos", FormattableString.Invariant($"{uiCamera.transform.position.x:R},{uiCamera.transform.position.y:R},{uiCamera.transform.position.z:R}")),
            new XAttribute("uiCameraForward", FormattableString.Invariant($"{uiCamera.transform.forward.x:R},{uiCamera.transform.forward.y:R},{uiCamera.transform.forward.z:R}")),
            new XAttribute("mainCameraPos", FormattableString.Invariant($"{camera.transform.position.x:R},{camera.transform.position.y:R},{camera.transform.position.z:R}")),
            new XAttribute("probeLayer", probeRoot.layer),
            new XAttribute("cubeLayer", probeRoot.transform.GetChild(0).gameObject.layer),
            new XAttribute("uiRect", "24,24,96,64"),
            new XAttribute("uiColor", "1,0,1,1"),
            new XAttribute("dofMode", "Manual"),
            new XAttribute("focusDistance", FormattableString.Invariant($"{s_DofFocusDistance:R}")),
            new XAttribute("nearFocusStart", "0"),
            new XAttribute("nearFocusEnd", FormattableString.Invariant($"{s_DofFocusDistance * 0.5f:R}")),
            new XAttribute("farFocusStart", FormattableString.Invariant($"{s_DofFocusDistance + 0.05f:R}")),
            new XAttribute("farFocusEnd", FormattableString.Invariant($"{s_DofFocusDistance + 0.45f:R}")),
            new XAttribute("nearProbeDepth", nearDepthText), new XAttribute("farProbeDepth", farDepthText),
            new XAttribute("nearProbeRect", nearRect), new XAttribute("farProbeRect", farRect),
            new XAttribute("targetWidth", s_Target.width), new XAttribute("targetHeight", s_Target.height)));
        receipt.Save(path);
        return root;
    }

    static IEnumerator<object> RunB2(ulong device, Camera camera, DlssRRCameraBinding binding, Exposure exposure)
    {
        var backend = DlssRREditorRegistrationBackend.BeginExecution(device, DlssRREditorRegistrationBackend.ExecutionStage.B2);
        s_RenderLedger.BindExecution(backend);
        using var service = new DLSSRRRuntimeService(backend) { RequestedQuality = DlssRRQualityMode.DLAA };
        service.Register();
        int id = camera.GetInstanceID();
        var rigid = B2Rigid ? new RigidReplay(camera, binding) : null;
        if (B2Rigid) s_RigidReplay = rigid;
        binding.Rebind();
        if (B2Rigid)
            Require(rigid.Certify(service), "B2 rigid live requires the signed rigid fixture inventory.");
        else
            Require(binding.CertifyContent(Array.Empty<ulong>()), "B2 requires the signed static Sponza inventory.");
        Require(service.QuerySupport(out var supportCode, out var supportReason), $"B2 SDK support: {supportCode} {supportReason}");
        exposure.mode.Override(ExposureMode.Fixed);
        exposure.adaptationMode.Override(AdaptationMode.Fixed);
        int Warmup = FailEvalLive ? 2 : SrMutual ? 1 : B2Rigid ? 12 : PerfCapture ? 30 : Item5Capture ? 8 : DofUi ? 4 : B2Smoke ? 2 : 30;
        int StaticSamples = FailEvalLive ? 2 : SrMutual ? 2 : B2Rigid ? 60 : PerfCapture ? 1000 : Item5Capture ? 4 : DofUi ? 2 : B2Smoke ? 3 : 60;
        const int PerfRrSamples = 700;
        int MovingSamples = FailEvalLive ? 0 : B2Rigid || PerfCapture || Item5Capture || DofUi || SrMutual ? 0 : B2Smoke ? 2 : 120;
        const int MotionStart = 30;
        var receipt = new XElement("b2-capture", new XAttribute("stage", FailEvalLive ? "fail-eval" : PerfCapture ? "perf" : B2Rigid ? "rigid" : Item5Capture ? "item5" : DofUi ? "dofui" : SrMutual ? "srmutual" : B2Smoke ? "smoke" : "formal"), new XAttribute("result", "Incomplete"),
            new XAttribute("viewport", unchecked((uint)id)), new XAttribute("device", device));
        string path = Path.Combine(s_Dir, PerfCapture ? "PerfCapture.xml" : B2Rigid ? "RigidLive.xml" : SrMutual ? "SrMutual.xml" : "B2Capture.xml");
        receipt.Save(path);
        if (Item5Particles)
            s_ParticleFixture = CreateParticleFixture(camera, receipt);
        if (Item5Sss)
            s_ParticleFixture = CreateSssFixture(camera, receipt, path);
        if (DofUi)
            s_DofUiFixture = CreateDofUiFixture(camera, receipt, path);
        var type = typeof(HDRenderPipeline).Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRGuideCapture", true);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var inputHook = type.GetField("AllocationInputObserved", flags);
        var guardHook = type.GetField("ReplayFreshInputVerified", flags);
        var branchType = type.Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRBranchProbe", true);
        var branchHook = branchType.GetField("current", flags);
        var phaseHook = typeof(HDCamera).GetField("RRReplayJitterPhase", flags);
        var maskCameraHook = type.GetField("ProductionTransparencyMaskCamera", flags);
        var maskCallbackHook = type.GetField("ProductionTransparencyMask", flags);
        var sssCameraHook = type.GetField("ProductionSssMaskCamera", flags);
        var sssCallbackHook = type.GetField("ProductionSssMask", flags);
        var geometryHook = B2Rigid ? typeof(HDRenderPipeline).GetField("RRReplayGeometry", flags) : null;
        var suppressHook = PerfCapture ? type.GetField("SuppressExecutionReadbacks", flags) : null;
        Require(new[] { inputHook, guardHook, branchHook, phaseHook }.All(f => f != null && f.GetValue(null) == null) &&
            (!B2Rigid || geometryHook != null && geometryHook.GetValue(null) == null) &&
            (!PerfCapture || suppressHook != null && (bool)suppressHook.GetValue(null) == false),
            "B2 requires exclusive per-camera witness hooks.");
        Require(!Item5Capture || (maskCameraHook != null && maskCallbackHook != null &&
            maskCameraHook.GetValue(null) == null && maskCallbackHook.GetValue(null) == null),
            "Item5 requires exclusive transparency mask hooks.");
        Require(!Item5Sss || (sssCameraHook != null && sssCallbackHook != null &&
            sssCameraHook.GetValue(null) == null && sssCallbackHook.GetValue(null) == null),
            "Item5 SSS requires exclusive SSS mask hooks.");
        bool depthInverted = false, depthJittered = false, motionVectorsJittered = false;
        if (B2Rigid)
        {
            var inputCapture = typeof(HDRenderPipeline).Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRInputCapture", true);
            bool ConstBool(string name)
            {
                var field = inputCapture?.GetField(name, flags);
                Require(field != null && field.IsLiteral && field.GetRawConstantValue() is bool, $"Missing RR input contract constant {name}.");
                return (bool)field.GetRawConstantValue();
            }
            depthInverted = ConstBool("DepthInverted");
            depthJittered = ConstBool("DepthJittered");
            motionVectorsJittered = ConstBool("MotionVectorsJittered");
        }

        PropertyInfo rrCandidateProperty = null;
        MethodInfo isDlssEnabledMethod = null, isDlssRrEnabledMethod = null;
        FieldInfo dlssPassEnabledField = null, dlssPassField = null, cameraCanRenderDlssField = null;
        if (SrMutual)
        {
            const BindingFlags probeFlags = BindingFlags.Instance | BindingFlags.NonPublic;
            rrCandidateProperty = typeof(HDCamera).GetProperty("RRRequestedCandidate", probeFlags);
            isDlssEnabledMethod = typeof(HDCamera).GetMethod("IsDLSSEnabled", probeFlags);
            isDlssRrEnabledMethod = typeof(HDCamera).GetMethod("IsDLSSRREnabled", probeFlags);
            dlssPassEnabledField = typeof(HDRenderPipeline).GetField("m_DLSSPassEnabled", probeFlags);
            dlssPassField = typeof(HDRenderPipeline).GetField("m_DLSSPass", probeFlags);
            cameraCanRenderDlssField = typeof(HDAdditionalCameraData).GetField("cameraCanRenderDLSS", probeFlags);
            Require(rrCandidateProperty != null && isDlssEnabledMethod != null && isDlssRrEnabledMethod != null &&
                dlssPassEnabledField != null && dlssPassField != null && cameraCanRenderDlssField != null,
                "SR mutual probe requires exclusive HDRP RR/SR state fields.");
            var hdData = camera.GetComponent<HDAdditionalCameraData>();
            hdData.allowDynamicResolution = true;
            hdData.allowDeepLearningSuperSampling = true;
            hdData.deepLearningSuperSamplingUseOptimalSettings = false;
            var capabilityType = typeof(HDRenderPipeline).Assembly.GetType("UnityEngine.Rendering.HighDefinition.HDDynamicResolutionPlatformCapabilities", true);
            var detectedProperty = capabilityType.GetProperty("DLSSDetected", BindingFlags.Static | BindingFlags.Public);
            var activateMethod = capabilityType.GetMethod("ActivateDLSS", BindingFlags.Static | BindingFlags.NonPublic);
            Require(detectedProperty != null && activateMethod != null, "SR mutual probe requires the dynamic resolution capability probe.");
            bool dlssDetectedBefore = (bool)detectedProperty.GetValue(null);
            activateMethod.Invoke(null, null);
            bool dlssDetectedAfter = (bool)detectedProperty.GetValue(null);
            var liveAsset = (HDRenderPipelineAsset)QualitySettings.renderPipeline;
            var liveSettings = liveAsset.currentPlatformRenderPipelineSettings;
            var drs = liveSettings.dynamicResolutionSettings;
            drs.enabled = true;
            drs.enableDLSS = true;
            drs.DLSSInjectionPoint = UnityEngine.Rendering.DynamicResolutionHandler.UpsamplerScheduleType.BeforePost;
            drs.DLSSUseOptimalSettings = false;
            drs.DLSSPerfQualitySetting = 0;
            drs.dynResType = UnityEngine.Rendering.DynamicResolutionType.Software;
            drs.forceResolution = true;
            drs.forcedPercentage = 50f;
            liveSettings.dynamicResolutionSettings = drs;
            liveAsset.currentPlatformRenderPipelineSettings = liveSettings;
            receipt.Add(new XElement("srConfig", new XAttribute("allowDynamicResolution", hdData.allowDynamicResolution),
                new XAttribute("allowDeepLearningSuperSampling", hdData.allowDeepLearningSuperSampling),
                new XAttribute("dlssDetectedBefore", dlssDetectedBefore), new XAttribute("dlssDetectedForced", dlssDetectedAfter),
                new XAttribute("capabilityProbe", "forced_for_gating_probe"),
                new XAttribute("enableDLSS", drs.enableDLSS), new XAttribute("drsEnabled", drs.enabled),
                new XAttribute("injectionPoint", drs.DLSSInjectionPoint), new XAttribute("forcedPercentage", drs.forcedPercentage),
                new XAttribute("dynResType", drs.dynResType), new XAttribute("outputWidth", s_Target.width),
                new XAttribute("outputHeight", s_Target.height)));
            receipt.Save(path);
        }
        XElement RecordSrProbe(string phase, int admission, int frame)
        {
            var livePipeline = (HDRenderPipeline)RenderPipelineManager.currentPipeline;
            var hdData = camera.GetComponent<HDAdditionalCameraData>();
            var hdc = HDCamera.GetOrCreate(camera);
            var snap = service.GetCameraSnapshot(id);
            var drh = UnityEngine.Rendering.DynamicResolutionHandler.instance;
            var passObject = dlssPassField.GetValue(livePipeline);
            string passFeatureSr = "unknown";
            bool passDevicePresent = false;
            if (passObject != null)
            {
                const BindingFlags passFlags = BindingFlags.Instance | BindingFlags.NonPublic;
                var featuresProperty = passObject.GetType().GetProperty("features", passFlags);
                var featuresObject = featuresProperty?.GetValue(passObject);
                var srField = featuresObject?.GetType().GetField("superResolution", passFlags);
                if (srField != null) passFeatureSr = srField.GetValue(featuresObject).ToString();
                var deviceField = passObject.GetType().GetField("m_Device", passFlags);
                if (deviceField != null) passDevicePresent = deviceField.GetValue(passObject) != null;
            }
            return new XElement("srMutualState", new XAttribute("phase", phase),
                new XAttribute("admission", admission), new XAttribute("unityFrame", frame),
                new XAttribute("requestedMode", service.RequestedMode), new XAttribute("activeMode", snap.ActiveMode),
                new XAttribute("outcome", snap.LastExecutionOutcome), new XAttribute("availability", snap.Availability),
                new XAttribute("failureReason", snap.FailureReason ?? string.Empty),
                new XAttribute("cameraCanRenderDLSS", (bool)cameraCanRenderDlssField.GetValue(hdData)),
                new XAttribute("rrRequestedCandidate", (bool)rrCandidateProperty.GetValue(hdc)),
                new XAttribute("isDlssEnabled", (bool)isDlssEnabledMethod.Invoke(hdc, null)),
                new XAttribute("isDlssRrEnabled", (bool)isDlssRrEnabledMethod.Invoke(hdc, null)),
                new XAttribute("dlssPassExists", passObject != null),
                new XAttribute("dlssPassFeatureSr", passFeatureSr),
                new XAttribute("dlssPassDevicePresent", passDevicePresent),
                new XAttribute("dlssPassEnabled", (bool)dlssPassEnabledField.GetValue(livePipeline)),
                new XAttribute("dynamicResolutionEnabled", drh.DynamicResolutionEnabled()),
                new XAttribute("upscaleFilter", drh.filter), new XAttribute("evaluateCalls", s_RenderLedger.EvaluateCalls),
                new XAttribute("targetWidth", camera.pixelWidth), new XAttribute("targetHeight", camera.pixelHeight));
        }

        byte[] item5Before = null, item5After = null;
        string item5MaskError = null;
        int item5MaskCount = 0;
        RenderLedger.Lane item5Lane = default;
        string item5Segment = null;
        int item5Ordinal = 0, item5Admission = 0, item5Frame = 0;
        Vector2Int item5Size = default;
        byte[] item5SssBefore = null, item5SssAfter = null;
        string item5SssMaskError = null;
        int item5SssMaskCount = 0;
        RenderLedger.Lane item5SssLane = default;
        string item5SssSegment = null;
        int item5SssOrdinal = 0, item5SssAdmission = 0, item5SssFrame = 0;
        Vector2Int item5SssSize = default;
        void OnItem5Mask(string name, AsyncGPUReadbackRequest request)
        {
            if (request.hasError) { item5MaskError = "mask readback error: " + name; return; }
            var bytes = request.GetData<byte>().ToArray();
            if (name == "beforeTransparencyColor") item5Before = bytes;
            else if (name == "afterTransparencyColor") item5After = bytes;
        }

        void OnItem5SssMask(string name, AsyncGPUReadbackRequest request)
        {
            if (request.hasError) { item5SssMaskError = "mask readback error: " + name; return; }
            var bytes = request.GetData<byte>().ToArray();
            if (name == "beforeSssColor") item5SssBefore = bytes;
            else if (name == "afterSssColor") item5SssAfter = bytes;
        }

        void FinishItem5SssMask()
        {
            Require(item5SssMaskError == null, item5SssMaskError ?? "Item5 SSS mask readback error.");
            Require(item5SssBefore != null && item5SssAfter != null, "Item5 missing same-frame SSS color readbacks.");
            int pixels = item5SssSize.x * item5SssSize.y;
            Require(pixels > 0 && item5SssBefore.Length % pixels == 0 && item5SssAfter.Length == item5SssBefore.Length,
                "Item5 SSS mask readbacks do not match the camera extent.");
            int stride = item5SssBefore.Length / pixels;
            Require(stride == 4 || stride == 8, $"Item5 SSS unexpected color readback stride {stride}.");
            int rgbBytes = stride == 8 ? 6 : 4;
            var contribution = new byte[pixels];
            int changed = 0, first = -1, last = -1;
            for (int i = 0; i < pixels; ++i)
            {
                int offset = i * stride;
                bool differs = false;
                for (int b = 0; b < rgbBytes; ++b)
                    if (item5SssBefore[offset + b] != item5SssAfter[offset + b]) { differs = true; break; }
                if (differs) { contribution[i] = 1; ++changed; if (first < 0) first = i; last = i; }
            }
            Require(changed > 0, $"Item5 SSS {item5SssLane} frame {item5SssOrdinal} recorded no SSS contribution.");
            string maskDir = Path.Combine(s_Dir, "masksSss", item5SssSegment, item5SssLane.ToString());
            Directory.CreateDirectory(maskDir);
            string prefix = Path.Combine(maskDir, $"{item5SssOrdinal:000}");
            File.WriteAllBytes(prefix + "-BeforeSss.raw", item5SssBefore);
            File.WriteAllBytes(prefix + "-AfterSss.raw", item5SssAfter);
            File.WriteAllBytes(prefix + "-Contribution.mask", contribution);
            ++item5SssMaskCount;
            receipt.Add(new XElement("item5SssMask", new XAttribute("segment", item5SssSegment), new XAttribute("lane", item5SssLane),
                new XAttribute("ordinal", item5SssOrdinal), new XAttribute("admission", item5SssAdmission), new XAttribute("unityFrame", item5SssFrame),
                new XAttribute("width", item5SssSize.x), new XAttribute("height", item5SssSize.y), new XAttribute("bytesPerPixel", stride),
                new XAttribute("changed", changed), new XAttribute("firstPixel", first), new XAttribute("lastPixel", last)));
            receipt.Save(path);
        }

        void FinishItem5Mask()
        {
            Require(item5MaskError == null, item5MaskError ?? "Item5 mask readback error.");
            Require(item5Before != null && item5After != null, "Item5 missing same-frame transparency color readbacks.");
            int pixels = item5Size.x * item5Size.y;
            Require(pixels > 0 && item5Before.Length % pixels == 0 && item5After.Length == item5Before.Length,
                "Item5 mask readbacks do not match the camera extent.");
            int stride = item5Before.Length / pixels;
            Require(stride == 4 || stride == 8, $"Item5 unexpected color readback stride {stride}.");
            int rgbBytes = stride == 8 ? 6 : 4;
            var contribution = new byte[pixels];
            int changed = 0, first = -1, last = -1;
            for (int i = 0; i < pixels; ++i)
            {
                int offset = i * stride;
                bool differs = false;
                for (int b = 0; b < rgbBytes; ++b)
                    if (item5Before[offset + b] != item5After[offset + b]) { differs = true; break; }
                if (differs) { contribution[i] = 1; ++changed; if (first < 0) first = i; last = i; }
            }
            Require(changed > 0, $"Item5 {item5Lane} frame {item5Ordinal} recorded no transparency contribution.");
            string maskDir = Path.Combine(s_Dir, "masks", item5Segment, item5Lane.ToString());
            Directory.CreateDirectory(maskDir);
            string prefix = Path.Combine(maskDir, $"{item5Ordinal:000}");
            File.WriteAllBytes(prefix + "-Before.raw", item5Before);
            File.WriteAllBytes(prefix + "-After.raw", item5After);
            File.WriteAllBytes(prefix + "-Contribution.mask", contribution);
            ++item5MaskCount;
            receipt.Add(new XElement("item5Mask", new XAttribute("segment", item5Segment), new XAttribute("lane", item5Lane),
                new XAttribute("ordinal", item5Ordinal), new XAttribute("admission", item5Admission), new XAttribute("unityFrame", item5Frame),
                new XAttribute("width", item5Size.x), new XAttribute("height", item5Size.y), new XAttribute("bytesPerPixel", stride),
                new XAttribute("changed", changed), new XAttribute("firstPixel", first), new XAttribute("lastPixel", last)));
            receipt.Save(path);
        }

        (int unityFrame, int admission, float multiplier, int guardCalls) Draw(RenderLedger.Lane lane, string segment,
            int ordinal, int phase)
        {
            int frame = Time.frameCount, admission = s_Frames + 1, inputCalls = 0, guards = 0, ended = 0;
            bool matchingInput = false;
            var probe = CreateBranchProbes(branchType, camera, lane != RenderLedger.Lane.Classic);
            Vector2Int inputSize = default;
            RenderTexture boundExposure = null;
            Vector4 taaJitter = default;
            int geometryObservations = 0;
            Vector2 rasterOffset = default;
            byte[] depthReadback = null, motionReadback = null;
            byte[] dofUiPreBytes = null;
            void CameraEnd(ScriptableRenderContext _, Camera endedCamera)
            {
                if (endedCamera != camera) return;
                Require(Time.frameCount == frame && ++ended == 1, "Duplicate or out-of-frame B2 camera callback.");
                var hd = HDCamera.GetOrCreate(camera);
                inputSize = new Vector2Int(hd.actualWidth, hd.actualHeight);
                taaJitter = hd.taaJitter;
                boundExposure = BoundExposure(camera);
            }
            void OnInput(Texture source, Texture input, Vector2Int size)
            {
                ++inputCalls;
                matchingInput = Time.frameCount == frame && s_Frames == admission && source.GetInstanceID() != input.GetInstanceID() &&
                    size.x == s_Target.width && size.y == s_Target.height && source.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat &&
                    input.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat;
            }
            void OnGeometry(HDCamera hd, CommandBuffer commands, Texture depthSource, Texture motionSource, Vector2 actualOffset)
            {
                if (hd.camera != camera) return;
                Require(Time.frameCount == frame && ++geometryObservations == 1 &&
                    depthSource.graphicsFormat == GraphicsFormat.R32_SFloat && motionSource.graphicsFormat == GraphicsFormat.R16G16_SFloat,
                    "Unexpected rigid live geometry frame or source format.");
                rasterOffset = actualOffset;
                int w = hd.actualWidth, h = hd.actualHeight;
                commands.RequestAsyncReadback(depthSource, 0, 0, w, 0, h, 0, 1, r => depthReadback = r.hasError ? null : r.GetData<byte>().ToArray());
                commands.RequestAsyncReadback(motionSource, 0, 0, w, 0, h, 0, 1, r => motionReadback = r.hasError ? null : r.GetData<byte>().ToArray());
            }
            bool Fresh()
            {
                ++guards;
                var branches = RecordBranchProbes(probe, "B2RawInput", admission, frame);
                return guards == 1 && inputCalls == 1 && matchingInput && HasFreshReplayInput(branches);
            }
            phaseHook.SetValue(null, (Func<Camera, int?>)(current => current == camera ? phase : (int?)null));
            branchHook.SetValue(null, probe);
            inputHook.SetValue(null, (Action<Texture, Texture, Vector2Int>)OnInput);
            guardHook.SetValue(null, (Func<bool>)Fresh);
            if (Item5Capture && segment != null)
            {
                item5Before = null; item5After = null; item5MaskError = null;
                maskCameraHook.SetValue(null, camera);
                maskCallbackHook.SetValue(null, (Action<string, AsyncGPUReadbackRequest>)OnItem5Mask);
                if (Item5Sss)
                {
                    item5SssBefore = null; item5SssAfter = null; item5SssMaskError = null;
                    sssCameraHook.SetValue(null, camera);
                    sssCallbackHook.SetValue(null, (Action<string, AsyncGPUReadbackRequest>)OnItem5SssMask);
                }
            }
            if (B2Rigid && segment != null)
                geometryHook.SetValue(null, (Action<HDCamera, CommandBuffer, Texture, Texture, Vector2>)OnGeometry);
            RenderPipelineManager.endCameraRendering += CameraEnd;
            try { RenderEligibleProductionCamera(camera, lane); }
            finally
            {
                RenderPipelineManager.endCameraRendering -= CameraEnd;
                if (Item5Capture && segment != null)
                {
                    maskCameraHook.SetValue(null, null);
                    maskCallbackHook.SetValue(null, null);
                    if (Item5Sss)
                    {
                        sssCameraHook.SetValue(null, null);
                        sssCallbackHook.SetValue(null, null);
                    }
                }
                geometryHook?.SetValue(null, null);
                foreach (var hook in new[] { inputHook, guardHook, branchHook, phaseHook }) hook.SetValue(null, null);
            }
            if (SrMutual)
            {
                string probePhase = segment != null ? "rr-" + segment : lane == RenderLedger.Lane.RR ? "rr-registration" : "rr-warmup";
                receipt.Add(RecordSrProbe(probePhase, admission, frame));
                receipt.Save(path);
            }
            AsyncGPUReadback.WaitAllRequests();
            Require(ended == 1 && boundExposure, "Missing the actual B2 camera output or exposure binding.");
            if (DofUi && segment != null)
            {
                bool dofActive = HDCamera.GetOrCreate(camera).frameSettings.IsEnabled(FrameSettingsField.DepthOfField);
                Require(dofActive && s_DofUiCamera != null, "DoF/UI probe requires active DoF frame setting and independent UI camera.");
                var preUi = AsyncGPUReadback.Request(s_Target, 0);
                preUi.WaitForCompletion();
                Require(!preUi.hasError, "Could not read pre-UI B2 target.");
                var preBytes = preUi.GetData<byte>().ToArray();
                dofUiPreBytes = preBytes;
                var sceneRenderers = FindObjectsOfType<Renderer>();
                var sceneRendererStates = sceneRenderers.Select(r => r.enabled).ToArray();
                int disabledSceneRenderers = 0;
                for (int r = 0; r < sceneRenderers.Length; ++r)
                {
                    if (sceneRenderers[r].gameObject.layer == 30) continue;
                    if (sceneRendererStates[r]) ++disabledSceneRenderers;
                    sceneRenderers[r].enabled = false;
                }
                s_DofUiCamera.enabled = true;
                try { s_DofUiCamera.Render(); }
                finally
                {
                    s_DofUiCamera.enabled = false;
                    for (int r = 0; r < sceneRenderers.Length; ++r)
                        if (sceneRenderers[r] != null) sceneRenderers[r].enabled = sceneRendererStates[r];
                }
                var uiReadback = AsyncGPUReadback.Request(s_DofUiTarget, 0);
                uiReadback.WaitForCompletion();
                Require(!uiReadback.hasError, "Could not read the independent UI target.");
                var uiBytes = uiReadback.GetData<byte>().ToArray();
                Graphics.Blit(s_DofUiTarget, s_Target, s_DofUiCompositeMaterial);
                var postUi = AsyncGPUReadback.Request(s_Target, 0);
                postUi.WaitForCompletion();
                Require(!postUi.hasError, "Could not read post-UI B2 target.");
                var postBytes = postUi.GetData<byte>().ToArray();
                int w0 = s_Target.width, h0 = s_Target.height;
                int changed = 0, inside = 0, outside = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                int uiX0 = 24, uiX1 = 120, uiY0 = h0 - 24 - 64, uiY1 = h0 - 24;
                for (int py = 0; py < h0; ++py)
                    for (int px = 0; px < w0; ++px)
                    {
                        int off = (py * w0 + px) * 4;
                        if (preBytes[off] != postBytes[off] || preBytes[off + 1] != postBytes[off + 1] ||
                            preBytes[off + 2] != postBytes[off + 2] || preBytes[off + 3] != postBytes[off + 3])
                        {
                            ++changed;
                            if (px >= uiX0 && px < uiX1 && py >= uiY0 && py < uiY1) ++inside; else ++outside;
                            minX = Math.Min(minX, px); maxX = Math.Max(maxX, px);
                            minY = Math.Min(minY, py); maxY = Math.Max(maxY, py);
                        }
                    }
                Require(inside == 96 * 64, $"Independent UI overlay did not fill its marker rect: inside={inside} outside={outside}");
                Require(disabledSceneRenderers > 0, "Independent UI probe did not isolate scene renderers.");
                string uiDir = Path.Combine(s_Dir, "dofui", segment, lane.ToString());
                Directory.CreateDirectory(uiDir);
                string uiPrefix = Path.Combine(uiDir, $"{ordinal:000}");
                File.WriteAllBytes(uiPrefix + "-PreUi.raw", preBytes);
                File.WriteAllBytes(uiPrefix + "-UiOverlay.raw", uiBytes);
                File.WriteAllBytes(uiPrefix + "-PostUi.raw", postBytes);
                receipt.Add(new XElement("dofUiSample", new XAttribute("segment", segment), new XAttribute("lane", lane),
                    new XAttribute("ordinal", ordinal), new XAttribute("admission", admission), new XAttribute("unityFrame", frame),
                    new XAttribute("width", w0), new XAttribute("height", h0), new XAttribute("dofActive", dofActive),
                    new XAttribute("uiChanged", changed), new XAttribute("uiInside", inside), new XAttribute("uiOutside", outside),
                    new XAttribute("uiDisabledSceneRenderers", disabledSceneRenderers), new XAttribute("mainCameraEnabled", camera.enabled),
                    new XAttribute("uiOverlayWidth", s_DofUiTarget.width), new XAttribute("uiOverlayHeight", s_DofUiTarget.height),
                    new XAttribute("uiComposite", "AlphaOverAfterDof"),
                    new XAttribute("uiMinX", minX), new XAttribute("uiMinY", minY),
                    new XAttribute("uiMaxX", maxX), new XAttribute("uiMaxY", maxY)));
                receipt.Save(path);
            }
            if (lane != RenderLedger.Lane.RR)
            {
                var branches = RecordBranchProbes(probe, lane.ToString(), admission, frame);
                var rtr = branches.Element("RTR");
                Require((int)rtr.Attribute("dispatches") == 1 &&
                    (int)rtr.Attribute("denoiseCalls") == (lane == RenderLedger.Lane.Classic ? 1 : 0),
                    $"B2 {lane} did not render through its intended RTR path.");
                if (lane == RenderLedger.Lane.Noisy)
                    Require(HasFreshReplayInput(branches), "B2 Noisy lane did not remain on the fresh noisy path.");
                receipt.Add(branches);
            }
            float multiplier = ReadExposureMultiplier(boundExposure);
            if (Item5Capture && segment != null)
            {
                item5Lane = lane; item5Segment = segment; item5Ordinal = ordinal;
                item5Admission = admission; item5Frame = frame; item5Size = inputSize;
                if (Item5Sss)
                {
                    item5SssLane = lane; item5SssSegment = segment; item5SssOrdinal = ordinal;
                    item5SssAdmission = admission; item5SssFrame = frame; item5SssSize = inputSize;
                }
            }
            if (segment != null && !PerfCapture)
            {
                byte[] capturedBytes;
                if (DofUi)
                {
                    Require(dofUiPreBytes != null, "DoF/UI capture requires the pre-UI admitted B2 color.");
                    capturedBytes = dofUiPreBytes;
                }
                else
                {
                    var pixels = AsyncGPUReadback.Request(s_Target, 0);
                    pixels.WaitForCompletion();
                    Require(!pixels.hasError, "Could not read the admitted final B2 color.");
                    capturedBytes = pixels.GetData<byte>().ToArray();
                }
                s_RenderLedger.RecordCapture(admission, frame, lane, segment, ordinal, inputSize,
                    new Vector2Int(s_Target.width, s_Target.height), camera.transform.position, camera.transform.rotation,
                    multiplier, capturedBytes);
                if (B2Rigid)
                {
                    Require(geometryObservations == 1 && depthReadback != null && motionReadback != null,
                        "Missing same-frame rigid live depth/MV readback.");
                    rigid.Save(lane, ordinal, admission, frame, inputSize, depthReadback, motionReadback, rasterOffset);
                    receipt.Add(new XElement("rigidRuntime", new XAttribute("segment", segment), new XAttribute("ordinal", ordinal),
                        new XAttribute("admission", admission), new XAttribute("unityFrame", frame),
                        new XAttribute("jitter", FormattableString.Invariant($"{taaJitter.x:R},{taaJitter.y:R}")),
                        new XAttribute("jitterOffset", FormattableString.Invariant($"{-taaJitter.x:R},{-taaJitter.y:R}")),
                        new XAttribute("rasterOffset", FormattableString.Invariant($"{rasterOffset.x:R},{rasterOffset.y:R}")),
                        new XAttribute("mvecScale", "1,1"), new XAttribute("motionVectorsJittered", motionVectorsJittered),
                        new XAttribute("depthInverted", depthInverted), new XAttribute("depthJittered", depthJittered),
                        new XAttribute("cameraPosition", FormattableString.Invariant($"{camera.transform.position.x:R},{camera.transform.position.y:R},{camera.transform.position.z:R}"))));
                    receipt.Save(path);
                }
            }
            if (lane == RenderLedger.Lane.RR)
                receipt.Add(new XElement("rrInput", new XAttribute("segment", segment ?? "registration"),
                    new XAttribute("ordinal", ordinal), new XAttribute("admission", admission), new XAttribute("unityFrame", frame),
                    new XAttribute("guards", guards), new XAttribute("inputCalls", inputCalls), new XAttribute("phase", phase)));
            return (frame, admission, multiplier, guards);
        }

        ulong registrationGeneration = 0, target = 0, completed = 0;
        int registrationTicket = 0;
        service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
        yield return null;
        Draw(RenderLedger.Lane.RR, null, 0, 0);
        while (!backend.TryFinishRegistration(out registrationGeneration, out registrationTicket, out target, out completed))
            yield return null;
        Require(s_RenderLedger.TryFinishRrFrame() && s_RenderLedger.EvaluateCalls == 0, "B2 registration must not evaluate.");
        receipt.Add(new XElement("registration", new XAttribute("generation", registrationGeneration), new XAttribute("ticket", registrationTicket),
            new XAttribute("target", target), new XAttribute("completed", completed)));
        receipt.Save(path);

        int successful = 0, fallbackVerified = 0;
        ulong lastWork = 0, lastBoundary = target;
        bool evidenceFailed = false, postFailChecked = false;
        var lanes = FailEvalLive ? new[] { RenderLedger.Lane.RR } :
            B2Rigid || SrMutual ? new[] { RenderLedger.Lane.RR } :
            PerfCapture ? new[] { RenderLedger.Lane.Classic, RenderLedger.Lane.RR } :
            new[] { RenderLedger.Lane.Noisy, RenderLedger.Lane.Classic, RenderLedger.Lane.RR };
        var segments = FailEvalLive ? new[] { ("static", StaticSamples, false) } :
            B2Rigid ? new[] { ("rigid", StaticSamples, true) } :
            SrMutual ? new[] { ("static", StaticSamples, false) } :
            Item5Capture ? new[] { ("static", StaticSamples, false) } :
            new[] { ("static", StaticSamples, false), ("moving", MovingSamples, true) };
        if (PerfCapture)
        {
            s_PerfSuppressHook = suppressHook;
            suppressHook.SetValue(null, true);
            var csv = new List<string>
            {
                "lane,index,unityFrame,admission,renderCallMs,finishWaitMs,frameIntervalMs,gcAllocBytes,gen0,gen1,gen2,totalAllocatedBytes,totalReservedBytes,monoUsedBytes,tempAllocatorBytes,graphicsDriverBytes,sdkSuccess"
            };
            long totalGc = 0;
            int startGen0 = GC.CollectionCount(0), startGen1 = GC.CollectionCount(1), startGen2 = GC.CollectionCount(2);
            long startAllocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            long startReserved = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong();
            long startMono = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            long startGraphics = UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver();
            double Percentile(List<double> values, double percentile)
            {
                var sorted = values.OrderBy(value => value).ToList();
                int index = Mathf.Clamp((int)Math.Round((sorted.Count - 1) * percentile), 0, sorted.Count - 1);
                return sorted[index];
            }
            foreach (var lane in lanes)
            {
                bool evaluate = lane == RenderLedger.Lane.RR;
                int samples = evaluate ? PerfRrSamples : StaticSamples;
                service.RequestedMode = evaluate ? DlssRRRequestedMode.RayReconstruction : DlssRRRequestedMode.Off;
                HDCamera.GetOrCreate(camera).Reset();
                if (evaluate) service.RequestResetHistory(id);
                for (int i = 0; i < Warmup; ++i)
                {
                    yield return null;
                    Draw(evaluate ? RenderLedger.Lane.Noisy : lane, null, i, (i + 1) % 32);
                }
                var renderCall = new List<double>();
                var finishWait = new List<double>();
                var frameInterval = new List<double>();
                var gcAlloc = new List<double>();
                long laneStart = Stopwatch.GetTimestamp();
                for (int i = 0; i < samples; ++i)
                {
                    long gcStart = GC.GetAllocatedBytesForCurrentThread();
                    int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                    long frameStart = Stopwatch.GetTimestamp();
                    yield return null;
                    int phase = (Warmup + i + 1) % 32;
                    var renderWatch = Stopwatch.StartNew();
                    var row = Draw(lane, "perf", i, phase);
                    renderWatch.Stop();
                    double finishMs = 0;
                    bool sdkOk = true;
                    if (evaluate)
                    {
                        var finishWatch = Stopwatch.StartNew();
                        for (int wait = 0; !s_RenderLedger.TryFinishRrFrame(recordIncompleteReadbacks: true); ++wait)
                        {
                            Require(wait < 60, "Perf RR frame did not finish; leave its lease pinned.");
                            yield return null;
                        }
                        finishWatch.Stop();
                        finishMs = finishWatch.Elapsed.TotalMilliseconds;
                        sdkOk = row.guardCalls == 1 && s_RenderLedger.LastRrSdkSuccess;
                        Require(sdkOk, $"Perf RR evaluate did not succeed at ordinal {i}.");
                        if (s_RenderLedger.LastRrWork > lastWork) lastWork = s_RenderLedger.LastRrWork;
                        if (s_RenderLedger.LastRrBoundary > lastBoundary) lastBoundary = s_RenderLedger.LastRrBoundary;
                        ++successful;
                    }
                    long frameEnd = Stopwatch.GetTimestamp();
                    long gcDelta = GC.GetAllocatedBytesForCurrentThread() - gcStart;
                    double renderMs = renderWatch.Elapsed.TotalMilliseconds;
                    double intervalMs = (frameEnd - frameStart) * 1000.0 / Stopwatch.Frequency;
                    renderCall.Add(renderMs);
                    finishWait.Add(finishMs);
                    frameInterval.Add(intervalMs);
                    gcAlloc.Add(gcDelta);
                    totalGc += gcDelta;
                    csv.Add(FormattableString.Invariant(
                        $"{lane},{i},{row.unityFrame},{row.admission},{renderMs:R},{finishMs:R},{intervalMs:R},{gcDelta},{gen0},{gen1},{gen2},{UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()},{UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()},{UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()},{UnityEngine.Profiling.Profiler.GetTempAllocatorSize()},{UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver()},{sdkOk}"));
                }
                double laneSeconds = (Stopwatch.GetTimestamp() - laneStart) / (double)Stopwatch.Frequency;
                receipt.Add(new XElement("perfSummary", new XAttribute("lane", lane), new XAttribute("samples", samples),
                    new XAttribute("evaluates", evaluate ? samples : 0), new XAttribute("wallSeconds", laneSeconds),
                    new XAttribute("renderCallMsP50", Percentile(renderCall, 0.5)), new XAttribute("renderCallMsP95", Percentile(renderCall, 0.95)),
                    new XAttribute("renderCallMsMax", renderCall.Max()),
                    new XAttribute("finishWaitMsP50", Percentile(finishWait, 0.5)), new XAttribute("finishWaitMsP95", Percentile(finishWait, 0.95)),
                    new XAttribute("finishWaitMsMax", finishWait.Max()),
                    new XAttribute("frameIntervalMsP50", Percentile(frameInterval, 0.5)), new XAttribute("frameIntervalMsP95", Percentile(frameInterval, 0.95)),
                    new XAttribute("frameIntervalMsMax", frameInterval.Max()),
                    new XAttribute("gcAllocBytesPerFrameMean", gcAlloc.Average()), new XAttribute("gcAllocBytesPerFrameMax", gcAlloc.Max())));
                receipt.Save(path);
                yield return null;
            }
            File.WriteAllLines(Path.Combine(s_Dir, "Perf.csv"), csv);
            receipt.Add(new XElement("perfTotals", new XAttribute("classicFrames", StaticSamples),
                new XAttribute("rrEvaluations", PerfRrSamples), new XAttribute("rrSuccess", successful),
                new XAttribute("gcAllocBytesTotal", totalGc),
                new XAttribute("gcGen0Delta", GC.CollectionCount(0) - startGen0),
                new XAttribute("gcGen1Delta", GC.CollectionCount(1) - startGen1),
                new XAttribute("gcGen2Delta", GC.CollectionCount(2) - startGen2),
                new XAttribute("totalAllocatedStart", startAllocated),
                new XAttribute("totalAllocatedEnd", UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()),
                new XAttribute("totalReservedStart", startReserved),
                new XAttribute("totalReservedEnd", UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong()),
                new XAttribute("monoUsedStart", startMono),
                new XAttribute("monoUsedEnd", UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong()),
                new XAttribute("graphicsDriverStart", startGraphics),
                new XAttribute("graphicsDriverEnd", UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver()),
                new XAttribute("graphicsMemorySize", SystemInfo.graphicsMemorySize),
                new XAttribute("unityVersion", Application.unityVersion),
                new XAttribute("graphicsDevice", SystemInfo.graphicsDeviceName)));
            receipt.Save(path);
        }
        else
        {
        foreach (var (segment, samples, moving) in segments)
        {
            foreach (var lane in lanes)
            {
                service.RequestedMode = lane == RenderLedger.Lane.RR ? DlssRRRequestedMode.RayReconstruction : DlssRRRequestedMode.Off;
                HDCamera.GetOrCreate(camera).Reset();
                if (lane == RenderLedger.Lane.RR) service.RequestResetHistory(id);
                for (int i = 0; i < Warmup; ++i)
                {
                    yield return null;
                    if (moving) ApplyMotionSample(0);
                    int phase = (i + 1) % 32;
                    Draw(lane == RenderLedger.Lane.RR ? RenderLedger.Lane.Noisy : lane, null, i, phase);
                }
                for (int i = 0; i < samples && !evidenceFailed; ++i)
                {
                    yield return null;
                    int motionSample = moving ? MotionStart + i : 0;
                    if (moving) ApplyMotionSample(motionSample);
                    int phase = moving ? (motionSample + 1) % 32 : (Warmup + i + 1) % 32;
                    var row = Draw(lane, segment, i, phase);
                    if (Item5Capture)
                    {
                        for (int wait = 0; (item5Before == null || item5After == null) && item5MaskError == null && wait < 120; ++wait)
                            yield return null;
                        FinishItem5Mask();
                        if (Item5Sss)
                        {
                            for (int wait = 0; (item5SssBefore == null || item5SssAfter == null) && item5SssMaskError == null && wait < 120; ++wait)
                                yield return null;
                            FinishItem5SssMask();
                        }
                    }
                    if (lane == RenderLedger.Lane.RR)
                    {
                        bool failFrame = FailEvalLive && i == 1;
                        for (int wait = 0; !s_RenderLedger.TryFinishRrFrame(recordIncompleteReadbacks: wait >= 12); ++wait)
                        {
                            Require(wait < 60, "B2 RR frame did not finish; leave its lease pinned.");
                            yield return null;
                        }
                        bool valid = row.guardCalls == 1 && (failFrame
                            ? s_RenderLedger.LastRrOutcome == DlssRRExecutionOutcome.SpatialFallback &&
                              s_RenderLedger.LastRrSdkResult is int failedSdk && failedSdk != 0 &&
                              s_RenderLedger.LastRrFailure != 0 && s_RenderLedger.LastRrFallbackProven && !s_RenderLedger.LastRrValidated
                            : s_RenderLedger.LastRrValidated);
                        if (s_RenderLedger.LastRrWork > lastWork) lastWork = s_RenderLedger.LastRrWork;
                        if (s_RenderLedger.LastRrBoundary > lastBoundary) lastBoundary = s_RenderLedger.LastRrBoundary;
                        if (valid && failFrame) ++fallbackVerified; else if (valid) ++successful;
                        receipt.Add(new XElement("rrSample", new XAttribute("segment", segment), new XAttribute("ordinal", i),
                            new XAttribute("admission", row.admission), new XAttribute("unityFrame", row.unityFrame),
                            new XAttribute("actualExposure", row.multiplier), new XAttribute("sdkImageVerified", valid && !failFrame),
                            new XAttribute("submittedReset", s_RenderLedger.LastRrReset),
                            new XAttribute("outcome", s_RenderLedger.LastRrOutcome),
                            new XAttribute("sdkResult", s_RenderLedger.LastRrSdkResult),
                            new XAttribute("failure", s_RenderLedger.LastRrFailure),
                            new XAttribute("fallbackProven", failFrame && s_RenderLedger.LastRrFallbackProven)));
                        receipt.Save(path);
                        evidenceFailed |= !valid;
                        if (failFrame && valid)
                        {
                            int failureCode = s_RenderLedger.LastRrFailure;
                            service.ReportCameraState(id, DlssRRActiveMode.Off, DlssRRAvailability.Faulted,
                                DlssRRExecutionOutcome.SpatialFallback, failureCode, "");
                            uint beforePostEvaluate = s_RenderLedger.EvaluateCalls;
                            yield return null;
                            var postRow = Draw(RenderLedger.Lane.Classic, "postfail", 0, (Warmup + i + 2) % 32);
                            var latchSnap = service.GetCameraSnapshot(id);
                            bool latchOk = postRow.guardCalls == 0 && s_RenderLedger.EvaluateCalls == beforePostEvaluate &&
                                latchSnap.ActiveMode == DlssRRActiveMode.Off && latchSnap.Availability == DlssRRAvailability.Faulted &&
                                latchSnap.LastExecutionOutcome == DlssRRExecutionOutcome.SpatialFallback &&
                                latchSnap.FailureCode == failureCode && latchSnap.FailureReason == "Execution failure";
                            receipt.Add(new XElement("failEvalLatch", new XAttribute("admission", postRow.admission),
                                new XAttribute("unityFrame", postRow.unityFrame), new XAttribute("guardCalls", postRow.guardCalls),
                                new XAttribute("evaluateCallsBefore", beforePostEvaluate), new XAttribute("evaluateCallsAfter", s_RenderLedger.EvaluateCalls),
                                new XAttribute("activeMode", latchSnap.ActiveMode), new XAttribute("availability", latchSnap.Availability),
                                new XAttribute("outcome", latchSnap.LastExecutionOutcome), new XAttribute("failureCode", latchSnap.FailureCode),
                                new XAttribute("failureReason", latchSnap.FailureReason ?? string.Empty), new XAttribute("latched", latchOk)));
                            receipt.Save(path);
                            evidenceFailed |= !latchOk;
                            postFailChecked |= latchOk;
                        }
                    }
                }
                receipt.Add(new XElement("laneComplete", new XAttribute("segment", segment), new XAttribute("lane", lane),
                    new XAttribute("evaluates", s_RenderLedger.EvaluateCalls)));
                receipt.Save(path);
                if (evidenceFailed) break;
            }
            if (evidenceFailed) break;
        }
        }
        ApplyMotionSample(0);
        service.RequestedMode = DlssRRRequestedMode.Off;
        if (SrMutual)
        {
            HDCamera.GetOrCreate(camera).Reset();
            for (int i = 0; i < 2; ++i)
            {
                yield return null;
                RenderEligibleProductionCamera(camera);
                receipt.Add(RecordSrProbe("sr-" + (i + 1), 0, Time.frameCount));
                receipt.Save(path);
            }
            service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
            HDCamera.GetOrCreate(camera).Reset();
            service.RequestResetHistory(id);
            yield return null;
            Draw(RenderLedger.Lane.Noisy, null, 0, 1);
            yield return null;
            var returnRow = Draw(RenderLedger.Lane.RR, "srreturn", 0, 2);
            for (int wait = 0; !s_RenderLedger.TryFinishRrFrame(recordIncompleteReadbacks: wait >= 12); ++wait)
            {
                Require(wait < 60, "SR mutual return RR frame did not finish; leave its lease pinned.");
                yield return null;
            }
            bool returnValid = returnRow.guardCalls == 1 && s_RenderLedger.LastRrValidated;
            if (s_RenderLedger.LastRrWork > lastWork) lastWork = s_RenderLedger.LastRrWork;
            if (s_RenderLedger.LastRrBoundary > lastBoundary) lastBoundary = s_RenderLedger.LastRrBoundary;
            if (returnValid) ++successful;
            receipt.Add(new XElement("rrSample", new XAttribute("segment", "srreturn"), new XAttribute("ordinal", 0),
                new XAttribute("admission", returnRow.admission), new XAttribute("unityFrame", returnRow.unityFrame),
                new XAttribute("actualExposure", returnRow.multiplier), new XAttribute("sdkImageVerified", returnValid),
                new XAttribute("submittedReset", s_RenderLedger.LastRrReset)));
            receipt.Save(path);
            evidenceFailed |= !returnValid;
            service.RequestedMode = DlssRRRequestedMode.Off;
            HDCamera.GetOrCreate(camera).Reset();
            yield return null;
            RenderEligibleProductionCamera(camera);
            receipt.Add(RecordSrProbe("sr-after-return", 0, Time.frameCount));
            receipt.Save(path);
        }
        if (lastWork != 0)
        {
            Require(backend.TrySubmitRelease(), "B2 RELEASE was not submitted.");
            int ticket;
            ulong last, release, done;
            for (int i = 0; !backend.TryFinishRetirement(out ticket, out last, out release, out done); ++i)
            {
                Require(i < 60, "B2 RELEASE or exact RTHandle ACK did not complete.");
                if (i < 8 && !s_RenderLedger.AlreadyRendered(Time.frameCount)) Render();
                yield return null;
            }
            Require(last == lastWork && release > lastBoundary && done >= release, "Release did not cover final B2 work.");
            receipt.Add(new XElement("release", new XAttribute("ticket", ticket), new XAttribute("lastWork", last),
                new XAttribute("target", release), new XAttribute("completed", done)));
        }
        else
            Require(backend.TryDiscardExecutionRegistration(), "Unused B2 registration could not be returned safely.");
        receipt.SetAttributeValue("result", evidenceFailed ? "EvidenceRejected" : PerfCapture ? "PerfCaptured" : "CapturedNotMeasured");
        receipt.SetAttributeValue("sdkCalls", s_RenderLedger.EvaluateCalls);
        receipt.Save(path);
        if (Item5Capture)
            receipt.Save(Path.Combine(s_Dir, "Item5Capture.xml"));
        if (Item5Sss)
            receipt.Save(Path.Combine(s_Dir, "Item5SssCapture.xml"));
        if (B2Rigid)
            receipt.Save(Path.Combine(s_Dir, "RigidLive.xml"));
        if (PerfCapture)
            receipt.Save(Path.Combine(s_Dir, "PerfCapture.xml"));
        Require(!evidenceFailed && (FailEvalLive ? successful == 1 && fallbackVerified == 1 && postFailChecked
                : successful == (PerfCapture ? PerfRrSamples : StaticSamples + MovingSamples + (SrMutual ? 1 : 0))),
            "B2 driver did not complete the required three-lane sequence.");
        Require(!B2Rigid || successful == StaticSamples, "B2 rigid live did not complete the required RR rigid sequence.");
        Require(!PerfCapture || successful == PerfRrSamples && s_RenderLedger.EvaluateCalls == PerfRrSamples,
            "Perf capture did not complete the required steady-state RR sequence.");
        Require(!Item5Capture || item5MaskCount == lanes.Length * StaticSamples,
            "Item5 did not export the required same-frame contribution masks.");
        Require(!Item5Sss || item5SssMaskCount == lanes.Length * StaticSamples,
            "Item5 SSS did not export the required same-frame contribution masks.");
        Require(!DofUi || receipt.Elements("dofUiSample").Count() == lanes.Length * StaticSamples,
            "DoF/UI probe did not export the required same-frame UI transition evidence.");
    }

    static IEnumerator<object> RunR5b(ulong device, Camera camera, DlssRRCameraBinding binding, Exposure exposure, bool stableMetering)
    {
        var backend = R5bExecution ? DlssRREditorRegistrationBackend.BeginExecution(device, R5bStage) :
            new DlssRREditorRegistrationBackend(device, allocationOnly: true, frameControl: true);
        if (R5bExecution) s_RenderLedger.BindExecution(backend);
        using var service = new DLSSRRRuntimeService(backend) { RequestedQuality = DlssRRQualityMode.DLAA };
        service.Register();
        int id = camera.GetInstanceID();
        binding.Rebind();
        Require(binding.CertifyContent(Array.Empty<ulong>()), "R5b requires the signed static Sponza inventory.");
        Require(service.QuerySupport(out var supportCode, out var reason), $"R5b SDK support: {supportCode} {reason}");
        exposure.adaptationMode.Override(stableMetering || R5bProgressiveMetering ? AdaptationMode.Progressive : AdaptationMode.Fixed);
        var receipt = new XElement("r5b-d10", new XAttribute("stage", R5bBeforeEvaluate ? "before-evaluate" : R5bLive ? "formal" : "rehearsal"),
            new XAttribute("result", "Incomplete"), new XAttribute("viewport", unchecked((uint)id)), new XAttribute("device", device));
        string path = Path.Combine(s_Dir, "R5bD10.xml");
        receipt.Save(path);
        var type = typeof(HDRenderPipeline).Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRGuideCapture", true);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var inputHook = type.GetField("AllocationInputObserved", flags);
        var guardHook = type.GetField("ReplayFreshInputVerified", flags);
        var branchType = type.Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRBranchProbe", true);
        var branchHook = branchType.GetField("current", flags);
        var phaseHook = typeof(HDCamera).GetField("RRReplayJitterPhase", flags);
        var meteringHook = typeof(HDRenderPipeline).GetField("rrHistogramObserved", flags);
        Require(new[] { inputHook, guardHook, branchHook, phaseHook, meteringHook }.All(f => f != null && f.GetValue(null) == null),
            "R5b requires exclusive per-camera witness hooks.");
        int automaticWarmup = stableMetering ? 24 : R5bWarmup;
        bool freshMetering = stableMetering || R5bWarmFreshMetering;
        if (stableMetering)
            receipt.Add(new XElement("meteringSchedule", new XAttribute("deltaTime", Time.captureDeltaTime), new XAttribute("adaptation", exposure.adaptationMode.value),
                new XAttribute("automaticWarmup", automaticWarmup), new XAttribute("sampling", "cycling")));
        var metering = R5bMeteringProbe ? new XElement("histogram-metering", new XAttribute("viewport", unchecked((uint)id)),
            new XAttribute("warmupFrames", automaticWarmup), new XAttribute("captureDeltaTime", Time.captureDeltaTime),
            new XAttribute("rasterPhase", R5bHoldRasterPhase ? "held" : "cycling"),
            new XAttribute("rrWarmup", R5bWarmFreshMetering ? "fresh-noisy" : "classic"),
            new XAttribute("adaptation", exposure.adaptationMode.value),
            new XAttribute("lightToDark", exposure.adaptationSpeedLightToDark.value),
            new XAttribute("darkToLight", exposure.adaptationSpeedDarkToLight.value)) : null;
        string meteringDirectory = Path.Combine(s_Dir, "metering");
        if (metering != null) Directory.CreateDirectory(meteringDirectory);
        var guideJoin = R5bGuideJoin ? new R5bGuideWitness(type, camera) : null;

        (int unityFrame, int admission, float multiplier, int guardCalls) Draw(RenderLedger.Lane lane, int phase,
            string segment = null, int ordinal = 0, bool armDry = false)
        {
            int frame = Time.frameCount, admission = s_Frames + 1, inputCalls = 0, guards = 0, ended = 0;
            bool matchingInput = false;
            var probe = CreateBranchProbes(branchType, camera, lane == RenderLedger.Lane.Noisy || lane == RenderLedger.Lane.RR && segment != null);
            Vector2Int inputSize = default;
            RenderTexture boundExposure = null;
            XElement branches = null;
            void CameraEnd(ScriptableRenderContext _, Camera endedCamera)
            {
                if (endedCamera != camera) return;
                Require(Time.frameCount == frame && ++ended == 1, "Duplicate or out-of-frame R5b camera callback.");
                var hd = HDCamera.GetOrCreate(camera);
                inputSize = new Vector2Int(hd.actualWidth, hd.actualHeight);
                boundExposure = BoundExposure(camera);
            }
            void OnInput(Texture source, Texture input, Vector2Int size)
            {
                ++inputCalls;
                matchingInput = Time.frameCount == frame && s_Frames == admission && source.GetInstanceID() != input.GetInstanceID() &&
                    size.x == s_Target.width && size.y == s_Target.height && source.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat &&
                    input.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat;
            }
            bool Fresh()
            {
                ++guards;
                branches = RecordBranchProbes(probe, "R5bRawInput", admission, frame);
                return segment != null && guards == 1 && inputCalls == 1 && matchingInput && HasFreshReplayInput(branches);
            }
            bool observeMetering = metering != null && exposure.mode.value == ExposureMode.AutomaticHistogram;
            int rasterPhase = observeMetering && R5bHoldRasterPhase ? R5bWarmup : phase % 32;
            XElement meteringFrame = null;
            byte[] hdr = null;
            uint[] bins = null;
            float[] previous = null, next = null;
            void OnHistogram(HDCamera current, CommandBuffer commands, Texture source, Texture previousSlot, Texture nextSlot,
                ComputeBuffer histogram, Vector2Int viewport, bool historyReset)
            {
                if (current.camera != camera) return;
                Require(meteringFrame == null && s_Frames == admission && Time.frameCount == frame &&
                    viewport.x == s_Target.width && viewport.y == s_Target.height &&
                    source.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat && previousSlot != nextSlot,
                    "Histogram probe did not observe the admitted camera and distinct exposure slots.");
                meteringFrame = new XElement("frame", new XAttribute("admission", admission), new XAttribute("unityFrame", frame),
                    new XAttribute("lane", lane), new XAttribute("requestedLane", service.RequestedMode == DlssRRRequestedMode.Off ? "Classic" : "RR"),
                    new XAttribute("ordinal", segment == null ? -1 : ordinal), new XAttribute("phase", rasterPhase), new XAttribute("deltaTime", Time.deltaTime),
                    new XAttribute("jitterX", current.taaJitter.x), new XAttribute("jitterY", current.taaJitter.y),
                    new XAttribute("width", viewport.x), new XAttribute("height", viewport.y), new XAttribute("historyReset", historyReset),
                    new XAttribute("sourceTexture", source.GetInstanceID()), new XAttribute("previousTexture", previousSlot.GetInstanceID()),
                    new XAttribute("nextTexture", nextSlot.GetInstanceID()));
                commands.RequestAsyncReadback(source, 0, 0, viewport.x, 0, viewport.y, 0, 1, r => { if (!r.hasError) hdr = r.GetData<byte>().ToArray(); });
                commands.RequestAsyncReadback(previousSlot, 0, r => { if (!r.hasError) previous = r.GetData<float>().ToArray(); });
                commands.RequestAsyncReadback(nextSlot, 0, r => { if (!r.hasError) next = r.GetData<float>().ToArray(); });
                commands.RequestAsyncReadback(histogram, r => { if (!r.hasError) bins = r.GetData<uint>().ToArray(); });
            }
            if (armDry) backend.ArmMotionControlFrame((uint)frame);
            phaseHook.SetValue(null, (Func<Camera, int?>)(current => current == camera ? rasterPhase : (int?)null));
            if (observeMetering)
                meteringHook.SetValue(null, (Action<HDCamera, CommandBuffer, Texture, Texture, Texture, ComputeBuffer, Vector2Int, bool>)OnHistogram);
            branchHook.SetValue(null, probe);
            inputHook.SetValue(null, (Action<Texture, Texture, Vector2Int>)OnInput);
            guardHook.SetValue(null, (Func<bool>)Fresh);
            bool joinGuides = guideJoin != null && lane == RenderLedger.Lane.RR && segment != null && ordinal == 0;
            if (joinGuides) guideJoin.Attach(backend, frame, admission);
            RenderPipelineManager.endCameraRendering += CameraEnd;
            try
            {
                RenderEligibleProductionCamera(camera, lane);
                if (joinGuides) AsyncGPUReadback.WaitAllRequests();
            }
            finally
            {
                if (joinGuides) guideJoin.Detach(backend);
                RenderPipelineManager.endCameraRendering -= CameraEnd;
                foreach (var hook in new[] { inputHook, guardHook, branchHook, phaseHook, meteringHook }) hook.SetValue(null, null);
            }
            AsyncGPUReadback.WaitAllRequests();
            Require(ended == 1 && boundExposure, "Missing the actual R5b camera output or exposure binding.");
            if (branches != null) receipt.Add(branches);
            if (lane == RenderLedger.Lane.Classic && segment != null)
                Require((int)RecordBranchProbes(probe, "Classic", admission, frame).Element("RTR").Attribute("denoiseCalls") == 1,
                    "R5b Classic comparator did not run its reflection denoiser.");
            float multiplier = ReadExposureMultiplier(boundExposure);
            if (stableMetering)
                Require(Mathf.Abs(Time.deltaTime - 1f / 60f) < 1e-7f, "R5b requires its fixed metering timebase.");
            XElement warmBranches = null;
            if (lane == RenderLedger.Lane.Noisy)
            {
                warmBranches = RecordBranchProbes(probe, "R5bMeteringWarmup", admission, frame);
                Require(HasFreshReplayInput(warmBranches) && (string)warmBranches.Element("SSGI").Attribute("indirectDiffuseRoute") == "Off" &&
                    guards == 0 && inputCalls == 0, "Metering warmup did not remain on the fresh HDR path without a Native batch.");
                if (R5bLive) receipt.Add(new XElement("preheat", new XAttribute("phase", rasterPhase), new XAttribute("deltaTime", Time.deltaTime), warmBranches));
            }
            if (observeMetering)
            {
                Require(meteringFrame != null && hdr?.LongLength == (long)s_Target.width * s_Target.height * 8 && bins?.Length == 128 &&
                    bins.Any(v => v != 0) && previous?.Length == 2 && next?.Length == 2 && previous[0] > 0 && next[0] > 0 &&
                    previous.Concat(next).All(v => !float.IsNaN(v) && !float.IsInfinity(v)), "Missing or invalid histogram GPU readbacks.");
                string rawName = admission.ToString(CultureInfo.InvariantCulture) + "-MeteringInput.rgba16f";
                using (var raw = new FileStream(Path.Combine(meteringDirectory, rawName), FileMode.CreateNew))
                    raw.Write(hdr, 0, hdr.Length);
                using var sha = SHA256.Create();
                meteringFrame.Add(new XAttribute("boundTexture", boundExposure.GetInstanceID()), new XAttribute("boundMultiplier", multiplier),
                    new XAttribute("previousMultiplier", previous[0]), new XAttribute("previousEV", previous[1]),
                    new XAttribute("nextMultiplier", next[0]), new XAttribute("nextEV", next[1]), new XAttribute("raw", rawName),
                    new XAttribute("sha256", BitConverter.ToString(sha.ComputeHash(hdr)).Replace("-", "").ToLowerInvariant()),
                    new XElement("bins", string.Join(" ", bins)));
                if (warmBranches != null) meteringFrame.Add(warmBranches);
                metering.Add(meteringFrame);
                metering.Save(Path.Combine(meteringDirectory, "Histogram.xml"));
            }
            if (segment != null)
            {
                var pixels = AsyncGPUReadback.Request(s_Target, 0);
                pixels.WaitForCompletion();
                Require(!pixels.hasError, "Could not read the admitted final R5b color.");
                s_RenderLedger.RecordCapture(admission, frame, lane, segment, ordinal, inputSize,
                    new Vector2Int(s_Target.width, s_Target.height), camera.transform.position, camera.transform.rotation,
                    multiplier, pixels.GetData<byte>().ToArray());
            }
            return (frame, admission, multiplier, guards);
        }

        ulong registrationGeneration = 0, target = 0, completed = 0;
        int registrationTicket = 0;
        service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
        yield return null;
        Draw(R5bExecution ? RenderLedger.Lane.RR : RenderLedger.Lane.Classic, 0);
        while (!backend.TryFinishRegistration(out registrationGeneration, out registrationTicket, out target, out completed))
            yield return null;
        if (R5bExecution) Require(s_RenderLedger.TryFinishRrFrame() && s_RenderLedger.EvaluateCalls == 0, "Registration must not evaluate.");
        receipt.Add(new XElement("registration", new XAttribute("generation", registrationGeneration), new XAttribute("ticket", registrationTicket),
            new XAttribute("target", target), new XAttribute("completed", completed)));
        receipt.Save(path);

        int successful = 0, dryBatches = 0;
        ulong lastWork = 0, lastBoundary = target;
        bool evidenceFailed = false;
        foreach (var (segment, mode) in new[] { ("fixed-exposure", ExposureMode.Fixed), ("automatic-exposure", ExposureMode.AutomaticHistogram) })
        {
            if (R5bBeforeEvaluate && mode != (R5bFixedProof ? ExposureMode.Fixed : ExposureMode.AutomaticHistogram)) continue;
            int sampleCount = R5bBeforeEvaluate ? 1 : R5bSamples;
            exposure.mode.Override(mode);
            int warmup = mode == ExposureMode.AutomaticHistogram ? automaticWarmup : R5bWarmup;
            foreach (var lane in new[] { RenderLedger.Lane.Classic, RenderLedger.Lane.RR })
            {
                service.RequestedMode = lane == RenderLedger.Lane.RR ? DlssRRRequestedMode.RayReconstruction : DlssRRRequestedMode.Off;
                HDCamera.GetOrCreate(camera).Reset();
                if (lane == RenderLedger.Lane.RR) service.RequestResetHistory(id);
                for (int i = 0; i < warmup; ++i)
                {
                    yield return null;
                    bool autoCut = lane == RenderLedger.Lane.RR && mode == ExposureMode.AutomaticHistogram && i == 0;
                    bool noisyWarmup = freshMetering && lane == RenderLedger.Lane.RR && mode == ExposureMode.AutomaticHistogram && !autoCut;
                    var warmupLane = autoCut ? RenderLedger.Lane.RR : noisyWarmup ? RenderLedger.Lane.Noisy : RenderLedger.Lane.Classic;
                    var row = Draw(warmupLane, i, armDry: R5bRehearsal && autoCut);
                    if (noisyWarmup)
                        Require(R5bExecution ? !backend.ExecutionAwaitingReceipt && backend.ExecutionCounts() == ((uint)s_Frames, (uint)successful) :
                            backend.AllocationHandoffEntries == dryBatches && s_RenderLedger.EvaluateCalls == 0,
                            "Fresh metering warmup reserved a Native batch.");
                    if (autoCut)
                    {
                        var cut = service.GetCameraSnapshot(id);
                        bool noCall = R5bExecution ? !backend.ExecutionAwaitingReceipt && s_RenderLedger.TryFinishRrFrame() &&
                            s_RenderLedger.EvaluateCalls == successful : backend.AllocationHandoffEntries == dryBatches;
                        bool classic = cut.ActiveMode == DlssRRActiveMode.Off && cut.LastExecutionOutcome == DlssRRExecutionOutcome.NotSubmitted;
                        bool resetPending = R5bExecution && backend.HasPendingExecutionReset;
                        evidenceFailed |= !noCall || !classic || (R5bExecution && !resetPending) || row.guardCalls != 0 ||
                            cut.FailureReason != "RR current-frame exposure unavailable or invalid.";
                        receipt.Add(new XElement("automaticCut", new XAttribute("admission", row.admission), new XAttribute("unityFrame", row.unityFrame),
                            new XAttribute("noEvaluate", noCall), new XAttribute("classic", classic), new XAttribute("resetPending", resetPending),
                            new XAttribute("reason", cut.FailureReason ?? string.Empty)));
                        receipt.Save(path);
                        Require(noCall, "Automatic cut unexpectedly entered the native handoff; stop admitting frames.");
                    }
                }
                for (int i = 0; i < sampleCount && !evidenceFailed; ++i)
                {
                    yield return null;
                    var row = Draw(lane, warmup + i, segment, i, R5bRehearsal && lane == RenderLedger.Lane.RR);
                    bool valid = true;
                    bool reset = false;
                    XElement dryHandoff = null;
                    if (lane == RenderLedger.Lane.RR && R5bExecution)
                    {
                        if (CancelExecutionProof || UnknownExecutionProof)
                        {
                            Require(backend.ExecutionAwaitingReceipt && backend.AllocationHandoffUnknown == UnknownExecutionProof &&
                                backend.AllocationHandoffEntries == (UnknownExecutionProof ? 1 : 0) &&
                                backend.OwnsAllocationLeaseWithoutCapture(unchecked((uint)id), (uint)row.unityFrame) &&
                                !backend.TrySubmitRelease(), "Faulted execution did not retain the lease and reject early release.");
                            Require(backend.TrySubmitCancelledAllocationBoundary() == CancelExecutionProof &&
                                !backend.TrySubmitCancelledAllocationBoundary(), "Only proven-unhanded work may submit one managed fallback fence.");
                            receipt.Add(new XElement("handoffFault", new XAttribute("mode", CancelExecutionProof ? "never-handed" : "ack-suppressed"),
                                new XAttribute("admission", row.admission), new XAttribute("entries", backend.AllocationHandoffEntries),
                                new XAttribute("unresolvedLeaseHeld", true), new XAttribute("earlyReleaseRejected", true),
                                new XAttribute("fallbackBoundarySubmitted", CancelExecutionProof)));
                            receipt.Save(path);
                        }
                        for (int wait = 0; !s_RenderLedger.TryFinishRrFrame(recordIncompleteReadbacks: wait >= 12); ++wait)
                        {
                            Require(wait < 60, "Live frame or GPU boundary did not finish; leave its lease pinned.");
                            yield return null;
                        }
                        reset = s_RenderLedger.LastRrReset;
                        valid = row.guardCalls == 1 && reset == (i == 0) && (R5bBeforeEvaluate
                            ? s_RenderLedger.LastRrBeforeEvaluateProven && backend.RequiresExecutionReset && s_RenderLedger.EvaluateCalls == 0
                            : s_RenderLedger.LastRrValidated);
                        if (s_RenderLedger.LastRrWork > lastWork) lastWork = s_RenderLedger.LastRrWork;
                        if (s_RenderLedger.LastRrBoundary > lastBoundary) lastBoundary = s_RenderLedger.LastRrBoundary;
                        if (valid) ++successful;
                    }
                    else if (lane == RenderLedger.Lane.RR)
                    {
                        Require(row.guardCalls == 1 && backend.AllocationHandoffEntries == dryBatches + 1,
                            "Rehearsal did not hand off exactly one zero-call frame.");
                        ulong boundary;
                        for (int wait = 0; !backend.TryFinishAllocation(out _, out _, out _, out target, out boundary, out completed, out _, out _); ++wait)
                        {
                            Require(wait < 60, "Rehearsal fence did not complete.");
                            yield return null;
                        }
                        Require(target > lastBoundary && completed >= boundary, "Rehearsal work did not advance the GPU boundary.");
                        Require(Mathf.Abs(row.multiplier - backend.FrameControlMarshalledExposure.multiplier) <= row.multiplier * 1e-7f &&
                            backend.FrameControlMarshalledExposure.scale == 1, "Rehearsal bound exposure disagrees with marshalled input.");
                        dryHandoff = new XElement("dryHandoff", new XAttribute("ticket", backend.FrameControlTicket),
                            new XAttribute("target", target), new XAttribute("boundary", boundary), new XAttribute("completed", completed),
                            new XAttribute("preExposure", backend.FrameControlMarshalledExposure.multiplier),
                            new XAttribute("exposureScale", backend.FrameControlMarshalledExposure.scale));
                        if (guideJoin != null && i == 0)
                            dryHandoff.Add(guideJoin.Save(row.admission, row.unityFrame, device, registrationGeneration, registrationTicket,
                                backend.FrameControlTicket, target, boundary, completed, row.multiplier));
                        lastWork = target;
                        lastBoundary = boundary;
                        ++dryBatches;
                    }
                    receipt.Add(new XElement("sample", new XAttribute("segment", segment), new XAttribute("lane", lane),
                        new XAttribute("ordinal", i), new XAttribute("admission", row.admission), new XAttribute("unityFrame", row.unityFrame),
                        new XAttribute("actualExposure", row.multiplier), new XAttribute("sdkImageVerified", R5bLive && lane == RenderLedger.Lane.RR && valid),
                        new XAttribute("submittedReset", reset), dryHandoff));
                    receipt.Save(path);
                    evidenceFailed |= !valid;
                }
                if (evidenceFailed) break;
            }
            if (evidenceFailed) break;
        }

        bool cancelledBootstrap = s_RenderLedger.LastExecutionCancelled;
        if ((CancelExecutionProof || UnknownExecutionProof) && !evidenceFailed)
        {
            yield return null;
            var next = Draw(RenderLedger.Lane.RR, 0);
            bool noReplay = !backend.ExecutionAwaitingReceipt && s_RenderLedger.TryFinishRrFrame() && s_RenderLedger.EvaluateCalls == 0 &&
                backend.AllocationHandoffEntries == (UnknownExecutionProof ? 1 : 0) && next.guardCalls == 0;
            bool leaseHeld = backend.OwnsAllocationLeaseWithoutCapture(unchecked((uint)id), (uint)next.unityFrame);
            Require(noReplay && leaseHeld == UnknownExecutionProof, "Next execution admission replayed work or lost tracking of the original lease.");
            receipt.Element("handoffFault").Add(new XAttribute("nextAdmission", next.admission), new XAttribute("noReplay", noReplay),
                new XAttribute("leaseHeldAfterFence", leaseHeld), new XAttribute("unpublishedReturned", cancelledBootstrap));
            receipt.Save(path);
        }
        if (cancelledBootstrap)
            Require(lastWork != 0 && !backend.TrySubmitRelease(), "Cancelled bootstrap must have a managed fallback fence and no Native release obligation.");
        else if (lastWork == 0 && R5bExecution)
            Require(backend.TryDiscardExecutionRegistration(), "Unused R5b registration could not be returned safely.");
        else
        {
            Require(backend.TrySubmitRelease(), "R5b RELEASE was not submitted.");
            int ticket;
            ulong last, release, done;
            for (int i = 0; !backend.TryFinishRetirement(out ticket, out last, out release, out done); ++i)
            {
                Require(i < 60, "R5b RELEASE or exact RTHandle ACK did not complete.");
                if (i < 8 && !s_RenderLedger.AlreadyRendered(Time.frameCount)) Render();
                yield return null;
            }
            Require(last == lastWork && release > lastBoundary && done >= release, "Release did not cover final R5b work.");
            receipt.Add(new XElement("release", new XAttribute("ticket", ticket), new XAttribute("lastWork", last),
                new XAttribute("target", release), new XAttribute("completed", done)));
        }
        receipt.SetAttributeValue("result", evidenceFailed ? "EvidenceRejected" : R5bBeforeEvaluate ? "BeforeEvaluateProven" :
            R5bLive ? "CapturedNotMeasured" : "Rehearsed");
        receipt.SetAttributeValue("sdkCalls", s_RenderLedger.EvaluateCalls);
        receipt.Save(path);
        Require(!evidenceFailed && (R5bExecution ? successful : dryBatches) == (R5bBeforeEvaluate ? 1 : R5bSamples * 2),
            "R5b driver did not complete the required exposure sequence.");
    }

    static void SaveRgbaPng(string path, Vector2Int size, byte[] raw)
    {
        var texture = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, false);
        try
        {
            texture.LoadRawTextureData(raw);
            texture.Apply(false, false);
            var png = texture.EncodeToPNG();
            using var file = new FileStream(path, FileMode.CreateNew);
            file.Write(png, 0, png.Length);
        }
        finally { Destroy(texture); }
    }

    static System.Collections.Generic.IEnumerator<object> RegisterAndAllocate(ulong deviceGeneration, XElement allocation,
        string prefix, Camera camera, DlssRRCameraBinding binding)
    {
        var backend = new DlssRREditorRegistrationBackend(deviceGeneration, allocation != null, FrameControl);
        using var service = new DLSSRRRuntimeService(backend) { RequestedQuality = DlssRRQualityMode.DLAA };
        service.Register();
        var cameraId = camera.GetInstanceID();
        binding.Rebind();
        Require(RigidScenario ? s_RigidReplay.Certify(service) : binding.CertifyContent(Array.Empty<ulong>()),
            "Could not certify the selected content scope.");
        Require(service.QuerySupport(out var supportCode, out var supportReason), $"SDK support: {supportCode} {supportReason}");
        service.RequestedMode = DlssRRRequestedMode.RayReconstruction;
        ulong generation = 0, target = 0, completed = 0;
        int ticket = 0;
        bool registered = false;
        for (int i = 0; i < 20 && !registered; ++i)
        {
            RenderEligibleProductionCamera(camera);
            if (AutomaticExposureControl) AsyncGPUReadback.WaitAllRequests();
            yield return null;
            registered = backend.TryFinishRegistration(out generation, out ticket, out target, out completed);
        }
        var state = service.GetCameraSnapshot(cameraId);
        Require(registered, $"Production registration did not complete: {state.Availability}/{state.FailureReason}");
        if (allocation != null)
        {
            if (AutomaticExposureControl)
            {
                var hd = HDCamera.GetOrCreate(camera);
                var reset = typeof(HDCamera).GetField("resetPostProcessingHistory", ProbeFields);
                Require(reset != null, "Missing HDRP exposure history flag.");
                reset.SetValue(hd, true);
                int cutFrame = Time.frameCount;
                RenderEligibleProductionCamera(camera);
                var cut = service.GetCameraSnapshot(cameraId);
                Require(cut.ActiveMode == DlssRRActiveMode.Off && cut.LastExecutionOutcome == DlssRRExecutionOutcome.NotSubmitted &&
                    cut.FailureReason == "RR current-frame exposure unavailable or invalid." && backend.WantsAllocation &&
                    backend.FrameControlTicket == 0 && backend.AllocationHandoffEntries == 0,
                    "Automatic cut must leave the existing registration without reserving a frame batch.");
                allocation.SetAttributeValue("automaticCutUnityFrame", cutFrame);
                AsyncGPUReadback.WaitAllRequests();
                yield return null;
            }
            if (RebuildControl)
            {
                Require(camera.targetTexture == s_Target, "Camera did not use the expected output target.");
                allocation.SetAttributeValue("outputTargetId", camera.targetTexture.GetInstanceID());
                allocation.SetAttributeValue("registrationCameraRender", s_Frames);
            }
            if (MotionScenario)
            {
                using var motion = CaptureMotionFallback(backend, service, camera, deviceGeneration, generation,
                    ticket, target, completed, allocation);
                while (motion.MoveNext()) yield return null;
            }
            else if (InheritedExposureControl)
            {
                using var inherited = AllocateWithInheritedExposure(backend, service, camera, deviceGeneration, generation,
                    ticket, target, completed, allocation, prefix);
                while (inherited.MoveNext()) yield return null;
            }
            else
            {
                using var receipt = AllocateAndRetire(backend, service, camera, cameraId,
                    deviceGeneration, generation, ticket, target, completed, allocation, prefix);
                while (receipt.MoveNext()) yield return null;
            }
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

    static IEnumerator<object> AllocateWithInheritedExposure(DlssRREditorRegistrationBackend backend,
        DLSSRRRuntimeService service, Camera camera, ulong deviceGeneration, ulong resourceGeneration,
        int registrationTicket, ulong registrationTarget, ulong registrationCompleted, XElement evidence, string prefix)
    {
        var setParent = typeof(HDCamera).GetMethod("SetParentCamera", ProbeFields);
        Require(setParent != null, "Missing HDRP parent exposure binding.");
        var childHd = HDCamera.GetOrCreate(camera);
        var parentObject = new GameObject("GLX automatic exposure source", typeof(Camera), typeof(HDAdditionalCameraData));
        var parent = parentObject.GetComponent<Camera>();
        var target = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGBHalf);
        try
        {
            parent.CopyFrom(camera);
            parent.enabled = false;
            parent.cullingMask = 0;
            parent.targetTexture = target;
            Require(target.Create(), "Could not create the exposure source target.");
            var data = parent.GetComponent<HDAdditionalCameraData>();
            data.xrRendering = false;
            data.hasPersistentHistory = true;
            data.customRenderingSettings = true;
            foreach (var field in new[] { FrameSettingsField.RayTracing, FrameSettingsField.SSR, FrameSettingsField.SSGI,
                         FrameSettingsField.Postprocess, FrameSettingsField.ExposureControl })
            {
                data.renderingPathCustomFrameSettings.SetEnabled(field,
                    field == FrameSettingsField.Postprocess || field == FrameSettingsField.ExposureControl);
                data.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)field] = true;
            }
            for (int i = 0; i < 2; ++i)
            {
                s_RenderLedger.AdmitRender(Time.frameCount, RenderLedger.Lane.Classic);
                parent.Render();
                AsyncGPUReadback.WaitAllRequests();
                yield return null;
            }
            var parentHd = HDCamera.GetOrCreate(parent);
            var source = BoundExposure(parent);
            float multiplier = ReadExposureMultiplier(source);
            int cameraId = camera.GetInstanceID();
            setParent.Invoke(childHd, new object[] { parentHd, true, multiplier });
            int fetchedFrame = Time.frameCount;
            RenderEligibleProductionCamera(camera);
            var rejected = service.GetCameraSnapshot(cameraId);
            Require(rejected.ActiveMode == DlssRRActiveMode.Off && rejected.LastExecutionOutcome == DlssRRExecutionOutcome.NotSubmitted &&
                rejected.FailureReason == "RR current-frame exposure unavailable or invalid." && backend.FrameControlTicket == 0,
                "Identical fetched exposure without the parent copy must not reserve a Native batch.");
            evidence.SetAttributeValue("fetchedExposureRejectedUnityFrame", fetchedFrame);
            yield return null;
            setParent.Invoke(childHd, new object[] { parentHd, false, 0f });
            using var receipt = AllocateAndRetire(backend, service, camera, cameraId, deviceGeneration, resourceGeneration,
                registrationTicket, registrationTarget, registrationCompleted, evidence, prefix, source);
            while (receipt.MoveNext()) yield return null;
        }
        finally
        {
            setParent.Invoke(childHd, new object[] { null, false, 0f });
            Destroy(parentObject);
            Destroy(target);
        }
    }

    static IEnumerator<object> CaptureMotionFallback(DlssRREditorRegistrationBackend backend,
        DLSSRRRuntimeService service, Camera camera, ulong deviceGeneration, ulong resourceGeneration,
        int registrationTicket, ulong registrationTarget, ulong registrationCompleted, XElement evidence)
    {
        int cameraId = camera.GetInstanceID();
        string path = Path.Combine(s_Dir, "MotionFallback.xml");
        evidence.SetAttributeValue("result", "Incomplete");
        evidence.Add(new XElement("registration", new XAttribute("deviceGeneration", deviceGeneration),
            new XAttribute("viewportId", unchecked((uint)cameraId)), new XAttribute("resourceGeneration", resourceGeneration),
            new XAttribute("ticket", registrationTicket), new XAttribute("target", registrationTarget),
            new XAttribute("completed", registrationCompleted)));
        evidence.Save(path);

        var capture = typeof(HDRenderPipeline).Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRGuideCapture", true);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var beforePost = capture.GetField("BeforePostOperands", flags);
        var uber = capture.GetField("UberInput", flags);
        var inputHook = RigidScenario ? capture.GetField("AllocationInputObserved", flags) : null;
        var freshHook = RigidScenario ? capture.GetField("ReplayFreshInputVerified", flags) : null;
        var probeType = RigidScenario ? capture.Assembly.GetType("UnityEngine.Rendering.HighDefinition.RRBranchProbe", true) : null;
        var branchHook = probeType?.GetField("current", flags);
        Require(beforePost != null && uber != null && beforePost.GetValue(null) == null && uber.GetValue(null) == null &&
            (!RigidScenario || inputHook != null && freshHook != null && branchHook != null && new[] { inputHook, freshHook, branchHook }.All(f => f.GetValue(null) == null)),
            "Motion dry run requires exclusive HDRP hooks.");
        uint handle = 0;
        int lastTicket = 0;
        ulong lastWork = 0, lastBoundary = registrationTarget;
        try
        {
            if (RigidScenario)
            {
                ResetRigidReplay(camera);
                for (int sample = 0; sample < MotionFirst; ++sample)
                {
                    if (sample == 0) yield return null;
                    ApplyMotionSample(sample);
                    using var render = RenderSampleCamera(camera, RenderLedger.Lane.Classic, sample);
                    while (render.MoveNext()) yield return null;
                    Require(backend.FrameControlTicket == 0 && backend.AllocationHandoffEntries == 0,
                        "Unarmed rigid warm-up queued a Native frame batch.");
                }
            }
            for (int sample = MotionFirst; sample <= MotionLast; ++sample)
            {
                if (!RigidScenario)
                    do { yield return null; } while (s_RenderLedger.AlreadyRendered(Time.frameCount));
                ApplyMotionSample(sample);
                int frame = -1, render = s_Frames + 1;
                int beforeCalls = 0, uberCalls = 0, fallbackId = 0, outputId = 0, postId = 0;
                var reads = new Dictionary<string, byte[]>();
                Texture postTexture = null;
                var size = new Vector2Int(s_Target.width, s_Target.height);
                var probe = RigidScenario ? CreateBranchProbes(probeType, camera, true) : null;
                int inputCalls = 0, hdrId = 0, inputId = 0, postInputId = 0;
                bool inputValid = false;
                XElement branches = null;
                void OnInput(Texture source, Texture input, Vector2Int viewport)
                {
                    ++inputCalls;
                    hdrId = source.GetInstanceID();
                    inputId = input.GetInstanceID();
                    inputValid = Time.frameCount == frame && s_Frames == render && hdrId != 0 && inputId != 0 &&
                        hdrId != inputId && viewport == size && source.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat &&
                        input.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat;
                }
                bool FreshInputVerified()
                {
                    branches = RecordBranchProbes(probe, "RRDryRawInput", render, frame);
                    return inputCalls == 1 && inputValid && HasFreshReplayInput(branches);
                }
                void OnBeforePost(Texture input, Texture fallback, Texture output, Texture source)
                {
                    ++beforeCalls;
                    postInputId = input.GetInstanceID();
                    fallbackId = fallback.GetInstanceID();
                    outputId = output.GetInstanceID();
                    postId = source.GetInstanceID();
                    postTexture = source;
                }
                void OnUber(int id, Texture source, Vector2Int viewport, CommandBuffer commands)
                {
                    if (id != cameraId) return;
                    ++uberCalls;
                    if (uberCalls == 1 && beforeCalls == 1 && Time.frameCount == frame && viewport == size &&
                        ReferenceEquals(source, postTexture) && source is RenderTexture texture &&
                        texture.graphicsFormat == GraphicsFormat.R16G16B16A16_SFloat)
                        commands.RequestAsyncReadback(source, 0, 0, size.x, 0, size.y, 0, 1,
                            result => reads.Add("UberInput", result.hasError ? null : result.GetData<byte>().ToArray()));
                }

                backend.AllocationReadback = (name, bytes) => reads.Add(name, bytes);
                inputHook?.SetValue(null, (Action<Texture, Texture, Vector2Int>)OnInput);
                freshHook?.SetValue(null, (Func<bool>)FreshInputVerified);
                branchHook?.SetValue(null, probe);
                beforePost.SetValue(null, (Action<Texture, Texture, Texture, Texture>)OnBeforePost);
                uber.SetValue(null, (Action<int, Texture, Vector2Int, CommandBuffer>)OnUber);
                try
                {
                    using var scene = RenderSceneSample(RenderLedger.Lane.RR, sample: sample, arm: actual =>
                    {
                        frame = actual;
                        backend.ArmMotionControlFrame((uint)actual);
                    });
                    while (scene.MoveNext()) yield return null;
                }
                finally
                {
                    inputHook?.SetValue(null, null);
                    freshHook?.SetValue(null, null);
                    branchHook?.SetValue(null, null);
                    beforePost.SetValue(null, null);
                    uber.SetValue(null, null);
                    backend.AllocationReadback = null;
                }
                RequireAllocationInactive(service, cameraId);
                if (RigidScenario && (branches == null || !inputValid || inputCalls != 1 || inputId != postInputId || !HasFreshReplayInput(branches)))
                {
                    evidence.Add(new XElement("inputRejected", new XAttribute("ordinal", sample), new XAttribute("unityFrame", frame),
                        new XAttribute("inputValid", inputValid), new XAttribute("calls", inputCalls), branches));
                    evidence.Save(path);
                    throw new InvalidOperationException("Fresh replay input was not certified for the exact Native boundary.");
                }
                Require(backend.FrameControlIndex == (uint)frame && backend.AllocationHandoffEntries == sample - MotionFirst + 1,
                    "Motion dry admission did not hand off exactly one batch.");
                uint receivedHandle;
                int create, allocate;
                ulong work, boundary, completed;
                for (int i = 0; !backend.TryFinishAllocation(out receivedHandle, out create, out allocate,
                    out work, out boundary, out completed, out _, out _); ++i)
                {
                    Require(i < 60, "Motion work/post fence did not complete.");
                    yield return null;
                }
                int evaluate = backend.FrameControlTicket;
                Require(receivedHandle != 0 && (handle == 0 ? lastTicket < create && create < allocate && allocate < evaluate :
                    handle == receivedHandle && create == 0 && allocate == 0 && lastTicket < evaluate) &&
                    work > lastBoundary && boundary >= work && completed >= boundary, "Motion receipt is not an ordered reuse of the fenced generation.");
                handle = receivedHandle;
                lastTicket = evaluate;
                lastWork = work;
                lastBoundary = boundary;
                int expectedReads = RigidScenario ? 7 : 5;
                for (int i = 0; i < 8 && reads.Count < expectedReads; ++i) yield return null;
                Require(beforeCalls == 1 && uberCalls == 1 && fallbackId != 0 && outputId != 0 && postId != 0 &&
                    fallbackId != outputId && outputId != postId && fallbackId != postId && reads.Count == expectedReads,
                    "Motion fallback did not reach the same frame's actual Uber input.");
                var receipt = new XElement("sample", new XAttribute("ordinal", sample), new XAttribute("cameraRender", render),
                    new XAttribute("unityFrame", frame), new XAttribute("handle", handle), new XAttribute("create", create),
                    new XAttribute("allocate", allocate), new XAttribute("evaluate", evaluate), new XAttribute("work", work),
                    new XAttribute("boundary", boundary), new XAttribute("completed", completed), new XAttribute("sdkCalled", 0),
                    new XAttribute("outcome", DlssRRExecutionOutcome.SpatialFallback));
                var folder = Path.Combine(s_Dir, "MotionFallback", sample.ToString("D3", CultureInfo.InvariantCulture));
                Directory.CreateDirectory(folder);
                using var sha = SHA256.Create();
                var textures = new List<(string, int)> { ("BeforeNative", outputId), ("Fallback", fallbackId),
                    ("NativeOutput", outputId), ("BeforePost", postId), ("UberInput", postId) };
                if (RigidScenario)
                {
                    textures.Add(("HdrCompositeSource", hdrId));
                    textures.Add(("InputColor", inputId));
                    receipt.Add(new XElement("freshInput", new XAttribute("calls", inputCalls),
                        new XAttribute("source", hdrId), new XAttribute("input", inputId),
                        new XAttribute("format", GraphicsFormat.R16G16B16A16_SFloat), branches));
                }
                foreach (var (name, texture) in textures)
                {
                    Require(reads.TryGetValue(name, out var raw) && raw?.Length == checked(size.x * size.y * 8), $"Invalid {name} motion readback.");
                    using var file = new FileStream(Path.Combine(folder, name + ".rgba16f"), FileMode.CreateNew);
                    file.Write(raw, 0, raw.Length);
                    receipt.Add(new XElement("readback", new XAttribute("name", name), new XAttribute("texture", texture),
                        new XAttribute("sha256", BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "").ToLowerInvariant())));
                }
                evidence.Add(receipt);
                evidence.Save(path);
            }
        }
        finally { camera.transform.position = s_TrackOrigin; }

        Require(backend.TrySubmitRelease(), "Motion RELEASE was not submitted.");
        int release;
        ulong releaseWork, releaseTarget, releaseCompleted;
        for (int i = 0; !backend.TryFinishRetirement(out release, out releaseWork, out releaseTarget, out releaseCompleted); ++i)
        {
            Require(i < 14, "Motion RELEASE fence, texture destroy or exact host acknowledgement did not complete.");
            if (i < 8 && !s_RenderLedger.AlreadyRendered(Time.frameCount)) Render();
            yield return null;
        }
        Require(release > lastTicket && releaseWork == lastWork && releaseTarget > lastBoundary && releaseCompleted >= releaseTarget,
            "Motion retirement did not fence the last replay frame.");
        RequireAllocationInactive(service, cameraId);
        evidence.Add(new XElement("release", new XAttribute("handle", handle), new XAttribute("ticket", release),
            new XAttribute("lastWork", releaseWork), new XAttribute("target", releaseTarget), new XAttribute("completed", releaseCompleted)));
        evidence.SetAttributeValue("result", "Completed");
        evidence.Save(path);
    }

    static IEnumerator<object> AllocateAndRetire(DlssRREditorRegistrationBackend backend,
        DLSSRRRuntimeService service, Camera camera, int cameraId, ulong deviceGeneration, ulong resourceGeneration,
        int registrationTicket, ulong registrationTarget, ulong registrationCompleted, XElement evidence, string prefix,
        RenderTexture inheritedSource = null)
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
        Exception scenarioCaptureError = null;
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
                Require(i < 20, backend.WantsAllocation ? "No eligible allocation batch was handed off." :
                    "Production allocation did not complete its post-command-list boundary fence.");
                rendering = backend.WantsAllocation;
                var probe = NoisyControl && rendering ? CreateBranchProbes(probeType, camera, true) : null;
                currentProbe?.SetValue(null, probe);
                try
                {
                    if (ScenarioDryRun && rendering)
                    {
                        try
                        {
                            using var scene = RenderSceneSample(RenderLedger.Lane.RR, () => !backend.WantsAllocation);
                            Require(!scene.MoveNext(), "Static dry frame must render synchronously.");
                        }
                        catch (Exception error) when (!backend.WantsAllocation) { scenarioCaptureError = error; }
                    }
                    else
                        RenderEligibleProductionCamera(camera, noisy: probe != null);
                }
                finally
                {
                    rendering = false;
                    currentProbe?.SetValue(null, null);
                }
                if (probe != null && !backend.WantsAllocation) noisyProbe = probe;
                if (AutomaticExposureControl)
                {
                    if (backend.FrameControlIndex == (uint)Time.frameCount && backend.FrameControlTicket != 0)
                    {
                        try
                        {
                            var texture = BoundExposure(camera);
                            var (multiplier, scale) = backend.FrameControlMarshalledExposure;
                            int expected = BitConverter.SingleToInt32Bits(multiplier);
                            Require(multiplier > 0 && !float.IsInfinity(multiplier) && scale == 1f &&
                                BitConverter.SingleToInt32Bits(ReadExposureMultiplier(texture)) == expected,
                                "Automatic exposure passed to the Native batch differs from the bound GPU texel.");
                            if (inheritedSource)
                                Require(inheritedSource != texture && BitConverter.SingleToInt32Bits(ReadExposureMultiplier(inheritedSource)) == expected,
                                    "The actual child exposure texel must be a copy of the distinct parent texture.");
                            evidence.Add(new XElement("automaticExposure", new XAttribute("unityFrame", backend.FrameControlIndex),
                                new XAttribute("evaluateTicket", backend.FrameControlTicket), new XAttribute("texture", texture.GetInstanceID()),
                                new XAttribute("multiplier", multiplier), new XAttribute("scale", scale),
                                inheritedSource ? new XAttribute("parentTexture", inheritedSource.GetInstanceID()) : null));
                        }
                        catch (Exception error) { scenarioCaptureError = error; }
                    }
                    else if (backend.WantsAllocation) AsyncGPUReadback.WaitAllRequests();
                }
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
            if (scenarioCaptureError != null)
            {
                evidence.SetAttributeValue("result", "CaptureIncomplete");
                evidence.Add(new XElement("captureError", scenarioCaptureError.ToString()));
            }
            else evidence.SetAttributeValue("result", "Completed");
        }
        else if (sdkSucceeded) evidence.SetAttributeValue("result", "Completed");
        SaveEvidence();

        bool allocateTicketOrder() => allocationTicket < backend.FrameControlTicket && backend.FrameControlTicket < releaseTicket &&
            backend.FrameControlIndex > 0 && backend.AllocationHandoffEntries == 1 && !reads.ContainsKey("ManagedOutput");
    }

    static bool HasFreshReplayInput(XElement branches)
    {
        var rtr = branches.Element("RTR");
        return (int)rtr.Attribute("dispatches") == 1 && (int)rtr.Attribute("rtrAdjustWeightDispatches") == 1 &&
            new[] { "rtrTemporalDispatches", "rtrHistoryCopyDispatches", "rtrUpscaleDispatches" }.All(name => (int)rtr.Attribute(name) == 0) &&
            branches.Elements().All(branch => new[] { "denoiseCalls", "upscaleCalls", "temporalDispatches", "historyCopyDispatches" }
                .All(name => (int)branch.Attribute(name) == 0)) &&
            (string)branches.Element("SSGI").Attribute("predictedIndirectDiffuseRoute") != "ScreenSpace" &&
            (int)branches.Element("AreaShadow").Attribute("areaHistoryWrites") == 0;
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

    static RenderTexture BoundExposure(Camera camera)
    {
        var pipeline = (HDRenderPipeline)RenderPipelineManager.currentPipeline;
        var getExposure = typeof(HDRenderPipeline).GetMethod("GetExposureTexture", ProbeFields);
        Require(getExposure != null, "Missing HDRP exposure source accessor.");
        var handle = (RTHandle)getExposure.Invoke(pipeline, new object[] { HDCamera.GetOrCreate(camera) });
        var texture = handle?.rt;
        Require(texture && texture.width == 1 && texture.height == 1 && texture.graphicsFormat == GraphicsFormat.R32G32_SFloat,
            "Missing actual bound HDRP exposure texel.");
        return texture;
    }

    static float ReadExposureMultiplier(RenderTexture texture)
    {
        var read = AsyncGPUReadback.Request(texture, 0);
        read.WaitForCompletion();
        Require(!read.hasError && read.GetData<float>().Length == 2, "Could not read HDRP's bound exposure texel.");
        return read.GetData<float>()[0];
    }

    static void ResetRigidReplay(Camera camera)
    {
        ApplyMotionSample(0);
        HDCamera.GetOrCreate(camera).Reset();
    }

    static IEnumerator<object> RenderSampleCamera(Camera camera, RenderLedger.Lane lane, int ordinal, Action<int> admit = null)
    {
        if (!RigidScenario)
        {
            admit?.Invoke(Time.frameCount);
            RenderEligibleProductionCamera(camera, lane);
            yield break;
        }
        int frame = -1;
        bool ended = false;
        void Begin(ScriptableRenderContext _, Camera current)
        {
            if (current != camera) return;
            Require(frame < 0 && Camera.main == camera && camera.cameraType == CameraType.Game &&
                !UnityEngine.FrameDebugger.enabled && CoreUtils.ArePostProcessesEnabled(camera) &&
                glx_rr_get_render_event_func() == IntPtr.Zero, "Rigid replay did not admit one eligible zero-call camera.");
            frame = Time.frameCount;
            s_RenderLedger.AdmitRender(frame, lane);
            admit?.Invoke(frame);
        }
        void End(ScriptableRenderContext _, Camera current)
        {
            if (current != camera) return;
            Require(!ended && frame == Time.frameCount, "Rigid replay rendered outside its admission frame.");
            ended = true;
            camera.enabled = false;
        }
        var phase = typeof(HDCamera).GetField("RRReplayJitterPhase", BindingFlags.NonPublic | BindingFlags.Static);
        Require(!s_RigidCameraPending && phase != null && phase.GetValue(null) == null,
            "Automatic replay requires its own camera admission and jitter phase.");
        phase.SetValue(null, (Func<Camera, int?>)(current => current == camera ? (ordinal + 1) % 32 : (int?)null));
        s_RigidCameraPending = true;
        RenderPipelineManager.beginCameraRendering += Begin;
        RenderPipelineManager.endCameraRendering += End;
        camera.enabled = true;
        try
        {
            for (int i = 0; !ended; ++i)
            {
                Require(i < 60, "Rigid replay camera did not render.");
                yield return null;
            }
        }
        finally
        {
            camera.enabled = false;
            s_RigidCameraPending = false;
            phase.SetValue(null, null);
            RenderPipelineManager.beginCameraRendering -= Begin;
            RenderPipelineManager.endCameraRendering -= End;
        }
    }

    static IEnumerator<object> RenderSceneSample(RenderLedger.Lane lane, Func<bool> capture = null, int sample = 0,
        Action<int> arm = null)
    {
        var camera = s_Camera;
        int unityFrame = -1, admission = s_Frames + 1, rendered = 0;
        Vector2Int input = default;
        RenderTexture exposure = null;
        Require(s_Target.graphicsFormat == GraphicsFormat.R8G8B8A8_SRGB, "Scenario sample requires an sRGB RGBA8 target.");
        void OnCameraEnd(ScriptableRenderContext context, Camera ended)
        {
            if (ended != camera) return;
            Require(Time.frameCount == unityFrame && ++rendered == 1, "Unexpected or duplicate camera render.");
            var hd = HDCamera.GetOrCreate(camera);
            input = new Vector2Int(hd.actualWidth, hd.actualHeight);
            exposure = BoundExposure(camera);
        }
        int geometryObservations = 0;
        Vector2 rasterOffset = default;
        byte[] depth = null, motion = null;
        var geometry = RigidScenario ? typeof(HDRenderPipeline).GetField("RRReplayGeometry", BindingFlags.NonPublic | BindingFlags.Static) : null;
        void OnGeometry(HDCamera hd, CommandBuffer commands, Texture depthSource, Texture motionSource, Vector2 actualOffset)
        {
            if (hd.camera != camera) return;
            Require(Time.frameCount == unityFrame && ++geometryObservations == 1 &&
                depthSource.graphicsFormat == GraphicsFormat.R32_SFloat && motionSource.graphicsFormat == GraphicsFormat.R16G16_SFloat,
                "Unexpected replay geometry frame or source format.");
            rasterOffset = actualOffset;
            int w = hd.actualWidth, h = hd.actualHeight;
            commands.RequestAsyncReadback(depthSource, 0, 0, w, 0, h, 0, 1, r => depth = r.hasError ? null : r.GetData<byte>().ToArray());
            commands.RequestAsyncReadback(motionSource, 0, 0, w, 0, h, 0, 1, r => motion = r.hasError ? null : r.GetData<byte>().ToArray());
        }
        if (RigidScenario)
        {
            Require(geometry != null && geometry.GetValue(null) == null, "Rigid replay requires an exclusive geometry witness.");
            geometry.SetValue(null, (Action<HDCamera, CommandBuffer, Texture, Texture, Vector2>)OnGeometry);
        }
        RenderPipelineManager.endCameraRendering += OnCameraEnd;
        try
        {
            using var render = RenderSampleCamera(camera, lane, sample, frame => { unityFrame = frame; arm?.Invoke(frame); });
            while (render.MoveNext()) yield return null;
        }
        finally
        {
            RenderPipelineManager.endCameraRendering -= OnCameraEnd;
            geometry?.SetValue(null, null);
        }
        if (capture != null && !capture()) yield break;
        Require(rendered == 1 && exposure, "Missing actual HDRP bound exposure for the rendered frame.");
        var exposureRead = AsyncGPUReadback.Request(exposure, 0);
        var colorRead = AsyncGPUReadback.Request(s_Target, 0);
        exposureRead.WaitForCompletion();
        colorRead.WaitForCompletion();
        Require(!exposureRead.hasError && !colorRead.hasError && exposureRead.GetData<float>().Length == 2,
            "Scenario color or exposure readback failed.");
        s_RenderLedger.RecordCapture(admission, unityFrame, lane, SceneSegment, sample, input,
            new Vector2Int(s_Target.width, s_Target.height), camera.transform.position, camera.transform.rotation,
            exposureRead.GetData<float>()[0], colorRead.GetData<byte>().ToArray());
        if (RigidScenario)
        {
            AsyncGPUReadback.WaitAllRequests();
            Require(geometryObservations == 1, "Missing resolved geometry for the admitted frame.");
            s_RigidReplay.Save(lane, sample, admission, unityFrame, input, depth, motion, rasterOffset);
        }
    }

    static void RenderEligibleProductionCamera(Camera camera, bool noisy = false) =>
        RenderEligibleProductionCamera(camera, noisy ? RenderLedger.Lane.Noisy : RenderLedger.Lane.Classic);

    static void RenderEligibleProductionCamera(Camera camera, RenderLedger.Lane lane)
    {
        camera.enabled = true;
        try
        {
            Require(Camera.main == camera && camera.cameraType == CameraType.Game && !UnityEngine.FrameDebugger.enabled &&
                CoreUtils.ArePostProcessesEnabled(camera), "The manual render does not have an eligible primary Game camera.");
            Render(lane);
        }
        finally { camera.enabled = false; }
    }

    static void Render(bool noisy = false) => Render(noisy ? RenderLedger.Lane.Noisy : RenderLedger.Lane.Classic);

    static void Render(RenderLedger.Lane lane)
    {
        Require(glx_rr_get_render_event_func() == IntPtr.Zero, "RR business callback must remain unavailable.");
        var viewport = lane == RenderLedger.Lane.RR && !ScenarioDryRun && !R5bRehearsal ? unchecked((uint)s_Camera.GetInstanceID()) : 0;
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
