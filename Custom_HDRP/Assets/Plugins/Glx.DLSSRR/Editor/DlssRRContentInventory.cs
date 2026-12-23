using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Glx.DLSSRR.Editor
{
    internal static class DlssRRContentInventory
    {
        private const string OutputArgument = "-rrInventoryOutput";
        private const string DecalProjectorType = "UnityEngine.Rendering.HighDefinition.DecalProjector";

        private static readonly string[] MaterialProperties =
        {
            "_SurfaceType", "_AlphaCutoffEnable", "_AlphaCutoff", "_AlphaToMask", "_DoubleSidedEnable",
            "_DoubleSidedNormalMode", "_CullMode", "_CullModeForward", "_MaterialID", "_TransmissionEnable",
            "_LayerCount", "_RefractionModel", "_CoatMask", "_DisplacementMode", "_RayTracing", "_BlendMode",
            "_ZWrite", "_TransparentZWrite", "_TransparentWritingMotionVec", "_AddPrecomputedVelocity",
            "_SupportDecals", "_AffectAlbedo", "_AffectNormal", "_AffectMetal", "_AffectAO", "_AffectSmoothness"
        };

        private static readonly string[] PassNames =
        {
            "GBuffer", "Forward", "ForwardOnly", "RRForwardGuide", "RRStackLitGuide", "DepthOnly", "DepthForwardOnly",
            "MotionVectors", "ShadowCaster", "TransparentDepthPrepass", "TransparentBackface",
            "TransparentDepthPostpass", "DistortionVectors", "RayTracingPrepass", "SubSurfaceDXR",
            "DBufferMesh", "DBufferProjector", "DecalMeshForwardEmissive", "DecalProjectorForwardEmissive"
        };

        private static readonly string[] LitMaterialModels =
        {
            "subsurface-scattering", "standard", "anisotropy", "iridescence", "specular-color", "translucent"
        };

        public static void Export()
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new BuildFailedException("Run the inventory exporter in a dedicated, non-playing batch Editor.");
            var output = GetOutputPath(Environment.GetCommandLineArgs());
            var report = new Inventory();
            var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled)
                .OrderBy(scene => scene.path, StringComparer.Ordinal).ToArray();
            if (scenes.Length == 0)
                throw new BuildFailedException("No enabled build scenes to inventory.");

            foreach (var entry in scenes)
            {
                var scene = SceneManager.GetSceneByPath(entry.path);
                var opened = !scene.isLoaded;
                if (opened)
                    scene = EditorSceneManager.OpenScene(entry.path, OpenSceneMode.Additive);
                if (!scene.IsValid() || !scene.isLoaded)
                    throw new BuildFailedException("Could not load scene: " + entry.path);

                try
                {
                    report.scenes.Add(CollectScene(scene, entry.guid.ToString()));
                }
                finally
                {
                    if (opened && !EditorSceneManager.CloseScene(scene, true))
                        throw new BuildFailedException("Could not close scene without saving: " + entry.path);
                }
            }

            WriteInventory(output, report);
        }

        public static void ExportPlayModeSnapshot(string argument)
        {
            if (!Application.isBatchMode || !Application.isPlaying)
                throw new BuildFailedException("Runtime inventory requires a dedicated batch PlayMode run.");

            var report = new Inventory
            {
                evidenceStatus = "playmode-observation-only",
                scope = "Editor PlayMode snapshot of loaded scene Renderer and DecalProjector components and missing scripts. Not draw visibility, camera coverage or a complete dynamic key list.",
                dynamicKeysStatus = "sampled-not-certified"
            };
            var scenes = Resources.FindObjectsOfTypeAll<Transform>()
                .Select(transform => transform.gameObject.scene)
                .Where(scene => scene.IsValid() && scene.isLoaded)
                .Distinct().OrderBy(scene => scene.path, StringComparer.Ordinal).ThenBy(scene => scene.name, StringComparer.Ordinal);
            foreach (var scene in scenes)
            {
                var inventory = CollectScene(scene, AssetDatabase.AssetPathToGUID(scene.path));
                inventory.sceneName = scene.name;
                report.scenes.Add(inventory);
            }
            WriteInventory(GetOutputPath(Environment.GetCommandLineArgs(), argument), report);
        }

        private static SceneInventory CollectScene(Scene scene, string guid)
        {
            var inventory = new SceneInventory { scenePath = scene.path, sceneGuid = guid };
            var roots = scene.GetRootGameObjects();
            Array.Sort(roots, (a, b) => a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex()));
            foreach (var root in roots)
                Collect(root.transform, "", inventory.components);
            return inventory;
        }

        private static void WriteInventory(string output, Inventory report)
        {
            var json = JsonUtility.ToJson(report, true);
            // A new file also avoids writing through an existing link or overwriting evidence.
            using (var writer = new StreamWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write)))
                writer.WriteLine(json);
            Debug.Log("DLSS-RR content inventory candidate written to " + output);
        }

        private static string GetOutputPath(string[] args, string argument = OutputArgument)
        {
            var index = Array.IndexOf(args, argument);
            if (index < 0 || index != Array.LastIndexOf(args, argument) || index + 1 >= args.Length ||
                string.IsNullOrWhiteSpace(args[index + 1]))
                throw new BuildFailedException("Specify one " + argument + " followed by an absolute external JSON path.");

            var path = args[index + 1].Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || (Path.DirectorySeparatorChar == '\\' &&
                (root.Length <= 1 || root.EndsWith(":", StringComparison.Ordinal) ||
                path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))))
                throw new BuildFailedException("Expected a fully qualified output path: " + path);

            var output = Path.GetFullPath(path);
            var project = Directory.GetParent(Application.dataPath);
            if (!string.Equals(Path.GetExtension(output), ".json", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(output).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                File.Exists(output) || Directory.Exists(output))
                throw new BuildFailedException("Expected a new external .json file: " + output);

            var parent = Directory.GetParent(output);
            if (parent == null || !parent.Exists)
                throw new BuildFailedException("The output parent directory must already exist: " + output);

            // Reject redirected directory paths instead of guessing where they lead.
            for (var directory = project; directory != null; directory = directory.Parent)
                RequireDirectDirectory(directory);
            for (var directory = parent; directory != null; directory = directory.Parent)
            {
                if (string.Equals(directory.FullName, project.FullName, StringComparison.OrdinalIgnoreCase))
                    throw new BuildFailedException("Inventory output must be outside the Unity project: " + output);
                RequireDirectDirectory(directory);
            }
            return output;
        }

        private static void RequireDirectDirectory(DirectoryInfo directory)
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new BuildFailedException("Inventory paths must not traverse linked directories: " + directory.FullName);
        }

        private static void Collect(Transform transform, string parentPath, List<ComponentInventory> inventory)
        {
            var go = transform.gameObject;
            var name = go.name.Replace("\\", "\\\\").Replace("/", "\\/");
            var path = parentPath + "/" + transform.GetSiblingIndex().ToString(CultureInfo.InvariantCulture) + ":" + name;
            var components = go.GetComponents<Component>();
            for (var i = 0; i < components.Length; ++i)
            {
                var component = components[i];
                var renderer = component as Renderer;
                var behaviour = component as MonoBehaviour;
                var isDecal = behaviour && behaviour.GetType().FullName == DecalProjectorType;
                if (component && !renderer && !isDecal)
                    continue;

                var item = new ComponentInventory
                {
                    hierarchyPath = path,
                    componentIndex = i,
                    componentType = component ? component.GetType().FullName : "unknown-missing-script",
                    layer = go.layer,
                    layerName = LayerMask.LayerToName(go.layer),
                    activeSelf = go.activeSelf,
                    activeInHierarchy = go.activeInHierarchy
                };
                inventory.Add(item);
                if (renderer)
                {
                    var materials = renderer.sharedMaterials;
                    item.status = materials.Length == 0 ? "unknown-no-shared-material-slots" : "renderer";
                    item.enabled = renderer.enabled;
                    item.forceRenderingOff = renderer.forceRenderingOff;
                    item.hasPropertyBlock = renderer.HasPropertyBlock();
                    item.renderingLayerMask = renderer.renderingLayerMask;
                    item.motionVectors = renderer.motionVectorGenerationMode.ToString();
                    item.shadowCasting = renderer.shadowCastingMode.ToString();
                    for (var slot = 0; slot < materials.Length; ++slot)
                        item.materialSlots.Add(InspectMaterial(materials[slot], slot, renderer is MeshRenderer && !item.hasPropertyBlock));
                }
                else if (isDecal)
                {
                    item.status = "decal-projector-review";
                    item.enabled = behaviour.enabled;
                    using (var serialized = new SerializedObject(behaviour))
                    {
                        var material = serialized.FindProperty("m_Material");
                        var transparency = serialized.FindProperty("m_AffectsTransparency");
                        if (transparency != null && transparency.propertyType == SerializedPropertyType.Boolean)
                            item.decalAffectsTransparency = transparency.boolValue ? "enabled" : "disabled";
                        item.materialSlots.Add(material == null || material.propertyType != SerializedPropertyType.ObjectReference
                            ? new MaterialSlot { slotIndex = 0, classification = "unknown-decal-material-property" }
                            : InspectMaterial(material.objectReferenceValue as Material, 0, false));
                    }
                }
                else
                    item.status = "unknown-missing-script";
            }

            for (var i = 0; i < transform.childCount; ++i)
                Collect(transform.GetChild(i), path, inventory);
        }

        private static MaterialSlot InspectMaterial(Material material, int index, bool ordinaryMesh)
        {
            var slot = new MaterialSlot { slotIndex = index, classification = "unknown-null-material" };
            if (!material)
                return slot;

            slot.materialName = material.name;
            slot.materialPath = AssetDatabase.GetAssetPath(material);
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material, out string materialGuid, out long materialId))
            {
                slot.materialGuid = materialGuid;
                slot.materialLocalFileId = materialId.ToString(CultureInfo.InvariantCulture);
            }
            slot.renderQueue = material.renderQueue;
            using (var serialized = new SerializedObject(material))
            {
                var customQueue = serialized.FindProperty("m_CustomRenderQueue");
                if (customQueue != null && customQueue.propertyType == SerializedPropertyType.Integer)
                {
                    slot.rawRenderQueue = customQueue.intValue;
                    slot.rawRenderQueueKnown = true;
                }
                var textures = serialized.FindProperty("m_SavedProperties.m_TexEnvs");
                if (textures != null && textures.isArray)
                {
                    slot.textureBindingsStatus = "imported-saved-properties";
                    for (var i = 0; i < textures.arraySize; ++i)
                        slot.textureBindings.Add(InspectTextureBinding(material, textures.GetArrayElementAtIndex(i)));
                    slot.textureBindings.Sort((a, b) => StringComparer.Ordinal.Compare(a.name, b.name));
                }
            }
            slot.doubleSidedGI = material.doubleSidedGI;
            slot.enabledKeywords = material.shaderKeywords;
            Array.Sort(slot.enabledKeywords, StringComparer.Ordinal);

            var shader = material.shader;
            slot.classification = "unknown-missing-or-error-shader";
            if (!shader)
                return slot;

            slot.shaderName = shader.name;
            slot.shaderPath = AssetDatabase.GetAssetPath(shader);
            if (!string.IsNullOrEmpty(slot.shaderPath))
                slot.shaderGuid = AssetDatabase.AssetPathToGUID(slot.shaderPath);
            slot.renderTypeTag = material.GetTag("RenderType", false, "");
            if (slot.shaderName == "Hidden/InternalErrorShader")
                return slot;

            foreach (var property in MaterialProperties)
            {
                var value = ReadNumber(material, property);
                if (value.HasValue)
                    slot.numericProperties.Add(new NumericProperty
                    {
                        name = property, value = value.Value.ToString("R", CultureInfo.InvariantCulture)
                    });
            }
            var lightMode = new ShaderTagId("LightMode");
            var subshadersByLightMode = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            for (var subshader = 0; subshader < shader.subshaderCount; ++subshader)
            for (var passIndex = 0; passIndex < shader.GetPassCountInSubshader(subshader); ++passIndex)
            {
                var tag = shader.FindPassTagValue(subshader, passIndex, lightMode).name;
                if (string.IsNullOrEmpty(tag)) continue;
                if (!subshadersByLightMode.TryGetValue(tag, out var subshaders))
                    subshadersByLightMode.Add(tag, subshaders = new HashSet<int>());
                subshaders.Add(subshader);
            }
            foreach (var pass in PassNames)
                slot.passHints.Add(new PassHint
                {
                    name = pass,
                    foundInActiveSubshader = material.FindPass(pass) >= 0,
                    materialEnabledHint = material.GetShaderPassEnabled(pass),
                    importedLightModeSubshaders = subshadersByLightMode.TryGetValue(pass, out var indices)
                        ? indices.OrderBy(index => index).ToArray() : Array.Empty<int>()
                });

            // Match the actual HDRP assets, not a name shared by a custom shader.
            var lit = slot.shaderName == "HDRP/Lit" && slot.shaderGuid == "6e4ae4064600d784cac1e41a9e6f2e59";
            var layered = slot.shaderName == "HDRP/LayeredLit" && slot.shaderGuid == "81d02e8644315b742b154842a3a2f98c";
            var decal = slot.shaderName == "HDRP/Decal" && slot.shaderGuid == "1d64af84bdc970c4fae0c1e06dd95b73";
            slot.classification = decal ? "special-decal-review" : "unknown-shader-review";
            if (!lit && !layered)
                return slot;

            var surface = ReadToggle(material, "_SurfaceType", "_SURFACE_TYPE_TRANSPARENT");
            var alpha = ReadToggle(material, "_AlphaCutoffEnable", "_ALPHATEST_ON");
            var sided = ReadToggle(material, "_DoubleSidedEnable", "_DOUBLESIDED_ON");
            var model = ReadNumber(material, "_MaterialID");
            slot.surface = surface == 0 ? "opaque" : surface == 1 ? "transparent" : "unknown";
            slot.alphaTest = alpha == 0 ? "disabled" : alpha == 1 ? "enabled" : "unknown";
            slot.doubleSided = sided == 0 ? "disabled" : sided == 1 ? "enabled" : "unknown";
            slot.classification = "unknown-or-inconsistent-hdrp-state-review";
            if (!model.HasValue || model < 0 || model >= LitMaterialModels.Length || model != Math.Truncate(model.Value) ||
                (layered && model != 0 && model != 1 && model != 5))
                return slot;

            slot.materialModel = LitMaterialModels[(int)model.Value];
            var transmissionToggle = ReadNumber(material, "_TransmissionEnable");
            var expectsTransmission = model == 5 || (model == 0 && transmissionToggle == 1);
            var transmissionKeyword = material.IsKeywordEnabled("_MATERIAL_FEATURE_TRANSMISSION");
            if ((model != 0 || transmissionToggle == 0 || transmissionToggle == 1) && expectsTransmission == transmissionKeyword)
                slot.transmission = transmissionKeyword ? "enabled" : "disabled";

            if (!surface.HasValue || !alpha.HasValue || !sided.HasValue || slot.transmission == "unknown" ||
                (model == 0) != material.IsKeywordEnabled("_MATERIAL_FEATURE_SUBSURFACE_SCATTERING"))
                return slot;

            slot.classification = "special-hdrp-state-review";
            if (lit && ordinaryMesh && surface == 0 && alpha == 0 && sided == 0 && model == 1 &&
                slot.renderQueue >= (int)RenderQueue.Geometry && slot.renderQueue < (int)RenderQueue.AlphaTest &&
                ReadNumber(material, "_RefractionModel") == 0 && ReadNumber(material, "_DisplacementMode") == 0 &&
                ReadNumber(material, "_RayTracing") == 0 && ReadNumber(material, "_CoatMask") == 0 &&
                slot.passHints.Any(pass => pass.name == "GBuffer" && pass.importedLightModeSubshaders.Length > 0 && pass.materialEnabledHint) &&
                !slot.enabledKeywords.Any(keyword => keyword.StartsWith("_MATERIAL_FEATURE_", StringComparison.Ordinal)))
                slot.classification = "classic-opaque-lit-candidate-review";
            return slot;
        }

        private static TextureBinding InspectTextureBinding(Material material, SerializedProperty entry)
        {
            var name = entry.FindPropertyRelative("first");
            var reference = entry.FindPropertyRelative("second.m_Texture");
            var binding = new TextureBinding();
            if (name == null || name.propertyType != SerializedPropertyType.String ||
                reference == null || reference.propertyType != SerializedPropertyType.ObjectReference)
                return binding;

            binding.name = name.stringValue;
            var asset = reference.objectReferenceValue;
            if (asset is Texture texture && texture)
            {
                binding.importedStatus = "resolved";
                binding.assetPath = AssetDatabase.GetAssetPath(texture);
                if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string guid, out long localId))
                {
                    binding.assetGuid = guid;
                    binding.assetLocalFileId = localId.ToString(CultureInfo.InvariantCulture);
                }
            }
            else if (asset)
                binding.importedStatus = "non-texture-reference";
            else
                binding.importedStatus = reference.objectReferenceInstanceIDValue != 0
                    ? "missing-reference" : "null-reference";

            var shader = material.shader;
            var property = shader ? shader.FindPropertyIndex(binding.name) : -1;
            if (property >= 0 && shader.GetPropertyType(property) == ShaderPropertyType.Texture)
            {
                binding.shaderTextureProperty = true;
                var effective = material.GetTexture(binding.name);
                binding.effectiveTextureBound = effective;
                if (effective)
                    binding.effectiveAssetPath = AssetDatabase.GetAssetPath(effective);
            }
            return binding;
        }

        private static int? ReadToggle(Material material, string property, string keyword)
        {
            var value = ReadNumber(material, property);
            if (value == 0 && !material.IsKeywordEnabled(keyword)) return 0;
            if (value == 1 && material.IsKeywordEnabled(keyword)) return 1;
            return null;
        }

        private static double? ReadNumber(Material material, string property)
        {
            var shader = material.shader;
            var index = shader.FindPropertyIndex(property);
            if (index < 0)
                return null;
            var type = shader.GetPropertyType(index);
            if (type == ShaderPropertyType.Int)
                return material.GetInteger(property);
            if (type == ShaderPropertyType.Float || type == ShaderPropertyType.Range)
                return material.GetFloat(property);
            return null;
        }

        [Serializable]
        private sealed class Inventory
        {
            public int schemaVersion = 3;
            public string evidenceStatus = "static-evidence-candidate-only";
            public string scope = "Batch Editor snapshot of enabled build scenes, Renderer.sharedMaterials, and HDRP DecalProjector materials. Pass hints do not establish runtime coverage, camera visibility, or dynamic content. Compare imported texture bindings with source serialization: null-reference alone does not distinguish empty from unresolved.";
            public string certificationStatus = "independent-owner-certification-required";
            public string dynamicKeysStatus = "not-inventoried-unknown";
            public List<SceneInventory> scenes = new List<SceneInventory>();
        }

        [Serializable]
        private sealed class SceneInventory
        {
            public string scenePath, sceneGuid, sceneName;
            public List<ComponentInventory> components = new List<ComponentInventory>();
        }

        [Serializable]
        private sealed class ComponentInventory
        {
            public string hierarchyPath, componentType, status, layerName, motionVectors, shadowCasting;
            public int componentIndex, layer;
            public uint renderingLayerMask;
            public bool activeSelf, activeInHierarchy, enabled, forceRenderingOff, hasPropertyBlock;
            public string decalAffectsTransparency = "unknown";
            public List<MaterialSlot> materialSlots = new List<MaterialSlot>();
        }

        [Serializable]
        private sealed class MaterialSlot
        {
            public int slotIndex, renderQueue = -1, rawRenderQueue = -1;
            public string materialName, materialPath, materialGuid, materialLocalFileId;
            public string shaderName, shaderPath, shaderGuid, renderTypeTag, classification;
            public string surface = "unknown", alphaTest = "unknown", doubleSided = "unknown", materialModel = "unknown", transmission = "unknown";
            public bool doubleSidedGI, rawRenderQueueKnown;
            public string[] enabledKeywords = Array.Empty<string>();
            public List<NumericProperty> numericProperties = new List<NumericProperty>();
            public List<PassHint> passHints = new List<PassHint>();
            public string textureBindingsStatus = "unknown";
            public List<TextureBinding> textureBindings = new List<TextureBinding>();
        }

        [Serializable]
        private sealed class TextureBinding
        {
            public string name, assetPath, assetGuid, assetLocalFileId, effectiveAssetPath;
            public string importedStatus = "unknown";
            public bool shaderTextureProperty, effectiveTextureBound;
        }

        [Serializable]
        private sealed class NumericProperty
        {
            public string name, value;
        }

        [Serializable]
        private sealed class PassHint
        {
            public string name;
            public bool foundInActiveSubshader, materialEnabledHint;
            public int[] importedLightModeSubshaders;
        }
    }
}
