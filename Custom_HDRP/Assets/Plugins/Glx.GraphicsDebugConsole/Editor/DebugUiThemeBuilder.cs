using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using Glx.GraphicsDebug.UI;

namespace Glx.GraphicsDebug.Editor
{
    public static class DebugUiThemeBuilder
    {
        public const string ThemeFolder = "Assets/Plugins/Glx.GraphicsDebugConsole/Theme";
        public const string FontsFolder = ThemeFolder + "/Fonts";
        public const string SourceFontPath = FontsFolder + "/NotoSansSC-Regular.otf";
        public const string FontAssetPath = FontsFolder + "/NotoSansSC-Regular SDF.asset";
        public const string ThemeAssetPath = ThemeFolder + "/DebugUiTheme.asset";
        private const int AtlasSize = 2048;
        private const int SamplingPointSize = 64;
        private const int AtlasPadding = 5;

        [MenuItem("Tools/GraphicsDebugConsole/Rebuild Theme & Font")]
        public static void RebuildMenu()
        {
            DebugUiTheme theme = BuildTheme(true);
            Debug.Log("[GraphicsDebugConsole] Theme rebuilt: " + (theme != null ? ThemeAssetPath : "FAILED"));
        }

        public static DebugUiTheme EnsureTheme()
        {
            return BuildTheme(false);
        }

        public static DebugUiTheme BuildTheme(bool rebuildFontAsset)
        {
            EnsureFolder("Assets/Plugins/Glx.GraphicsDebugConsole", "Theme");
            EnsureFolder(ThemeFolder, "Fonts");

            TMP_FontAsset fontAsset = LoadOrCreateFontAsset(rebuildFontAsset);
            if (fontAsset == null)
            {
                Debug.LogError("[GraphicsDebugConsole] Source font not found: " + SourceFontPath);
                return null;
            }

            DebugUiTheme theme = AssetDatabase.LoadAssetAtPath<DebugUiTheme>(ThemeAssetPath);
            if (theme == null)
            {
                theme = ScriptableObject.CreateInstance<DebugUiTheme>();
                theme.name = "DebugUiTheme";
                AssetDatabase.CreateAsset(theme, ThemeAssetPath);
            }
            theme.font = fontAsset;
            EditorUtility.SetDirty(theme);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return theme;
        }

        private static TMP_FontAsset LoadOrCreateFontAsset(bool rebuild)
        {
            TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
            if (existing != null && !rebuild)
                return existing;

            Font sourceFont = AssetDatabase.LoadAssetAtPath<Font>(SourceFontPath);
            if (sourceFont == null)
                return null;

            TrueTypeFontImporter importer = AssetImporter.GetAtPath(SourceFontPath) as TrueTypeFontImporter;
            if (importer != null && !importer.includeFontData)
            {
                importer.includeFontData = true;
                importer.SaveAndReimport();
                sourceFont = AssetDatabase.LoadAssetAtPath<Font>(SourceFontPath);
                if (sourceFont == null)
                    return null;
            }

            if (existing != null)
            {
                TMP_FontAsset old = existing;
                existing = null;
                AssetDatabase.DeleteAsset(FontAssetPath);
                if (old != null)
                    Object.DestroyImmediate(old, true);
            }

            TMP_FontAsset fontAsset = CreateDynamicFontAsset(sourceFont);
            if (fontAsset == null)
                return null;

            fontAsset.name = Path.GetFileNameWithoutExtension(FontAssetPath);
            AssetDatabase.CreateAsset(fontAsset, FontAssetPath);

            Texture2D atlas = new Texture2D(AtlasSize, AtlasSize, TextureFormat.Alpha8, false);
            atlas.name = fontAsset.name + " Atlas";
            Color32[] pixels = new Color32[AtlasSize * AtlasSize];
            atlas.SetPixels32(pixels);
            atlas.Apply(false, false);
            fontAsset.atlasTextures = new Texture2D[] { atlas };
            AssetDatabase.AddObjectToAsset(atlas, fontAsset);

            ShaderUtilities.GetShaderPropertyIDs();
            Material material = fontAsset.material;
            if (material == null)
            {
                material = new Material(Shader.Find("TextMeshPro/Mobile/Distance Field"));
                fontAsset.material = material;
            }
            material.name = atlas.name + " Material";
            material.SetTexture(ShaderUtilities.ID_MainTex, atlas);
            material.SetFloat(ShaderUtilities.ID_TextureWidth, AtlasSize);
            material.SetFloat(ShaderUtilities.ID_TextureHeight, AtlasSize);
            material.SetFloat(ShaderUtilities.ID_GradientScale, AtlasPadding + 1);
            material.SetFloat(ShaderUtilities.ID_WeightNormal, fontAsset.normalStyle);
            material.SetFloat(ShaderUtilities.ID_WeightBold, fontAsset.boldStyle);
            AssetDatabase.AddObjectToAsset(material, fontAsset);
            fontAsset.ReadFontAssetDefinition();

            EditorUtility.SetDirty(fontAsset);
            AssetDatabase.SaveAssets();
            return fontAsset;
        }

        private static TMP_FontAsset CreateDynamicFontAsset(Font font)
        {
            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                font,
                SamplingPointSize,
                AtlasPadding,
                GlyphRenderMode.SDFAA,
                AtlasSize,
                AtlasSize,
                AtlasPopulationMode.Dynamic,
                true);
            return fontAsset;
        }

        private static void EnsureFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + child))
                AssetDatabase.CreateFolder(parent, child);
        }
    }
}
