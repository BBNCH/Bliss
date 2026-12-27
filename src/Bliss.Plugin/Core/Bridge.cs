using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Bindings;
using UnityEngine.Rendering;
using U = UnityEngine;

namespace Bliss.Core
{
    internal static unsafe class Bridge
    {
        public static void Find<T>(Component root, bool inactive, List<T> into) where T : Component
        {
            into.Clear();
            foreach (var c in root.GetComponentsInChildren<T>(inactive)) into.Add(c);
        }

        public static void Find<T>(GameObject root, bool inactive, List<T> into) where T : Component =>
            Find(root.transform, inactive, into);

        public static void Materials(Renderer r, List<Material> into)
        {
            into.Clear();
            foreach (var m in r.sharedMaterials) into.Add(m);
        }

        public static bool Same(object a, object b) =>
            ReferenceEquals(a, b) || (a is Il2CppObjectBase x && b is Il2CppObjectBase y && x.Pointer == y.Pointer);

        public static Il2CppStructArray<TTo> Copy<TFrom, TTo>(ReadOnlySpan<TFrom> from) where TFrom : unmanaged where TTo : unmanaged
        {
            var to = new Il2CppStructArray<TTo>(from.Length);
            MemoryMarshal.Cast<TFrom, TTo>(from).CopyTo(to.AsSpan());
            return to;
        }

        public static Il2CppStructArray<U.Vector2> ToGame(this Vector2[] a) => Copy<Vector2, U.Vector2>(a);
        public static Il2CppStructArray<U.Vector3> ToGame(this Vector3[] a) => Copy<Vector3, U.Vector3>(a);
        public static Il2CppStructArray<U.Vector4> ToGame(this Vector4[] a) => Copy<Vector4, U.Vector4>(a);
        public static Il2CppStructArray<U.Color32> ToGame(this Color32[] a) => Copy<Color32, U.Color32>(a);
        public static Il2CppStructArray<U.Matrix4x4> ToGame(this Matrix4x4[] a) => Copy<Matrix4x4, U.Matrix4x4>(a);

        public static Matrix4x4[] FromGame(this Il2CppStructArray<U.Matrix4x4> a) => MemoryMarshal.Cast<U.Matrix4x4, Matrix4x4>(a.AsSpan()).ToArray();

        public static bool Box(Renderer r, out Bounds box)
        {
            var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
            box = mesh != null ? mesh.bounds : default;
            return mesh != null;
        }

        public static Bounds Box(SkinnedMeshRenderer r)
        {
            var root = r.rootBone;
            Matrix4x4 m = (root != null ? root : r.transform).worldToLocalMatrix;
            Bounds world = r.bounds;
            Vector3 e = world.extents;
            var half = new Vector3(
                Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z,
                Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z,
                Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z);
            return new Bounds(m.MultiplyPoint3x4(world.center), half * 2f);
        }

        private static IntPtr Native(U.Object o)
        {
            IntPtr p = o.m_CachedPtr;
            if (p == IntPtr.Zero) throw new ObjectDisposedException(o.GetType().Name);
            return p;
        }

        // Keep this order
        private struct Raw { public void* Begin; public int Length; }

        public static void Pixels<T>(this Texture2D t, T[] data) where T : unmanaged =>
            data.AsSpan().CopyTo(new Span<T>((void*)t.GetWritableImageData(0), data.Length));

        private static void Channel<T>(Mesh m, VertexAttribute channel, VertexAttributeFormat format, int size, ReadOnlySpan<T> data) where T : unmanaged
        {
            fixed (T* p = data)
            {
                var raw = new Raw { Begin = p, Length = data.Length * sizeof(T) };
                Mesh.SetArrayForChannelImpl_Injected(Native(m), channel, format, size, ref *(ManagedSpanWrapper*)&raw, data.Length, 0, data.Length, MeshUpdateFlags.Default);
            }
        }

        public static void Vertices(this Mesh m, ReadOnlySpan<Vector3> v) => Channel(m, VertexAttribute.Position, VertexAttributeFormat.Float32, 3, v);
        public static void Vertices(this Mesh m, List<Vector3> v) => m.Vertices(CollectionsMarshal.AsSpan(v));
        public static void Normals(this Mesh m, ReadOnlySpan<Vector3> v) => Channel(m, VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, v);
        public static void Tangents(this Mesh m, ReadOnlySpan<Vector4> v) => Channel(m, VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4, v);
        public static void Colors(this Mesh m, ReadOnlySpan<Color32> c) => Channel(m, VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4, c);
        public static void Colors(this Mesh m, List<Color32> c) => m.Colors(CollectionsMarshal.AsSpan(c));
        public static void Uvs(this Mesh m, ReadOnlySpan<Vector2> v) => Channel(m, VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, v);
        public static void Uvs(this Mesh m, List<Vector2> v) => m.Uvs(CollectionsMarshal.AsSpan(v));

        public static void Triangles(this Mesh m, ReadOnlySpan<int> i, int submesh = 0, bool bounds = false)
        {
            fixed (int* p = i)
            {
                var raw = new Raw { Begin = p, Length = i.Length * sizeof(int) };
                Mesh.SetIndicesImpl_Injected(Native(m), submesh, MeshTopology.Triangles, IndexFormat.UInt32, ref *(ManagedSpanWrapper*)&raw, 0, i.Length, bounds, 0, 0);
            }
        }

        public static void Triangles(this Mesh m, List<int> i) => m.Triangles(CollectionsMarshal.AsSpan(i));
    }
}
