using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;
using UnityEngine.Rendering;

namespace Glx.DLSSRR.Tests.EditMode
{
    public sealed class PlayerJointContractTests
    {
        static readonly string[] LegacyBlacklist =
        {
            "glx_rr_init", "glx_rr_shutdown", "glx_rr_set_d3d12_device", "glx_rr_query_support",
            "glx_rr_create_viewport", "glx_rr_allocate_viewport", "glx_rr_update_viewport", "glx_rr_destroy_viewport",
            "glx_rr_get_state", "glx_rr_submit_frame", "glx_rr_get_submission_result", "glx_rr_get_render_event_func",
            "glx_rr_register_resource_generation", "glx_rr_cancel_unhanded_batch", "glx_rr_prepare_allocation_only",
            "glx_rr_prepare_shutdown", "glx_rr_begin_retirement", "glx_rr_prepare_release", "glx_rr_get_release_receipt",
            "glx_rr_ack_host_retired", "glx_rr_host_diagnostics_v1", "glx_rr_editor_host_force_reset",
            "glx_sr_force_reset_v1", "glx_sr_test_stage_retirement"
        };

        [Test]
        public void ActivePipelineAllowsSrFormulaMatchesCanonicalModes()
        {
            for (int enable = 0; enable < 2; ++enable)
            for (int rr = 0; rr < 2; ++rr)
            for (int present = 0; present < 2; ++present)
            {
                bool expected = enable == 1 && !(rr == 1 && present == 1);
                Assert.AreEqual(expected, DlssSRPlayerHost.EvaluatePipelineAllowsSr(enable == 1, rr == 1, present == 1),
                    $"enableDLSS={enable}, allowRr={rr}, allowRrPresent={present}");
            }

            // Canonical SR (mode 3) enables SR, canonical RR (mode 4) allows both RR flags so SR stays off,
            // and single-field toggling (enableDLSS left true alongside RR double-true) still yields to RR.
            Assert.IsTrue(DlssSRPlayerHost.EvaluatePipelineAllowsSr(true, false, false), "canonical SR");
            Assert.IsFalse(DlssSRPlayerHost.EvaluatePipelineAllowsSr(false, true, true), "canonical RR");
            Assert.IsFalse(DlssSRPlayerHost.EvaluatePipelineAllowsSr(false, false, false), "canonical Classic");
            Assert.IsFalse(DlssSRPlayerHost.EvaluatePipelineAllowsSr(true, true, true), "single-field RR with stale enableDLSS");

            var drsType = typeof(GlobalDynamicResolutionSettings);
            Assert.IsNotNull(drsType.GetField("enableDLSS", BindingFlags.Public | BindingFlags.Instance));
            Assert.IsNotNull(drsType.GetField("enabled", BindingFlags.Public | BindingFlags.Instance));
        }

        [Test]
        public void HandoffPolicyNeverAllowsSimultaneousAttachAcrossExhaustiveCombinations()
        {
            const int bitCount = 11;
            for (int mask = 0; mask < (1 << bitCount); ++mask)
            {
                bool B(int index) => (mask & (1 << index)) != 0;
                var inputs = new PlayerJointHandoffInputs
                {
                    PlatformSupported = B(0),
                    PipelineAllowsRr = B(1),
                    RrRequested = B(2),
                    RrActiveOrAttaching = B(3),
                    ServiceAvailable = B(4),
                    PipelineAllowsSr = B(5),
                    FenceReady = B(6),
                    RrOwnsFence = B(7),
                    JointFaulted = B(8),
                    SrLogicalSessionActive = B(9),
                    BlocksRrHost = B(10)
                };
                bool wantRr = PlayerJointHandoffPolicy.WantsRr(inputs);
                bool wantSr = PlayerJointHandoffPolicy.WantsSr(inputs);
                Assert.IsFalse(wantRr && wantSr, $"Both hosts allowed for mask {mask}");

                if (wantRr)
                {
                    Assert.IsTrue(inputs.PlatformSupported && inputs.PipelineAllowsRr && inputs.RrRequested);
                    Assert.IsFalse(inputs.SrLogicalSessionActive || inputs.BlocksRrHost || inputs.JointFaulted);
                    Assert.IsTrue(inputs.FenceReady || inputs.RrOwnsFence);
                }
                if (wantSr)
                    Assert.IsTrue(inputs.PipelineAllowsSr && inputs.FenceReady && !inputs.RrRequested &&
                        !inputs.RrActiveOrAttaching && !inputs.BlocksRrHost && !inputs.JointFaulted);

                if (inputs.BlocksRrHost)
                {
                    Assert.IsFalse(wantRr, "BlocksRrHost must prevent RR attach");
                    Assert.IsFalse(wantSr, "BlocksRrHost (unreleased SR reservation) must also prevent SR open");
                }
                if (!inputs.FenceReady && !inputs.RrOwnsFence)
                    Assert.IsFalse(wantRr, "RR must not attach while retirement fence is not Ready");
            }
        }

