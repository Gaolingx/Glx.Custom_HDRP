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
        public const string SpritesFolder = ThemeFolder + "/Sprites";
        public const string PanelSpritePath = SpritesFolder + "/RoundedPanel.png";
        public const string CardSpritePath = SpritesFolder + "/RoundedCard.png";
        public const string ButtonSpritePath = SpritesFolder + "/RoundedButton.png";
        private const int SpriteTextureSize = 64;
        private const int SpritePixelsPerUnit = 100;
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
            EnsureFolder(ThemeFolder, "Sprites");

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
            theme.panelSprite = EnsureRoundedSprite(PanelSpritePath, theme.panelCornerRadius, rebuildFontAsset);
            theme.cardSprite = EnsureRoundedSprite(CardSpritePath, theme.cardCornerRadius, rebuildFontAsset);
            theme.buttonSprite = EnsureRoundedSprite(ButtonSpritePath, theme.buttonCornerRadius, rebuildFontAsset);
            EditorUtility.SetDirty(theme);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return theme;
        }

        private static Sprite EnsureRoundedSprite(string assetPath, float cornerRadius, bool forceRebuild)
        {
            int radius = Mathf.Max(1, Mathf.RoundToInt(cornerRadius));
            int border = Mathf.Min(radius + 1, SpriteTextureSize / 2 - 1);
            Vector4 expectedBorder = new Vector4(border, border, border, border);
            Sprite existing = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (!forceRebuild && existing != null && File.Exists(assetPath) && BorderMatches(existing.border, expectedBorder))
                return existing;

            Texture2D texture = BuildRoundedTexture(radius);
            byte[] png = texture.EncodeToPNG();
            Object.DestroyImmediate(texture);
            File.WriteAllBytes(assetPath, png);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                TextureImporterSettings settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.textureType = TextureImporterType.Sprite;
                settings.spriteMode = (int)SpriteImportMode.Single;
                settings.spritePixelsPerUnit = SpritePixelsPerUnit;
                settings.spriteBorder = expectedBorder;
                settings.mipmapEnabled = false;
                settings.alphaIsTransparency = true;
                settings.sRGBTexture = true;
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
        }

        private static bool BorderMatches(Vector4 actual, Vector4 expected)
        {
            return Mathf.Approximately(actual.x, expected.x)
                && Mathf.Approximately(actual.y, expected.y)
                && Mathf.Approximately(actual.z, expected.z)
                && Mathf.Approximately(actual.w, expected.w);
        }

        private static Texture2D BuildRoundedTexture(int radius)
        {
            Texture2D texture = new Texture2D(SpriteTextureSize, SpriteTextureSize, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[SpriteTextureSize * SpriteTextureSize];
            float half = SpriteTextureSize * 0.5f;
            float inset = 0.5f;
            float halfW = half - inset;
            float halfH = half - inset;
            float r = Mathf.Min(radius, Mathf.Min(halfW, halfH));
            for (int y = 0; y < SpriteTextureSize; y++)
            {
                float py = y + 0.5f - half;
                for (int x = 0; x < SpriteTextureSize; x++)
                {
                    float px = x + 0.5f - half;
                    float qx = Mathf.Abs(px) - (halfW - r);
                    float qy = Mathf.Abs(py) - (halfH - r);
                    float outsideX = Mathf.Max(qx, 0f);
                    float outsideY = Mathf.Max(qy, 0f);
                    float distance = Mathf.Min(Mathf.Max(qx, qy), 0f) + Mathf.Sqrt(outsideX * outsideX + outsideY * outsideY) - r;
                    float alpha = Mathf.Clamp01(0.5f - distance);
                    pixels[y * SpriteTextureSize + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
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
