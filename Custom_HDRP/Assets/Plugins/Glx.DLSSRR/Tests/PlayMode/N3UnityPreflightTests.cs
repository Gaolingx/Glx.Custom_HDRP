#if UNITY_EDITOR
using System;
using System.Collections;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
#if GLX_RR_ISOLATED_GUIDE
using UnityEngine.Rendering.HighDefinition;
using GuideSlot = Glx.DLSSRR.Contracts.DlssRRResourceSemantic;
#endif

namespace Glx.DLSSRR.Tests.PlayMode
{
    public sealed class N3UnityPreflightTests
    {
        private const string FixturePath = "Assets/Plugins/Glx.DLSSRR/Tests/PlayMode/N3UnityPreflight";
        private const int Size = 32;
        private const int FallbackWidth = 960;
        private const int FallbackHeight = 540;
        private const uint Marker = 0x4d13aa79;
        private static readonly int ColorId = Shader.PropertyToID("_N3ProbeColor");
        private static readonly int GlobalId = Shader.PropertyToID("_N3ProbeGlobal");
        private static readonly int ResultId = Shader.PropertyToID("_N3ProbeResult");
        private static readonly int MarkerId = Shader.PropertyToID("_N3ProbeMarker");

        [DllImport("GlxDLSSRRN3Preflight", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n3_preflight_event(out int begin, out int end);

        [DllImport("GlxDLSSRRN3Preflight", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n3_preflight_result([Out] ulong[] values);

        [DllImport("GlxDLSSRRN3Preflight", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n3_preflight_read_fallback([Out] uint[] pixels, uint words);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n3_optimal_event([MarshalAs(UnmanagedType.LPUTF8Str)] string runtimePath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string logPath, out int eventId);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n3_optimal_result([Out] int[] result, out IntPtr error);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n3_allocation_events([MarshalAs(UnmanagedType.LPUTF8Str)] string runtimePath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string logPath, out int allocate, out int release);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n3_allocation_drained();

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n3_allocation_result([Out] int[] stages, [Out] ulong[] values);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n3_evaluate_events([MarshalAs(UnmanagedType.LPUTF8Str)] string runtimePath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string logPath, out int begin, out int end, out int release);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n3_evaluate_result([Out] int[] stages);

        [DllImport("GlxDLSSRRN3Live", EntryPoint = "glx_n3_preflight_result", CallingConvention = CallingConvention.StdCall)]
        private static extern int LiveCommandStreamResult([Out] ulong[] values);

        [DllImport("GlxDLSSRRN3Live", EntryPoint = "glx_n3_preflight_read_fallback", CallingConvention = CallingConvention.StdCall)]
        private static extern int ReadLiveOutput([Out] uint[] pixels, uint words);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n4_queue_events([Out] int[] ids);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern IntPtr glx_n4_live_queue_events([MarshalAs(UnmanagedType.LPUTF8Str)] string runtimePath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string logPath, int failure, int reuseViewport, int firstFrameMode, [Out] int[] ids);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n4_queue_sdk_calls([Out] uint[] calls);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n4_queue_lifecycle([Out] int[] stages, out ulong completed);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_queue_has_release_receipt(ulong key);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_queue_ack_host_retired(ulong key);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n4_queue_observe_exit(uint stage);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_queue_reload_hold();

        private static bool s_ReloadHostLocked;

        [InitializeOnLoadMethod]
        private static void InstallReloadHost()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-glxN4ReloadHost") < 0) return;
            EditorApplication.update -= TickReloadHost;
            EditorApplication.update += TickReloadHost;
        }

        private static void TickReloadHost()
        {
            var hold = glx_n4_queue_reload_hold();
            if (hold && !s_ReloadHostLocked)
            {
                EditorApplication.LockReloadAssemblies();
                s_ReloadHostLocked = true;
                glx_n4_queue_observe_exit(12);
            }
            else if (!hold && s_ReloadHostLocked)
            {
                s_ReloadHostLocked = false;
                glx_n4_queue_observe_exit(13);
                EditorApplication.UnlockReloadAssemblies();
            }
        }

        [InitializeOnLoadMethod]
        private static void ObserveEditorExit()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-glxN4ObserveExit") < 0) return;
            AssemblyReloadEvents.beforeAssemblyReload += () => glx_n4_queue_observe_exit(1);
            AssemblyReloadEvents.afterAssemblyReload += () => glx_n4_queue_observe_exit(6);
            EditorApplication.quitting += () => glx_n4_queue_observe_exit(3);
            Application.quitting += () => glx_n4_queue_observe_exit(4);
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingPlayMode) glx_n4_queue_observe_exit(2);
                else if (state == PlayModeStateChange.EnteredEditMode) glx_n4_queue_observe_exit(5);
            };
        }

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n4_queue_status([Out] ulong[] values);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n4_queue_submit(uint generation, uint frame, out int evaluate, out int allocate);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n4_queue_stop();

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_queue_commit(int first, int paired);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n4_queue_reserve_expiry(uint generation, uint frame, out int id);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n4_queue_discard(uint through);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_queue_recorded(int id, out ulong target, out ulong completed);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_queue_overlap(int first, int second, out ulong firstTarget, out ulong secondCompleted);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n4_queue_force_device_removal();

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n4_queue_read(int id, [Out] uint[] pixels, uint words, [Out] ulong[] values);

        private static (string runtimePath, string logsPath) AuthorizedLivePaths()
        {
            Assert.That(Application.unityVersion, Is.EqualTo("2022.3.62f1"));
            Assert.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            var args = Environment.GetCommandLineArgs();
            var runtime = Array.IndexOf(args, "-glxN3Runtime");
            var logs = Array.IndexOf(args, "-glxN3SdkLogs");
            Assert.That(runtime >= 0 && runtime + 1 < args.Length && System.IO.Directory.Exists(args[runtime + 1]), Is.True);
            Assert.That(logs >= 0 && logs + 1 < args.Length && System.IO.Directory.Exists(args[logs + 1]), Is.True);
            var allowed = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "sl.interposer.dll", "sl.common.dll", "sl.dlss_d.dll", "nvngx_dlssd.dll", "NvLowLatencyVk.dll"
            };
            foreach (var file in System.IO.Directory.EnumerateFiles(args[runtime + 1], "*.dll"))
                Assert.That(allowed.Remove(System.IO.Path.GetFileName(file)), Is.True, "Unexpected runtime module: " + file);
            Assert.That(allowed, Is.Empty, "Required runtime modules missing.");
            return (args[runtime + 1], args[logs + 1]);
        }

        [UnityTest, Explicit("Requires separate authorization for OptimalSettings in the isolated Editor project")]
        [Category("N3UnityOptimalSettings")]
        public IEnumerator ReadsOptimalSettingsWithoutAllocatingOrEvaluating()
        {
            var (runtime, logs) = AuthorizedLivePaths();
            var callback = glx_n3_optimal_event(runtime, logs, out var eventId);
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));
            using (var cmd = new CommandBuffer { name = "N3 signed runtime OptimalSettings only" })
            {
                cmd.IssuePluginEventAndData(callback, eventId, IntPtr.Zero);
                Graphics.ExecuteCommandBuffer(cmd);
            }

            var report = new int[7];
            var deadline = Time.realtimeSinceStartupAsDouble + 30;
            IntPtr error;
            while (!glx_n3_optimal_result(report, out error))
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "OptimalSettings event timed out.");
                yield return null;
            }

            Debug.Log($"[N3 OptimalSettings] init={report[0]}; device={report[1]}; support={report[2]}; " +
                $"optimal={report[3]}; shutdown={report[4]}; Quality/Preset F: {report[5]}x{report[6]} -> 1920x1080; " +
                $"detail={Marshal.PtrToStringUTF8(error)}; allocate/evaluate/VRAM NOT CALLED");
            for (var i = 0; i < 5; i++)
                Assert.That(report[i], Is.Zero, $"Native stage {i}: {Marshal.PtrToStringUTF8(error)}");
            Assert.That(report[5], Is.InRange(1, 1920));
            Assert.That(report[6], Is.InRange(1, 1080));
        }

        [UnityTest, Explicit("Requires local isolated authorization for allocation and subsequent RR VRAM query")]
        [Category("N3UnityAllocation")]
        public IEnumerator AllocatesSyntheticViewportAndFreesAfterUnityFence()
        {
            var (runtime, logs) = AuthorizedLivePaths();
            var callback = glx_n3_allocation_events(runtime, logs, out var allocate, out var release);
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));
            var omitBootstrap = Array.IndexOf(Environment.GetCommandLineArgs(), "-glxN4SkipBootstrapTags") >= 0;
            IssueLiveEvent(callback, allocate, "N3 allocate synthetic viewport", new IntPtr(omitBootstrap ? 1 : 0));
            var deadline = Time.realtimeSinceStartupAsDouble + 45;
            while (!glx_n3_allocation_drained())
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Allocation fence timed out; RELEASE not queued.");
                yield return null;
            }
            IssueLiveEvent(callback, release, "N3 query VRAM and release drained viewport");

            var stages = new int[13];
            var values = new ulong[7];
            deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (!glx_n3_allocation_result(stages, values))
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "RELEASE event timed out.");
                yield return null;
            }
            Debug.Log($"[N3 allocation] init={stages[0]}; device={stages[1]}; support={stages[2]}; optimal={stages[3]}; " +
                $"upload=0x{stages[4]:x8}; options={stages[5]}; token0={stages[6]}; constants={stages[7]}; tags={stages[8]}; " +
                $"allocate={stages[9]}; VRAM={stages[10]}/{values[6]} bytes; free={stages[11]}; shutdown={stages[12]}; evaluate NOT CALLED");
            Debug.Log($"[N3 allocation] list=0x{values[0]:x}; fence target={values[1]}; observed at RELEASE={values[2]}; " +
                $"input={values[3]}x{values[4]}; textures={values[5]}");
            Assert.That(values[0] != 0 && values[1] != 0 && values[2] >= values[1] && values[2] != ulong.MaxValue, Is.True);
            Assert.That(values[5], Is.EqualTo(10));
            for (var i = 0; i < stages.Length; i++)
                Assert.That(stages[i], Is.Zero, $"Native allocation stage {i}");
        }

        private static void IssueLiveEvent(IntPtr callback, int eventId, string name, IntPtr data = default)
        {
            using var cmd = new CommandBuffer { name = name };
            cmd.IssuePluginEventAndData(callback, eventId, data);
            Graphics.ExecuteCommandBuffer(cmd);
        }

        [UnityTest, Explicit("Run once per process in an isolated Windows D3D12 Editor project without Streamline")]
        [Category("N4UnityQueue")]
        public IEnumerator DrainsQueuedFramesBeforeReleasingEachResourceGeneration() => RunQueue(false);

        [UnityTest, Explicit("Requires local isolated authorization for real synthetic RR evaluation")]
        [Category("N4UnityLiveQueue")]
        public IEnumerator EvaluatesQueuedFramesAndFreesEachSdkViewport() => RunQueue(true);

        [UnityTest, Explicit("Requires local isolated authorization and a synthetic test pipeline")]
        [Category("N4UnityHostLifecycle")]
        public IEnumerator RetainsUnityOutputAcrossCameraAndPipelineDestruction() => RunQueue(true, true);

        public sealed class CameraLifetime : MonoBehaviour
        {
            internal Action Stop;
            private void OnDestroy() => Stop?.Invoke();
        }

        public sealed class LifetimePipelineAsset : RenderPipelineAsset
        {
            internal Action Stop;
            internal Action<ScriptableRenderContext> BeforeSubmit;
            protected override RenderPipeline CreatePipeline() => new LifetimePipeline(this);
        }

        private sealed class LifetimePipeline : RenderPipeline
        {
            private readonly LifetimePipelineAsset asset;
            internal LifetimePipeline(LifetimePipelineAsset asset) => this.asset = asset;
            protected override void Render(ScriptableRenderContext context, Camera[] cameras)
            {
                var beforeSubmit = asset.BeforeSubmit;
                asset.BeforeSubmit = null;
                beforeSubmit?.Invoke(context);
                context.Submit();
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) asset.Stop?.Invoke();
                base.Dispose(disposing);
            }
        }

        [UnityTest, Explicit("Requires local isolated authorization and a synthetic test pipeline")]
        [Category("N4UnityHostPendingFence")]
        public IEnumerator DestroysOwnersAfterNativeRecordingBeforeFrameFence() => RunQueue(true, true, true);