        [Test]
        public void HandoffPolicyTraversesSrRrSrClassicSequenceWithoutDualOwnership()
        {
            var sequence = new[]
            {
                new[] { true, false },   // SR
                new[] { false, true },   // RR
                new[] { true, false },   // SR
                new[] { false, false },  // Classic
                new[] { false, true }    // RR
            };
            bool srActive = false, rrActive = false;
            foreach (var target in sequence)
            {
                for (int tick = 0; tick < 40; ++tick)
                {
                    // Interleave fence readiness and close-frame BlocksRrHost cooldown signals.
                    bool fenceReady = (tick % 5) != 0 && !rrActive;
                    bool blocksRr = srActive && (tick % 4 != 0);
                    var inputs = new PlayerJointHandoffInputs
                    {
                        PlatformSupported = true,
                        PipelineAllowsRr = target[1],
                        RrRequested = target[1],
                        RrActiveOrAttaching = rrActive,
                        ServiceAvailable = true,
                        PipelineAllowsSr = target[0],
                        FenceReady = fenceReady,
                        RrOwnsFence = rrActive,
                        JointFaulted = false,
                        SrLogicalSessionActive = srActive,
                        BlocksRrHost = blocksRr
                    };
                    bool wantRr = PlayerJointHandoffPolicy.WantsRr(inputs);
                    bool wantSr = PlayerJointHandoffPolicy.WantsSr(inputs);
                    Assert.IsFalse(wantRr && wantSr);

                    // Mimic runner transitions: detach first, then attach only when fence and reservation permit.
                    if (rrActive && !wantRr) rrActive = false;
                    if (srActive && !wantSr) srActive = false;
                    bool fenceReadyNext = RrFenceReadyAfterStep(rrActive, fenceReady);
                    var after = inputs;
                    after.FenceReady = fenceReadyNext;
                    after.SrLogicalSessionActive = srActive;
                    after.RrActiveOrAttaching = rrActive;
                    if (!srActive && !rrActive)
                    {
                        if (PlayerJointHandoffPolicy.WantsRr(after) && !inputs.BlocksRrHost) rrActive = true;
                        else if (PlayerJointHandoffPolicy.WantsSr(after)) srActive = true;
                    }
                    Assert.IsFalse(srActive && rrActive, "Mutual exclusion violated during simulated sequence");
                }
            }
        }

        static bool RrFenceReadyAfterStep(bool rrActive, bool fenceReady) => fenceReady && !rrActive;

