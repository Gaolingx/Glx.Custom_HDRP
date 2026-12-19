using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.Runtime.Scheduling;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_B
{
    public sealed class NegativePathTests
    {
        private sealed class TestPipelineAsset : RenderPipelineAsset
        {
            protected override RenderPipeline CreatePipeline()
            {
                return null;
            }
        }

        private sealed class QualityFake : IQualityBackend
        {
            public int SwitchedIndex = -1;
            public Action<int> OnSwitch = null;
            public IReadOnlyList<QualityPresetInfo> Presets = Array.Empty<QualityPresetInfo>();

            public IReadOnlyList<QualityPresetInfo> ReadPresets()
            {
                return Presets;
            }

            public int GetCurrentIndex()
            {
                return SwitchedIndex;
            }

            public QualityApplyResult SwitchTo(int qualityIndex)
            {
                SwitchedIndex = qualityIndex;
                OnSwitch?.Invoke(qualityIndex);
                return QualityApplyResult.NoOp;
            }

            public void ApplyProfile(PresetProfile profile)
            {
            }
        }

        private static TestPipelineAsset CreateTestPipeline(string name)
        {
            TestPipelineAsset asset = ScriptableObject.CreateInstance<TestPipelineAsset>();
            asset.name = name;
            return asset;
        }

        [Test]
        public void ReadCurrentReportsNonHdrpForNullAndNonHdrpAsset()
        {
            var nullBackend = new HdrpPipelineBackend(null, null, null, () => null);
            PipelineReadResult nullRead = nullBackend.ReadCurrent();
            Assert.IsFalse(nullRead.IsHdrp);
            Assert.IsNull(nullRead.Asset);
            Assert.IsNull(nullRead.ActivePipeline);
            Assert.IsEmpty(nullRead.AssetName);
            Assert.IsFalse(nullBackend.CaptureSessionBaseline());

            TestPipelineAsset asset = CreateTestPipeline("BuiltIn Test Pipeline");
            try
            {
                var backend = new HdrpPipelineBackend(null, null, null, () => asset);
                PipelineReadResult read = backend.ReadCurrent();
                Assert.IsFalse(read.IsHdrp);
                Assert.IsNull(read.Asset);
                Assert.AreSame(asset, read.ActivePipeline);
                Assert.AreEqual("BuiltIn Test Pipeline", read.AssetName);
                Assert.IsFalse(backend.CaptureSessionBaseline());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void NonHdrpEditAndApplyAreRejectedWithoutExceptions()
        {
            TestPipelineAsset asset = CreateTestPipeline("BuiltIn Test Pipeline");
            try
            {
                string log = null;
                var backend = new HdrpPipelineBackend(null, message => log = message, null, () => asset);

                ApplyResult edit = backend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:lightLoop.maxDirectionalLightsOnScreen", 32)
                });
                Assert.AreEqual(PipelineApplyStatus.NoOp, edit.Status);
                StringAssert.Contains("not HDRP", log);
                object draft;
                Assert.IsFalse(backend.TryGetDraft("lightLoop.maxDirectionalLightsOnScreen", out draft));

                log = null;
                ApplyResult apply = backend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.ApplyRpEdits, CommandPhase.Pipeline, "rp-apply", new[]
                    {
                        new RpFieldEdit("lightLoop.maxDirectionalLightsOnScreen", 32)
                    })
                });
                Assert.AreEqual(PipelineApplyStatus.NoOp, apply.Status);
                StringAssert.Contains("not HDRP", log);
                backend.RestoreAll(1);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void StateBuilderProducesReadOnlySnapshotWhenNotHdrp()
        {
            TestPipelineAsset asset = CreateTestPipeline("BuiltIn Test Pipeline");
            try
            {
                var backend = new HdrpPipelineBackend(null, null, null, () => asset);
                var builder = new DebugStateBuilder(new QualitySettingsBackend(), new DisplayBackend(), backend);
                DebugStateSnapshot snapshot = builder.Build(SchedulerState.Idle, false);

                Assert.IsNotNull(snapshot.Pipeline);
                Assert.IsFalse(snapshot.Pipeline.IsHdrp);
                Assert.AreEqual("BuiltIn Test Pipeline", snapshot.Pipeline.AssetName);
                Assert.AreEqual(RpTunableCatalog.Bindings.Count, snapshot.Pipeline.Groups.Count);
                Assert.IsFalse(snapshot.Pipeline.AnyDirty);
                for (int i = 0; i < snapshot.Pipeline.Groups.Count; i++)
                {
                    Assert.AreEqual(RpFieldAvailability.NotSupportedOnPipeline, snapshot.Pipeline.Groups[i].Availability);
                    Assert.IsNull(snapshot.Pipeline.Groups[i].Value);
                    Assert.IsFalse(snapshot.Pipeline.Groups[i].IsDirty);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void NonHdrpQualitySwitchStillInvokesQualityBackend()
        {
            TestPipelineAsset first = CreateTestPipeline("BuiltIn First");
            TestPipelineAsset second = CreateTestPipeline("BuiltIn Second");
            try
            {
                RenderPipelineAsset active = first;
                var quality = new QualityFake();
                var backend = new HdrpPipelineBackend(null, null, quality, () => active);

                quality.OnSwitch = index => { active = first; };
                ApplyResult sameAsset = backend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.SwitchQualityPreset, CommandPhase.Pipeline, "preset", 3)
                });
                Assert.AreEqual(3, quality.SwitchedIndex);
                Assert.AreEqual(PipelineApplyStatus.NoOp, sameAsset.Status);

                quality.OnSwitch = index => { active = second; };
                ApplyResult changedAsset = backend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.SwitchQualityPreset, CommandPhase.Pipeline, "preset", 4)
                });
                Assert.AreEqual(4, quality.SwitchedIndex);
                Assert.AreEqual(PipelineApplyStatus.NeedsRebuild, changedAsset.Status);
                Assert.AreEqual(second.GetInstanceID(), changedAsset.ExpectedAssetId);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }
    }
}
