using TMPro;
using UnityEngine;

namespace Bliss.Render
{
    public static class Text2D
    {
        private static TextMeshProUGUI _measure;

        public static float LineHeight(float size) => Mathf.Ceil(size * 1.25f);

        public static Vector2 Measure(string text, float size, Weight weight = Weight.Regular)
        {
            if (!Fonts.Ready || string.IsNullOrEmpty(text)) return Vector2.zero;
            if (_measure == null)
            {
                var root = DrawLayer.Default?.TextRoot;
                if (root == null) return Vector2.zero;
                var go = new GameObject("Bliss.Measure");
                go.AddComponent<RectTransform>().SetParent(root, false);
                _measure = go.AddComponent<TextMeshProUGUI>();
                _measure.raycastTarget = false;
                _measure.enableWordWrapping = false;
                _measure.enabled = false;
            }
            var mfont = Fonts.Get(weight);
            if (mfont == null) return Vector2.zero;
            _measure.font = mfont;
            _measure.fontSize = size;
            return _measure.GetPreferredValues(text);
        }

        public static void Icon(string glyph, Vector2 pos, float size, Color32 color, bool shadow = false) =>
            Draw(glyph, pos, size, color, TextAlignmentOptions.Center, Weight.Icons, shadow);

        public static float Draw(string text, Vector2 pos, float size, Color32 color,
            TextAlignmentOptions align = TextAlignmentOptions.Center, Weight weight = Weight.Regular, bool shadow = true)
        {
            var layer = DrawLayer.Current;
            if (!Fonts.Ready || layer == null || !layer.CanDrawText || string.IsNullOrEmpty(text)) return 0f;

            var font = Fonts.Get(weight);
            if (font == null) return 0f;

            float k = layer.Scale;
            Vector2 px = new Vector2(Mathf.Round(pos.x * k), Mathf.Round(pos.y * k));
            float pxSize = size * k;

            if (weight == Weight.Pixel && Fonts.PixelIsBitmap)
            {
                pxSize = Fonts.SnapPixelSize(pxSize);
                if (shadow)
                {
                    float step = pxSize / Fonts.PixelSize;
                    Color32 sc = new Color32(0, 0, 0, (byte)(color.a * 0.85f));
                    Place(layer, text, px + new Vector2(step, -step), pxSize, sc, align, font, font.material);
                }
                Place(layer, text, px, pxSize, color, align, font, font.material);
                return LineHeight(pxSize / k);
            }

            Place(layer, text, px, pxSize, color, align, font, shadow ? Fonts.ShadowMaterial(weight) : font.material);
            return LineHeight(size);
        }

        private static void Place(DrawLayer layer, string text, Vector2 px, float pxSize, Color32 color,
            TextAlignmentOptions align, TMP_FontAsset font, Material mat)
        {
            if (DrawLayer.Bad(px) || !(pxSize > 0f && pxSize < 10000f)) { DrawLayer.CountBad(1, !(px.x + px.y + pxSize < float.PositiveInfinity)); return; }
            var label = layer.NextLabel();
            var tmp = label.Tmp;
            if (!ReferenceEquals(label.Font, font)) { label.Font = font; tmp.font = font; label.Mat = null; }
            if (!ReferenceEquals(label.Mat, mat)) { label.Mat = mat; tmp.fontSharedMaterial = mat; }
            if (label.Text != text) { label.Text = text; tmp.text = text; }
            if (!Mathf.Approximately(label.Size, pxSize)) { label.Size = pxSize; tmp.fontSize = pxSize; }
            if (label.Align != align) { label.Align = align; tmp.alignment = align; }
            int rgba = System.Runtime.CompilerServices.Unsafe.BitCast<Color32, int>(color);
            if (label.Rgba != rgba) { label.Rgba = rgba; tmp.color = color; }
            if (label.At != px) { label.At = px; label.Rect.anchoredPosition = px; }
            if (!label.Active) { label.Active = true; tmp.enabled = true; }
        }
    }
}
