using System;
using System.Collections;
using System.Reflection;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using Glx.DLSSRR.Tests.Fakes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.PlayMode.WPB
{
    public sealed class RRUserOptionTests
    {
        const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [Test, Category("W2UserOption")]
        public void PlatformGateIsSharedByEditorAndPlayer()
        {
            var method = typeof(HDRenderPipeline).GetMethod("IsRRPlatformSupported",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(method);
            Assert.IsTrue((bool)method.Invoke(null, new object[] { RuntimePlatform.WindowsEditor, GraphicsDeviceType.Direct3D12 }));
            Assert.IsTrue((bool)method.Invoke(null, new object[] { RuntimePlatform.WindowsPlayer, GraphicsDeviceType.Direct3D12 }));
            Assert.IsFalse((bool)method.Invoke(null, new object[] { RuntimePlatform.WindowsEditor, GraphicsDeviceType.Direct3D11 }));
            Assert.IsFalse((bool)method.Invoke(null, new object[] { RuntimePlatform.WindowsPlayer, GraphicsDeviceType.Direct3D11 }));
            Assert.IsFalse((bool)method.Invoke(null, new object[] { RuntimePlatform.LinuxPlayer, GraphicsDeviceType.Direct3D12 }));
        }

        [UnityTest, Category("W2UserOption")]
        public IEnumerator AssetDrivesRRCandidateAndLocalOverrideRestoresClassic()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var oldQualityAsset = QualitySettings.renderPipeline;
            var oldService = DlssRRServiceRegistry.Service;
            bool hadPreference = PlayerPrefs.HasKey(DlssRRUserSettings.FollowPipelineAssetPreferenceKey);
            int preference = PlayerPrefs.GetInt(DlssRRUserSettings.FollowPipelineAssetPreferenceKey, 1);
            Assert.IsInstanceOf<HDRenderPipelineAsset>(GraphicsSettings.currentRenderPipeline);
            var source = (HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var disabled = UnityEngine.Object.Instantiate(source);
            var enabled = UnityEngine.Object.Instantiate(source);
            var settings = source.currentPlatformRenderPipelineSettings;
            settings.supportRayTracing = false;
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = true;
            drs.dynResType = DynamicResolutionType.Software;
            drs.forceResolution = false;
            drs.minPercentage = drs.maxPercentage = 75;
            settings.dynamicResolutionSettings = drs;
            settings.allowDLSSRayReconstruction = false;
            disabled.currentPlatformRenderPipelineSettings = settings;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = true;
            settings.dlssResolutionMode = DlssResolutionMode.Preset;
            settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
            enabled.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend { RenderWidth = 1280, RenderHeight = 720 };
            var service = new DLSSRRRuntimeService(backend, log: Debug.Log);
            var go = new GameObject("RR user option camera") { tag = "MainCamera" };
            var camera = go.AddComponent<Camera>();
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGBHalf);
            try
            {
                camera.targetTexture = target;
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.cullingMask = 0;
                var data = go.AddComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                data.allowDynamicResolution = true;
                data.allowDeepLearningSuperSampling = false;
                DlssRRUserSettings.ResetToDefault();
                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                Assert.AreSame(camera, Camera.main);
                Assert.IsTrue(DlssRRUserSettings.FollowPipelineAsset);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                QualitySettings.renderPipeline = disabled;
                camera.Render();
                camera.Render();
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);

                void Render(string phase, HDRenderPipelineAsset asset, bool expectedCandidate, int expectedWidth, int expectedHeight)
                {
                    QualitySettings.renderPipeline = asset;
                    camera.Render();
                    var hd = HDCamera.GetOrCreate(camera);
                    bool candidate = (bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd);
                    bool active = (bool)typeof(HDCamera).GetMethod("IsDLSSRREnabled", PrivateInstance).Invoke(hd, null);
                    var snapshot = service.GetCameraSnapshot(camera.GetInstanceID());
                    Debug.Log($"[W2UserOption] {phase}: candidate={candidate} active={active} " +
                        $"input={hd.actualWidth}x{hd.actualHeight} requested={snapshot.RequestedMode} " +
                        $"availability={snapshot.Availability} reason={snapshot.FailureReason}");
                    Assert.AreEqual(expectedCandidate, candidate, phase);
                    Assert.IsFalse(active, phase);
                    Assert.AreEqual(expectedWidth, hd.actualWidth, phase);
                    Assert.AreEqual(expectedHeight, hd.actualHeight, phase);
                    Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, snapshot.LastExecutionOutcome, phase);
                    Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts, phase);
                }

                Render("asset-enabled-drives-request", enabled, true, 1280, 720);
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);

                // Reject the RR candidate with an out-of-range custom scale; Classic software DRS restores 75%.
                var rejectedSettings = enabled.currentPlatformRenderPipelineSettings;
                rejectedSettings.dlssResolutionMode = DlssResolutionMode.CustomScale;
                rejectedSettings.dlssResolutionCustomScale = 0.5f;
                enabled.currentPlatformRenderPipelineSettings = rejectedSettings;
                Render("preflight-resolution-reject-falls-back-classic", enabled, false, 1440, 810);
                var rejected = service.GetCameraSnapshot(camera.GetInstanceID());
                StringAssert.Contains("output=1920x1080 scale=0.5 input=960x540", rejected.FailureReason);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, rejected.LastExecutionOutcome);
                Assert.IsTrue(DlssRRUserSettings.SetFollowPipelineAsset(false));
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
                Render("follow-pipeline-unchecked-restores-classic", enabled, false, 1440, 810);
                Assert.IsTrue(DlssRRUserSettings.SetFollowPipelineAsset(true));
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                Render("follow-pipeline-checked-keeps-rejected-candidate", enabled, false, 1440, 810);
                rejectedSettings.dlssResolutionMode = DlssResolutionMode.Preset;
                enabled.currentPlatformRenderPipelineSettings = rejectedSettings;
                Render("follow-pipeline-checked-restores-candidate", enabled, true, 1280, 720);
                rejectedSettings.dlssResolutionMode = DlssResolutionMode.CustomScale;
                rejectedSettings.dlssResolutionCustomScale = 0.5f;
                enabled.currentPlatformRenderPipelineSettings = rejectedSettings;
                Render("follow-pipeline-rejection-falls-back-classic", enabled, false, 1440, 810);
                rejectedSettings.dlssResolutionMode = DlssResolutionMode.Preset;
                enabled.currentPlatformRenderPipelineSettings = rejectedSettings;
                Render("asset-disabled-drives-off", disabled, false, 1440, 810);
                Assert.AreEqual(DlssRRRequestedMode.Off, service.RequestedMode);
            }
            finally
            {
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                else if (DlssRRServiceRegistry.Service == service) DlssRRServiceRegistry.Unregister(service);
                QualitySettings.renderPipeline = oldQualityAsset;
                camera.targetTexture = null;
                if (hadPreference)
                {
                    PlayerPrefs.SetInt(DlssRRUserSettings.FollowPipelineAssetPreferenceKey, preference);
                    PlayerPrefs.Save();
                }
                else DlssRRUserSettings.ResetToDefault();
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(target);
                UnityEngine.Object.Destroy(disabled);
                UnityEngine.Object.Destroy(enabled);
            }
            yield return null;
        }

        [UnityTest, Category("W2UserOption")]
        public IEnumerator PipelineAssetDrivesPresentRenderScaleAndPreset()
        {
            Assert.AreEqual(GraphicsDeviceType.Direct3D12, SystemInfo.graphicsDeviceType);
            var oldQualityAsset = QualitySettings.renderPipeline;
            var oldService = DlssRRServiceRegistry.Service;
            bool hadPreference = PlayerPrefs.HasKey(DlssRRUserSettings.FollowPipelineAssetPreferenceKey);
            int preference = PlayerPrefs.GetInt(DlssRRUserSettings.FollowPipelineAssetPreferenceKey, 1);
            var source = (HDRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var asset = UnityEngine.Object.Instantiate(source);
            var settings = source.currentPlatformRenderPipelineSettings;
            settings.supportRayTracing = false;
            var drs = settings.dynamicResolutionSettings;
            drs.enabled = true;
            drs.dynResType = DynamicResolutionType.Software;
            drs.forceResolution = false;
            drs.minPercentage = drs.maxPercentage = 75;
            settings.dynamicResolutionSettings = drs;
            settings.allowDLSSRayReconstruction = true;
            settings.allowDLSSRRPresent = false;
            settings.dlssResolutionMode = DlssResolutionMode.CustomScale;
            settings.dlssResolutionPreset = DlssResolutionPreset.Quality;
            settings.dlssResolutionCustomScale = 0.5f;
            settings.dlssRRPreset = DlssRRPreset.F;
            asset.currentPlatformRenderPipelineSettings = settings;

            var backend = new FakeDlssRRBackend
            {
                RenderWidth = 1280, RenderHeight = 720,
                MinRenderWidth = 64, MinRenderHeight = 64,
                MaxRenderWidth = 1920, MaxRenderHeight = 1080
            };
            var requirements = new DlssRRRequirements(1, 1, 16384, 16384,
                (1u << (int)DlssRRPreset.Default) | (1u << (int)DlssRRPreset.F));
            var service = new DLSSRRRuntimeService(backend, requirements, Debug.Log);
            var go = new GameObject("RR pipeline settings camera") { tag = "MainCamera" };
            var camera = go.AddComponent<Camera>();
            var target = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGBHalf);
            try
            {
                camera.targetTexture = target;
                camera.stereoTargetEye = StereoTargetEyeMask.None;
                camera.cullingMask = 0;
                var data = go.AddComponent<HDAdditionalCameraData>();
                data.xrRendering = false;
                data.allowDynamicResolution = true;
                data.allowDeepLearningSuperSampling = false;
                DlssRRUserSettings.ResetToDefault();
                if (oldService != null) DlssRRServiceRegistry.Unregister(oldService);
                service.Register();
                QualitySettings.renderPipeline = asset;
                Assert.AreSame(camera, Camera.main);

                camera.Render();
                var hd = HDCamera.GetOrCreate(camera);
                Assert.IsFalse(service.PipelineAllowsRRPresent);
                Assert.IsFalse((bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd));
                Assert.AreEqual(1440, hd.actualWidth);
                Assert.AreEqual(810, hd.actualHeight);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, service.GetCameraSnapshot(camera.GetInstanceID()).LastExecutionOutcome);

                settings.allowDLSSRRPresent = true;
                asset.currentPlatformRenderPipelineSettings = settings;
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                Assert.IsTrue(service.PipelineAllowsRRPresent);
                Assert.AreEqual(DlssRRRequestedMode.RayReconstruction, service.RequestedMode);
                Assert.AreEqual(DlssRRPreset.F, service.RequestedPreset);
                Assert.IsTrue((bool)typeof(HDCamera).GetProperty("RRRequestedCandidate", PrivateInstance).GetValue(hd),
                    service.GetCameraSnapshot(camera.GetInstanceID()).FailureReason);
                Assert.AreEqual(960, hd.actualWidth);
                Assert.AreEqual(540, hd.actualHeight);
                Assert.AreEqual(DlssRRPreset.F, backend.LastOptimalPreset);
                Assert.AreEqual(DlssRRExecutionOutcome.NotSubmitted, service.GetCameraSnapshot(camera.GetInstanceID()).LastExecutionOutcome);
                Assert.Zero(backend.ViewportAttempts + backend.FrameAttempts);

                settings.dlssRRPreset = DlssRRPreset.Default;
                settings.dlssResolutionCustomScale = 0.25f;
                asset.currentPlatformRenderPipelineSettings = settings;
                camera.Render();
                hd = HDCamera.GetOrCreate(camera);
                Assert.AreEqual(DlssRRPreset.Default, service.RequestedPreset);
                Assert.AreEqual(DlssRRPreset.Default, backend.LastOptimalPreset);
                Assert.AreEqual(480, hd.actualWidth);
                Assert.AreEqual(270, hd.actualHeight);
            }
            finally
            {
                service.Dispose();
                if (oldService != null) DlssRRServiceRegistry.Register(oldService);
                QualitySettings.renderPipeline = oldQualityAsset;
                camera.targetTexture = null;
                if (hadPreference)
                {
                    PlayerPrefs.SetInt(DlssRRUserSettings.FollowPipelineAssetPreferenceKey, preference);
                    PlayerPrefs.Save();
                }
                else DlssRRUserSettings.ResetToDefault();
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(target);
                UnityEngine.Object.Destroy(asset);
            }
            yield return null;
        }
    }
}
