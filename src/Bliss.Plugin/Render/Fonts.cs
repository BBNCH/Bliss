using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace Bliss.Render
{
    public enum Weight { Regular, Medium, SemiBold, Bold, Icons, Pixel }

    public enum TextScope { PlayerInfo, Containers, Loot, Exfils, FeatureList, Hud, Quests }

    public static class Fonts
    {
        private static readonly string[] Files =
            { "inter-regular", "inter-medium", "inter-semibold", "inter-bold", "phosphor-fill", "silkscreen-regular" };
        private static readonly TMP_FontAsset[] _assets = new TMP_FontAsset[6];
        private static readonly Material[] _shadowMats = new Material[6];

        public const float PixelSize = 8f;

        public static bool Ready { get; private set; }

        public static bool PixelIsBitmap { get; private set; }

        public static bool PixelEverywhere { get; set; }
        public static int PixelScopes { get; set; }

        public static Weight For(TextScope scope, Weight normal = Weight.Regular) =>
            _assets[(int)Weight.Pixel] != null && (PixelEverywhere || (PixelScopes & (1 << (int)scope)) != 0)
                ? Weight.Pixel : normal;

        internal static void Init()
        {
            var sdf = Shader.Find("TextMeshPro/Distance Field");
            if (sdf == null)
            {
                Log.Error("TextMeshPro/Distance Field shader not found; text disabled");
                return;
            }
            var bitmap = Shader.Find("TextMeshPro/Bitmap") ?? Shader.Find("TextMeshPro/Mobile/Bitmap");
            SetShaderRef("k_ShaderRef_MobileSDF", sdf);
            if (bitmap != null) SetShaderRef("k_ShaderRef_MobileBitmap", bitmap);

            for (int i = 0; i < Files.Length; i++)
            {
                var ttf = BlissAssets.Get<Font>(Files[i]);
                if (ttf == null) continue;

                bool pixel = i == (int)Weight.Pixel;
                bool raster = pixel && bitmap != null;
                var asset = raster
                    ? TMP_FontAsset.CreateFontAsset(ttf, (int)PixelSize, 2, GlyphRenderMode.RASTER, 512, 512, AtlasPopulationMode.Dynamic, true)
                    : TMP_FontAsset.CreateFontAsset(ttf, 64, 6, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
                if (asset == null) { Log.Error($"Couldn't create font from {Files[i]}"); continue; }

                asset.name = Files[i];
                asset.material.shader = raster ? bitmap : sdf;
                asset.hideFlags = HideFlags.DontUnloadUnusedAsset;
                asset.material.hideFlags = HideFlags.DontUnloadUnusedAsset;
                if (asset.atlasTextures != null)
                    foreach (var tex in asset.atlasTextures)
                    {
                        if (tex == null) continue;
                        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                        if (raster) tex.filterMode = FilterMode.Point;
                    }
                _assets[i] = asset;

                if (raster)
                {
                    _shadowMats[i] = asset.material;
                    PixelIsBitmap = true;
                    continue;
                }

                var shadow = new Material(asset.material) { name = Files[i] + "-shadow", hideFlags = HideFlags.DontUnloadUnusedAsset };
                shadow.EnableKeyword(ShaderUtilities.Keyword_Underlay);
                shadow.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0f, 0f, 0f, 0.85f));
                shadow.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0.6f);
                shadow.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.6f);
                shadow.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.2f);
                shadow.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.25f);
                _shadowMats[i] = shadow;
            }

            for (int i = 1; i < 4; i++)
                if (_assets[i] == null) { _assets[i] = _assets[0]; _shadowMats[i] = _shadowMats[0]; }

            var px = _assets[(int)Weight.Pixel];
            if (px != null && _assets[0] != null)
                px.fallbackFontAssetTable = new List<TMP_FontAsset> { _assets[0] };

            Ready = _assets[0] != null;
            if (!Ready) Log.Info("No fonts available; text disabled");
            else Log.Detail($"Fonts ready (Inter, {(_assets[(int)Weight.Icons] != null ? "Phosphor icons" : "no icons")}, " +
                            $"{(px == null ? "no pixel font" : PixelIsBitmap ? "Silkscreen bitmap" : "Silkscreen SDF (no bitmap shader)")})");
        }

        private static void SetShaderRef(string field, Shader shader) =>
            typeof(ShaderUtilities).GetField(field, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                ?.SetValue(null, shader);

        public static TMP_FontAsset Get(Weight w) => _assets[(int)w];
        public static Material ShadowMaterial(Weight w) => _shadowMats[(int)w];

        public static float SnapPixelSize(float px) => Mathf.Max(1f, Mathf.Round(px / PixelSize)) * PixelSize;
    }
}
