using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.Runtime.Scheduling;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_B
{
    public sealed class RuntimeDraftTests
    {
        private const string IntFieldId = "lightLoop.maxDirectionalLightsOnScreen";

        [SetUp]
        public void SetUp()
        {
            RenderPipelineAsset active = GraphicsSettings.currentRenderPipeline;
            if (!(active is HDRenderPipelineAsset))
                Assert.Ignore("An HDRP asset must be active for draft tests.");
        }

        [Test]
        public void DraftEditIsStoredAndClearedWithoutWritingAsset()
        {
            var backend = new HdrpPipelineBackend();
            PipelineReadResult read = backend.ReadCurrent();
            Assert.IsTrue(read.IsHdrp);
            RpBinding binding = RpTunableCatalog.Find(IntFieldId);
            Assert.IsNotNull(binding);

            RenderPipelineSettings settings = read.Asset.currentPlatformRenderPipelineSettings;
            int original = Convert.ToInt32(binding.Read(ref settings));
            int target = original == 0 ? 1 : original - 1;
            Assert.AreNotEqual(original, target);

            ApplyResult result = backend.ApplyBatch(new[]
            {
                new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:" + IntFieldId, target)
            });
            Assert.AreEqual(PipelineApplyStatus.NoOp, result.Status);

            object draft;
            Assert.IsTrue(backend.TryGetDraft(IntFieldId, out draft));
            Assert.AreEqual(target, Convert.ToInt32(draft));

            RenderPipelineSettings unchanged = read.Asset.currentPlatformRenderPipelineSettings;
            Assert.AreEqual(original, Convert.ToInt32(binding.Read(ref unchanged)));

            backend.ApplyBatch(new[]
            {
                new DebugCommand(CommandKind.ResetRpDrafts, CommandPhase.Pipeline, "rp-reset", null)
            });
            Assert.IsFalse(backend.TryGetDraft(IntFieldId, out draft));
        }

        [Test]
        public void ReadOnlyFieldEditIsRejectedAndNotStored()
        {
            string log = null;
            var backend = new HdrpPipelineBackend(null, message => log = message);
            string readOnlyId = "dynamicRes.dynamicResolutionSettings";
            RpBinding binding = RpTunableCatalog.Find(readOnlyId);
            Assert.IsNotNull(binding);
            Assert.IsFalse(binding.Descriptor.Editable);

            ApplyResult result = backend.ApplyBatch(new[]
            {
                new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:" + readOnlyId, true)
            });

            Assert.AreEqual(PipelineApplyStatus.NoOp, result.Status);
            object draft;
            Assert.IsFalse(backend.TryGetDraft(readOnlyId, out draft));
            StringAssert.Contains("read-only", log);
        }

        [Test]
        public void StateBuilderExposesDraftAsDirtyWithPendingValue()
        {
            var coverage = ScriptableObject.CreateInstance<FeatureCoverageAsset>();
            coverage.SetGeneratedData(new[] { "Assets/Test.asset" }, new[] { "SSR" }, Array.Empty<string>());
            try
            {
                var quality = new QualitySettingsBackend();
                var display = new DisplayBackend();
                var backend = new HdrpPipelineBackend(coverage);
                RpBinding binding = RpTunableCatalog.Find(IntFieldId);
                RenderPipelineSettings settings = backend.ReadCurrent().Asset.currentPlatformRenderPipelineSettings;
                int original = Convert.ToInt32(binding.Read(ref settings));
                int target = original == 0 ? 1 : original - 1;
                backend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:" + IntFieldId, target)
                });
                var builder = new DebugStateBuilder(quality, display, backend, coverage);
                DebugStateSnapshot snapshot = builder.Build(SchedulerState.Idle, false);

                RpFieldViewState field = null;
                for (int i = 0; i < snapshot.Pipeline.Groups.Count; i++)
                {
                    if (snapshot.Pipeline.Groups[i].Descriptor.Id == IntFieldId)
                    {
                        field = snapshot.Pipeline.Groups[i];
                        break;
                    }
                }
                Assert.IsNotNull(field);
                Assert.IsTrue(snapshot.Pipeline.AnyDirty);
                Assert.IsTrue(field.IsDirty);
                Assert.AreEqual(target, Convert.ToInt32(field.PendingValue));
                Assert.AreEqual(original, Convert.ToInt32(field.Value));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(coverage);
            }
        }

        [Test]
        public void EnumDescriptorsExposeEnumNames()
        {
            RpBinding binding = RpTunableCatalog.Find("shadows.shadowFilteringQuality");
            Assert.IsNotNull(binding);
            Assert.IsNotNull(binding.Descriptor.EnumNames);
            Assert.Greater(binding.Descriptor.EnumNames.Length, 0);
        }

        [Test]
        public void UncoveredFeatureEnableDraftIsRejected()
        {
            var backend = new HdrpPipelineBackend();
            PipelineReadResult read = backend.ReadCurrent();
            RenderPipelineSettings settings = read.Asset.currentPlatformRenderPipelineSettings;
            RpBinding targetBinding = null;
            for (int i = 0; i < RpTunableCatalog.Bindings.Count; i++)
            {
                RpBinding binding = RpTunableCatalog.Bindings[i];
                if (!string.Equals(binding.Descriptor.GroupId, "Features", StringComparison.Ordinal))
                    continue;
                object value = binding.Read(ref settings);
                if (value is bool && !(bool)value)
                {
                    targetBinding = binding;
                    break;
                }
            }
            if (targetBinding == null)
                Assert.Ignore("Active HDRP asset has every whitelisted feature enabled.");

            var emptyCoverage = ScriptableObject.CreateInstance<FeatureCoverageAsset>();
            var covered = ScriptableObject.CreateInstance<FeatureCoverageAsset>();
            try
            {
                emptyCoverage.SetGeneratedData(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
                covered.SetGeneratedData(new[] { "Assets/Test.asset" }, new[] { targetBinding.Descriptor.FeatureGate }, Array.Empty<string>());

                string log = null;
                var uncoveredBackend = new HdrpPipelineBackend(emptyCoverage, message => log = message);
                uncoveredBackend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:" + targetBinding.Descriptor.Id, true)
                });
                object draft;
                Assert.IsFalse(uncoveredBackend.TryGetDraft(targetBinding.Descriptor.Id, out draft));
                StringAssert.Contains("not covered", log);

                var coveredBackend = new HdrpPipelineBackend(covered);
                coveredBackend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:" + targetBinding.Descriptor.Id, true)
                });
                Assert.IsTrue(coveredBackend.TryGetDraft(targetBinding.Descriptor.Id, out draft));
                Assert.AreEqual(true, draft);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(emptyCoverage);
                UnityEngine.Object.DestroyImmediate(covered);
            }
        }
    }
}
