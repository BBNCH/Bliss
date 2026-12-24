using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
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

        public static void Pixels<T>(this Texture2DArray t, T[] data, int slice) where T : unmanaged
        {
            fixed (T* p = data) t.SetPixelDataImpl((IntPtr)p, 0, slice, sizeof(T), data.Length, 0);
        }

        private static void Channel<T>(Mesh m, VertexAttribute channel, VertexAttributeFormat format, int size, ReadOnlySpan<T> data) where T : unmanaged
        {
            fixed (T* p = data) m.SetSizedNativeArrayForChannel(channel, format, size, (IntPtr)p, data.Length, 0, data.Length, MeshUpdateFlags.Default);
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
            fixed (int* p = i) m.SetIndicesNativeArrayImpl(submesh, MeshTopology.Triangles, IndexFormat.UInt32, (IntPtr)p, 0, i.Length, bounds, 0, 0);
        }

        public static void Triangles(this Mesh m, List<int> i) => m.Triangles(CollectionsMarshal.AsSpan(i));
    }
}
