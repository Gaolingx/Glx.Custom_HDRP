using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using Glx.GraphicsDebug.Core;
using Glx.GraphicsDebug.Runtime.Backends;

namespace Glx.GraphicsDebug.Tests.EditMode.WP_B
{
    [Serializable]
    public enum VolumeTestMode
    {
        Alpha = 1,
        Beta = 2,
        Gamma = 4
    }

    public sealed class VolumeTestEnumParameter : VolumeParameter<VolumeTestMode>
    {
        public VolumeTestEnumParameter(VolumeTestMode value, bool overrideState = false)
            : base(value, overrideState)
        {
        }
    }

    [Serializable]
    public sealed class VolumeTestComponent : VolumeComponent
    {
        public FloatParameter exposure = new FloatParameter(1f);
        public ClampedFloatParameter intensity = new ClampedFloatParameter(0.5f, 0f, 2f);
        public BoolParameter enabled = new BoolParameter(false);
        public IntParameter count = new IntParameter(3);
        public VolumeTestEnumParameter mode = new VolumeTestEnumParameter(VolumeTestMode.Beta);
        public ColorParameter tint = new ColorParameter(Color.red);
        public Vector2Parameter offset = new Vector2Parameter(new Vector2(1f, 2f));
        public Vector3Parameter direction = new Vector3Parameter(new Vector3(3f, 4f, 5f));
        public Vector4Parameter plane = new Vector4Parameter(new Vector4(6f, 7f, 8f, 9f));
    }

    public sealed class VolumeBackendTests
    {
        private readonly List<GameObject> _gameObjects = new List<GameObject>();
        private readonly List<VolumeProfile> _profiles = new List<VolumeProfile>();
        private readonly List<VolumeComponent> _components = new List<VolumeComponent>();

        [TearDown]
        public void TearDown()
        {
            for (int i = 0; i < _gameObjects.Count; i++)
            {
                if (_gameObjects[i] != null)
                    UnityEngine.Object.DestroyImmediate(_gameObjects[i]);
            }
            _gameObjects.Clear();
            for (int i = 0; i < _profiles.Count; i++)
            {
                if (_profiles[i] != null)
                    UnityEngine.Object.DestroyImmediate(_profiles[i]);
            }
            _profiles.Clear();
            for (int i = 0; i < _components.Count; i++)
            {
                if (_components[i] != null)
                    UnityEngine.Object.DestroyImmediate(_components[i]);
            }
            _components.Clear();
        }