#if GLX_RR_ISOLATED_GUIDE
        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_whole_batch(ulong release, [Out] int[] tickets, out int createEvent);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_whole_batch_commit(int[] tickets);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool glx_n4_whole_batch_cancel_unhanded(int[] tickets);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern int glx_n4_whole_batch_query(int ticket, out int outcome);

        [DllImport("GlxDLSSRRN3Live", CallingConvention = CallingConvention.StdCall)]
        private static extern void glx_n4_whole_batch_create_witness([Out] ulong[] values);

        private enum Handoff { Prepared, NeverHanded, Accepted, Unknown }
        private sealed class LostHandoffAcknowledgment : Exception { }

        private sealed class WholeBatchHost
        {
            internal readonly int[] Tickets = new int[3];
            internal readonly ulong Release = ReleaseKey(1, 9);
            internal readonly RTHandle Handle;
            private readonly RRGuideResources guides = new RRGuideResources();
            private readonly ulong lease;
            private bool stopped, retired;
            internal Handoff State { get; private set; }
            internal int Calls { get; private set; }

            internal WholeBatchHost()
            {
                var layout = new RRInputCapture(new Vector2Int(1280, 720), new Vector2Int(1920, 1080),
                    GraphicsFormat.R16G16B16A16_SFloat, false);
                Assert.That(guides.TryAcquire(layout, out var acquired), Is.True);
                lease = acquired;
                Handle = guides.Get(lease, GuideSlot.OutputColor);
            }

            internal void Stop()
            {
                if (stopped) return;
                stopped = true;
                glx_n4_queue_stop();
                guides.Dispose();
            }

            internal bool TryHandoff(ScriptableRenderContext context, IntPtr callback, int[] ids, int createEvent, Handoff control)
            {
                if (State != Handoff.Prepared || stopped) return false;
                using var cmd = new CommandBuffer { name = "N4 whole first-frame handoff" };
                cmd.IssuePluginEventAndData(callback, createEvent, new IntPtr(Tickets[0]));
                cmd.IssuePluginEventAndData(callback, ids[3], new IntPtr(Tickets[1]));
                cmd.IssuePluginEventAndData(callback, ids[1], new IntPtr(Tickets[2]));
                cmd.IssuePluginEventAndData(callback, ids[2], EventData(Release));
                if (control == Handoff.NeverHanded)
                {
                    cmd.Clear();
                    State = Handoff.NeverHanded;
                    Stop();
                    Assert.That(TryCancel(), Is.True);
                    return true;
                }
                State = Handoff.Unknown;
                ++Calls;
                try
                {
                    context.ExecuteCommandBuffer(cmd);
                    if (control == Handoff.Unknown) throw new LostHandoffAcknowledgment();
                    State = Handoff.Accepted;
                }
                catch (LostHandoffAcknowledgment) { }
                finally { Stop(); }
                return true;
            }

            internal bool TryCancel() => State == Handoff.NeverHanded && Calls == 0 &&
                glx_n4_whole_batch_cancel_unhanded(Tickets);

            internal bool TryRetire(ulong completed, ulong target, ulong receipt)
            {
                if (!stopped || retired || target == 0 || completed == ulong.MaxValue || completed < target || receipt != Release ||
                    !glx_n4_queue_has_release_receipt(receipt)) return false;
                guides.Retire(lease);
                retired = true;
                return true;
            }
        }

        [UnityTest, Explicit("Run each boundary control in a separate authorized isolated D3D12 Editor")]
        [Category("N4UnityWholeBatchHandoff")]
        public IEnumerator WholeFrameBatchUsesOneUnityHandoff()
        {
            const int pending = 8, unavailable = 1;
            var args = Environment.GetCommandLineArgs();
            var mode = Array.IndexOf(args, "-glxN4Handoff");
            var prefix = Array.IndexOf(args, "-glxN3ReadbackPrefix");
            Assert.That(mode >= 0 && mode + 1 < args.Length && prefix >= 0 && prefix + 1 < args.Length, Is.True);
            var control = (Handoff)Enum.Parse(typeof(Handoff), args[mode + 1]);
            Assert.That(control == Handoff.NeverHanded || control == Handoff.Accepted || control == Handoff.Unknown, Is.True);
            Assert.That(Array.IndexOf(args, "-glxN4ExecuteEvaluate"), Is.GreaterThanOrEqualTo(0));
            Assert.That(GraphicsSettings.currentRenderPipeline, Is.Null);
            var (runtime, logs) = AuthorizedLivePaths();
            var ids = new int[6];
            var callback = glx_n4_live_queue_events(runtime, logs, 0, 0, 1, ids);
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));
            var queue = new ulong[16];
            var stages = new int[12];
            IssueLiveEvent(callback, ids[0], "N4 prepare synthetic inputs", new IntPtr(1));
            yield return WaitForQueue(true, queue, s => s[1] != 0x8000000a &&
                (s[1] != 0 || (s[2] != 0 && s[3] >= s[2])), "synthetic input upload");
            Assert.That(queue[1], Is.Zero);
            var uploadTarget = queue[2];
            glx_n4_queue_lifecycle(stages, out _);
            for (var i = 0; i < 4; i++) Assert.That(stages[i], Is.Zero, $"SDK init stage {i}");

            var host = new WholeBatchHost();
            var output = host.Handle.rt;
            IssueLiveEvent(callback, ids[4], "N4 bind leased FP16 output", output.GetNativeTexturePtr());
            yield return WaitForQueue(true, queue, s => s[12] != 0, "leased output registration");
            Assert.That(queue[10], Is.EqualTo(1));
            Assert.That(glx_n4_whole_batch(host.Release, host.Tickets, out var createEvent), Is.True);
            Assert.That(glx_n4_queue_commit(host.Tickets[0], 0), Is.False, "CREATE must not commit alone.");
            Assert.That(glx_n4_whole_batch_commit(host.Tickets), Is.True);

            var driver = new GameObject("N4 test SRP driver", typeof(Camera));
            var camera = driver.GetComponent<Camera>();
            camera.enabled = false;
            var producer = new GameObject("N4 owner", typeof(Camera));
            producer.GetComponent<Camera>().enabled = false;
            var ownerDestroyed = false;
            producer.AddComponent<CameraLifetime>().Stop = () => { ownerDestroyed = true; host.Stop(); };
            var pipeline = ScriptableObject.CreateInstance<LifetimePipelineAsset>();
            var pipelineDisposed = false;
            pipeline.Stop = () => { pipelineDisposed = true; host.Stop(); };
            var beforeSubmit = new int[3];
            var repeatRejected = false;
            pipeline.BeforeSubmit = context =>
            {
                host.TryHandoff(context, callback, ids, createEvent, control);
                repeatRejected = !host.TryHandoff(context, callback, ids, createEvent, control);
                for (var i = 0; i < beforeSubmit.Length; i++)
                    beforeSubmit[i] = glx_n4_whole_batch_query(host.Tickets[i], out _);
            };
            GraphicsSettings.defaultRenderPipeline = pipeline;
            camera.Render();
            Assert.That(host.State, Is.EqualTo(control));
            UnityEngine.Object.DestroyImmediate(producer);
            GraphicsSettings.defaultRenderPipeline = null;
            camera.Render();
            UnityEngine.Object.DestroyImmediate(driver);
            UnityEngine.Object.DestroyImmediate(pipeline);
            Assert.That(ownerDestroyed && pipelineDisposed && repeatRejected, Is.True);
            Assert.That(host.TryCancel(), Is.False);
            Assert.That(output.IsCreated(), Is.True);
            Assert.That(glx_n4_queue_submit(1, 2, out _, out _), Is.EqualTo(unavailable));
            var neverHanded = control == Handoff.NeverHanded;
            Assert.That(host.Calls, Is.EqualTo(neverHanded ? 0 : 1));
            Assert.That(beforeSubmit, Is.All.EqualTo(neverHanded ? unavailable : pending));
            Debug.Log($"[N4 handoff] state={host.State}; UnityExecuteCalls={host.Calls}; tickets={string.Join(",", host.Tickets)}; " +
                $"beforeSubmit={string.Join(",", beforeSubmit)}; cameraDestroyed={ownerDestroyed}; pipelineDisposed={pipelineDisposed}; retryRejected={repeatRejected}");

            var calls = new uint[6];
            var createWitness = new ulong[3];
            var target = uploadTarget;
            var completed = queue[3];
            if (neverHanded)
            {
                foreach (var ticket in host.Tickets)
                {
                    Assert.That(glx_n4_whole_batch_query(ticket, out var outcome), Is.EqualTo(unavailable));
                    Assert.That(outcome, Is.EqualTo(4), "Cancelled work did not record a fallback copy.");
                }
                glx_n4_queue_status(queue);
                Assert.That(queue[7], Is.EqualTo(1));
            }
            else
            {
                const int width = 1920, height = 1080;
                var report = new ulong[22];
                var image = new uint[width * height * 2];
                yield return WaitForQueue(true, queue, s => s[4] == 1, "early matching RELEASE rejected");
                Assert.That(glx_n4_queue_has_release_receipt(host.Release), Is.False);
                yield return ReadQueueFrame(host.Tickets[2], pending, image, report);
                VerifyQueueFrame(1, 1, host.Tickets[2], width, height, image, report, uploadTarget, args[prefix + 1], true, false, 42);
                target = report[3];
                completed = report[5];
                glx_n4_whole_batch_create_witness(createWitness);
                Assert.That(createWitness, Is.EqualTo(new ulong[] { 1, report[2], target }));
            }
            glx_n4_whole_batch_create_witness(createWitness);
            glx_n4_queue_sdk_calls(calls);
            Assert.That(calls, Is.EqualTo(neverHanded ? new uint[6] : new uint[] { 2, 2, 2, 2, 1, 1 }));
            Assert.That(createWitness[0], Is.EqualTo(neverHanded ? 0 : 1));
            Debug.Log($"[N4 batch order] createCalls={createWitness[0]}; createList=0x{createWitness[1]:x}; createTarget={createWitness[2]}; " +
                $"token/constants/options/tags/allocate/evaluate={string.Join(",", calls)}");

            if (control == Handoff.Unknown)
            {
                var wrongGeneration = ReleaseKey(2, 9);
                var wrongTicket = ReleaseKey(1, 10);
                IssueLiveEvent(callback, ids[2], "N4 wrong generation RELEASE", EventData(wrongGeneration));
                IssueLiveEvent(callback, ids[2], "N4 wrong attempt RELEASE", EventData(wrongTicket));
                yield return WaitForQueue(true, queue, s => s[4] == 3, "wrong RELEASEs rejected after actual fence");
                Assert.That(glx_n4_queue_has_release_receipt(wrongGeneration) || glx_n4_queue_has_release_receipt(wrongTicket), Is.False);
                Assert.That(host.TryRetire(completed, target, wrongGeneration) || host.TryRetire(completed, target, wrongTicket), Is.False);
                for (var observation = 0; observation < 3; observation++)
                {
                    Assert.That(host.TryRetire(completed, target, host.Release), Is.False);
                    Assert.That(output.IsCreated(), Is.True);
                    yield return null;
                }
                Debug.Log($"[N4 hold] fence={completed}/{target}; late batch recorded once; wrongGeneration={wrongGeneration}; " +
                    $"wrongTicket={wrongTicket}; blockedReleases={queue[4]}; leaseAlive={output.IsCreated()} after three observations without receipt");
            }
            Assert.That(host.TryRetire(completed, target, host.Release), Is.False);
            IssueLiveEvent(callback, ids[2], "N4 release after proven drain", EventData(host.Release));
            yield return WaitForQueue(true, queue, s => glx_n4_queue_has_release_receipt(host.Release), "matching RELEASE receipt");
            glx_n4_queue_lifecycle(stages, out var completedAtRelease);
            Assert.That(completedAtRelease, Is.GreaterThanOrEqualTo(target).And.Not.EqualTo(ulong.MaxValue));
            Assert.That(stages[10], Is.EqualTo(neverHanded ? -1 : 0));
            Assert.That(host.TryRetire(ulong.MaxValue, target, host.Release), Is.False);
            Assert.That(host.TryRetire(target - 1, target, host.Release), Is.False);
            Assert.That(output.IsCreated(), Is.True);
            Assert.That(host.TryRetire(completedAtRelease, target, host.Release), Is.True);
            yield return null;
            Assert.That(output == null, Is.True);
            Assert.That(glx_n4_queue_ack_host_retired(host.Release), Is.True);
            IssueLiveEvent(callback, ids[5], "N4 shutdown after lease retirement", EventData(host.Release));
            yield return WaitForQueue(true, queue, s => s[15] != 0, "SDK shutdown after retirement");
            glx_n4_queue_lifecycle(stages, out _);
            Assert.That(stages[11], Is.Zero);
            Assert.That(queue[8], Is.Zero);
            Debug.Log($"[N4 retirement] state={host.State}; target={target}; completedAtRelease={completedAtRelease}; " +
                $"receipt={host.Release}; sdkFree={stages[10]}; outputDestroyed={output == null}; shutdown={stages[11]}");
        }

        [UnityTest, Explicit("Requires the isolated Core and Guide source fixture")]
        [Category("N4UnityGuideLease")]
        public IEnumerator RetiresGuideLeaseOnlyAfterMatchingReleaseReceipt() => RunQueue(true, true, true, true);

        [UnityTest, Explicit("Requires two generations of isolated threaded D3D12 RR")]
        [Category("N4UnityOverlap")]
        public IEnumerator ObservesTwoRecordedFramesBeforeTheirFenceTargets() => RunQueue(true, true, true, true, true);

        [Test, Explicit("Run in an isolated Editor with -force-d3d11, without the SDK")]
        [Category("N4UnityUnsupported")]
        public void RefusesQueueWithoutD3D12()
        {
            Assert.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D11));
            var ids = new[] { -1, -1, -1, -1, -1, -1 };
            Assert.That(glx_n4_queue_events(ids), Is.EqualTo(IntPtr.Zero));
            Assert.That(glx_n4_live_queue_events("", "", 0, 0, 0, ids), Is.EqualTo(IntPtr.Zero));
            Assert.That(ids, Is.All.EqualTo(-1));
            var queue = new ulong[16];
            glx_n4_queue_status(queue);
            var sdk = new uint[6];
            glx_n4_queue_sdk_calls(sdk);
            Assert.That(sdk, Is.All.Zero);
            Assert.That(queue[0] | queue[5] | queue[8] | queue[9] | queue[15], Is.Zero);
            Debug.Log($"[N4 unsupported] api={SystemInfo.graphicsDeviceType}; callback=null; tickets=0; releases={queue[5]}; sdkLoaded={queue[8]}");
        }

        [UnityTest, Explicit("Run both controls in separate authorized isolated Editor processes")]
        [Category("N4UnityFirstFrameAllocate")]
        public IEnumerator FirstFrameAllocationControlsEvaluationAndFenceRetirement()
        {
            const int width = 1920, height = 1080, pending = 8;
            var args = Environment.GetCommandLineArgs();
            Assert.That(Array.IndexOf(args, "-glxN4ExecuteEvaluate"), Is.GreaterThanOrEqualTo(0));
            Assert.That(Array.IndexOf(args, "-glxN4ControlledFailure"), Is.EqualTo(-1));
            Assert.That(GraphicsSettings.currentRenderPipeline, Is.Null);
            var prefixIndex = Array.IndexOf(args, "-glxN3ReadbackPrefix");
            Assert.That(prefixIndex >= 0 && prefixIndex + 1 < args.Length, Is.True);
            var omitTags = Array.IndexOf(args, "-glxN4SkipBootstrapTags") >= 0;
            var (runtime, logs) = AuthorizedLivePaths();
            var ids = new int[6];
            var callback = glx_n4_live_queue_events(runtime, logs, 0, 0, omitTags ? 2 : 1, ids);
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));
            var queue = new ulong[16];
            var stages = new int[12];
            IssueLiveEvent(callback, ids[0], "N4 upload first generation", new IntPtr(1));
            yield return WaitForQueue(true, queue, s => s[1] != 0x8000000a &&
                (s[1] != 0 || (s[2] != 0 && s[3] >= s[2])), "generation upload");
            Assert.That(queue[1], Is.Zero);
            Assert.That(queue[9], Is.EqualTo(1));
            glx_n4_queue_lifecycle(stages, out _);
            for (var i = 0; i < 4; i++) Assert.That(stages[i], Is.Zero, $"SDK init stage {i}");

            var guides = new RRGuideResources();
            var layout = new RRInputCapture(new Vector2Int(1280, 720), new Vector2Int(width, height),
                GraphicsFormat.R16G16B16A16_SFloat, false);
            Assert.That(guides.TryAcquire(layout, out var lease), Is.True);
            var handle = guides.Get(lease, GuideSlot.OutputColor);
            var output = handle.rt;
            IssueLiveEvent(callback, ids[4], "N4 bind leased first-frame output", output.GetNativeTexturePtr());
            yield return WaitForQueue(true, queue, s => s[12] != 0, "Unity-owned output registration");
            Assert.That(queue[10], Is.EqualTo(1));

            var image = new uint[width * height * 2];
            var report = new ulong[22];
            Assert.That(glx_n4_queue_submit(1, 1, out var evaluate, out var allocate), Is.Zero);
            Assert.That(allocate, Is.Positive);
            Assert.That(evaluate, Is.EqualTo(allocate + 1));
            Assert.That(glx_n4_queue_commit(allocate, evaluate), Is.True);
            Assert.That(glx_n4_queue_read(evaluate, image, (uint)image.Length, report), Is.EqualTo(pending));
            glx_n4_queue_stop();
            guides.Dispose();
            Assert.Throws<InvalidOperationException>(() => guides.Get(lease, GuideSlot.OutputColor));
            Assert.That(output.IsCreated(), Is.True);
            var earlyRelease = ReleaseKey(1, 1);
            using (var cmd = new CommandBuffer { name = "N4 first-frame allocate, evaluate, early release and replay" })
            {
                cmd.IssuePluginEventAndData(callback, ids[3], new IntPtr(allocate));
                cmd.IssuePluginEventAndData(callback, ids[1], new IntPtr(evaluate));
                cmd.IssuePluginEventAndData(callback, ids[2], EventData(earlyRelease));
                cmd.IssuePluginEventAndData(callback, ids[3], new IntPtr(allocate));
                Graphics.ExecuteCommandBuffer(cmd);
            }
            yield return WaitForQueue(true, queue, s => s[4] == 1 && s[6] == 1, "early RELEASE and ALLOCATE replay rejection");
            Assert.That(glx_n4_queue_has_release_receipt(earlyRelease), Is.False);
            Assert.That(queue[5], Is.Zero);
            Assert.That(output.IsCreated(), Is.True);
            yield return ReadQueueFrame(evaluate, pending, image, report);
            var calls = new uint[6];
            glx_n4_queue_sdk_calls(calls);
            glx_n4_queue_lifecycle(stages, out _);
            Debug.Log($"[N4 first allocation] allocateTicket={allocate}; evaluateCallbackTicket={evaluate}; token0={stages[9]}; " +
                $"tokenResult={stages[4]}; constants={stages[5]}; options={stages[6]}; tags={stages[7]}; allocate={stages[8]}; " +
                $"SDK calls(token,constants,options,tags,allocate,evaluate)={string.Join(",", calls)}; " +
                $"earlyReleaseBlocked={queue[4]}; allocateReplayRejected={queue[6]}");
            VerifyQueueFrame(1, 1, evaluate, width, height, image, report, 0, args[prefixIndex + 1], true, false, 42, omitTags);
            for (var i = 4; i <= 6; i++) Assert.That(stages[i], Is.Zero, $"SDK bootstrap stage {i}");
            Assert.That(stages[7], Is.EqualTo(omitTags ? -1 : 0));
            Assert.That(stages[8], Is.EqualTo(omitTags ? 25 : 0));
            Assert.That(stages[9], Is.Zero);
            Assert.That(calls, Is.EqualTo(omitTags ? new uint[] { 1, 1, 1, 0, 1, 0 } : new uint[] { 2, 2, 2, 2, 1, 1 }));

            var receipt = ReleaseKey(1, 2);
            IssueLiveEvent(callback, ids[2], "N4 release first frame after its Unity fence", EventData(receipt));
            yield return WaitForQueue(true, queue, s => glx_n4_queue_has_release_receipt(receipt), "fence-ordered RELEASE receipt");
            glx_n4_queue_lifecycle(stages, out var completedAtFree);
            Assert.That(completedAtFree, Is.GreaterThanOrEqualTo(report[3]).And.Not.EqualTo(ulong.MaxValue));
            Assert.That(stages[10], Is.Zero);
            Assert.That(queue[0], Is.Zero);
            Assert.That(queue[7], Is.EqualTo(1));
            Assert.That(queue[11], Is.EqualTo(report[9]));
            Assert.That(output.IsCreated(), Is.True);
            guides.Retire(lease);
            Assert.That(handle.rt, Is.Null);
            yield return null;
            Assert.That(output == null, Is.True);
            Assert.That(glx_n4_queue_ack_host_retired(receipt), Is.True);
            IssueLiveEvent(callback, ids[5], "N4 shutdown after Guide retirement", EventData(receipt));
            yield return WaitForQueue(true, queue, s => s[15] != 0, "SDK shutdown after host retirement");
            glx_n4_queue_lifecycle(stages, out _);
            Assert.That(stages[11], Is.Zero);
            Assert.That(queue[8], Is.Zero);
            Debug.Log($"[N4 first retire] target={report[3]}; completedAtFree={completedAtFree}; free={stages[10]}; " +
                $"receipt={receipt}; outputDestroyed={output == null}; shutdown={stages[11]}");
        }

        [UnityTest, Explicit("Requires the isolated fixture in an Editor-only test assembly")]
        [Category("N4UnityDomainReload")]
        public IEnumerator PreservesRetiredStateAcrossActualEditorDomainReload()
        {
            yield return new EnterPlayMode();
            yield return RunQueue(true, true, true, true);
            yield return new ExitPlayMode();
            const string reloadRequested = "GLX.RR.N4.ReloadRequested";
            if (!SessionState.GetBool(reloadRequested, false))
            {
                SessionState.SetBool(reloadRequested, true);
                EditorUtility.RequestScriptReload();
            }
            yield return new WaitForDomainReload();
            Assert.That(EditorApplication.isPlaying, Is.False);
            var trace = System.IO.File.ReadAllLines(Environment.GetEnvironmentVariable("GLX_RR_EXIT_TRACE"));
            var sdkShutdown = Array.FindIndex(trace, line => line.StartsWith("sdk-shutdown-event ", StringComparison.Ordinal));
            var beforeReload = Array.FindIndex(trace, line => line.StartsWith("before-assembly-reload ", StringComparison.Ordinal));
            var afterReload = Array.FindIndex(trace, line => line.StartsWith("after-assembly-reload ", StringComparison.Ordinal));
            Assert.That(sdkShutdown, Is.GreaterThanOrEqualTo(0));
            Assert.That(beforeReload, Is.GreaterThan(sdkShutdown));
            Assert.That(afterReload, Is.GreaterThan(beforeReload));
            for (var i = beforeReload; i <= afterReload; i++)
                StringAssert.Contains("generation=0 drained=1 released=2 receipt=8589934595 hostRetired=8589934595 sdkLoaded=0 shutdown=0", trace[i]);
            Debug.Log(trace[beforeReload] + "\n" + trace[afterReload]);
        }

        [UnityTest, Explicit("Requires the isolated fixture in an Editor-only test assembly")]
        [Category("N4UnityActiveDomainReload")]
        public IEnumerator DelaysRequestedReloadUntilActiveTicketsAndGuideRetire()
        {
            yield return new EnterPlayMode();
            Assert.That(Environment.GetEnvironmentVariable("GLX_RR_EXIT_TRACE"), Is.Not.Null.And.Not.Empty);
            yield return RunQueue(true, true, true, true, requestReload: () =>
            {
                EditorApplication.LockReloadAssemblies();
                glx_n4_queue_observe_exit(7);
                EditorUtility.RequestScriptReload();
            });
            glx_n4_queue_observe_exit(8);
            EditorApplication.UnlockReloadAssemblies();
            yield return new WaitForDomainReload();
            if (EditorApplication.isPlaying)
                yield return new ExitPlayMode();

            var trace = System.IO.File.ReadAllLines(Environment.GetEnvironmentVariable("GLX_RR_EXIT_TRACE"));
            int Find(string name) => Array.FindIndex(trace, line => line.StartsWith(name + " ", StringComparison.Ordinal));
            var requested = Find("reload-requested-while-active");
            var shutdown = Find("sdk-shutdown-event");
            var unlocked = Find("reload-unlock-after-retire");
            var before = Find("before-assembly-reload");
            var after = Find("after-assembly-reload");
            Assert.That(requested, Is.GreaterThanOrEqualTo(0));
            StringAssert.Contains("generation=2 drained=0 released=1", trace[requested]);
            StringAssert.Contains("sdkLoaded=1 shutdown=-1", trace[requested]);
            Assert.That(shutdown, Is.GreaterThan(requested));
            Assert.That(unlocked, Is.GreaterThan(shutdown));
            Assert.That(before, Is.GreaterThan(unlocked));
            Assert.That(after, Is.GreaterThan(before));
            StringAssert.Contains("generation=0 drained=1 released=2 receipt=8589934595 hostRetired=8589934595 sdkLoaded=0 shutdown=0", trace[before]);
            StringAssert.Contains("generation=0 drained=1 released=2 receipt=8589934595 hostRetired=8589934595 sdkLoaded=0 shutdown=0", trace[after]);
            Debug.Log(string.Join("\n", trace));
        }

        [UnityTest, Explicit("Requires the isolated fixture and a separate Editor process for an unforced active-ticket domain reload")]
        [Category("N4UnityUnforcedDomainReload")]
        public IEnumerator AttemptsUnforcedDomainReloadWhileTicketIsActive()
        {
            Assert.That(Array.IndexOf(Environment.GetCommandLineArgs(), "-glxN4UnforcedReload"), Is.GreaterThanOrEqualTo(0));
            yield return new EnterPlayMode();
            Assert.That(Environment.GetEnvironmentVariable("GLX_RR_EXIT_TRACE"), Is.Not.Null.And.Not.Empty);
            yield return RunQueue(true, true, true, true, requestReload: () =>
            {
                glx_n4_queue_observe_exit(11);
                EditorUtility.RequestScriptReload();
            });
            yield return new WaitForDomainReload();
            Assert.Fail("Unforced reload did not interrupt active-ticket execution; inspect the exit trace.");
        }

        [UnityTest, Explicit("Requires the isolated fixture, reload host guard and a separate Editor process")]
        [Category("N4UnityHostedDomainReload")]
        public IEnumerator DefersUnforcedReloadThroughHostGuard()
        {
            Assert.That(Array.IndexOf(Environment.GetCommandLineArgs(), "-glxN4ReloadHost"), Is.GreaterThanOrEqualTo(0));
            yield return new EnterPlayMode();
            Assert.That(Environment.GetEnvironmentVariable("GLX_RR_EXIT_TRACE"), Is.Not.Null.And.Not.Empty);
            yield return RunQueue(true, true, true, true, requestReload: () =>
            {
                glx_n4_queue_observe_exit(11);
                EditorUtility.RequestScriptReload();
            });
            while (s_ReloadHostLocked) yield return null;
            yield return new WaitForDomainReload();
            if (EditorApplication.isPlaying)
                yield return new ExitPlayMode();

            var trace = System.IO.File.ReadAllLines(Environment.GetEnvironmentVariable("GLX_RR_EXIT_TRACE"));
            int Find(string name) => Array.FindIndex(trace, line => line.StartsWith(name + " ", StringComparison.Ordinal));
            var requested = Find("unforced-reload-requested-while-active");
            var locked = Find("host-lock-during-active");
            var unlocked = Find("host-unlock-after-retire");
            var shutdown = Find("sdk-shutdown-event");
            var before = Find("before-assembly-reload");
            var after = Find("after-assembly-reload");
            Assert.That(locked, Is.GreaterThanOrEqualTo(0));
            Assert.That(requested, Is.GreaterThan(locked));
            StringAssert.Contains("generation=2 drained=0 released=1", trace[requested]);
            StringAssert.Contains("sdkLoaded=1 shutdown=-1", trace[requested]);
            Assert.That(shutdown, Is.GreaterThan(requested));
            Assert.That(unlocked, Is.GreaterThan(shutdown));
            Assert.That(before, Is.GreaterThan(unlocked));
            Assert.That(after, Is.GreaterThan(before));
            StringAssert.Contains("generation=0 drained=1 released=2 receipt=8589934595 hostRetired=8589934595 sdkLoaded=0 shutdown=0", trace[before]);
            StringAssert.Contains("generation=0 drained=1 released=2 receipt=8589934595 hostRetired=8589934595 sdkLoaded=0 shutdown=0", trace[after]);
            Debug.Log(string.Join("\n", trace));
        }

        private static RRGuideResources s_PermanentNoReceiptGuides;
        private static RTHandle s_PermanentNoReceiptOutput;
        private static ulong s_PermanentNoReceiptLease;

        [UnityTest, Explicit("Requires the isolated fixture and a separate Editor process for permanent no-receipt boundary")]
        [Category("N4UnityPermanentNoReceipt")]
        public IEnumerator HoldsLeaseWithoutReleaseReceiptAtProcessBoundary()
        {
            Assert.That(Array.IndexOf(Environment.GetCommandLineArgs(), "-glxN4NoReceipt"), Is.GreaterThanOrEqualTo(0));
            Assert.That(Application.unityVersion, Is.EqualTo("2022.3.62f1"));
            Assert.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            Assert.That(GraphicsSettings.currentRenderPipeline, Is.Null);
            const int pending = 8, unavailable = 1;
            var args = Environment.GetCommandLineArgs();
            var prefixArg = Array.IndexOf(args, "-glxN3ReadbackPrefix");
            var prefix = prefixArg < 0 ? null : args[prefixArg + 1];
            var (runtime, logs) = AuthorizedLivePaths();
            var ids = new int[6];
            var callback = glx_n4_live_queue_events(runtime, logs, 0, 0, 1, ids);
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));
            var queue = new ulong[16];
            var stages = new int[12];
            IssueLiveEvent(callback, ids[0], "N4 upload permanent-no-receipt generation", new IntPtr(1));
            yield return WaitForQueue(true, queue, s => s[1] != 0x8000000a &&
                (s[1] != 0 || (s[2] != 0 && s[3] >= s[2])), "permanent-no-receipt generation upload");
            Assert.That(queue[1], Is.Zero);
            Assert.That(queue[0], Is.EqualTo(1));
            glx_n4_queue_lifecycle(stages, out _);
            for (var i = 0; i < 4; i++) Assert.That(stages[i], Is.Zero, $"SDK init stage {i}");
            Assert.That(queue[8], Is.EqualTo(1));

            s_PermanentNoReceiptGuides = new RRGuideResources();
            var layout = new RRInputCapture(new Vector2Int(1280, 720), new Vector2Int(1920, 1080),
                GraphicsFormat.R16G16B16A16_SFloat, false);
            Assert.That(s_PermanentNoReceiptGuides.TryAcquire(layout, out s_PermanentNoReceiptLease), Is.True);
            s_PermanentNoReceiptOutput = s_PermanentNoReceiptGuides.Get(s_PermanentNoReceiptLease, GuideSlot.OutputColor);
            var output = s_PermanentNoReceiptOutput.rt;
            Assert.That(output.GetNativeTexturePtr(), Is.Not.EqualTo(IntPtr.Zero));
            IssueLiveEvent(callback, ids[4], "N4 bind permanent-no-receipt output", output.GetNativeTexturePtr());
            yield return WaitForQueue(true, queue, s => s[12] != 0, "permanent-no-receipt output registration");
            Assert.That(queue[10], Is.EqualTo(1));

            Assert.That(glx_n4_queue_submit(1, 1, out var firstId, out var allocateId), Is.Zero);
            Assert.That(glx_n4_queue_commit(allocateId, firstId), Is.True);
            var image = new uint[1920 * 1080 * 2];
            var report = new ulong[22];
            Assert.That(glx_n4_queue_read(firstId, image, (uint)image.Length, report), Is.EqualTo(pending));
            var producer = new GameObject("N4 permanent-no-receipt owner", typeof(Camera));
            producer.GetComponent<Camera>().enabled = false;
            var stopped = false;
            producer.AddComponent<CameraLifetime>().Stop = () => { stopped = true; glx_n4_queue_stop(); };
            IssueFirstQueueFrame(callback, ids, allocateId, firstId);
            GL.Flush();
            ulong frameTarget = 0, frameCompleted = 0;
            var deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (!glx_n4_queue_recorded(firstId, out frameTarget, out frameCompleted) ||
                   frameCompleted < frameTarget || frameCompleted == ulong.MaxValue)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Permanent no-receipt frame did not reach a real Unity fence.");
                yield return null;
            }
            UnityEngine.Object.DestroyImmediate(producer);
            Assert.That(stopped, Is.True);
            yield return ReadQueueFrame(firstId, pending, image, report);
            VerifyQueueFrame(1, 1, firstId, 1920, 1080, image, report, 0, prefix, true, false, 42);
            var releaseKey = ReleaseKey(1, 1);
            Assert.That(glx_n4_queue_has_release_receipt(releaseKey), Is.False);
            Assert.That(glx_n4_queue_ack_host_retired(releaseKey), Is.False);
            Assert.That(glx_n4_queue_submit(1, 2, out _, out _), Is.EqualTo(unavailable));
            IssueLiveEvent(callback, ids[5], "N4 shutdown must remain blocked with no matching RELEASE", EventData(releaseKey));
            yield return WaitForQueue(true, queue, s => s[14] == 1, "shutdown blocked with permanent no-receipt hold");
            Assert.That(queue[0], Is.EqualTo(1));
            Assert.That(queue[5], Is.Zero);
            Assert.That(queue[8], Is.EqualTo(1));
            Assert.That(queue[15], Is.Zero);
            glx_n4_queue_lifecycle(stages, out _);
            Assert.That(stages[10], Is.EqualTo(-1));
            Assert.That(stages[11], Is.EqualTo(-1));
            Assert.That(output.IsCreated(), Is.True);
            Assert.That(s_PermanentNoReceiptGuides.Get(s_PermanentNoReceiptLease, GuideSlot.OutputColor).rt, Is.SameAs(output));

            for (var observation = 0; observation < 5; observation++)
            {
                yield return new WaitForSecondsRealtime(0.05f);
                glx_n4_queue_status(queue);
                Assert.That(queue[0], Is.EqualTo(1));
                Assert.That(queue[5], Is.Zero);
                Assert.That(queue[8], Is.EqualTo(1));
                Assert.That(queue[15], Is.Zero);
                Assert.That(glx_n4_queue_has_release_receipt(releaseKey), Is.False);
                Assert.That(output.IsCreated(), Is.True);
            }
            glx_n4_queue_observe_exit(9);
            Debug.Log($"[N4 permanent no receipt] generation={queue[0]}; frame={firstId}; target={frameTarget}; completed={frameCompleted}; " +
                $"released={queue[5]}; shutdownBlocked={queue[14]}; sdkLoaded={queue[8]}; leaseAlive={output.IsCreated()}; " +
                $"noReceipt=True; processBoundary=holdWithoutSuccess");
        }

        [UnityTest, Explicit("Requires the isolated fixture and a separate Editor process for Unity D3D12 device loss")]
        [Category("N4UnityDeviceLoss")]
        public IEnumerator FreezesActiveTicketOnUnityDeviceLoss()
        {
            const int pending = 8;
            Assert.That(Array.IndexOf(Environment.GetCommandLineArgs(), "-glxN4DeviceLoss"), Is.GreaterThanOrEqualTo(0));
            Assert.That(Application.unityVersion, Is.EqualTo("2022.3.62f1"));
            Assert.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            Assert.That(GraphicsSettings.currentRenderPipeline, Is.Null);
            var (runtime, logs) = AuthorizedLivePaths();
            var ids = new int[6];
            var callback = glx_n4_live_queue_events(runtime, logs, 0, 0, 4, ids);
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));
            var queue = new ulong[16];
            var stages = new int[12];
            IssueLiveEvent(callback, ids[0], "N4 upload device-loss generation", new IntPtr(1));
            yield return WaitForQueue(true, queue, s => s[1] != 0x8000000a &&
                (s[1] != 0 || (s[2] != 0 && s[3] >= s[2])), "device-loss generation upload");
            Assert.That(queue[1], Is.Zero);
            Assert.That(queue[0], Is.EqualTo(1));
            glx_n4_queue_lifecycle(stages, out _);
            for (var i = 0; i < 4; i++) Assert.That(stages[i], Is.Zero, $"SDK init stage {i}");
            Assert.That(queue[8], Is.EqualTo(1));

            var guides = new RRGuideResources();
            var layout = new RRInputCapture(new Vector2Int(1280, 720), new Vector2Int(1920, 1080),
                GraphicsFormat.R16G16B16A16_SFloat, false);
            Assert.That(guides.TryAcquire(layout, out var lease), Is.True);
            var output = guides.Get(lease, GuideSlot.OutputColor).rt;
            IssueLiveEvent(callback, ids[4], "N4 bind device-loss output", output.GetNativeTexturePtr());
            yield return WaitForQueue(true, queue, s => s[12] != 0, "device-loss output registration");
            Assert.That(queue[10], Is.EqualTo(1));

            Assert.That(glx_n4_queue_submit(1, 1, out var firstId, out var allocateId), Is.Zero);
            Assert.That(glx_n4_queue_commit(allocateId, firstId), Is.True);
            var image = new uint[1920 * 1080 * 2];
            var report = new ulong[22];
            Assert.That(glx_n4_queue_read(firstId, image, (uint)image.Length, report), Is.EqualTo(pending));
            IssueFirstQueueFrame(callback, ids, allocateId, firstId);
            GL.Flush();
            ulong frameTarget = 0, frameCompleted = 0;
            var deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (!glx_n4_queue_recorded(firstId, out frameTarget, out frameCompleted))
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Device-loss frame was not recorded.");
                yield return null;
            }
            Assert.That(frameTarget, Is.Not.Zero);
            var completedBefore = frameCompleted;
            Assert.That(glx_n4_queue_force_device_removal(), Is.Zero);
            glx_n4_queue_status(queue);
            glx_n4_queue_lifecycle(stages, out var releaseCompleted);
            var key = ReleaseKey(1, 1);
            var submitAfter = glx_n4_queue_submit(1, 2, out _, out _);
            var readAfter = glx_n4_queue_read(firstId, image, (uint)image.Length, report);
            var receipt = glx_n4_queue_has_release_receipt(key);
            var ack = glx_n4_queue_ack_host_retired(key);
            glx_n4_queue_observe_exit(10);
            Assert.That(queue[3], Is.EqualTo(ulong.MaxValue), "Removed Unity device did not expose UINT64_MAX fence.");
            Assert.That(queue[0], Is.EqualTo(1));
            Assert.That(queue[5], Is.Zero);
            Assert.That(queue[8], Is.EqualTo(1));
            Assert.That(queue[10], Is.EqualTo(1));
            Assert.That(submitAfter, Is.EqualTo(5), "Device loss did not reject new submission with GLX_RR_E_DEVICE.");
            Assert.That(readAfter, Is.EqualTo(5), "Device loss did not reject readback with GLX_RR_E_DEVICE.");
            Assert.That(receipt, Is.False);
            Assert.That(ack, Is.False);
            Assert.That(stages[10], Is.EqualTo(-1));
            Assert.That(stages[11], Is.EqualTo(-1));
            Assert.That(releaseCompleted, Is.EqualTo(0));
            Assert.That(output.IsCreated(), Is.True);
            Debug.Log($"[N4 device loss] generation={queue[0]}; frame={firstId}; target={frameTarget}; completedBefore={completedBefore}; " +
                $"fenceStatus={queue[3]}; released={queue[5]}; sdkLoaded={queue[8]}; submitAfter={submitAfter}; readAfter={readAfter}; " +
                $"receipt={receipt}; hostRetired={ack}; sdkFree={stages[10]}; shutdown={stages[11]}; leaseAlive={output.IsCreated()}");
        }