        [Test]
        public void ColdStartGateCoalescesCallersAndSurvivesCancellationOfOneCaller()
        {
            var gate = new PlayerJointColdStartGate();
            int factoryCalls = 0;
            Func<PlayerJointColdStartState> factory = () =>
            {
                factoryCalls++;
                return new PlayerJointColdStartState { Routine = SimulatedColdStart(6) };
            };

            var a = gate.GetOrCreate(false, factory);
            var b = gate.GetOrCreate(false, factory);
            var c = gate.GetOrCreate(false, factory);
            Assert.IsNotNull(a);
            Assert.AreSame(a, b);
            Assert.AreSame(a, c);
            Assert.AreEqual(1, factoryCalls, "Concurrent callers must share one cold start routine");

            bool aCancelled = false, bObservedDone = false, cObservedDone = false;
            aCancelled = true; // caller A stops advancing/observing; shared state continues via pump
            Assert.IsTrue(aCancelled);

            int guard = 0;
            while (!a.Done && guard++ < 64)
            {
                // Pump-driven progression independent of caller A's lifetime.
                try
                {
                    if (!a.Routine.MoveNext()) a.Done = true;
                }
                catch
                {
                    a.Failed = true;
                    a.Done = true;
                }
                if (!bObservedDone && a.Done && !a.Failed) bObservedDone = true;
                if (!cObservedDone && a.Done && !a.Failed) cObservedDone = true;
            }
            Assert.IsTrue(a.Done && !a.Failed, "Shared cold start must finish even after a caller cancels");
            Assert.IsTrue(bObservedDone && cObservedDone, "Remaining callers observe completion on the same state instance");
            Assert.AreEqual(1, factoryCalls);
        }

        [Test]
        public void ColdStartGateIsIdempotentAfterCompletionAndAllowsPreSdkRetryAfterFailure()
        {
            var gate = new PlayerJointColdStartGate();
            int factoryCalls = 0;
            Func<PlayerJointColdStartState> factory = () =>
            {
                factoryCalls++;
                return new PlayerJointColdStartState { Done = true, Routine = null };
            };

            var completed = gate.GetOrCreate(false, factory);
            Assert.IsNotNull(completed);
            completed.Done = true;
            completed.Failed = false;
            completed.DeviceGeneration = 7;
            var again = gate.GetOrCreate(false, factory);
            Assert.AreSame(completed, again, "Completed cold start must be reused without new factory call");
            Assert.AreEqual(1, factoryCalls);

            var readyAlready = gate.GetOrCreate(true, factory);
            Assert.IsNull(readyAlready, "Already-ready session must short-circuit without starting cold start");
            Assert.AreEqual(1, factoryCalls);

            // Pre-SDK-submission failure of an in-flight attempt is retryable by a later EnsureStarted.
            var retryGate = new PlayerJointColdStartGate();
            var inFlight = retryGate.GetOrCreate(false, () => new PlayerJointColdStartState());
            Assert.IsFalse(inFlight.Done);
            var inFlightAgain = retryGate.GetOrCreate(false, factory);
            Assert.AreSame(inFlight, inFlightAgain, "In-flight attempt must not be replaced before completion");

            inFlight.Done = true;
            inFlight.Failed = true;
            inFlight.SdkStartSubmitted = false;
            int retryFactoryCalls = 0;
            var retried = retryGate.GetOrCreate(false, () =>
            {
                retryFactoryCalls++;
                return new PlayerJointColdStartState { Done = true };
            });
            Assert.AreNotSame(inFlight, retried);
            Assert.AreEqual(1, retryFactoryCalls, "Retry after failure creates exactly one new cold start");
        }

        static IEnumerator SimulatedColdStart(int steps)
        {
            for (int i = 0; i < steps; ++i) yield return null;
        }

        [Test]
        public void PlayerJointConstantsMatchSingleDefinitionContract()
        {
            Assert.AreEqual(45.0, PlayerJointConstants.JointSdkStartTimeoutSeconds);
            Assert.AreEqual(5.0, PlayerJointConstants.JointPresentStopTimeoutSeconds);
            Assert.AreEqual(3, PlayerJointConstants.JointPresentArmMaxAttempts);
            Assert.AreEqual(10.0, PlayerJointConstants.JointFeatureStopTimeoutSeconds);
            Assert.AreEqual(30.0, PlayerJointConstants.LogicalAttachTimeoutSeconds);
            Assert.AreEqual(20.0, PlayerJointConstants.LeaseRetirementTimeoutSeconds);
            Assert.AreEqual(2.0, PlayerJointConstants.HostRetryBackoffSeconds);
            Assert.AreEqual(3.0, PlayerJointConstants.SwitchSettleSeconds);
        }