        [Test]
        public void SnapshotListsPropertiesFeaturesAndParameterKinds()
        {
            VolumeTestComponent component;
            VolumeProfile profile = CreateProfile(out component);
            Volume volume = CreateVolume("SceneSettings", profile, true);
            var backend = new VolumeBackend(null, () => new List<Volume> { volume });

            VolumeSnapshot snapshot = backend.BuildSnapshot();
            Assert.AreEqual(1, snapshot.Volumes.Count);
            VolumeItemViewState item = snapshot.Volumes[0];
            Assert.AreEqual(volume.GetInstanceID(), item.InstanceId);
            Assert.AreEqual("SceneSettings", item.Name);
            Assert.IsFalse(item.GameObjectActive);
            Assert.IsTrue(item.Enabled);
            Assert.AreEqual(profile.name, item.ProfileName);
            Assert.IsFalse(item.UsesRuntimeProfile);
            Assert.IsFalse(item.Modified);

            Assert.AreEqual(5, item.PropertyFields.Count);
            RpFieldViewState weight = FindField(item.PropertyFields, "vol:" + item.InstanceId + ":prop:weight");
            Assert.IsNotNull(weight);
            Assert.AreEqual(RpValueKind.Float, weight.Descriptor.Kind);
            Assert.AreEqual(0, weight.Descriptor.Min, 0.0001);
            Assert.AreEqual(1, weight.Descriptor.Max, 0.0001);
            Assert.AreEqual(CommandKind.EditVolumeField, weight.Descriptor.EditCommand);
            Assert.AreEqual(CommandPhase.Immediate, weight.Descriptor.EditPhase);
            Assert.AreEqual(string.Empty, weight.Descriptor.CommandKeyPrefix);
            Assert.IsFalse(weight.IsDirty);

            Assert.AreEqual(1, item.Features.Count);
            VolumeFeatureViewState feature = item.Features[0];
            Assert.AreEqual(typeof(VolumeTestComponent).FullName, feature.TypeName);
            Assert.IsFalse(string.IsNullOrEmpty(feature.DisplayName));
            Assert.IsTrue(feature.Active);
            Assert.IsFalse(feature.Modified);
            Assert.AreEqual(10, feature.Fields.Count);

            string prefix = "vol:" + item.InstanceId + ":comp:" + feature.TypeName + ":param:";
            RpFieldViewState exposure = FindField(feature.Fields, prefix + "exposure");
            Assert.IsNotNull(exposure);
            Assert.AreEqual(RpValueKind.Float, exposure.Descriptor.Kind);
            Assert.IsTrue(exposure.Descriptor.Editable);
            Assert.AreEqual(1f, (float)exposure.Value, 0.0001f);
            Assert.IsTrue(exposure.ShowOverrideState);
            Assert.IsFalse(exposure.OverrideState);

            RpFieldViewState intensity = FindField(feature.Fields, prefix + "intensity");
            Assert.IsNotNull(intensity);
            Assert.AreEqual(0, intensity.Descriptor.Min, 0.0001);
            Assert.AreEqual(2, intensity.Descriptor.Max, 0.0001);

            RpFieldViewState mode = FindField(feature.Fields, prefix + "mode");
            Assert.IsNotNull(mode);
            Assert.AreEqual(RpValueKind.Enum, mode.Descriptor.Kind);
            Assert.AreEqual(3, mode.Descriptor.EnumNames.Length);
            Assert.AreEqual(1, (int)mode.Value);

            RpFieldViewState tint = FindField(feature.Fields, prefix + "tint");
            Assert.IsNotNull(tint);
            Assert.AreEqual(RpValueKind.Color, tint.Descriptor.Kind);
            Assert.IsTrue(tint.Descriptor.Editable);
            Assert.AreEqual(RpFieldAvailability.Available, tint.Availability);
            Assert.AreEqual(new RpVectorValue(1f, 0f, 0f, 1f), (RpVectorValue)tint.Value);

            RpFieldViewState offset = FindField(feature.Fields, prefix + "offset");
            Assert.AreEqual(RpValueKind.Vector2, offset.Descriptor.Kind);
            Assert.AreEqual(new RpVectorValue(1f, 2f), (RpVectorValue)offset.Value);
            RpFieldViewState direction = FindField(feature.Fields, prefix + "direction");
            Assert.AreEqual(RpValueKind.Vector3, direction.Descriptor.Kind);
            Assert.AreEqual(new RpVectorValue(3f, 4f, 5f), (RpVectorValue)direction.Value);
            RpFieldViewState plane = FindField(feature.Fields, prefix + "plane");
            Assert.AreEqual(RpValueKind.Vector4, plane.Descriptor.Kind);
            Assert.AreEqual(new RpVectorValue(6f, 7f, 8f, 9f), (RpVectorValue)plane.Value);
        }

