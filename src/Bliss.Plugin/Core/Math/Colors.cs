using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using U = UnityEngine;

namespace Bliss
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Color : IEquatable<Color>
    {
        public float r, g, b, a;

        public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public Color(float r, float g, float b) { this.r = r; this.g = g; this.b = b; a = 1f; }

        public static Color white => new Color(1f, 1f, 1f, 1f);
        public static Color black => new Color(0f, 0f, 0f, 1f);
        public static Color clear => default;
        public static Color red => new Color(1f, 0f, 0f, 1f);
        public static Color green => new Color(0f, 1f, 0f, 1f);

        public readonly Color linear => ((U.Color)this).linear;
        public readonly Color gamma => ((U.Color)this).gamma;

        public static Color Lerp(Color x, Color y, float t)
        {
            t = Mathf.Clamp01(t);
            return new Color(x.r + (y.r - x.r) * t, x.g + (y.g - x.g) * t, x.b + (y.b - x.b) * t, x.a + (y.a - x.a) * t);
        }

        public static Color HSVToRGB(float h, float s, float v)
        {
            if (s == 0f) return new Color(v, v, v);
            if (v == 0f) return new Color(0f, 0f, 0f);
            float at = h * 6f;
            int sector = (int)MathF.Floor(at);
            float f = at - sector, p = v * (1f - s), q = v * (1f - s * f), t = v * (1f - s * (1f - f));
            return sector switch
            {
                0 or 6 => new Color(v, t, p),
                1 => new Color(q, v, p),
                2 => new Color(p, v, t),
                3 => new Color(p, q, v),
                4 => new Color(t, p, v),
                5 or -1 => new Color(v, p, q),
                _ => white,
            };
        }

        public static void RGBToHSV(Color c, out float h, out float s, out float v)
        {
            if (c.b > c.g && c.b > c.r) Hsv(4f, c.b, c.r, c.g, out h, out s, out v);
            else if (c.g > c.r) Hsv(2f, c.g, c.b, c.r, out h, out s, out v);
            else Hsv(0f, c.r, c.g, c.b, out h, out s, out v);
        }

        private static void Hsv(float offset, float dominant, float one, float two, out float h, out float s, out float v)
        {
            h = s = 0f;
            v = dominant;
            if (v == 0f) return;
            float span = v - (one > two ? two : one);
            if (span != 0f)
            {
                s = span / v;
                h = offset + (one - two) / span;
            }
            else h = offset + (one - two);
            h /= 6f;
            if (h < 0f) h += 1f;
        }

        public static Color operator +(Color x, Color y) => new Color(x.r + y.r, x.g + y.g, x.b + y.b, x.a + y.a);
        public static Color operator -(Color x, Color y) => new Color(x.r - y.r, x.g - y.g, x.b - y.b, x.a - y.a);
        public static Color operator *(Color x, Color y) => new Color(x.r * y.r, x.g * y.g, x.b * y.b, x.a * y.a);
        public static Color operator *(Color x, float k) => new Color(x.r * k, x.g * k, x.b * k, x.a * k);
        public static Color operator *(float k, Color x) => new Color(x.r * k, x.g * k, x.b * k, x.a * k);
        public static Color operator /(Color x, float k) => new Color(x.r / k, x.g / k, x.b / k, x.a / k);
        public static bool operator ==(Color x, Color y) => (Vector4)x == (Vector4)y;
        public static bool operator !=(Color x, Color y) => !(x == y);

        public static implicit operator Color(U.Color c) => Unsafe.BitCast<U.Color, Color>(c);
        public static implicit operator U.Color(Color c) => Unsafe.BitCast<Color, U.Color>(c);
        public static implicit operator Vector4(Color c) => new Vector4(c.r, c.g, c.b, c.a);
        public static implicit operator Color(Vector4 v) => new Color(v.x, v.y, v.z, v.w);
        public static implicit operator U.Vector4(Color c) => Unsafe.BitCast<Color, U.Vector4>(c);
        public static implicit operator U.Color32(Color c) => (Color32)c;

        public readonly bool Equals(Color o) => r == o.r && g == o.g && b == o.b && a == o.a;
        public override readonly bool Equals(object o) => o is Color c && Equals(c);
        public override readonly int GetHashCode() => HashCode.Combine(r, g, b, a);
        public override readonly string ToString() => string.Format(CultureInfo.InvariantCulture, "RGBA({0:F3}, {1:F3}, {2:F3}, {3:F3})", r, g, b, a);
    }

    [StructLayout(LayoutKind.Sequential, Size = 4)]
    public struct Color32 : IEquatable<Color32>
    {
        public byte r, g, b, a;

        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }

        private static byte Byte(float v) => (byte)MathF.Round(Mathf.Clamp01(v) * 255f);

        public static implicit operator Color32(Color c) => new Color32(Byte(c.r), Byte(c.g), Byte(c.b), Byte(c.a));
        public static implicit operator Color(Color32 c) => new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
        public static implicit operator Color32(U.Color32 c) => Unsafe.BitCast<U.Color32, Color32>(c);
        public static implicit operator U.Color32(Color32 c) => Unsafe.BitCast<Color32, U.Color32>(c);
        public static implicit operator Color32(U.Color c) => (Color)c;
        public static implicit operator U.Color(Color32 c) => (Color)c;

        public readonly bool Equals(Color32 o) => r == o.r && g == o.g && b == o.b && a == o.a;
        public override readonly bool Equals(object o) => o is Color32 c && Equals(c);
        public override readonly int GetHashCode() => r | g << 8 | b << 16 | a << 24;
        public override readonly string ToString() => $"RGBA({r}, {g}, {b}, {a})";
    }
}