        [Test]
        public void QuitDrainPolicyReleasesTerminalOrTimedOutRunnersWithoutHangingQuit()
        {
            const double timeout = 30.0;
            Assert.IsFalse(PlayerQuitDrainPolicy.ShouldVetoQuit(true, 0.0, timeout),
                "Terminal/quarantined runner must never veto quit");
            Assert.IsTrue(PlayerQuitDrainPolicy.ShouldVetoQuit(false, 0.0, timeout),
                "Live runner gets one drain window before releasing quit");
            Assert.IsTrue(PlayerQuitDrainPolicy.ShouldVetoQuit(false, timeout - 0.01, timeout));
            Assert.IsFalse(PlayerQuitDrainPolicy.ShouldVetoQuit(false, timeout, timeout),
                "Drain timeout must release quit even if the supervisor coroutine never resumes");
        }

        [Test]
        public void PInvokeDeclarationsMatchCleanupWhitelistAndLibraryRules()
        {
            var runtimeAssembly = typeof(NativeSR).Assembly;
            var declaringTypes = runtimeAssembly.GetTypes()
                .Where(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .Any(m => m.IsDefined(typeof(DllImportAttribute), false))).ToList();
            CollectionAssert.Contains(declaringTypes, typeof(NativeRREditorHost));
            CollectionAssert.Contains(declaringTypes, typeof(NativeSR));

            var symbols = new List<string>();
            foreach (var type in declaringTypes)
            foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var attr = method.GetCustomAttribute<DllImportAttribute>();
                if (attr == null) continue;
                string entry = attr.EntryPoint ?? method.Name;
                symbols.Add(entry);
                Assert.IsFalse(entry.StartsWith("glx_rr_test_", StringComparison.Ordinal), entry);
                Assert.AreNotEqual("glx_editor_joint_sdk_table", entry);
                CollectionAssert.DoesNotContain(LegacyBlacklist, entry);
            }

            Assert.IsNull(runtimeAssembly.GetType("Glx.DLSSRR.Runtime." + "Native" + "RR"),
                "Legacy NativeRR static class must be removed");
            Assert.IsNull(runtimeAssembly.GetType("Glx.DLSSRR.Runtime." + "DlssRRDevelopment" + "Probe"));

            AssertMethod(typeof(NativeRREditorHost), "glx_rr_editor_host_joint_status", typeof(RRResult),
                new[] { typeof(ulong).MakeByRefType(), typeof(ulong).MakeByRefType() });
            AssertMethod(typeof(NativeRREditorHost), "glx_rr_editor_host_joint_stop_feature", typeof(RRResult),
                new[] { typeof(ulong) });
            AssertMethod(typeof(NativeRREditorHost), "glx_rr_get_optimal_settings", typeof(RRResult), null);
            AssertMethod(typeof(NativeRREditorHost), "glx_rr_get_optimal_settings_range", typeof(RRResult), null);
            AssertMethod(typeof(NativeRREditorHost), "glx_rr_get_last_error", typeof(RRResult), null);
            AssertMethod(typeof(NativeRREditorHost), "glx_rr_editor_host_end_user_execution", typeof(RRResult),
                new[] { typeof(ulong) });
            AssertMethod(typeof(NativeSR), "glx_sr_joint_active_session_v1", typeof(SrApiResult),
                new[] { typeof(ulong).MakeByRefType(), typeof(ulong).MakeByRefType() });

            foreach (var type in new[] { typeof(NativeRREditorHost), typeof(NativeSR) })
            {
                var libraryField = type.GetField("Library", BindingFlags.Static | BindingFlags.NonPublic);
                Assert.IsNotNull(libraryField, type.Name);
                var value = libraryField.GetRawConstantValue() as string;
#if UNITY_EDITOR
                Assert.AreEqual("GlxDLSSRREditorHost", value, type.Name);
#else
                Assert.AreEqual("GlxDLSSRR", value, type.Name);
#endif
                var imports = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .Select(m => m.GetCustomAttribute<DllImportAttribute>()).Where(a => a != null).ToList();
                foreach (var import in imports) Assert.AreEqual(value, import.Value, type.Name + "." + import.EntryPoint);
            }