        [Test]
        public void SnapshotIncludesDisabledAndInactiveVolumesInStableOrder()
        {
            VolumeTestComponent component;
            VolumeProfile profile = CreateProfile(out component);
            Volume volumeB = CreateVolume("B Volume", profile, true);
            Volume volumeA = CreateVolume("A Volume", profile, false);
            var backend = new VolumeBackend(null, () => new List<Volume> { volumeB, volumeA });

            VolumeSnapshot snapshot = backend.BuildSnapshot();
            Assert.AreEqual(2, snapshot.Volumes.Count);
            Assert.AreEqual("A Volume", snapshot.Volumes[0].Name);
            Assert.IsFalse(snapshot.Volumes[0].Enabled);
            Assert.AreEqual("B Volume", snapshot.Volumes[1].Name);

            var sceneBackend = new VolumeBackend();
            VolumeSnapshot sceneSnapshot = sceneBackend.BuildSnapshot();
            bool foundA = false;
            bool foundB = false;
            for (int i = 0; i < sceneSnapshot.Volumes.Count; i++)
            {
                if (sceneSnapshot.Volumes[i].InstanceId == volumeA.GetInstanceID())
                    foundA = true;
                if (sceneSnapshot.Volumes[i].InstanceId == volumeB.GetInstanceID())
                    foundB = true;
            }
            Assert.IsTrue(foundA, "Scene scan must include inactive volume components.");
            Assert.IsTrue(foundB, "Scene scan must include inactive game objects.");
        }

        [Test]
        public void EditsApplyImmediatelyOnRuntimeCloneAndRestoreOriginal()
        {
            VolumeTestComponent sharedComponent;
            VolumeProfile sharedProfile = CreateProfile(out sharedComponent);
            Volume volume = CreateVolume("Editable Volume", sharedProfile, false);
            var backend = new VolumeBackend(null, () => new List<Volume> { volume });
            int id = volume.GetInstanceID();
            string componentType = typeof(VolumeTestComponent).FullName;
            string prefix = "vol:" + id + ":comp:" + componentType + ":";

            Assert.IsTrue(backend.ApplyEdit("vol:" + id + ":prop:weight", 0.4f));
            Assert.IsTrue(backend.ApplyEdit("vol:" + id + ":prop:priority", 7f));
            Assert.IsTrue(backend.ApplyEdit("vol:" + id + ":prop:isGlobal", false));
            Assert.IsTrue(backend.ApplyEdit("vol:" + id + ":prop:blendDistance", -3f));
            Assert.IsTrue(backend.ApplyEdit("vol:" + id + ":prop:enabled", true));
            Assert.AreEqual(0.4f, volume.weight, 0.0001f);
            Assert.AreEqual(7f, volume.priority, 0.0001f);
            Assert.IsFalse(volume.isGlobal);
            Assert.AreEqual(0f, volume.blendDistance, 0.0001f);
            Assert.IsTrue(volume.enabled);

            Assert.IsTrue(backend.ApplyEdit(prefix + "param:exposure", 4.5f));
            Assert.IsTrue(backend.ApplyEdit(prefix + "param:intensity", 99f));
            Assert.IsTrue(backend.ApplyEdit(prefix + "param:enabled", true));
            Assert.IsTrue(backend.ApplyEdit(prefix + "param:count", 12));
            Assert.IsTrue(backend.ApplyEdit(prefix + "param:mode", 2));
            Assert.IsTrue(backend.ApplyEdit(prefix + "param:tint", new RpVectorValue(0.1f, 0.2f, 0.3f, 0.4f)));
            Assert.IsTrue(backend.ApplyEdit(prefix + "param:offset", new RpVectorValue(-1f, 2f)));
            Assert.IsTrue(backend.ApplyEdit(prefix + "param:direction", new RpVectorValue(3.5f, 4.5f, 5.5f)));
            Assert.IsTrue(backend.ApplyEdit(prefix + "param:plane", new RpVectorValue(6.5f, 7.5f, 8.5f, 9.5f)));
            Assert.IsTrue(volume.HasInstantiatedProfile());
            Assert.IsFalse(ReferenceEquals(volume.profile, sharedProfile));

            VolumeTestComponent clone = (VolumeTestComponent)volume.profile.components[0];
            Assert.AreEqual(4.5f, clone.exposure.value, 0.0001f);
            Assert.IsTrue(clone.exposure.overrideState);
            Assert.AreEqual(2f, clone.intensity.value, 0.0001f);
            Assert.IsTrue(clone.intensity.overrideState);
            Assert.IsTrue(clone.enabled.value);
            Assert.AreEqual(12, clone.count.value);
            Assert.AreEqual(VolumeTestMode.Gamma, clone.mode.value);
            Assert.IsTrue(clone.mode.overrideState);
            Assert.AreEqual(new Color(0.1f, 0.2f, 0.3f, 0.4f), clone.tint.value);
            Assert.IsTrue(clone.tint.overrideState);
            Assert.AreEqual(new Vector2(-1f, 2f), clone.offset.value);
            Assert.AreEqual(new Vector3(3.5f, 4.5f, 5.5f), clone.direction.value);
            Assert.AreEqual(new Vector4(6.5f, 7.5f, 8.5f, 9.5f), clone.plane.value);

            Assert.AreEqual(1f, sharedComponent.exposure.value, 0.0001f);
            Assert.IsFalse(sharedComponent.exposure.overrideState);
            Assert.AreEqual(Color.red, sharedComponent.tint.value);
            Assert.AreEqual(new Vector3(3f, 4f, 5f), sharedComponent.direction.value);
            Assert.AreEqual(VolumeTestMode.Beta, sharedComponent.mode.value);
            Assert.IsFalse(sharedComponent.enabled.value);

            Assert.IsTrue(backend.ApplyEdit(prefix + "active", false));
            Assert.IsFalse(clone.active);
            Assert.IsTrue(sharedComponent.active);

            VolumeSnapshot snapshot = backend.BuildSnapshot();
            Assert.AreEqual(1, snapshot.Volumes.Count);
            Assert.IsTrue(snapshot.Volumes[0].UsesRuntimeProfile);
            Assert.IsTrue(snapshot.Volumes[0].Modified);
            Assert.IsTrue(FindField(snapshot.Volumes[0].PropertyFields, "vol:" + id + ":prop:weight").IsDirty);
            VolumeFeatureViewState feature = snapshot.Volumes[0].Features[0];
            Assert.IsFalse(feature.Active);
            Assert.IsTrue(feature.Modified);
            RpFieldViewState exposureState = FindField(feature.Fields, prefix + "param:exposure");
            Assert.IsNotNull(exposureState);
            Assert.IsTrue(exposureState.IsDirty);
            Assert.IsTrue(exposureState.OverrideState);
            Assert.AreEqual(4.5f, (float)exposureState.Value, 0.0001f);

            backend.RestoreAll();
            Assert.AreEqual(1f, volume.weight, 0.0001f);
            Assert.AreEqual(0f, volume.priority, 0.0001f);
            Assert.IsTrue(volume.isGlobal);
            Assert.AreEqual(0f, volume.blendDistance, 0.0001f);
            Assert.IsFalse(volume.enabled);
            Assert.IsFalse(volume.HasInstantiatedProfile());
            Assert.AreEqual(0, backend.ModifiedVolumeCount);
            Assert.IsTrue(sharedComponent.active);
            Assert.AreEqual(1f, sharedComponent.exposure.value, 0.0001f);
        }