#endif

        private static ulong ReleaseKey(uint generation, uint attempt) => ((ulong)generation << 32) | attempt;
        private static IntPtr EventData(ulong key) => new IntPtr((long)key);

        private static IEnumerator RunQueue(bool live, bool hostLifecycle = false, bool destroyAfterRecord = false,
            bool guideLease = false, bool requireOverlap = false, Action requestReload = null)
        {
            const int pending = 8, unavailable = 1, invalidArgument = 4;
            Assert.That(Application.unityVersion, Is.EqualTo("2022.3.62f1"));
            Assert.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            var ids = new int[6];
            var args = Environment.GetCommandLineArgs();
            var controlledFailure = live && Array.IndexOf(args, "-glxN4ControlledFailure") >= 0;
            var reuseViewport = live && Array.IndexOf(args, "-glxN4ReuseViewport") >= 0;
            IntPtr callback;
            if (live)
            {
                Assert.That(Array.IndexOf(args, "-glxN4ExecuteEvaluate"), Is.GreaterThanOrEqualTo(0));
                var (runtime, logs) = AuthorizedLivePaths();
                var overlapLoad = requireOverlap && Array.IndexOf(args, "-glxN4OverlapLoad") >= 0;
                callback = glx_n4_live_queue_events(runtime, logs, controlledFailure ? 1 : 0, reuseViewport ? 1 : 0, overlapLoad ? 3 : 0, ids);
                if (overlapLoad) Debug.Log("[N4 overlap workload] bounded scratch copies; actual Unity fence, no CPU signals");
            }
            else
                callback = glx_n4_queue_events(ids);
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));
            var queue = new ulong[16];
            if (hostLifecycle)
            {
                glx_n4_queue_status(queue);
                Assert.That(queue[9], Is.EqualTo(1), "Unity D3D12 v8 state tracking is unavailable.");
            }
            var report = new ulong[22];
            var stages = new int[12];
            var prefixArg = Array.IndexOf(args, "-glxN3ReadbackPrefix");
            if (prefixArg >= 0) Assert.That(prefixArg + 1, Is.LessThan(args.Length));
            var previousId = 0;
            ulong previousTarget = 0;
            ulong staleEvents = 0;
            uint[] firstGenerationImage = null;
            var overlappingGenerations = 0;
            for (uint generation = 1; generation <= 2; generation++)
            {
                var width = live ? 1920 : generation == 1 ? 96 : 128;
                var height = live ? 1080 : generation == 1 ? 54 : 72;
                var image = new uint[width * height * 2];
                IssueLiveEvent(callback, ids[0], "N4 upload generation", new IntPtr(generation));
                yield return WaitForQueue(live, queue, s => s[1] != 0x8000000a &&
                    (s[1] != 0 || (s[2] != 0 && s[3] >= s[2])), "generation upload");
                Debug.Log($"[N4 create] generation={queue[0]}; hr=0x{queue[1]:x8}; target={queue[2]}; completed={queue[3]}; streamlineLoaded={queue[8]}");
                if (live)
                {
                    glx_n4_queue_lifecycle(stages, out _);
                    Debug.Log($"[N4 SDK init] stages={string.Join(",", stages)}");
                    for (var i = 0; i < 4; i++) Assert.That(stages[i], Is.Zero, $"SDK init stage {i}");
                    Assert.That(queue[8], Is.EqualTo(1));
                }
                Assert.That(queue[1], Is.Zero);
                Assert.That(queue[0], Is.EqualTo(generation));
                var releaseKey = ReleaseKey(generation, 3);
                RenderTexture hostOutput = null;
#if GLX_RR_ISOLATED_GUIDE
                RRGuideResources guides = null;
                RTHandle guideOutput = null;
                ulong lease = 0, resourceGeneration = 0;
                bool TryRetireGuide(ulong observedKey)
                {
                    if (lease == 0 || observedKey != releaseKey || !glx_n4_queue_has_release_receipt(observedKey)) return false;
                    guides.Retire(lease);
                    lease = 0;
                    return true;
                }
#endif
                GameObject producer = null;
                LifetimePipelineAsset pipeline = null;
                var stoppedByOwner = false;
                var stopWitnessId = 0;
                var recordedAtStop = false;
                ulong targetAtStop = 0, completedAtStop = 0;
                if (hostLifecycle)
                {
#if GLX_RR_ISOLATED_GUIDE
                    if (guideLease)
                    {
                        guides = new RRGuideResources();
                        var layout = new RRInputCapture(new Vector2Int(1280, 720), new Vector2Int(width, height),
                            GraphicsFormat.R16G16B16A16_SFloat, false);
                        Assert.That(guides.TryAcquire(layout, out lease), Is.True);
                        guideOutput = guides.Get(lease, GuideSlot.OutputColor);
                        hostOutput = guideOutput.rt;
                        resourceGeneration = guides.Describe(lease, GuideSlot.OutputColor, 8).ResourceGeneration;
                        Assert.That(resourceGeneration, Is.Not.Zero);
                    }
                    else
#endif
                    {
                        hostOutput = new RenderTexture(width, height, 0, GraphicsFormat.R16G16B16A16_SFloat) { enableRandomWrite = true };
                        Assert.That(hostOutput.Create(), Is.True);
                    }
                    var buffer = hostOutput.GetNativeTexturePtr();
                    Assert.That(buffer, Is.Not.EqualTo(IntPtr.Zero));
                    IssueLiveEvent(callback, ids[4], "N4 bind Unity-owned output", buffer);
                    yield return WaitForQueue(live, queue, s => s[12] != 0, "Unity-owned output registration");
                    Debug.Log($"[N4 host descriptor] bind={queue[12]}; DXGI={queue[13] >> 32}; flags=0x{(uint)queue[13]:x}");
                    Assert.That(queue[10], Is.EqualTo(1));
                    void Stop()
                    {
                        glx_n4_queue_stop();
#if GLX_RR_ISOLATED_GUIDE
                        guides?.Dispose();
#endif
                        if (stopWitnessId != 0)
                            recordedAtStop = glx_n4_queue_recorded(stopWitnessId, out targetAtStop, out completedAtStop);
                        stoppedByOwner = true;
                    }
                    producer = new GameObject("N4 lifecycle camera", typeof(Camera));
                    if (generation == 1) producer.AddComponent<CameraLifetime>().Stop = Stop;
                    else
                    {
                        Assert.That(GraphicsSettings.defaultRenderPipeline, Is.Null);
                        pipeline = ScriptableObject.CreateInstance<LifetimePipelineAsset>();
                        GraphicsSettings.defaultRenderPipeline = pipeline;
                        producer.GetComponent<Camera>().Render();
                        var deadline = Time.realtimeSinceStartupAsDouble + 15;
                        while (!(RenderPipelineManager.currentPipeline is LifetimePipeline))
                        {
                            Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Test SRP did not initialize.");
                            yield return null;
                        }
                        pipeline.Stop = Stop;
                    }
                }
                if (previousId != 0)
                {
                    Assert.That(glx_n4_queue_submit(generation - 1, 2, out _, out _), Is.EqualTo(invalidArgument));
                    IssueLiveEvent(callback, ids[1], "N4 replay old generation ticket", new IntPtr(previousId));
                    staleEvents++;
                    yield return WaitForQueue(live, queue, s => s[6] == staleEvents, "stale event rejection");
                    Assert.That(glx_n4_queue_read(previousId, image, (uint)image.Length, report), Is.EqualTo(invalidArgument));
                    Debug.Log($"[N4 stale] id={previousId}; activeGeneration={queue[0]}; rejected={queue[6]}");
                }

                var firstFrame = (generation - 1) * 2 + 1;
                Assert.That(glx_n4_queue_submit(generation, firstFrame, out var firstId, out var allocateId), Is.Zero);
                Assert.That(glx_n4_queue_submit(generation, firstFrame + 1, out var lastId, out var unexpectedAllocate), Is.Zero);
                Assert.That(allocateId, Is.GreaterThan(previousId));
                Assert.That(firstId, Is.EqualTo(allocateId + 1));
                Assert.That(unexpectedAllocate, Is.Zero);
                Assert.That(lastId, Is.GreaterThan(firstId));
                Assert.That(glx_n4_queue_read(firstId, image, (uint)image.Length, report), Is.EqualTo(pending));
                Assert.That(glx_n4_queue_read(lastId, image, (uint)image.Length, report), Is.EqualTo(pending));
                Assert.That(glx_n4_queue_commit(allocateId, firstId), Is.True);
                Assert.That(glx_n4_queue_commit(lastId, 0), Is.True);
                var uncommittedId = 0;
                if (requireOverlap)
                {
                    stopWitnessId = firstId;
                    IssueFirstQueueFrame(callback, ids, allocateId, firstId);
                    yield return null;
                    using (var second = new CommandBuffer { name = "N4 consume second in-flight frame" })
                    {
                        second.IssuePluginEventAndData(callback, ids[1], new IntPtr(lastId));
                        Graphics.ExecuteCommandBuffer(second);
                    }
                    var overlapWait = System.Diagnostics.Stopwatch.StartNew();
                    var firstRecorded = false;
                    var secondRecorded = false;
                    while (!(firstRecorded && secondRecorded))
                    {
                        firstRecorded = glx_n4_queue_recorded(firstId, out _, out _);
                        secondRecorded = glx_n4_queue_recorded(lastId, out _, out _);
                        Assert.That(overlapWait.Elapsed.TotalSeconds, Is.LessThan(10), "Overlapping RR events were not recorded.");
                        if (!(firstRecorded && secondRecorded)) yield return null;
                    }
                    Assert.That(glx_n4_queue_overlap(firstId, lastId, out var firstTargetAtRecord, out var secondCompletedAtRecord), Is.True);
                    Assert.That(glx_n4_queue_recorded(lastId, out var secondTargetAtRecord, out _), Is.True);
                    var overlap = secondCompletedAtRecord < firstTargetAtRecord && secondTargetAtRecord > firstTargetAtRecord;
                    if (overlap) overlappingGenerations++;
                    Debug.Log($"[N4 overlap] generation={generation}; first={firstId}; second={lastId}; completedAtSecondRecord={secondCompletedAtRecord}; firstTarget={firstTargetAtRecord}; secondTarget={secondTargetAtRecord}; overlap={overlap}");
                }
                else if (destroyAfterRecord)
                {
                    Assert.That(glx_n4_queue_reserve_expiry(generation, firstFrame + 1, out uncommittedId), Is.Zero);
                    Assert.That(uncommittedId, Is.GreaterThan(lastId));
                    using (var abandoned = new CommandBuffer { name = "N4 discard before Unity handoff" })
                    {
                        abandoned.IssuePluginEventAndData(callback, ids[1], new IntPtr(uncommittedId));
                        Assert.That(abandoned.sizeInBytes, Is.GreaterThan(0));
                        abandoned.Clear();
                        Assert.That(abandoned.sizeInBytes, Is.Zero);
                    }
                    stopWitnessId = firstId;
                    IssueFirstQueueFrame(callback, ids, allocateId, firstId);
                    GL.Flush();
                    var wait = System.Diagnostics.Stopwatch.StartNew();
                    var spin = new System.Threading.SpinWait();
                    while (!glx_n4_queue_recorded(firstId, out _, out _))
                    {
                        Assert.That(wait.Elapsed.TotalSeconds, Is.LessThan(5), "RR event was not recorded during the current Unity frame.");
                        spin.SpinOnce();
                    }
                }
                if (hostLifecycle)
                {
                    if (generation == 1)
                    {
                        if (destroyAfterRecord) UnityEngine.Object.DestroyImmediate(producer);
                        else UnityEngine.Object.Destroy(producer);
                    }
                    else
                    {
                        GraphicsSettings.defaultRenderPipeline = null;
                        producer.GetComponent<Camera>().Render();
                    }
                    var deadline = Time.realtimeSinceStartupAsDouble + 15;
                    while (!stoppedByOwner)
                    {
                        Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Owner did not request drain.");
                        yield return null;
                    }
                    Assert.That(hostOutput.IsCreated(), Is.True);
#if GLX_RR_ISOLATED_GUIDE
                    if (guideLease)
                        Assert.Throws<InvalidOperationException>(() => guides.Get(lease, GuideSlot.OutputColor));
#endif
                    Debug.Log($"[N4 host stop] generation={generation}; source={(generation == 1 ? "camera OnDestroy" : "SRP Dispose")}; " +
                        $"outputAlive={hostOutput.IsCreated()}; recorded={recordedAtStop}; target={targetAtStop}; completed={completedAtStop}");
                    if (destroyAfterRecord && !requireOverlap)
                    {
                        Assert.That(recordedAtStop, Is.True);
                        Assert.That(completedAtStop, Is.LessThan(targetAtStop), "Frame fence completed before owner destruction.");
                        Assert.That(glx_n4_queue_recorded(lastId, out _, out _), Is.False, "The second ticket must still be queued.");
                        glx_n4_queue_discard(firstFrame + 1);
                        Assert.That(glx_n4_queue_read(uncommittedId, image, (uint)image.Length, report), Is.EqualTo(unavailable));
                        Assert.That(glx_n4_queue_read(lastId, image, (uint)image.Length, report), Is.EqualTo(pending));
                        Assert.That(glx_n4_queue_commit(uncommittedId, 0), Is.False);
                        IssueLiveEvent(callback, ids[1], "N4 reject cancelled reservation", new IntPtr(uncommittedId));
                        staleEvents++;
                        if (!requireOverlap)
                            yield return WaitForQueue(live, queue, s => s[6] == staleEvents, "cancelled reservation replay rejection");
                        Debug.Log($"[N4 cutoff] through={firstFrame + 1}; clearedBeforeExecute={uncommittedId}; retained={lastId}; rejected={queue[6]}");
                    }
                }
                else
                    glx_n4_queue_stop();
                Assert.That(glx_n4_queue_submit(generation, firstFrame + 1, out _, out _), Is.EqualTo(unavailable));
                var queuedReleaseKey = ReleaseKey(generation, 1);
                IssueLiveEvent(callback, ids[2], "N4 RELEASE while a ticket is queued", EventData(queuedReleaseKey));
                var blockedQueued = generation * 2 - 1;
                if (requireOverlap)
                {
                    yield return null;
                }
                else
                {
                    yield return WaitForQueue(live, queue, s => s[4] == blockedQueued, "queued RELEASE rejection");
                    Assert.That(glx_n4_queue_has_release_receipt(queuedReleaseKey), Is.False);
                    Assert.That(queue[0], Is.EqualTo(generation));
                    Assert.That(queue[5], Is.EqualTo(generation - 1));
                    Assert.That(queue[7], Is.Zero);
                    Debug.Log($"[N4 blocked] generation={queue[0]}; queued={(destroyAfterRecord ? lastId : firstId)}; blocked={queue[4]}; released={queue[5]}");
                }
                if (guideLease && generation == 2 && !requireOverlap)
                {
                    Assert.That(glx_n4_queue_ack_host_retired(releaseKey), Is.False);
                    IssueLiveEvent(callback, ids[5], "N4 reject shutdown without a RELEASE receipt", EventData(releaseKey));
                    yield return WaitForQueue(live, queue, s => s[14] == 1, "shutdown blocked while work is unresolved");
                    requestReload?.Invoke();
                    for (var i = 0; i < 3; i++)
                    {
                        yield return null;
                        glx_n4_queue_status(queue);
                        Assert.That(queue[0], Is.EqualTo(generation));
                        Assert.That(queue[8], Is.EqualTo(1));
                        Assert.That(queue[15], Is.Zero);
                        Assert.That(glx_n4_queue_read(lastId, image, (uint)image.Length, report), Is.EqualTo(pending));
                        Assert.That(glx_n4_queue_has_release_receipt(releaseKey), Is.False);
                        Assert.That(hostOutput.IsCreated(), Is.True);
                    }
                    Debug.Log($"[N4 shutdown blocked] reason=noReleaseReceipt; queued={lastId}; observedFrames=3; outputAlive=True; sdkLoaded={queue[8]}");
                }

                if (!destroyAfterRecord)
                {
                    IssueLiveEvent(callback, ids[1], "N4 reject EVALUATE before paired ALLOCATE", new IntPtr(firstId));
                    staleEvents++;
                    yield return WaitForQueue(live, queue, s => s[6] == staleEvents, "out-of-order EVALUATE rejection");
                    Assert.That(glx_n4_queue_read(firstId, image, (uint)image.Length, report), Is.EqualTo(pending));
                    Debug.Log($"[N4 pair] allocate={allocateId}; firstEvaluate={firstId}; reuse={lastId}; rejectedEarlyEvaluate={queue[6]}");
                    IssueFirstQueueFrame(callback, ids, allocateId, firstId);
                    yield return null;
                }
                var inFlightReleaseKey = ReleaseKey(generation, 2);
                using (var cmd = new CommandBuffer { name = "N4 consume final ticket then try RELEASE on the same list" })
                {
                    if (!requireOverlap)
                        cmd.IssuePluginEventAndData(callback, ids[1], new IntPtr(lastId));
                    cmd.IssuePluginEventAndData(callback, ids[2], EventData(inFlightReleaseKey));
                    Graphics.ExecuteCommandBuffer(cmd);
                    cmd.Clear();
                    Assert.That(cmd.sizeInBytes, Is.Zero);
                }
#if GLX_RR_ISOLATED_GUIDE
                if (guideLease)
                {
                    Assert.That(TryRetireGuide(releaseKey), Is.False);
                    Assert.That(guideOutput.rt, Is.SameAs(hostOutput));
                    Assert.That(hostOutput.IsCreated(), Is.True);
                    Debug.Log($"[N4 Guide retain] generation={generation}; resourceGeneration={resourceGeneration}; lease={lease}; handoffNotObservedByOwner=True; outputAlive=True");
                }
#endif
                yield return WaitForQueue(live, queue, s => s[4] == blockedQueued + 1, "in-flight RELEASE rejection after Execute/Clear");
                Assert.That(glx_n4_queue_has_release_receipt(inFlightReleaseKey), Is.False);
                Assert.That(glx_n4_queue_has_release_receipt(queuedReleaseKey), Is.False);
                Assert.That(queue[0], Is.EqualTo(generation));
                Assert.That(queue[5], Is.EqualTo(generation - 1));
                Debug.Log($"[N4 blocked] generation={queue[0]}; lastRetired={lastId}; blocked={queue[4]}; released={queue[5]}");
                var prefix = prefixArg < 0 ? null : args[prefixArg + 1];
                yield return ReadQueueFrame(firstId, pending, image, report);
                var viewport = reuseViewport ? 42u : 41u + generation;
                VerifyQueueFrame(generation, firstFrame, firstId, width, height, image, report, previousTarget, prefix, live, false, viewport);
                if (reuseViewport)
                {
                    if (generation == 1) firstGenerationImage = (uint[])image.Clone();
                    else
                    {
                        var changed = 0;
                        for (var i = 0; i < image.Length; i += 2)
                            if (firstGenerationImage[i] != image[i] || firstGenerationImage[i + 1] != image[i + 1]) changed++;
                        Debug.Log($"[N4 rebuild image] viewport={viewport}; changed={changed}/{width * height}");
                        Assert.That(changed, Is.GreaterThan(width * height / 2));
                    }
                }
                previousTarget = report[3];
                yield return ReadQueueFrame(lastId, pending, image, report);
                VerifyQueueFrame(generation, firstFrame + 1, lastId, width, height, image, report, previousTarget, prefix,
                    live, controlledFailure && generation == 2, viewport);
                previousTarget = report[3];
                if (hostLifecycle)
                {
                    Assert.That(hostOutput.IsCreated(), Is.True);
                    var read = AsyncGPUReadback.Request(hostOutput, 0);
                    yield return new WaitUntil(() => read.done);
                    Assert.That(read.hasError, Is.False);
                    var unityWords = read.GetData<uint>();
                    Assert.That(unityWords.Length, Is.EqualTo(image.Length));
                    var different = 0;
                    for (var i = 0; i < image.Length; i++) if (unityWords[i] != image[i]) different++;
                    Debug.Log($"[N4 host readback] generation={generation}; mismatchWords={different}/{image.Length}");
                    Assert.That(different, Is.Zero);
                }

                Assert.That(queue[6], Is.EqualTo(staleEvents));
#if GLX_RR_ISOLATED_GUIDE
                if (guideLease)
                {
                    Assert.That(TryRetireGuide(releaseKey), Is.False, "Fence completion is not a RELEASE receipt.");
                    if (generation == 2)
                    {
                        var oldKey = ReleaseKey(generation - 1, 3);
                        Assert.That(glx_n4_queue_has_release_receipt(oldKey), Is.True);
                        Assert.That(TryRetireGuide(oldKey), Is.False);
                        IssueLiveEvent(callback, ids[2], "N4 reject stale generation RELEASE", EventData(oldKey));
                        yield return WaitForQueue(live, queue, s => s[4] == blockedQueued + 2, "stale generation RELEASE rejection");
                        Assert.That(queue[0], Is.EqualTo(generation));
                        Assert.That(queue[5], Is.EqualTo(generation - 1));
                        Debug.Log($"[N4 Guide stale receipt] received={oldKey}; expected={releaseKey}; generation={generation}; rejected=True");
                    }
                    Assert.That(guideOutput.rt, Is.SameAs(hostOutput));
                    Assert.That(hostOutput.IsCreated(), Is.True);
                }
#endif
                IssueLiveEvent(callback, ids[2], "N4 RELEASE after the frame fence", EventData(releaseKey));
                yield return WaitForQueue(live, queue, s => s[5] == generation && glx_n4_queue_has_release_receipt(releaseKey),
                    "fence-ordered RELEASE receipt");
                Assert.That(queue[0], Is.Zero);
                Assert.That(queue[7], Is.EqualTo(1));
                if (live)
                {
                    glx_n4_queue_lifecycle(stages, out var completedAtFree);
                    Debug.Log($"[N4 SDK release] generation={generation}; stages={string.Join(",", stages)}; completedAtFree={completedAtFree}; lastTarget={previousTarget}");
                    for (var i = 4; i <= 10; i++) Assert.That(stages[i], Is.Zero, $"SDK bootstrap/free stage {i}");
                    Assert.That(stages[11], Is.EqualTo(-1));
                    Assert.That(queue[8], Is.EqualTo(1));
                    Assert.That(completedAtFree, Is.GreaterThanOrEqualTo(previousTarget).And.Not.EqualTo(ulong.MaxValue));
                }
                if (guideLease && generation == 2)
                {
                    Assert.That(glx_n4_queue_ack_host_retired(ReleaseKey(generation - 1, 3)), Is.False);
                    IssueLiveEvent(callback, ids[5], "N4 reject shutdown while Unity still owns the output", EventData(releaseKey));
                    yield return WaitForQueue(live, queue, s => s[14] == (requireOverlap ? 1u : 2u), "shutdown blocked before host retirement");
                    Assert.That(queue[8], Is.EqualTo(1));
                    Assert.That(queue[15], Is.Zero);
                    Assert.That(glx_n4_queue_has_release_receipt(releaseKey), Is.True);
                    Assert.That(hostOutput.IsCreated(), Is.True);
                    Debug.Log($"[N4 shutdown blocked] reason=unityOutputStillAlive; receipt={releaseKey}; outputAlive=True; sdkLoaded={queue[8]}");
                }
                if (hostLifecycle)
                {
                    Assert.That(queue[10], Is.Zero);
                    Assert.That(queue[11], Is.EqualTo(report[9]).And.Not.EqualTo(report[8]));
                    Assert.That(hostOutput.IsCreated(), Is.True);
#if GLX_RR_ISOLATED_GUIDE
                    if (guideLease)
                    {
                        Assert.That(TryRetireGuide(inFlightReleaseKey), Is.False);
                        Assert.That(TryRetireGuide(releaseKey), Is.True);
                        Assert.That(TryRetireGuide(releaseKey), Is.False);
                        Assert.That(guideOutput.rt, Is.Null);
                        yield return null;
                        Assert.That(hostOutput == null, Is.True);
                        Debug.Log($"[N4 Guide retire] generation={generation}; resourceGeneration={resourceGeneration}; receipt={releaseKey}; outputDestroyed=True");
                    }
                    else
#endif
                    {
                        hostOutput.Release();
                        Assert.That(hostOutput.IsCreated(), Is.False);
                        UnityEngine.Object.Destroy(hostOutput);
                        yield return null;
                        Assert.That(hostOutput == null, Is.True);
                    }
                    if (producer != null) UnityEngine.Object.Destroy(producer);
                    if (pipeline != null) UnityEngine.Object.Destroy(pipeline);
                    Debug.Log($"[N4 host retire] generation={generation}; nativeReleased={queue[5]}; releaseThread={queue[11]}; outputAlive={hostOutput != null && hostOutput.IsCreated()}");
                }
                if (live && generation == 2)
                {
                    Assert.That(glx_n4_queue_ack_host_retired(releaseKey), Is.True);
                    Assert.That(glx_n4_queue_ack_host_retired(releaseKey), Is.False);
                    Debug.Log($"[N4 host retirement ack] receipt={releaseKey}; outputAlive={hostOutput != null}");
                    IssueLiveEvent(callback, ids[5], "N4 shutdown after Unity owner retirement", EventData(releaseKey));
                    yield return WaitForQueue(live, queue, s => s[15] != 0, "SDK shutdown after host retirement");
                    glx_n4_queue_lifecycle(stages, out _);
                    Assert.That(stages[11], Is.Zero);
                    Assert.That(queue[15], Is.EqualTo(report[9]).And.Not.EqualTo(report[8]));
                    Assert.That(queue[8], Is.Zero);
                    Debug.Log($"[N4 SDK shutdown] receipt={releaseKey}; blocked={queue[14]}; result={stages[11]}; renderThread={queue[15]}; sdkLoaded={queue[8]}");
                }
                previousId = lastId;
                Debug.Log($"[N4 released] generations={queue[5]}; blocked={queue[4]}; rejected={queue[6]}; drained={queue[7]}; streamlineLoaded={queue[8]}");
            }
            if (requireOverlap)
                Assert.That(overlappingGenerations, Is.GreaterThan(0), "Neither generation had two recorded frames with distinct unfinished fence targets.");
        }

        private static void IssueFirstQueueFrame(IntPtr callback, int[] ids, int allocate, int evaluate)
        {
            using var cmd = new CommandBuffer { name = "N4 consume paired first-frame tickets" };
            cmd.IssuePluginEventAndData(callback, ids[3], new IntPtr(allocate));
            cmd.IssuePluginEventAndData(callback, ids[1], new IntPtr(evaluate));
            Graphics.ExecuteCommandBuffer(cmd);
        }


        private static IEnumerator WaitForQueue(bool live, ulong[] values, Func<ulong[], bool> ready, string phase)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 15;
            while (true)
            {
                glx_n4_queue_status(values);
                if (!live) Assert.That(values[8], Is.Zero, "The SDK must not be loaded by the queue fixture.");
                Assert.That(values[3], Is.Not.EqualTo(ulong.MaxValue), "The Unity fence reported device removal.");
                if (ready(values)) yield break;
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), phase + ": " + string.Join(",", values));
                yield return null;
            }
        }

        private static IEnumerator ReadQueueFrame(int id, int pending, uint[] pixels, ulong[] report)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 15;
            int result;
            while ((result = glx_n4_queue_read(id, pixels, (uint)pixels.Length, report)) == pending)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), $"Ticket {id} readback timed out.");
                yield return null;
            }
            Assert.That(result, Is.Zero, $"Ticket {id} readback failed.");
        }

        private static void VerifyQueueFrame(uint generation, uint frame, int id, int width, int height,
            uint[] image, ulong[] report, ulong previousTarget, string prefix, bool live, bool controlledFailure, uint viewport,
            bool allocationFailure = false)
        {
            if (prefix != null)
            {
                var bytes = new byte[image.Length * sizeof(uint)];
                Buffer.BlockCopy(image, 0, bytes, 0, bytes.Length);
                System.IO.File.WriteAllBytes($"{prefix}.frame{frame}.rgba16f", bytes);
            }
            var mismatches = 0;
            var sentinel = 0;
            var nonFinite = 0;
            var nonBlack = 0;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 2;
                var sampleX = !live && i == 0 ? (int)frame : x;
                var delta = (uint)((sampleX * 13 + y * 29) & 511);
                var first = image[i];
                var second = image[i + 1];
                if (first != (0x38003c00u | (delta << 16) | delta) || second != (0x3c003400u | delta)) mismatches++;
                if (first == 0x30003000u && second == 0x3c003000u) sentinel++;
                if (NonFiniteHalf(first) || NonFiniteHalf(first >> 16) || NonFiniteHalf(second) || NonFiniteHalf(second >> 16)) nonFinite++;
                if (((first & 0x7fff7fffu) | (second & 0x7fffu)) != 0) nonBlack++;
            }
            Debug.Log($"[N4 frame] id={id}; frame={report[1]}; generation={report[0]}; list=0x{report[2]:x}; target={report[3]}; " +
                $"completedAtRecord={report[4]}; completedAtMap={report[5]}; submitThread={report[8]}; renderThread={report[9]}; " +
                $"bootstrapList=0x{report[10]:x}; bootstrapTarget={report[11]}; output={report[6]}x{report[7]}; mismatch={mismatches}/{width * height}");
            if (frame % 2 != 0)
            {
                Assert.That(report[10], Is.EqualTo(report[2]));
                Assert.That(report[11], Is.EqualTo(report[3]));
            }
            else
                Assert.That(report[11], Is.EqualTo(previousTarget));
            Assert.That(report[0], Is.EqualTo(generation));
            Assert.That(report[1], Is.EqualTo(frame));
            Assert.That(report[2], Is.Not.Zero);
            Assert.That(report[3], Is.GreaterThan(previousTarget));
            Assert.That(report[4], Is.LessThan(report[3]));
            Assert.That(report[5], Is.GreaterThanOrEqualTo(report[3]).And.Not.EqualTo(ulong.MaxValue));
            Assert.That(report[6], Is.EqualTo(width));
            Assert.That(report[7], Is.EqualTo(height));
            Assert.That(report[8], Is.Not.Zero.And.Not.EqualTo(report[9]));
            Assert.That(report[9], Is.Not.Zero);
            if (live)
            {
                var fallbackExpected = controlledFailure || allocationFailure;
                Debug.Log($"[N4 SDK frame] viewport={report[21]}; tokenIndex={unchecked((int)report[12])}; " +
                    $"token={unchecked((int)report[13])}; constants={unchecked((int)report[14])}; options={unchecked((int)report[15])}; " +
                    $"tags={unchecked((int)report[16])}; evaluate={unchecked((int)report[17])}; fallback={report[18]}; " +
                    $"outcome={report[19]}; failure={report[20]}; sentinel={sentinel}; nonFinite={nonFinite}; nonBlack={nonBlack}");
                Assert.That(report[21], Is.EqualTo(viewport));
                Assert.That(report[12], Is.EqualTo(allocationFailure ? uint.MaxValue : frame));
                for (var i = 13; i <= 16; i++)
                    Assert.That(unchecked((int)report[i]), Is.EqualTo(allocationFailure ? -1 : 0), $"SDK frame stage {i}");
                Assert.That(unchecked((int)report[17]), Is.EqualTo(allocationFailure ? -1 : controlledFailure ? 20 : 0));
                Assert.That(report[18], Is.EqualTo(fallbackExpected ? 1 : 0));
                Assert.That(report[19], Is.EqualTo(fallbackExpected ? 3 : 2));
                Assert.That(report[20], Is.EqualTo(fallbackExpected ? 6 : 0));
                Assert.That(sentinel, Is.Zero);
                Assert.That(nonFinite, Is.Zero);
            }
            if (!live || controlledFailure || allocationFailure)
                Assert.That(mismatches, Is.Zero);
            else
            {
                Assert.That(mismatches, Is.GreaterThan(0));
                Assert.That(nonBlack, Is.GreaterThan(width * height / 2));
            }
        }

        [UnityTest, Explicit("Run once per process in an isolated Windows D3D12 Editor project without Streamline")]
        [Category("N3UnityPreflight")]
        public IEnumerator DrawAndDispatchAfterNativeRasterStateChange() => RunCommandStream(false);

        [UnityTest, Explicit("Requires local isolated authorization for real RR evaluate on synthetic textures")]
        [Category("N3UnityEvaluate")]
        public IEnumerator EvaluatesOrFallsBackThenRunsUnityCommands() => RunCommandStream(true);

        private static bool NonFiniteHalf(uint bits) => (bits & 0x7c00u) == 0x7c00u;

        private static IEnumerator RunCommandStream(bool live)
        {
            Assert.That(SystemInfo.graphicsDeviceType, Is.EqualTo(GraphicsDeviceType.Direct3D12));
            Assert.That(SystemInfo.supportsAsyncGPUReadback && SystemInfo.supportsComputeShaders, Is.True);
            var args = Environment.GetCommandLineArgs();
            var replayRasterState = Array.IndexOf(args, "-glxN3NoReplay") < 0;
            var copyFallback = Array.IndexOf(args, "-glxN3SkipFallbackCopy") < 0;
            var controlledFailure = live && Array.IndexOf(args, "-glxN3ControlledFailure") >= 0;
            var flags = (replayRasterState ? 1 : 0) | (copyFallback ? 2 : 0) | (controlledFailure ? 4 : 0);
            IntPtr callback;
            int begin, end, release = -1;
            if (live)
            {
                Assert.That(Array.IndexOf(args, "-glxN3ExecuteEvaluate"), Is.GreaterThanOrEqualTo(0));
                var (runtime, logs) = AuthorizedLivePaths();
                callback = glx_n3_evaluate_events(runtime, logs, out begin, out end, out release);
            }
            else
                callback = glx_n3_preflight_event(out begin, out end);
            Assert.That(callback, Is.Not.EqualTo(IntPtr.Zero));
            Assert.That(begin, Is.GreaterThanOrEqualTo(0));
            Assert.That(end, Is.EqualTo(begin + 1));

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(FixturePath + ".shader");
            var compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(FixturePath + ".compute");
            Assert.That(shader && shader.isSupported && compute, Is.True);
            var kernel = compute.FindKernel("WriteMarker");
            var material = new Material(shader);
            var target = new RenderTexture(Size, Size, 0, GraphicsFormat.R8G8B8A8_UNorm);
            var warmupTarget = live ? new RenderTexture(Size, Size, 0, GraphicsFormat.R8G8B8A8_UNorm) : null;
            var output = new ComputeBuffer(1, sizeof(uint));
            var cmd = new CommandBuffer { name = live ? "N3 real RR evaluate and Unity witnesses" : "N3 Unity preflight (no SDK)" };
            var submitted = false;
            var drained = false;
            try
            {
                Assert.That(target.Create(), Is.True);
                output.SetData(new uint[] { 0 });
                cmd.SetRenderTarget(target);
                cmd.ClearRenderTarget(false, true, Color.black);
                if (warmupTarget != null)
                {
                    Assert.That(warmupTarget.Create(), Is.True);
                    cmd.SetRenderTarget(warmupTarget);
                    cmd.ClearRenderTarget(false, true, Color.black);
                }
                cmd.SetViewport(new Rect(8, 8, 16, 16));
                cmd.EnableScissorRect(new Rect(12, 12, 8, 8));
                cmd.SetGlobalTexture(GlobalId, Texture2D.whiteTexture);
                var red = new MaterialPropertyBlock();
                red.SetVector(ColorId, new Vector4(1, 0, 0, 1));
                var green = new MaterialPropertyBlock();
                green.SetVector(ColorId, new Vector4(0, 1, 0, 1));
                cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, red);
                cmd.IssuePluginEventAndData(callback, begin, new IntPtr(flags));
                cmd.SetRenderTarget(target);
                cmd.SetViewport(new Rect(8, 8, 16, 16));
                cmd.DisableScissorRect();
                cmd.EnableScissorRect(new Rect(12, 12, 8, 8));
                cmd.SetGlobalTexture(GlobalId, Texture2D.whiteTexture);
                cmd.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, green);
                cmd.DisableScissorRect();
                cmd.SetComputeIntParam(compute, MarkerId, (int)Marker);
                cmd.SetComputeBufferParam(compute, kernel, ResultId, output);
                cmd.DispatchCompute(compute, kernel, 1, 1, 1);
                cmd.IssuePluginEventAndData(callback, end, IntPtr.Zero);
                Graphics.ExecuteCommandBuffer(cmd);
                submitted = true;

                var pixels = AsyncGPUReadback.Request(target, 0);
                var word = AsyncGPUReadback.Request(output);
                var values = new ulong[7];
                var deadline = Time.realtimeSinceStartupAsDouble + (live ? 60 : 30);
                int status;
                do
                {
                    status = live ? LiveCommandStreamResult(values) : glx_n3_preflight_result(values);
                    if (pixels.done && word.done && status != 0)
                        break;
                    yield return null;
                } while (Time.realtimeSinceStartupAsDouble < deadline);

                drained = pixels.done && word.done;
                Debug.Log($"[N3 preflight] list before=0x{values[0]:x} after=0x{values[1]:x}; " +
                    $"fence before={values[2]} after={values[3]} completed={values[4]}; native={status}");
                var unityReadback = drained && !pixels.hasError && !word.hasError;
                var draw = unityReadback ? pixels.GetData<byte>().ToArray() : Array.Empty<byte>();
                var computeData = unityReadback ? word.GetData<byte>().ToArray() : Array.Empty<byte>();
                var width = live ? 1920 : FallbackWidth;
                var height = live ? 1080 : FallbackHeight;
                var image = new uint[width * height * 2];
                var readback = status != 1 ? -1 : live
                    ? ReadLiveOutput(image, (uint)image.Length)
                    : glx_n3_preflight_read_fallback(image, (uint)image.Length);

                var eval = new int[7];
                var evalReported = live && glx_n3_evaluate_result(eval);
                var stages = new int[13];
                var lifetime = new ulong[7];
                if (live && glx_n3_allocation_drained())
                {
                    IssueLiveEvent(callback, release, "N3 release after evaluate and Unity fence");
                    deadline = Time.realtimeSinceStartupAsDouble + 15;
                    while (!glx_n3_allocation_result(stages, lifetime))
                    {
                        Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Live RELEASE event timed out.");
                        yield return null;
                    }
                }
                if (live)
                {
                    Debug.Log($"[N3 evaluate] token1={eval[0]}; constants={eval[1]}; options={eval[2]}; tags={eval[3]}; " +
                        $"sdk={eval[4]}; rejectedViewport={eval[6]}; fallbackCopy={eval[5]}; readback=0x{readback:x8}");
                    Debug.Log($"[N3 evaluate] allocation stages={string.Join(",", stages)}; VRAM={lifetime[6]} bytes; " +
                        $"fence target={lifetime[1]} observed at RELEASE={lifetime[2]}");
                }

                var readbackArg = Array.IndexOf(args, "-glxN3ReadbackPrefix");
                if (readbackArg >= 0)
                {
                    Assert.That(readbackArg + 1, Is.LessThan(args.Length));
                    var prefix = args[readbackArg + 1];
                    if (unityReadback)
                    {
                        System.IO.File.WriteAllBytes(prefix + ".rgba8", draw);
                        System.IO.File.WriteAllBytes(prefix + ".uint32", computeData);
                    }
                    if (readback == 0)
                    {
                        var bytes = new byte[image.Length * sizeof(uint)];
                        Buffer.BlockCopy(image, 0, bytes, 0, bytes.Length);
                        System.IO.File.WriteAllBytes(prefix + ".rgba16f", bytes);
                    }
                }
                Assert.That(status, Is.EqualTo(1), "Unity command list/fence mismatch, or synthetic resources failed.");
                Assert.That(readback, Is.Zero, "Native readback failed.");
                Assert.That(values[6], Is.EqualTo(10));
                Assert.That(draw.Length, Is.EqualTo(Size * Size * 4));
                Assert.That(computeData.Length, Is.EqualTo(sizeof(uint)));
                var drawMismatches = 0;
                for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                {
                    var i = (y * Size + x) * 4;
                    var inside = x >= 12 && x < 20 && y >= 12 && y < 20;
                    if (draw[i] != 0 || draw[i + 1] != (inside ? 255 : 0) || draw[i + 2] != 0 || draw[i + 3] != 255)
                        drawMismatches++;
                }
                var dispatch = BitConverter.ToUInt32(computeData, 0);
                Debug.Log($"[N3 command stream] draw mismatch={drawMismatches}/{Size * Size}; dispatch=0x{dispatch:x8}; " +
                    $"textures={values[6]}; texture HRESULT=0x{values[5]:x8}");
                Assert.That(drawMismatches, Is.Zero);
                Assert.That(dispatch, Is.EqualTo(Marker));
                if (live)
                {
                    Assert.That(evalReported && lifetime[1] != 0 && lifetime[2] >= lifetime[1] && lifetime[2] != ulong.MaxValue, Is.True);
                    for (var i = 0; i < stages.Length; i++)
                        Assert.That(stages[i], Is.Zero, $"Native allocation/release stage {i}");
                    for (var i = 0; i < 4; i++)
                        Assert.That(eval[i], Is.Zero, $"Native frame 1 stage {i}");
                    Assert.That(eval[4], Is.EqualTo(controlledFailure ? eval[6] : 0));
                }

                var fallbackMismatches = 0;
                var untouched = 0;
                var nonFinite = 0;
                var nonBlack = 0;
                for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var i = (y * width + x) * 2;
                    var delta = (uint)((x * 13 + y * 29) & 511);
                    var first = image[i];
                    var second = image[i + 1];
                    if (first != (0x38003c00u | (delta << 16) | delta) || second != (0x3c003400u | delta))
                        fallbackMismatches++;
                    if (first == 0x30003000u && second == 0x3c003000u)
                        untouched++;
                    if (NonFiniteHalf(first) || NonFiniteHalf(first >> 16) || NonFiniteHalf(second) || NonFiniteHalf(second >> 16))
                        nonFinite++;
                    if (((first & 0x7fff7fffu) | (second & 0x7fffu)) != 0)
                        nonBlack++;
                }
                Debug.Log($"[N3 output] {width}x{height}; fallbackMismatch={fallbackMismatches}/{width * height}; " +
                    $"sentinel={untouched}; nonFinite={nonFinite}; nonBlack={nonBlack}");
                if (!live || controlledFailure)
                    Assert.That(fallbackMismatches, Is.Zero, "Fallback must replace every prefilled pixel.");
                else
                {
                    Assert.That(eval[5], Is.Zero, "The successful SDK path must not use fallback.");
                    Assert.That(untouched, Is.Zero);
                    Assert.That(nonFinite, Is.Zero);
                    Assert.That(nonBlack, Is.GreaterThan(width * height / 2));
                    Assert.That(fallbackMismatches, Is.GreaterThan(0));
                }
            }
            finally
            {
                cmd.Release();
                if (!submitted || drained)
                {
                    output.Release();
                    target.Release();
                    UnityEngine.Object.Destroy(target);
                    if (warmupTarget != null)
                    {
                        warmupTarget.Release();
                        UnityEngine.Object.Destroy(warmupTarget);
                    }
                    UnityEngine.Object.Destroy(material);
                }
            }
        }
    }
}
#endif