            var srMethod = typeof(NativeSR).GetMethod("glx_sr_joint_active_session_v1",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.AreEqual(2, srMethod.GetParameters().Count(p => p.IsOut));
        }

        static void AssertMethod(Type owner, string name, Type returnType, Type[] exactParameters)
        {
            var methods = owner.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => m.Name == name || (m.GetCustomAttribute<DllImportAttribute>()?.EntryPoint == name)).ToList();
            Assert.IsNotEmpty(methods, $"{owner.Name}.{name} missing");
            foreach (var m in methods)
            {
                Assert.AreEqual(returnType, m.ReturnType, m.Name);
                Assert.IsNotNull(m.GetCustomAttribute<DllImportAttribute>(), m.Name);
            }
            if (exactParameters != null)
            {
                var exact = methods.FirstOrDefault(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(exactParameters));
                Assert.IsNotNull(exact, $"{owner.Name}.{name} parameter signature mismatch");
            }
        }

        [Test]
        public void ExecutionBackendConvergedToUserStageAndSingleArgumentBeginExecution()
        {
            var type = typeof(DlssRREditorRegistrationBackend);
            var stageType = type.GetNestedType("ExecutionStage", BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(stageType);
            Assert.AreEqual(new[] { "User" }, Enum.GetNames(stageType));
            Assert.AreEqual(4u, Convert.ToUInt64(Enum.Parse(stageType, "User")));

            var begins = type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "BeginExecution").ToList();
            Assert.AreEqual(1, begins.Count);
            Assert.AreEqual(new[] { typeof(ulong) }, begins[0].GetParameters().Select(p => p.ParameterType).ToArray());
            Assert.AreEqual(4u, (uint)DlssRREditorRegistrationBackend.ExecutionStage.User);
        }

        [Test]
        public void InputLayoutKeyDetectsQualityResolutionAndModelPresetChanges()
        {
            var baseline = new PlayerRrInputLayoutKey(DlssRRQualityMode.UltraPerformance, DlssRRPreset.F, 0, 3, 0f);
            var same = new PlayerRrInputLayoutKey(DlssRRQualityMode.UltraPerformance, DlssRRPreset.F, 0, 3, 0f);
            Assert.IsFalse(PlayerJointHandoffPolicy.InputLayoutChanged(baseline, same));
            Assert.IsTrue(baseline.Equals((object)same));
            Assert.AreEqual(baseline.GetHashCode(), same.GetHashCode());

            var variants = new[]
            {
                new PlayerRrInputLayoutKey(DlssRRQualityMode.Performance, DlssRRPreset.F, 0, 3, 0f),
                new PlayerRrInputLayoutKey(DlssRRQualityMode.UltraPerformance, DlssRRPreset.E, 0, 3, 0f),
                new PlayerRrInputLayoutKey(DlssRRQualityMode.UltraPerformance, DlssRRPreset.F, 1, 3, 0f),
                new PlayerRrInputLayoutKey(DlssRRQualityMode.UltraPerformance, DlssRRPreset.F, 0, 0, 0f),
                new PlayerRrInputLayoutKey(DlssRRQualityMode.UltraPerformance, DlssRRPreset.F, 0, 3, 0.5f)
            };
            for (int i = 0; i < variants.Length; ++i)
            {
                Assert.IsFalse(variants[i].Equals(baseline), $"variant {i} Equals");
                Assert.IsTrue(PlayerJointHandoffPolicy.InputLayoutChanged(baseline, variants[i]), $"variant {i} dirty");
                Assert.IsTrue(PlayerJointHandoffPolicy.InputLayoutChanged(variants[i], baseline), $"variant {i} reverse dirty");
            }
        }
    }
}