        [Test]
        public void PreexistingInternalProfileIsRestoredAfterEdits()
        {
            VolumeTestComponent sharedComponent;
            VolumeProfile sharedProfile = CreateProfile(out sharedComponent);
            Volume volume = CreateVolume("Runtime Profile Volume", sharedProfile, true);
            VolumeProfile preExisting = ScriptableObject.CreateInstance<VolumeProfile>();
            _profiles.Add(preExisting);
            VolumeTestComponent preComponent = ScriptableObject.CreateInstance<VolumeTestComponent>();
            _components.Add(preComponent);
            preExisting.components.Add(preComponent);
            volume.profile = preExisting;

            var backend = new VolumeBackend(null, () => new List<Volume> { volume });
            int id = volume.GetInstanceID();
            string key = "vol:" + id + ":comp:" + typeof(VolumeTestComponent).FullName + ":param:exposure";
            Assert.IsTrue(backend.ApplyEdit(key, 9f));
            Assert.IsTrue(volume.HasInstantiatedProfile());
            Assert.IsFalse(ReferenceEquals(volume.profile, preExisting));
            Assert.AreEqual(9f, ((VolumeTestComponent)volume.profile.components[0]).exposure.value, 0.0001f);
            Assert.AreEqual(1f, preComponent.exposure.value, 0.0001f);

            backend.RestoreAll();
            Assert.IsTrue(volume.HasInstantiatedProfile());
            Assert.AreSame(preExisting, volume.profile);
            Assert.AreEqual(1f, preComponent.exposure.value, 0.0001f);
            Assert.AreEqual(1f, sharedComponent.exposure.value, 0.0001f);
        }

