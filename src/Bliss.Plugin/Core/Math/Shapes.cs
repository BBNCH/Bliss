using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using U = UnityEngine;

namespace Bliss
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect : IEquatable<Rect>
    {
        public float x, y, width, height;

        public Rect(float x, float y, float width, float height) { this.x = x; this.y = y; this.width = width; this.height = height; }
        public Rect(Vector2 position, Vector2 size) : this(position.x, position.y, size.x, size.y) { }

        public static Rect zero => default;
        public static Rect MinMaxRect(float xMin, float yMin, float xMax, float yMax) => new Rect(xMin, yMin, xMax - xMin, yMax - yMin);

        public float xMin { readonly get => x; set { float r = xMax; x = value; width = r - value; } }
        public float yMin { readonly get => y; set { float t = yMax; y = value; height = t - value; } }
        public float xMax { readonly get => x + width; set => width = value - x; }
        public float yMax { readonly get => y + height; set => height = value - y; }

        public Vector2 position { readonly get => new Vector2(x, y); set { x = value.x; y = value.y; } }
        public Vector2 size { readonly get => new Vector2(width, height); set { width = value.x; height = value.y; } }
        public Vector2 center
        {
            readonly get => new Vector2(x + width / 2f, y + height / 2f);
            set { x = value.x - width / 2f; y = value.y - height / 2f; }
        }
        public readonly Vector2 min => new Vector2(x, y);
        public readonly Vector2 max => new Vector2(xMax, yMax);

        public readonly bool Contains(Vector2 p) => p.x >= x && p.x < xMax && p.y >= y && p.y < yMax;
        public readonly bool Overlaps(Rect o) => o.xMax > x && o.x < xMax && o.yMax > y && o.y < yMax;

        public static bool operator ==(Rect a, Rect b) => a.Equals(b);
        public static bool operator !=(Rect a, Rect b) => !a.Equals(b);

        public static implicit operator Rect(U.Rect r) => Unsafe.BitCast<U.Rect, Rect>(r);
        public static implicit operator U.Rect(Rect r) => Unsafe.BitCast<Rect, U.Rect>(r);

        public readonly bool Equals(Rect o) => x == o.x && y == o.y && width == o.width && height == o.height;
        public override readonly bool Equals(object o) => o is Rect r && Equals(r);
        public override readonly int GetHashCode() => HashCode.Combine(x, y, width, height);
        public override readonly string ToString() => string.Format(CultureInfo.InvariantCulture, "(x:{0:F2}, y:{1:F2}, width:{2:F2}, height:{3:F2})", x, y, width, height);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Bounds : IEquatable<Bounds>
    {
        public Vector3 center, extents;

        public Bounds(Vector3 center, Vector3 size) { this.center = center; extents = size * 0.5f; }

        public Vector3 size { readonly get => extents * 2f; set => extents = value * 0.5f; }
        public Vector3 min { readonly get => center - extents; set => SetMinMax(value, max); }
        public Vector3 max { readonly get => center + extents; set => SetMinMax(min, value); }

        public void SetMinMax(Vector3 min, Vector3 max)
        {
            extents = (max - min) * 0.5f;
            center = min + extents;
        }

        public void Encapsulate(Vector3 p) => SetMinMax(Vector3.Min(min, p), Vector3.Max(max, p));
        public void Encapsulate(Bounds b) { Encapsulate(b.center - b.extents); Encapsulate(b.center + b.extents); }
        public void Expand(float amount) => extents += new Vector3(amount, amount, amount) * 0.5f;
        public void Expand(Vector3 amount) => extents += amount * 0.5f;

        public readonly bool Contains(Vector3 p)
        {
            Vector3 d = p - center;
            return Mathf.Abs(d.x) <= extents.x && Mathf.Abs(d.y) <= extents.y && Mathf.Abs(d.z) <= extents.z;
        }

        public static implicit operator Bounds(U.Bounds b) => Unsafe.BitCast<U.Bounds, Bounds>(b);
        public static implicit operator U.Bounds(Bounds b) => Unsafe.BitCast<Bounds, U.Bounds>(b);

        public readonly bool Equals(Bounds o) => center.Equals(o.center) && extents.Equals(o.extents);
        public override readonly bool Equals(object o) => o is Bounds b && Equals(b);
        public override readonly int GetHashCode() => HashCode.Combine(center, extents);
    }
}
