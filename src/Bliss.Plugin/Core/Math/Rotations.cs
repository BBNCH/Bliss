using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using U = UnityEngine;

namespace Bliss
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Quaternion : IEquatable<Quaternion>
    {
        public float x, y, z, w;

        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }

        public static Quaternion identity => new Quaternion(0f, 0f, 0f, 1f);

        public readonly Vector3 eulerAngles => ((U.Quaternion)this).eulerAngles;

        public readonly Quaternion normalized
        {
            get
            {
                float m = MathF.Sqrt(Dot(this, this));
                return m < Mathf.Epsilon ? identity : new Quaternion(x / m, y / m, z / m, w / m);
            }
        }

        public static float Dot(Quaternion a, Quaternion b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

        public static Quaternion Inverse(Quaternion q)
        {
            float n = Dot(q, q);
            return n < Mathf.Epsilon ? q : new Quaternion(-q.x / n, -q.y / n, -q.z / n, q.w / n);
        }

        public static float Angle(Quaternion a, Quaternion b)
        {
            float d = Mathf.Min(Mathf.Abs(Dot(a, b)), 1f);
            return d > 0.999999f ? 0f : MathF.Acos(d) * 2f * Mathf.Rad2Deg;
        }

        public static Quaternion AngleAxis(float degrees, Vector3 axis)
        {
            float m = axis.magnitude;
            if (m < 1E-06f) return identity;
            float half = degrees * Mathf.Deg2Rad * 0.5f, s = MathF.Sin(half) / m;
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, MathF.Cos(half));
        }

        public static Quaternion Euler(Vector3 e) => Euler(e.x, e.y, e.z);

        // Order is z x y
        public static Quaternion Euler(float ex, float ey, float ez)
        {
            float hx = ex * Mathf.Deg2Rad * 0.5f, hy = ey * Mathf.Deg2Rad * 0.5f, hz = ez * Mathf.Deg2Rad * 0.5f;
            float sx = MathF.Sin(hx), cx = MathF.Cos(hx), sy = MathF.Sin(hy), cy = MathF.Cos(hy), sz = MathF.Sin(hz), cz = MathF.Cos(hz);
            return new Quaternion(
                sx * cy * cz + cx * sy * sz,
                cx * sy * cz - sx * cy * sz,
                cx * cy * sz - sx * sy * cz,
                cx * cy * cz + sx * sy * sz);
        }

        public static Quaternion LookRotation(Vector3 forward) => U.Quaternion.LookRotation(forward, Vector3.up);
        public static Quaternion LookRotation(Vector3 forward, Vector3 up) => U.Quaternion.LookRotation(forward, up);
        public static Quaternion FromToRotation(Vector3 from, Vector3 to) => U.Quaternion.FromToRotation(from, to);
        public static Quaternion Slerp(Quaternion a, Quaternion b, float t) => U.Quaternion.Slerp(a, b, t);

        public static Quaternion operator *(Quaternion a, Quaternion b) => new Quaternion(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
        public static Quaternion operator *(U.Quaternion a, Quaternion b) => (Quaternion)a * b;
        public static Quaternion operator *(Quaternion a, U.Quaternion b) => a * (Quaternion)b;

        public static Vector3 operator *(Quaternion q, Vector3 v)
        {
            float x2 = q.x * 2f, y2 = q.y * 2f, z2 = q.z * 2f;
            float xx = q.x * x2, yy = q.y * y2, zz = q.z * z2, xy = q.x * y2, xz = q.x * z2, yz = q.y * z2;
            float wx = q.w * x2, wy = q.w * y2, wz = q.w * z2;
            return new Vector3(
                (1f - (yy + zz)) * v.x + (xy - wz) * v.y + (xz + wy) * v.z,
                (xy + wz) * v.x + (1f - (xx + zz)) * v.y + (yz - wx) * v.z,
                (xz - wy) * v.x + (yz + wx) * v.y + (1f - (xx + yy)) * v.z);
        }
        public static Vector3 operator *(Quaternion q, U.Vector3 v) => q * (Vector3)v;

        public static bool operator ==(Quaternion a, Quaternion b) => Dot(a, b) > 0.999999f;
        public static bool operator !=(Quaternion a, Quaternion b) => !(a == b);

        public static implicit operator Quaternion(U.Quaternion q) => Unsafe.BitCast<U.Quaternion, Quaternion>(q);
        public static implicit operator U.Quaternion(Quaternion q) => Unsafe.BitCast<Quaternion, U.Quaternion>(q);

        public readonly bool Equals(Quaternion o) => x == o.x && y == o.y && z == o.z && w == o.w;
        public override readonly bool Equals(object o) => o is Quaternion q && Equals(q);
        public override readonly int GetHashCode() => HashCode.Combine(x, y, z, w);
        public override readonly string ToString() => new Vector4(x, y, z, w).ToString("F5");
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Matrix4x4 : IEquatable<Matrix4x4>
    {
        public float m00, m10, m20, m30;
        public float m01, m11, m21, m31;
        public float m02, m12, m22, m32;
        public float m03, m13, m23, m33;

        public static Matrix4x4 identity => new Matrix4x4 { m00 = 1f, m11 = 1f, m22 = 1f, m33 = 1f };

        public float this[int row, int column]
        {
            readonly get => this[row + column * 4];
            set => this[row + column * 4] = value;
        }

        public float this[int i]
        {
            readonly get
            {
                if ((uint)i > 15) throw new IndexOutOfRangeException();
                return Unsafe.Add(ref Unsafe.AsRef(in m00), i);
            }
            set
            {
                if ((uint)i > 15) throw new IndexOutOfRangeException();
                Unsafe.Add(ref Unsafe.AsRef(in m00), i) = value;
            }
        }

        public readonly Vector4 GetColumn(int c) => new Vector4(this[0, c], this[1, c], this[2, c], this[3, c]);
        public readonly Vector4 GetRow(int r) => new Vector4(this[r, 0], this[r, 1], this[r, 2], this[r, 3]);

        public readonly Matrix4x4 inverse => ((U.Matrix4x4)this).inverse;
        public readonly Quaternion rotation => ((U.Matrix4x4)this).rotation;
        public readonly Vector3 lossyScale => ((U.Matrix4x4)this).lossyScale;

        public readonly Matrix4x4 transpose => new Matrix4x4
        {
            m00 = m00, m01 = m10, m02 = m20, m03 = m30,
            m10 = m01, m11 = m11, m12 = m21, m13 = m31,
            m20 = m02, m21 = m12, m22 = m22, m23 = m32,
            m30 = m03, m31 = m13, m32 = m23, m33 = m33,
        };

        public readonly Vector3 MultiplyPoint(Vector3 p)
        {
            float w = 1f / (m30 * p.x + m31 * p.y + m32 * p.z + m33);
            return MultiplyPoint3x4(p) * w;
        }

        public readonly Vector3 MultiplyPoint3x4(Vector3 p) => new Vector3(
            m00 * p.x + m01 * p.y + m02 * p.z + m03,
            m10 * p.x + m11 * p.y + m12 * p.z + m13,
            m20 * p.x + m21 * p.y + m22 * p.z + m23);

        public readonly Vector3 MultiplyVector(Vector3 v) => new Vector3(
            m00 * v.x + m01 * v.y + m02 * v.z,
            m10 * v.x + m11 * v.y + m12 * v.z,
            m20 * v.x + m21 * v.y + m22 * v.z);

        public static Matrix4x4 Scale(Vector3 s) => new Matrix4x4 { m00 = s.x, m11 = s.y, m22 = s.z, m33 = 1f };

        public static Matrix4x4 Translate(Vector3 t)
        {
            var m = identity;
            m.m03 = t.x; m.m13 = t.y; m.m23 = t.z;
            return m;
        }

        public static Matrix4x4 Rotate(Quaternion q) => TRS(default, q, Vector3.one);

        public static Matrix4x4 TRS(Vector3 t, Quaternion q, Vector3 s)
        {
            Vector3 x = q * new Vector3(s.x, 0f, 0f), y = q * new Vector3(0f, s.y, 0f), z = q * new Vector3(0f, 0f, s.z);
            return new Matrix4x4
            {
                m00 = x.x, m10 = x.y, m20 = x.z,
                m01 = y.x, m11 = y.y, m21 = y.z,
                m02 = z.x, m12 = z.y, m22 = z.z,
                m03 = t.x, m13 = t.y, m23 = t.z, m33 = 1f,
            };
        }

        public static Vector4 operator *(Matrix4x4 m, Vector4 v) => new Vector4(
            m.m00 * v.x + m.m01 * v.y + m.m02 * v.z + m.m03 * v.w,
            m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13 * v.w,
            m.m20 * v.x + m.m21 * v.y + m.m22 * v.z + m.m23 * v.w,
            m.m30 * v.x + m.m31 * v.y + m.m32 * v.z + m.m33 * v.w);

        public static Matrix4x4 operator *(Matrix4x4 a, Matrix4x4 b)
        {
            Matrix4x4 r = default;
            for (int c = 0; c < 4; c++)
            {
                Vector4 v = a * b.GetColumn(c);
                r[0, c] = v.x; r[1, c] = v.y; r[2, c] = v.z; r[3, c] = v.w;
            }
            return r;
        }
        public static Matrix4x4 operator *(U.Matrix4x4 a, Matrix4x4 b) => (Matrix4x4)a * b;
        public static Matrix4x4 operator *(Matrix4x4 a, U.Matrix4x4 b) => a * (Matrix4x4)b;

        public static bool operator ==(Matrix4x4 a, Matrix4x4 b) =>
            a.GetColumn(0) == b.GetColumn(0) && a.GetColumn(1) == b.GetColumn(1) && a.GetColumn(2) == b.GetColumn(2) && a.GetColumn(3) == b.GetColumn(3);
        public static bool operator !=(Matrix4x4 a, Matrix4x4 b) => !(a == b);

        public static implicit operator Matrix4x4(U.Matrix4x4 m) => Unsafe.BitCast<U.Matrix4x4, Matrix4x4>(m);
        public static implicit operator U.Matrix4x4(Matrix4x4 m) => Unsafe.BitCast<Matrix4x4, U.Matrix4x4>(m);

        public readonly bool Equals(Matrix4x4 o) =>
            GetColumn(0).Equals(o.GetColumn(0)) && GetColumn(1).Equals(o.GetColumn(1)) && GetColumn(2).Equals(o.GetColumn(2)) && GetColumn(3).Equals(o.GetColumn(3));
        public override readonly bool Equals(object o) => o is Matrix4x4 m && Equals(m);
        public override readonly int GetHashCode() => HashCode.Combine(GetColumn(0), GetColumn(1), GetColumn(2), GetColumn(3));
    }
}