        [Test]
        public void ReadOnlyAndUnknownFieldsAreRejected()
        {
            VolumeTestComponent component;
            VolumeProfile profile = CreateProfile(out component);
            Volume volume = CreateVolume("Rejected Volume", profile, true);
            var logs = new List<string>();
            var backend = new VolumeBackend(message => logs.Add(message), () => new List<Volume> { volume });
            int id = volume.GetInstanceID();
            string prefix = "vol:" + id + ":comp:" + typeof(VolumeTestComponent).FullName + ":";

            Assert.IsFalse(backend.ApplyEdit(prefix + "param:tint", new RpVectorValue(1f, 2f)));
            Assert.IsFalse(backend.ApplyEdit(prefix + "param:missing", 1f));
            Assert.IsFalse(backend.ApplyEdit("vol:" + id + ":prop:unknown", 1f));
            Assert.IsFalse(backend.ApplyEdit("vol:999999:prop:weight", 1f));
            Assert.IsFalse(backend.ApplyEdit("bogus", 1f));
            Assert.AreEqual(0, backend.ModifiedVolumeCount);
            Assert.IsFalse(volume.HasInstantiatedProfile());
            Assert.GreaterOrEqual(logs.Count, 5);
        }

        [Test]
        public void ScanningDisabledReturnsEmptySnapshot()
        {
            VolumeTestComponent component;
            VolumeProfile profile = CreateProfile(out component);
            Volume volume = CreateVolume("Hidden Volume", profile, true);
            var backend = new VolumeBackend(null, () => new List<Volume> { volume }) { ScanningEnabled = false };
            Assert.AreEqual(0, backend.BuildSnapshot().Volumes.Count);
            backend.ScanningEnabled = true;
            Assert.AreEqual(1, backend.BuildSnapshot().Volumes.Count);
        }

        [Test]
        public void PrettyNameFormatsFieldNames()
        {
            Assert.AreEqual("Enable Distortion", VolumeBackend.PrettyName("enableDistortion"));
            Assert.AreEqual("HDRI Sky", VolumeBackend.PrettyName("HDRISky"));
            Assert.AreEqual("Exposure", VolumeBackend.PrettyName("m_Exposure"));
        }

        private VolumeProfile CreateProfile(out VolumeTestComponent component)
        {
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Test Volume Profile";
            _profiles.Add(profile);
            component = ScriptableObject.CreateInstance<VolumeTestComponent>();
            component.name = "Volume Test Component";
            _components.Add(component);
            profile.components.Add(component);
            return profile;
        }

        private Volume CreateVolume(string name, VolumeProfile profile, bool enabled)
        {
            var go = new GameObject(name);
            go.SetActive(false);
            Volume volume = go.AddComponent<Volume>();
            volume.enabled = enabled;
            volume.sharedProfile = profile;
            _gameObjects.Add(go);
            return volume;
        }

        private static RpFieldViewState FindField(IReadOnlyList<RpFieldViewState> fields, string id)
        {
            if (fields == null)
                return null;
            for (int i = 0; i < fields.Count; i++)
            {
                if (fields[i] != null && fields[i].Descriptor != null && fields[i].Descriptor.Id == id)
                    return fields[i];
            }
            return null;
        }
    }
}
