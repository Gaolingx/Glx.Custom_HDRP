using Glx.DLSSRR.Contracts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;
using Glx.GraphicsDebug.Runtime.Catalog;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_B
{
    public sealed class DynamicResolutionLiveTests
    {
        [Test]
        public void CatalogExposesLiveDrsBindingsWithNonContiguousFilterMapping()
        {
            Assert.IsNull(RpTunableCatalog.Find("dynamicRes.dynamicResolutionSettings"));
            Assert.IsNull(RpTunableCatalog.Find("dynamicRes.DLSSPerfQualitySetting"));
            Assert.IsNull(RpTunableCatalog.Find("dynamicRes.dlssRRRenderScale"));

            string[] liveIds =
            {
                RpTunableCatalog.UpscalerModeFieldId,
                RpTunableCatalog.DrsEnabledFieldId,
                "dynamicRes.forceResolution",
                "dynamicRes.forcedPercentage",
                "dynamicRes.minPercentage",
                "dynamicRes.maxPercentage",
                "dynamicRes.dynResType",
                RpTunableCatalog.UpsampleFilterFieldId,
                "dynamicRes.DLSSInjectionPoint",
                "dynamicRes.dlssResolutionMode",
                "dynamicRes.dlssResolutionPreset",
                "dynamicRes.dlssResolutionCustomScale",
                "dynamicRes.dlssRRPreset",
                "dynamicRes.dlssRRUseCustomContentProfile",
                "dynamicRes.dlssRRContentProfileId",
                "dynamicRes.dlssRRContentProfileVersion",
                "dynamicRes.dlssRRContentProfileProducerVersion",
                "dynamicRes.dlssRRContentSupportedClassMask",
                "dynamicRes.dlssRRContentTransparencyPolicy",
                "dynamicRes.dlssRRContentSssGuideExpected",
                "dynamicRes.dlssRRContentRtSssGuideExpected",
                "dynamicRes.dlssRRContentSpecularHitDistanceExpected"
            };

            for (int i = 0; i < liveIds.Length; i++)
            {
                RpBinding binding = RpTunableCatalog.Find(liveIds[i]);
                Assert.IsNotNull(binding, liveIds[i]);
                Assert.IsTrue(binding.Descriptor.Editable, liveIds[i]);
                Assert.IsFalse(binding.Descriptor.RebuildRequired, liveIds[i]);
                Assert.AreEqual(CommandPhase.Immediate, binding.Descriptor.EditPhase, liveIds[i]);
            }

            RpFieldDescriptor filter = RpTunableCatalog.Find(RpTunableCatalog.UpsampleFilterFieldId).Descriptor;
            Assert.AreEqual(1, filter.GetValueForOption(0));
            Assert.AreEqual(3, filter.GetValueForOption(1));
            Assert.AreEqual(4, filter.GetValueForOption(2));
            Assert.AreEqual(5, filter.GetValueForOption(3));
            Assert.AreEqual(2, filter.GetOptionForValue(4));
            Assert.AreEqual(3, filter.GetOptionForValue(5));
            Assert.AreEqual("Contrast Adaptive Sharpen", RpValueFormatter.Format(filter, 3));

            RpBinding status = RpTunableCatalog.Find("dynamicRes.runtimeStatus");
            Assert.IsNotNull(status);
            Assert.IsFalse(status.Descriptor.Editable);
        }

        [Test]
        public void UpscalerModeRoundTripsAllModes()
        {
            var asset = ScriptableObject.CreateInstance<HDRenderPipelineAsset>();
            try
            {
                RenderPipelineSettings settings = asset.currentPlatformRenderPipelineSettings;
                settings.allowDLSSRayReconstruction = false;
                settings.dynamicResolutionSettings.enabled = false;
                settings.dynamicResolutionSettings.enableDLSS = false;
                settings.dynamicResolutionSettings.upsampleFilter = DynamicResUpscaleFilter.CatmullRom;

                for (int mode = 0; mode <= 4; mode++)
                {
                    RpTunableCatalog.SetUpscalerMode(ref settings, mode);
                    Assert.AreEqual(mode, RpTunableCatalog.GetUpscalerMode(settings), "mode " + mode);

                    if (mode == 4)
                    {
                        Assert.IsTrue(settings.allowDLSSRayReconstruction);
                        Assert.IsTrue(settings.allowDLSSRRPresent);
                        Assert.IsFalse(settings.dynamicResolutionSettings.enableDLSS);
                        Assert.IsFalse(settings.dynamicResolutionSettings.enabled);
                    }
                    else if (mode == 3)
                    {
                        Assert.IsTrue(settings.dynamicResolutionSettings.enableDLSS);
                        Assert.IsTrue(settings.dynamicResolutionSettings.enabled);
                        Assert.IsFalse(settings.allowDLSSRayReconstruction);
                    }
                    else if (mode == 2)
                    {
                        Assert.AreEqual(DynamicResUpscaleFilter.TAAU, settings.dynamicResolutionSettings.upsampleFilter);
                        Assert.IsTrue(settings.dynamicResolutionSettings.enabled);
                    }
                    else if (mode == 0)
                    {
                        Assert.IsFalse(settings.dynamicResolutionSettings.enabled);
                        Assert.IsFalse(settings.dynamicResolutionSettings.enableDLSS);
                        Assert.IsFalse(settings.allowDLSSRayReconstruction);
                    }
                }

                RpTunableCatalog.SetUpscalerMode(ref settings, 2);
                RpTunableCatalog.SetUpscalerMode(ref settings, 1);
                Assert.AreEqual(DynamicResUpscaleFilter.CatmullRom, settings.dynamicResolutionSettings.upsampleFilter);
            }
            finally
            {
                ScriptableObject.DestroyImmediate(asset);
            }
        }

        [Test]
        public void ApplyLiveFieldWritesAssetWithoutRebuildAndRestoresBaseline()
        {
            HDRenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset;
            if (asset == null)
                Assert.Ignore("An HDRP asset must be active for live DRS tests.");

            RenderPipelineSettings original = asset.currentPlatformRenderPipelineSettings;
            RenderPipeline pipelineBefore = RenderPipelineManager.currentPipeline;
            var backend = new HdrpPipelineBackend(null, null, null, () => asset);
            int assetId = asset.GetInstanceID();

            try
            {
                backend.ApplyLiveField("rp:" + RpTunableCatalog.UpscalerModeFieldId, 1);
                RenderPipelineSettings current = asset.currentPlatformRenderPipelineSettings;
                Assert.IsTrue(current.dynamicResolutionSettings.enabled);
                Assert.IsFalse(current.dynamicResolutionSettings.enableDLSS);
                Assert.IsFalse(current.allowDLSSRayReconstruction);
                Assert.IsTrue(ReferenceEquals(pipelineBefore, RenderPipelineManager.currentPipeline));
                Assert.IsFalse(backend.TryGetDraft(RpTunableCatalog.UpscalerModeFieldId, out _));

                backend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:" + RpTunableCatalog.UpsampleFilterFieldId, 3)
                });
                current = asset.currentPlatformRenderPipelineSettings;
                Assert.AreEqual(DynamicResUpscaleFilter.ContrastAdaptiveSharpen, current.dynamicResolutionSettings.upsampleFilter);
                Assert.IsTrue(ReferenceEquals(pipelineBefore, RenderPipelineManager.currentPipeline));

                Assert.IsFalse(backend.RestoreOriginal(assetId, Time.frameCount));
                current = asset.currentPlatformRenderPipelineSettings;
                Assert.AreEqual(original.dynamicResolutionSettings, current.dynamicResolutionSettings);
                Assert.AreEqual(original.allowDLSSRayReconstruction, current.allowDLSSRayReconstruction);
            }
            finally
            {
                backend.RestoreAll(Time.frameCount);
            }

            RenderPipelineSettings restored = asset.currentPlatformRenderPipelineSettings;
            Assert.AreEqual(original.dynamicResolutionSettings, restored.dynamicResolutionSettings);
            Assert.AreEqual(original.allowDLSSRayReconstruction, restored.allowDLSSRayReconstruction);
            Assert.AreEqual(original.dlssResolutionMode, restored.dlssResolutionMode);
            Assert.AreEqual(original.dlssResolutionPreset, restored.dlssResolutionPreset);
            Assert.AreEqual(original.dlssResolutionCustomScale, restored.dlssResolutionCustomScale);
            Assert.AreEqual(original.dlssRRPreset, restored.dlssRRPreset);
            Assert.AreEqual(original.dlssRRUseCustomContentProfile, restored.dlssRRUseCustomContentProfile);
            Assert.AreEqual(original.dlssRRContentProfileId, restored.dlssRRContentProfileId);
            Assert.AreEqual(original.dlssRRContentProfileVersion, restored.dlssRRContentProfileVersion);
            Assert.AreEqual(original.dlssRRContentProfileProducerVersion, restored.dlssRRContentProfileProducerVersion);
            Assert.AreEqual(original.dlssRRContentSupportedClasses, restored.dlssRRContentSupportedClasses);
            Assert.AreEqual(original.dlssRRContentTransparencyPolicy, restored.dlssRRContentTransparencyPolicy);
            Assert.AreEqual(original.dlssRRContentSssGuideExpected, restored.dlssRRContentSssGuideExpected);
            Assert.AreEqual(original.dlssRRContentRtSssGuideExpected, restored.dlssRRContentRtSssGuideExpected);
            Assert.AreEqual(original.dlssRRContentSpecularHitDistanceExpected, restored.dlssRRContentSpecularHitDistanceExpected);
        }

        [Test]
        public void UnifiedDlssFieldsApplyLiveAndRestoreBaseline()
        {
            HDRenderPipelineAsset asset = GraphicsSettings.currentRenderPipeline as HDRenderPipelineAsset;
            if (asset == null)
                Assert.Ignore("An HDRP asset must be active for live DRS tests.");

            RenderPipelineSettings original = asset.currentPlatformRenderPipelineSettings;
            var backend = new HdrpPipelineBackend(null, null, null, () => asset);
            int assetId = asset.GetInstanceID();
            try
            {
                backend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssResolutionMode", 1),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssResolutionPreset", 2),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssResolutionCustomScale", 0.5f),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRUseCustomContentProfile", true),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRContentProfileId", 7),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRContentProfileVersion", 3),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRContentProfileProducerVersion", 1),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRContentSupportedClassMask", 1),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRContentTransparencyPolicy", 1),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRContentSssGuideExpected", true),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRContentRtSssGuideExpected", false),
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Immediate, "rp:dynamicRes.dlssRRContentSpecularHitDistanceExpected", true)
                });

                RenderPipelineSettings current = asset.currentPlatformRenderPipelineSettings;
                Assert.AreEqual(DlssResolutionMode.CustomScale, current.dlssResolutionMode);
                Assert.AreEqual(DlssResolutionPreset.Quality, current.dlssResolutionPreset);
                Assert.AreEqual(0.5f, current.dlssResolutionCustomScale);
                Assert.IsTrue(current.dlssRRUseCustomContentProfile);
                Assert.AreEqual(7UL, current.dlssRRContentProfileId);
                Assert.AreEqual(3u, current.dlssRRContentProfileVersion);
                Assert.AreEqual(1u, current.dlssRRContentProfileProducerVersion);
                Assert.AreEqual(DlssRRRenderableClass.DeferredLit, current.dlssRRContentSupportedClasses);
                Assert.AreEqual(DlssRRTransparencyPolicy.ColorBeforeTransparency, current.dlssRRContentTransparencyPolicy);
                Assert.IsTrue(current.dlssRRContentSssGuideExpected);
                Assert.IsFalse(current.dlssRRContentRtSssGuideExpected);
                Assert.IsTrue(current.dlssRRContentSpecularHitDistanceExpected);

                Assert.IsFalse(backend.RestoreOriginal(assetId, Time.frameCount));
                RenderPipelineSettings restored = asset.currentPlatformRenderPipelineSettings;
                Assert.AreEqual(original.dlssResolutionMode, restored.dlssResolutionMode);
                Assert.AreEqual(original.dlssResolutionPreset, restored.dlssResolutionPreset);
                Assert.AreEqual(original.dlssResolutionCustomScale, restored.dlssResolutionCustomScale);
                Assert.AreEqual(original.dlssRRUseCustomContentProfile, restored.dlssRRUseCustomContentProfile);
                Assert.AreEqual(original.dlssRRContentProfileId, restored.dlssRRContentProfileId);
                Assert.AreEqual(original.dlssRRContentProfileVersion, restored.dlssRRContentProfileVersion);
                Assert.AreEqual(original.dlssRRContentProfileProducerVersion, restored.dlssRRContentProfileProducerVersion);
                Assert.AreEqual(original.dlssRRContentSupportedClasses, restored.dlssRRContentSupportedClasses);
                Assert.AreEqual(original.dlssRRContentTransparencyPolicy, restored.dlssRRContentTransparencyPolicy);
                Assert.AreEqual(original.dlssRRContentSssGuideExpected, restored.dlssRRContentSssGuideExpected);
                Assert.AreEqual(original.dlssRRContentRtSssGuideExpected, restored.dlssRRContentRtSssGuideExpected);
                Assert.AreEqual(original.dlssRRContentSpecularHitDistanceExpected, restored.dlssRRContentSpecularHitDistanceExpected);
            }
            finally
            {
                backend.RestoreAll(Time.frameCount);
            }
        }

        [Test]
        public void RenderingEnumsExposeEditableDraftBindingsWithEnumValueMapping()
        {
            string[] ids =
            {
                "rendering.supportedLitShaderMode",
                "rendering.msaaSampleCount",
                "rendering.colorBufferFormat",
                "rendering.customBufferFormat"
            };
            for (int i = 0; i < ids.Length; i++)
            {
                RpBinding binding = RpTunableCatalog.Find(ids[i]);
                Assert.IsNotNull(binding, ids[i]);
                Assert.IsTrue(binding.Descriptor.Editable, ids[i]);
                Assert.IsTrue(binding.Descriptor.RebuildRequired, ids[i]);
                Assert.AreEqual(CommandPhase.Pipeline, binding.Descriptor.EditPhase, ids[i]);
                Assert.IsNotNull(binding.Descriptor.EnumValues, ids[i]);
                Assert.AreEqual(binding.Descriptor.EnumNames.Length, binding.Descriptor.EnumValues.Length, ids[i]);
            }

            RpFieldDescriptor msaa = RpTunableCatalog.Find("rendering.msaaSampleCount").Descriptor;
            Assert.AreEqual(1, msaa.GetValueForOption(0));
            Assert.AreEqual(2, msaa.GetValueForOption(1));
            Assert.AreEqual(4, msaa.GetValueForOption(2));
            Assert.AreEqual(8, msaa.GetValueForOption(3));
            Assert.AreEqual(2, msaa.GetOptionForValue(4));

            RpFieldDescriptor litMode = RpTunableCatalog.Find("rendering.supportedLitShaderMode").Descriptor;
            Assert.AreEqual(1, litMode.GetValueForOption(0));
            Assert.AreEqual(2, litMode.GetValueForOption(1));
            Assert.AreEqual(3, litMode.GetValueForOption(2));

            RpFieldDescriptor colorFormat = RpTunableCatalog.Find("rendering.colorBufferFormat").Descriptor;
            Assert.AreEqual(2, colorFormat.EnumNames.Length);
            Assert.IsTrue(System.Array.IndexOf(colorFormat.EnumValues, (int)RenderPipelineSettings.ColorBufferFormat.R11G11B10) >= 0);
            Assert.IsTrue(System.Array.IndexOf(colorFormat.EnumValues, (int)RenderPipelineSettings.ColorBufferFormat.R16G16B16A16) >= 0);

            var asset = ScriptableObject.CreateInstance<HDRenderPipelineAsset>();
            var backend = new HdrpPipelineBackend(null, null, null, () => asset);
            try
            {
                RenderPipelineSettings settings = asset.currentPlatformRenderPipelineSettings;
                RenderPipelineSettings original = settings;
                backend.ApplyBatch(new[]
                {
                    new DebugCommand(CommandKind.EditRpField, CommandPhase.Pipeline, "rp:rendering.msaaSampleCount", 4)
                });

                Assert.AreEqual(original.msaaSampleCount, asset.currentPlatformRenderPipelineSettings.msaaSampleCount);
                Assert.IsTrue(backend.TryGetDraft("rendering.msaaSampleCount", out object draft));
                Assert.AreEqual(4, draft);

                RpBinding msaaBinding = RpTunableCatalog.Find("rendering.msaaSampleCount");
                Assert.IsTrue(msaaBinding.Write(ref settings, draft));
                Assert.AreEqual(MSAASamples.MSAA4x, settings.msaaSampleCount);
                Assert.IsTrue(msaaBinding.Write(ref settings, 1));
                Assert.AreEqual(MSAASamples.None, settings.msaaSampleCount);
            }
            finally
            {
                backend.ClearDrafts(asset.GetInstanceID());
                ScriptableObject.DestroyImmediate(asset);
            }
        }
    }
}
