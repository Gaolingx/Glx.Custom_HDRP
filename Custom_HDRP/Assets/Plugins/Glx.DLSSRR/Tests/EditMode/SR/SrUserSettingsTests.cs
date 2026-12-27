using System;
using System.Linq;
using Glx.DLSSRR.Contracts;
using Glx.DLSSRR.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Glx.DLSSRR.Tests.EditMode
{
    public sealed class SrUserSettingsTests
    {
        const string Unregistered = "not registered";
        const string Registered = "registered (admission not implied)";

        sealed class UnqueriedBackend : ISrBackend
        {
            public SrCapabilitySnapshot Capability => throw new InvalidOperationException();
            public SrOptimalSize GetOptimalSettings(in SrSettings settings) => throw new InvalidOperationException();
        }

        sealed class SrServiceBackend : ISrBackend
        {
            public SrCapabilitySnapshot Capability { get; set; } =
                new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.AdmittedEditor, 1, 2, 2, 14, 16, SrApiResult.Ok);
            public SrApiResult OptimalReason = SrApiResult.Ok;
            public int Queries;
            public SrQuality LastQuality;
            public SrSettings LastSettings;

            public SrOptimalSize GetOptimalSettings(in SrSettings settings)
            {
                ++Queries;
                LastQuality = settings.Quality;
                LastSettings = settings;
                return OptimalReason == SrApiResult.Ok
                    ? new SrOptimalSize(1280, 720, 960, 540, 1600, 900, settings.Revision, SrApiResult.Ok)
                    : new SrOptimalSize(0, 0, 0, 0, 0, 0, settings.Revision, OptimalReason);
            }
        }

        [Test]
        public void DiagnosticPresetPersistsWithoutChangingSrRequestOrRegisteringAProvider()
        {
            const string key = DlssSRUserSettings.DiagnosticPresetKey;
            bool hadPreset = PlayerPrefs.HasKey(key);
            int previous = PlayerPrefs.GetInt(key);
            bool requested = DlssSRUserSettings.Requested;
            var provider = DlssSRServiceRegistry.Service;
            try
            {
                PlayerPrefs.DeleteKey(key);
                Assert.That(DlssSRUserSettings.RequestedDiagnosticPreset, Is.EqualTo(SrPreset.Default));
                foreach (var preset in new[] { SrPreset.K, SrPreset.L, SrPreset.M, SrPreset.Default })
                {
                    Assert.IsTrue(DlssSRUserSettings.TrySetDiagnosticPreset(preset));
                    Assert.That(DlssSRUserSettings.RequestedDiagnosticPreset, Is.EqualTo(preset));
                }
                Assert.IsFalse(DlssSRUserSettings.TrySetDiagnosticPreset(SrPreset.J));
                Assert.IsFalse(DlssSRUserSettings.TrySetDiagnosticPreset((SrPreset)uint.MaxValue));
                Assert.That(PlayerPrefs.GetInt(key), Is.Zero);
                PlayerPrefs.SetInt(key, -1);
                Assert.That(DlssSRUserSettings.RequestedDiagnosticPreset, Is.EqualTo(SrPreset.Default));
                Assert.That(DlssSRUserSettings.Requested, Is.EqualTo(requested));
                Assert.AreSame(provider, DlssSRServiceRegistry.Service);
            }
            finally
            {
                if (hadPreset)
                    PlayerPrefs.SetInt(key, previous);
                else
                    PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void DiagnosticOptimalSettingsForwardPresetOnlyToDiagnosticBackend()
        {
            const string key = DlssSRUserSettings.DiagnosticPresetKey;
            bool hadPreset = PlayerPrefs.HasKey(key);
            int previous = PlayerPrefs.GetInt(key);
            var backend = new SrServiceBackend();
            Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out var service));
            try
            {
                Assert.IsTrue(DlssSRUserSettings.TrySetDiagnosticPreset(SrPreset.M));
                Assert.That(service.GetDiagnosticOptimalSettings(SrQuality.Performance, 1920, 1080, 7).Reason,
                    Is.EqualTo(SrApiResult.Unsupported));
                Assert.That(backend.Queries, Is.Zero);
                backend.Capability = new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.IsolatedHDRP,
                    1, 2, 2, 14, 16, SrApiResult.Ok);
                foreach (var preset in new[] { SrPreset.K, SrPreset.L, SrPreset.M })
                {
                    Assert.IsTrue(DlssSRUserSettings.TrySetDiagnosticPreset(preset));
                    var optimal = service.GetDiagnosticOptimalSettings(SrQuality.Performance, 1920, 1080, 7);
                    Assert.That(optimal.Reason, Is.EqualTo(SrApiResult.Ok));
                    Assert.That(optimal.OptionsRevision, Is.EqualTo(7ul));
                    Assert.That(backend.LastSettings.Preset, Is.EqualTo(preset));
                }
                Assert.That(backend.Queries, Is.EqualTo(3));
                Assert.IsFalse(service.LastOutcome.Active);
            }
            finally
            {
                service.Dispose();
                if (hadPreset)
                    PlayerPrefs.SetInt(key, previous);
                else
                    PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        static string RequestStatus(string request, string provider) =>
            $"Streamline DLSS-SR requested: {request}; provider: {provider}. This is not an active rendering status.";

        [Test]
        public void EditorMenuAndRuntimeApiWriteOnlyIndependentUserIntent()
        {
            const string menu = "Tools/DLSS-SR/Request Streamline Super Resolution";
            const string key = DlssSRUserSettings.PreferenceKey;
            const string rrKey = DlssRRUserSettings.RayReconstructionPreferenceKey;
            bool hadChoice = PlayerPrefs.HasKey(key);
            int oldChoice = PlayerPrefs.GetInt(key);
            bool hadRrChoice = PlayerPrefs.HasKey(rrKey);
            int rrChoice = PlayerPrefs.GetInt(rrKey);
            var before = DlssSRServiceRegistry.Service;
            try
            {
                PlayerPrefs.DeleteKey(key);
                Assert.IsFalse(DlssSRUserSettings.Requested);
                PlayerPrefs.SetInt(key, 2);
                Assert.IsFalse(DlssSRUserSettings.Requested);
                LogAssert.Expect(LogType.Log, RequestStatus("on", Unregistered));
                Assert.IsTrue(EditorApplication.ExecuteMenuItem(menu));
                Assert.IsTrue(DlssSRUserSettings.Requested);
                Assert.That(PlayerPrefs.GetInt(key), Is.EqualTo(1));
                DlssSRUserSettings.SetRequested(false);
                Assert.IsFalse(DlssSRUserSettings.Requested);
                Assert.That(PlayerPrefs.GetInt(key), Is.Zero);
                Assert.That(PlayerPrefs.HasKey(rrKey), Is.EqualTo(hadRrChoice));
                Assert.That(PlayerPrefs.GetInt(rrKey), Is.EqualTo(rrChoice));
                Assert.AreSame(before, DlssSRServiceRegistry.Service);
            }
            finally
            {
                if (hadChoice)
                    PlayerPrefs.SetInt(key, oldChoice);
                else
                    PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void PlayerConsoleOnlyChangesIntentForExplicitBooleanCommand()
        {
            const string command = "dlss-sr-request";
            const string key = DlssSRUserSettings.PreferenceKey;
            var commands = Type.GetType("DlssSRPlayerCommands, Assembly-CSharp", true);
            var console = Type.GetType("IngameDebugConsole.DebugLogConsole, IngameDebugConsole.Runtime", true);
            var register = commands.GetMethod("Register", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var execute = console.GetMethod("ExecuteCommand", new[] { typeof(string) });
            var remove = console.GetMethod("RemoveCommand", new[] { typeof(string) });
            bool hadChoice = PlayerPrefs.HasKey(key);
            int oldChoice = PlayerPrefs.GetInt(key);
            var before = DlssSRServiceRegistry.Service;
            try
            {
                PlayerPrefs.DeleteKey(key);
                register.Invoke(null, null);
                LogAssert.Expect(LogType.Log, RequestStatus("off", Unregistered));
                execute.Invoke(null, new object[] { command });
                Assert.IsFalse(PlayerPrefs.HasKey(key));
                Assert.IsTrue(DlssSRBackendRegistry.TryRegister(new UnqueriedBackend(), out var service));
                using (service)
                {
                    LogAssert.Expect(LogType.Log, RequestStatus("on", Registered));
                    execute.Invoke(null, new object[] { command + " true" });
                    Assert.IsTrue(DlssSRUserSettings.Requested);
                    Assert.AreSame(service, DlssSRServiceRegistry.Service);
                }
                LogAssert.Expect(LogType.Log, RequestStatus("off", Unregistered));
                execute.Invoke(null, new object[] { command + " false" });
                Assert.IsFalse(DlssSRUserSettings.Requested);
                Assert.AreSame(before, DlssSRServiceRegistry.Service);
            }
            finally
            {
                remove.Invoke(null, new object[] { command });
                if (hadChoice)
                    PlayerPrefs.SetInt(key, oldChoice);
                else
                    PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        [TestCase(false, CameraType.Game, false)]
        [TestCase(true, CameraType.Game, true)]
        [TestCase(true, CameraType.SceneView, false)]
        public void HdrpClassicSelectionReportsReasonOnlyForRequestedGameCamera(bool requested, CameraType cameraType, bool classic)
        {
            const string key = DlssSRUserSettings.PreferenceKey;
            const string hdrp = ", Unity.RenderPipelines.HighDefinition.Runtime";
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var pipeline = Type.GetType("UnityEngine.Rendering.HighDefinition.HDRenderPipeline" + hdrp, true);
            var cameraDataType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData" + hdrp, true);
            var chooseClassic = pipeline.GetMethod("TrySelectClassicForStreamlineSR", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var route = cameraDataType.GetField("streamlineSRRouteActive", fields);
            bool hadChoice = PlayerPrefs.HasKey(key);
            int oldChoice = PlayerPrefs.GetInt(key);
            var before = DlssSRServiceRegistry.Service;
            var go = new GameObject("SR selection fixture");
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.cameraType = cameraType;
                var cameraData = go.AddComponent(cameraDataType);
                DlssSRUserSettings.SetRequested(requested);
                var settings = Activator.CreateInstance(chooseClassic.GetParameters()[2].ParameterType);
                Assert.That(chooseClassic.Invoke(null, new[] { cameraData, camera, settings, false, false }), Is.EqualTo(classic));
                Assert.That(route.GetValue(cameraData), Is.False);
                Assert.That(cameraDataType.GetField("streamlineSRRejection", fields).GetValue(cameraData).ToString(),
                    Is.EqualTo(classic ? "AssetPermissionOff" : "None"));
                Assert.That(DlssSRUserSettings.Requested, Is.EqualTo(requested));
                Assert.AreSame(before, DlssSRServiceRegistry.Service);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                if (hadChoice)
                    PlayerPrefs.SetInt(key, oldChoice);
                else
                    PlayerPrefs.DeleteKey(key);
                PlayerPrefs.Save();
            }
        }

        [TestCase("AssetPermissionOff")]
        [TestCase("PresentPermissionOff")]
        [TestCase("CameraPermissionOff")]
        [TestCase("DynamicResolutionUnavailable")]
        [TestCase("XRNotAdmitted")]
        [TestCase("UnsupportedGraphicsHost")]
        [TestCase("InvalidOutputExtent")]
        [TestCase("InvalidQuality")]
        [TestCase("InvalidInjectionPoint")]
        [TestCase("NoAdmittedBackend")]
        public void HdrpPreflightRejectsWithSpecificReasonBeforeQueryingAnyBackend(string expected)
        {
            const string hdrp = ", Unity.RenderPipelines.HighDefinition.Runtime";
            var pipeline = Type.GetType("UnityEngine.Rendering.HighDefinition.HDRenderPipeline" + hdrp, true);
            var dataType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData" + hdrp, true);
            var reject = pipeline.GetMethod("GetStreamlineSRRejection", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var settingsType = reject.GetParameters()[1].ParameterType;
            var settings = Activator.CreateInstance(settingsType);
            settingsType.GetField("enableDLSS").SetValue(settings, expected != "AssetPermissionOff");
            settingsType.GetField("allowDLSSSRPresent").SetValue(settings, expected != "PresentPermissionOff");
            settingsType.GetField("enabled").SetValue(settings, true);
            settingsType.GetField("DLSSPerfQualitySetting").SetValue(settings, 99u);
            var point = settingsType.GetField("DLSSInjectionPoint");
            point.SetValue(settings, expected == "InvalidInjectionPoint" ? Enum.ToObject(point.FieldType, 99) : Enum.Parse(point.FieldType, "BeforePost"));
            var go = new GameObject("SR preflight fixture");
            try
            {
                go.AddComponent<Camera>();
                var data = go.AddComponent(dataType);
                dataType.GetField("allowDeepLearningSuperSampling").SetValue(data, expected != "CameraPermissionOff");
                dataType.GetField("deepLearningSuperSamplingUseCustomQualitySettings").SetValue(data, expected != "InvalidQuality");
                dataType.GetField("deepLearningSuperSamplingQuality").SetValue(data, (uint)SrQuality.Quality);
                Assert.IsTrue(DlssSRBackendRegistry.TryRegister(new UnqueriedBackend(), out var service));
                using (service)
                {
                    var device = expected == "UnsupportedGraphicsHost" ? UnityEngine.Rendering.GraphicsDeviceType.Null : UnityEngine.Rendering.GraphicsDeviceType.Direct3D12;
                    var output = expected == "InvalidOutputExtent" ? Vector2Int.zero : new Vector2Int(1920, 1080);
                    Assert.That(reject.Invoke(null, new object[] { data, settings, expected != "DynamicResolutionUnavailable",
                        expected == "XRNotAdmitted", RuntimePlatform.WindowsEditor, device, output }).ToString(), Is.EqualTo(expected));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [TestCase(true, false, "NoAdmittedBackend", "MotionVectorsDisabled")]
        [TestCase(false, true, "NoAdmittedBackend", "MotionVectorsDisabled")]
        [TestCase(true, true, "NoAdmittedBackend", "NoAdmittedBackend")]
        [TestCase(true, false, "CameraPermissionOff", "CameraPermissionOff")]
        [TestCase(true, false, "None", "None")]
        public void HdrpRefinesOnlyOtherwiseEligibleSrRejectionUsingEffectiveMotionVectors(
            bool cameraMotionVectors, bool assetMotionVectors, string preflight, string expected)
        {
            const string hdrp = "UnityEngine.Rendering.HighDefinition.";
            const string runtime = ", Unity.RenderPipelines.HighDefinition.Runtime";
            const System.Reflection.BindingFlags nonPublicStatic = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var pipeline = Type.GetType(hdrp + "HDRenderPipeline" + runtime, true);
            var frameSettingsType = Type.GetType(hdrp + "FrameSettings" + runtime, true);
            var pipelineSettingsType = Type.GetType(hdrp + "RenderPipelineSettings" + runtime, true);
            var motionVectors = Enum.Parse(Type.GetType(hdrp + "FrameSettingsField" + runtime, true), "MotionVectors");
            var pipelineSettings = pipelineSettingsType.GetMethod("NewDefault", nonPublicStatic).Invoke(null, null);
            pipelineSettingsType.GetField("supportMotionVectors").SetValue(pipelineSettings, assetMotionVectors);
            var frameSettings = Activator.CreateInstance(frameSettingsType);
            frameSettingsType.GetMethod("SetEnabled").Invoke(frameSettings, new[] { motionVectors, (object)cameraMotionVectors });

            var go = new GameObject("SR motion vectors fixture");
            try
            {
                var sanitizeArgs = new[] { frameSettings, go.AddComponent<Camera>(), pipelineSettings };
                frameSettingsType.GetMethod("Sanitize", nonPublicStatic).Invoke(null, sanitizeArgs);
                var refine = pipeline.GetMethod("RefineStreamlineSRRejection", nonPublicStatic);
                var reason = Enum.Parse(refine.ReturnType, preflight);
                Assert.That(refine.Invoke(null, new[] { reason, sanitizeArgs[0] }).ToString(), Is.EqualTo(expected));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static string QueryHdrpSrService(ISrBackend backend, RuntimePlatform platform, bool customQuality = false, uint quality = 2)
        {
            const string runtime = ", Unity.RenderPipelines.HighDefinition.Runtime";
            const System.Reflection.BindingFlags nonPublicStatic = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var pipeline = Type.GetType("UnityEngine.Rendering.HighDefinition.HDRenderPipeline" + runtime, true);
            var dataType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData" + runtime, true);
            var query = pipeline.GetMethod("QueryStreamlineSRService", nonPublicStatic);
            var go = new GameObject("SR service query fixture");
            DlssSRRuntimeService service = null;
            try
            {
                go.AddComponent<Camera>();
                var data = go.AddComponent(dataType);
                dataType.GetField("deepLearningSuperSamplingUseCustomQualitySettings").SetValue(data, customQuality);
                dataType.GetField("deepLearningSuperSamplingQuality").SetValue(data, quality);
                var settingsType = query.GetParameters()[1].ParameterType;
                var settings = Activator.CreateInstance(settingsType);
                settingsType.GetField("enableDLSS").SetValue(settings, true);
                settingsType.GetField("enabled").SetValue(settings, true);
                settingsType.GetField("DLSSPerfQualitySetting").SetValue(settings, quality);
                if (backend != null)
                    Assert.IsTrue(DlssSRBackendRegistry.TryRegister(backend, out service));
                return query.Invoke(null, new object[] { data, settings, new Vector2Int(1920, 1080), platform }).ToString();
            }
            finally
            {
                service?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void HdrpSrServiceQueryWithoutProviderKeepsNoAdmittedBackend()
        {
            Assert.That(QueryHdrpSrService(null, RuntimePlatform.WindowsEditor), Is.EqualTo("NoAdmittedBackend"));
        }

        [Test]
        public void HdrpSrServiceUnregisteredCapabilityKeepsNoAdmittedBackend()
        {
            var backend = new SrServiceBackend
            {
                Capability = new SrCapabilitySnapshot(false, SrAvailability.Available, SrHostScope.AdmittedEditor,
                    1, 2, 2, 14, 16, SrApiResult.Unavailable)
            };
            Assert.That(QueryHdrpSrService(backend, RuntimePlatform.WindowsEditor), Is.EqualTo("NoAdmittedBackend"));
            Assert.That(backend.Queries, Is.Zero);
        }

        [TestCase(SrAvailability.Unknown)]
        [TestCase(SrAvailability.Unsupported)]
        [TestCase(SrAvailability.Unavailable)]
        public void HdrpSrServiceUnavailableCapabilityReportsBackendUnavailable(SrAvailability availability)
        {
            var backend = new SrServiceBackend
            {
                Capability = new SrCapabilitySnapshot(true, availability, SrHostScope.AdmittedEditor,
                    1, 2, 2, 14, 16, SrApiResult.Unavailable)
            };
            Assert.That(QueryHdrpSrService(backend, RuntimePlatform.WindowsEditor), Is.EqualTo("BackendUnavailable"));
            Assert.That(backend.Queries, Is.Zero);
        }

        [TestCase(SrHostScope.Synthetic)]
        [TestCase(SrHostScope.IsolatedHDRP)]
        [TestCase(SrHostScope.AdmittedPlayer)]
        public void HdrpSrServiceRequiresHostMatchedAdmittedScope(SrHostScope scope)
        {
            var backend = new SrServiceBackend
            {
                Capability = new SrCapabilitySnapshot(true, SrAvailability.Available, scope, 1, 2, 2, 14, 16, SrApiResult.Ok)
            };
            Assert.That(QueryHdrpSrService(backend, RuntimePlatform.WindowsEditor), Is.EqualTo("NoAdmittedBackend"));
            Assert.That(backend.Queries, Is.Zero);
        }

        [Test]
        public void HdrpSrServiceAdmittedProviderQueriesOptimalAndStopsAtUnwiredExecution()
        {
            var backend = new SrServiceBackend();
            Assert.That(QueryHdrpSrService(backend, RuntimePlatform.WindowsEditor, customQuality: true, quality: (uint)SrQuality.Balanced),
                Is.EqualTo("ExecutionPathUnavailable"));
            Assert.That(backend.Queries, Is.EqualTo(1));
            Assert.That(backend.LastQuality, Is.EqualTo(SrQuality.Balanced));
            Assert.That(backend.LastSettings.Width, Is.EqualTo(1920u));
            Assert.That(backend.LastSettings.Height, Is.EqualTo(1080u));
        }

        [Test]
        public void HdrpSrServicePlayerRequiresAdmittedPlayerScope()
        {
            var backend = new SrServiceBackend();
            Assert.That(QueryHdrpSrService(backend, RuntimePlatform.WindowsPlayer), Is.EqualTo("NoAdmittedBackend"));
            Assert.That(backend.Queries, Is.Zero);

            var playerBackend = new SrServiceBackend
            {
                Capability = new SrCapabilitySnapshot(true, SrAvailability.Available, SrHostScope.AdmittedPlayer,
                    1, 2, 2, 14, 16, SrApiResult.Ok)
            };
            Assert.That(QueryHdrpSrService(playerBackend, RuntimePlatform.WindowsPlayer), Is.EqualTo("ExecutionPathUnavailable"));
            Assert.That(playerBackend.Queries, Is.EqualTo(1));
        }

        [Test]
        public void HdrpSrServiceRejectedOptimalQueryReportsOptimalSettingsRejected()
        {
            var backend = new SrServiceBackend { OptimalReason = SrApiResult.SdkError };
            Assert.That(QueryHdrpSrService(backend, RuntimePlatform.WindowsEditor), Is.EqualTo("OptimalSettingsRejected"));
            Assert.That(backend.Queries, Is.EqualTo(1));
        }

        [Test]
        public void HdrpInspectorsUseExistingQualityAndInjectionValues()
        {
            const string runtime = ", Unity.RenderPipelines.HighDefinition.Runtime";
            var styles = Type.GetType("UnityEditor.Rendering.HighDefinition.HDRenderPipelineUI+Styles, Unity.RenderPipelines.HighDefinition.Editor", true);
            var qualities = (int[])styles.GetField("DLSSQualityValues").GetValue(null);
            var injectionPoints = (int[])styles.GetField("DLSSInjectionPointValues").GetValue(null);
            var schedule = Type.GetType("UnityEngine.Rendering.DynamicResolutionHandler+UpsamplerScheduleType, Unity.RenderPipelines.Core.Runtime", true);
            Assert.That(qualities, Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(injectionPoints, Is.EqualTo(new[] { "BeforePost", "AfterDepthOfField", "AfterPost" }
                .Select(name => Convert.ToInt32(Enum.Parse(schedule, name))).ToArray()));

            var assetType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDRenderPipelineAsset" + runtime, true);
            var cameraDataType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDAdditionalCameraData" + runtime, true);
            var asset = ScriptableObject.CreateInstance(assetType);
            var go = new GameObject("SR configuration fixture");
            try
            {
                go.AddComponent<Camera>();
                using (var pipeline = new SerializedObject(asset))
                using (var camera = new SerializedObject(go.AddComponent(cameraDataType)))
                {
                    const string drs = "m_RenderPipelineSettings.dynamicResolutionSettings.";
                    var assetQuality = pipeline.FindProperty(drs + "DLSSPerfQualitySetting");
                    var cameraQuality = camera.FindProperty("deepLearningSuperSamplingQuality");
                    var point = pipeline.FindProperty(drs + "DLSSInjectionPoint");
                    for (int i = 0; i < qualities.Length; ++i)
                    {
                        var assetValue = qualities[i];
                        var cameraValue = qualities[qualities.Length - 1 - i];
                        var pointValue = injectionPoints[i % injectionPoints.Length];
                        assetQuality.intValue = assetValue;
                        cameraQuality.intValue = cameraValue;
                        point.intValue = pointValue;
                        pipeline.ApplyModifiedPropertiesWithoutUndo();
                        camera.ApplyModifiedPropertiesWithoutUndo();
                        pipeline.Update();
                        camera.Update();
                        Assert.That(assetQuality.intValue, Is.EqualTo(assetValue));
                        Assert.That(cameraQuality.intValue, Is.EqualTo(cameraValue));
                        Assert.That(point.intValue, Is.EqualTo(pointValue));
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void HdrpAssetUsesExistingSuperResolutionPermissionAndDefaultsOff()
        {
            var assetType = Type.GetType("UnityEngine.Rendering.HighDefinition.HDRenderPipelineAsset, Unity.RenderPipelines.HighDefinition.Runtime", true);
            var asset = ScriptableObject.CreateInstance(assetType);
            try
            {
                using (var serialized = new SerializedObject(asset))
                {
                    var sr = serialized.FindProperty("m_RenderPipelineSettings.dynamicResolutionSettings.enableDLSS");
                    var present = serialized.FindProperty("m_RenderPipelineSettings.dynamicResolutionSettings.allowDLSSSRPresent");
                    var rr = serialized.FindProperty("m_RenderPipelineSettings.allowDLSSRayReconstruction");
                    Assert.IsNotNull(sr);
                    Assert.IsNotNull(present);
                    Assert.IsNotNull(rr);
                    Assert.IsFalse(sr.boolValue);
                    Assert.IsFalse(present.boolValue);
                    Assert.IsFalse(rr.boolValue);
                    sr.boolValue = true;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    serialized.Update();
                    Assert.IsTrue(sr.boolValue);
                    Assert.IsFalse(present.boolValue);
                    present.boolValue = true;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    serialized.Update();
                    Assert.IsTrue(present.boolValue);
                    Assert.IsFalse(rr.boolValue);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }
    }
}
