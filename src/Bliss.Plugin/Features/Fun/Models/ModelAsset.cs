using System;
using System.Collections.Generic;
using System.Linq;
using Bliss.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Bliss.Features.Fun.Models
{
    internal sealed class ModelAsset : IDisposable
    {
        public readonly GltfModel Data;
        public readonly string Path;
        public string[] Names;
        public int[] Parents;
        public float[] Weights;
        public Matrix4x4?[] Bind;
        public readonly List<int> Drawn = new List<int>();
        public readonly List<int> FirstPerson = new List<int>();
        public bool Sways;
        public bool Ready { get; private set; }
        public float Glow = 1f;
        public string Error;

        private readonly List<Object> _owned = new List<Object>();
        private Texture2D[] _images;
        private bool[] _linear, _mask;
        private Material[] _materials;
        private Material _fallback;
        private Shader _opaque;
        private int _step = -1;

        private static readonly int ID_Color = Shader.PropertyToID("_Color");
        private static readonly int ID_MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int ID_BumpMap = Shader.PropertyToID("_BumpMap");
        private static readonly int ID_BumpScale = Shader.PropertyToID("_BumpScale");
        private static readonly int ID_MRTex = Shader.PropertyToID("_MRTex");
        private static readonly int ID_Metallic = Shader.PropertyToID("_Metallic");
        private static readonly int ID_Roughness = Shader.PropertyToID("_Roughness");
        private static readonly int ID_Occlusion = Shader.PropertyToID("_OcclusionMap");
        private static readonly int ID_EmissionMap = Shader.PropertyToID("_EmissionMap");
        private static readonly int ID_EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly int ID_EmissionMask = Shader.PropertyToID("_EmissionMask");
        private static readonly int ID_Cutoff = Shader.PropertyToID("_Cutoff");
        private static readonly int ID_Cull = Shader.PropertyToID("_Cull");
        private static readonly int ID_Scroll = Shader.PropertyToID("_Scroll");
        private static readonly int ID_Boost = Shader.PropertyToID("_Boost");
        private static readonly int ID_DstBlend = Shader.PropertyToID("_DstBlend");
        private static readonly int ID_Pan12 = Shader.PropertyToID("_Pan12");
        private static readonly int ID_Pan3 = Shader.PropertyToID("_Pan3");
        private static readonly int[] ID_Mask = { Shader.PropertyToID("_Mask1"), Shader.PropertyToID("_Mask2"), Shader.PropertyToID("_Mask3") };

        public ModelAsset(GltfModel data, string path) { Data = data; Path = path; }

        public bool Step()
        {
            if (Ready || Error != null) return false;
            try
            {
                if (_step < 0) { BuildSkeleton(); PlanImages(); _step = 0; return true; }
                while (_step < _images.Length && Data.Images[_step] == null) _step++;
                if (_step < _images.Length) { LoadImage(_step++); return true; }
                BuildMaterials();
                Data.Images.Clear();
                Ready = true;
                return false;
            }
            catch (Exception ex) { Error = ex.Message; Log.ErrorOnce("model.build", ex); return false; }
        }

        private static Vector3 V(float[] a, int i) => new Vector3(-a[i * 3], a[i * 3 + 1], a[i * 3 + 2]);
        private static Quaternion Q(float[] r) => new Quaternion(r[0], -r[1], -r[2], r[3]);

        private static Matrix4x4 M(float[] a, int o)
        {
            var m = new Matrix4x4();
            for (int c = 0; c < 4; c++)
                for (int r = 0; r < 4; r++)
                    m[r, c] = a[o + c * 4 + r] * ((r == 0) != (c == 0) ? -1f : 1f);
            return m;
        }

        internal static Vector3 Pos(float[] a, int i) => V(a, i);
        internal static Quaternion Rot(float[] r) => Q(r);
        internal static Matrix4x4 Mat(float[] a, int o) => M(a, o);

        public Material MaterialOf(int mesh, int prim)
        {
            var src = Data.Meshes[mesh];
            int m = prim < src.Materials.Count ? src.Materials[prim] : -1;
            if (_materials != null && m >= 0 && m < _materials.Length) return _materials[m];
            return _fallback ?? (_fallback = Own(new Material(_opaque ?? BlissAssets.Get<Shader>("model")) { name = "default" }));
        }

        private void BuildSkeleton()
        {
            int n = Data.Nodes.Count;
            Names = new string[n];
            Parents = new int[n];
            for (int i = 0; i < n; i++) { Names[i] = Data.Nodes[i].Name; Parents[i] = Data.Nodes[i].Parent; }
            Weights = Data.NodeWeights();
            for (int i = 0; i < n; i++)
            {
                var g = Data.Nodes[i];
                var m = g.Mesh >= 0 ? Data.Meshes[g.Mesh] : null;
                if (m != null && m.VertexCount > 0 && !GltfModel.Skipped(m)) (GltfModel.FirstPerson(m) ? FirstPerson : Drawn).Add(i);
                if (Sway.Flexible(g.Bliss?["jiggle"] as JObject)) Sways = true;
            }

            Bind = new Matrix4x4?[n];
            foreach (int i in Drawn.Concat(FirstPerson))
            {
                var g = Data.Nodes[i];
                if (g.Skin < 0) continue;
                var skin = Data.Skins[g.Skin];
                for (int j = 0; j < skin.Joints.Length; j++)
                    if (Bind[skin.Joints[j]] == null) Bind[skin.Joints[j]] = M(skin.InverseBind, j * 16).inverse;
            }
        }

        private void PlanImages()
        {
            int n = Data.Images.Count;
            _images = new Texture2D[n];
            _linear = new bool[n];
            _mask = new bool[n];
            foreach (var m in Data.Materials)
            {
                foreach (int t in new[] { m.NormalTex, m.MrTex, m.OcclusionTex }) { int i = Data.ImageOf(t); if (i >= 0) _linear[i] = true; }
                int e = Data.ImageOf(m.EmissiveTex);
                if (e >= 0 && m.Bliss?["illum"] != null) _linear[e] = true;
                else if (e >= 0) _mask[e] = true;
                if (m.Bliss?["fx"]?["masks"] is JArray masks)
                    foreach (var k in masks) { int i = Data.ImageOf((int?)k["texture"] ?? -1); if (i >= 0) _linear[i] = true; }
            }
        }

        private void LoadImage(int i)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, _linear[i]) { name = Data.ImageNames[i] };
            bool check = _mask[i];
            if (!tex.LoadImage((Il2CppStructArray<byte>)Data.Images[i], !check)) { Object.Destroy(tex); Log.Warn($"Model texture {Data.ImageNames[i]} could not be read"); return; }
            if (check)
            {
                var px = tex.GetPixels32(Math.Max(0, tex.mipmapCount - 4));
                bool grey = true;
                foreach (var p in px) if (Math.Abs(p.r - p.g) > 8 || Math.Abs(p.g - p.b) > 8) { grey = false; break; }
                _mask[i] = grey;
                tex.Apply(false, true);
            }
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Trilinear;
            tex.anisoLevel = 4;
            _images[i] = tex;
            _owned.Add(tex);
        }

        private Texture2D Image(int texture)
        {
            int i = Data.ImageOf(texture);
            return i >= 0 && i < _images.Length ? _images[i] : null;
        }

        private static Color Linear(float[] c) => new Color(c[0], c[1], c[2], c.Length > 3 ? c[3] : 1f);

        private void BuildMaterials()
        {
            var opaque = BlissAssets.Get<Shader>("model");
            var fade = BlissAssets.Get<Shader>("modelfade") ?? opaque;
            var fx = BlissAssets.Get<Shader>("modelfx");
            if (opaque == null) throw new InvalidOperationException("Model shader missing from bliss.bundle");

            var mats = new Material[Data.Materials.Count];
            for (int i = 0; i < mats.Length; i++)
            {
                var g = Data.Materials[i];
                var x = g.Bliss;
                bool additive = (bool?)(x?["fx"]?["additive"] ?? x?["additive"]) == true;
                if (fx != null && (x?["fx"] != null || additive))
                {
                    mats[i] = Own(FxMaterial(g, fx, additive));
                    continue;
                }
                var mat = new Material(g.AlphaMode == "BLEND" ? fade : opaque) { name = g.Name };
                mat.SetColor(ID_Color, Linear(g.BaseColor).gamma);
                var tex = Image(g.BaseTex); if (tex != null) mat.SetTexture(ID_MainTex, tex);
                tex = Image(g.NormalTex); if (tex != null) { mat.SetTexture(ID_BumpMap, tex); mat.SetFloat(ID_BumpScale, g.NormalScale); }
                tex = Image(g.MrTex); if (tex != null) mat.SetTexture(ID_MRTex, tex);
                mat.SetFloat(ID_Metallic, g.Metallic);
                mat.SetFloat(ID_Roughness, g.Roughness);
                tex = Image(g.OcclusionTex); if (tex != null) mat.SetTexture(ID_Occlusion, tex);
                tex = Image(g.EmissiveTex);
                if (tex != null)
                {
                    mat.SetTexture(ID_EmissionMap, tex);
                    int img = Data.ImageOf(g.EmissiveTex);
                    mat.SetFloat(ID_EmissionMask, _mask[img] ? 1f : 0f);
                }
                var glow = Linear(g.Emissive);
                if (x?["illum"] is JObject illum)
                {
                    glow *= Mathf.Clamp((float?)illum["strength"] ?? 1f, 0f, 16f) * Glow;
                    mat.SetFloat(ID_EmissionMask, Mathf.Clamp01((float?)illum["albedo"] ?? 1f));
                }
                mat.SetColor(ID_EmissionColor, glow.gamma);
                mat.SetFloat(ID_Cutoff, g.AlphaMode == "MASK" ? g.Cutoff : -1f);
                mat.SetFloat(ID_Cull, g.DoubleSided ? (float)CullMode.Off : (float)CullMode.Back);
                var scroll = Pan(x?["scroll"]);
                var glowScroll = Pan(x?["illum"]?["scroll"]);
                mat.SetVector(ID_Scroll, new Vector4(scroll.x, scroll.y, glowScroll.x, glowScroll.y));
                Tiling(mat, ID_MainTex, x?["uv"]);
                mats[i] = mat;
                _owned.Add(mat);
            }
            _materials = mats;
            _opaque = opaque;
        }

        private Material FxMaterial(GltfMaterial g, Shader shader, bool additive)
        {
            var x = g.Bliss;
            var mat = new Material(shader) { name = g.Name };
            mat.SetColor(ID_Color, Linear(g.BaseColor).gamma);
            var tex = Image(g.BaseTex); if (tex != null) mat.SetTexture(ID_MainTex, tex);
            Tiling(mat, ID_MainTex, x?["uv"]);
            var pans = new Vector2[3];
            if (x?["fx"]?["masks"] is JArray masks)
                for (int k = 0; k < masks.Count && k < 3; k++)
                {
                    var t = Image((int?)masks[k]["texture"] ?? -1);
                    if (t == null) continue;
                    mat.SetTexture(ID_Mask[k], t);
                    var sc = masks[k]["scale"] is JArray s && s.Count >= 2 ? new Vector2((float)s[0], (float)s[1]) : Vector2.one;
                    mat.SetTextureScale(ID_Mask[k], sc);
                    mat.SetTextureOffset(ID_Mask[k], new Vector2(0f, 1f - sc.y));
                    pans[k] = Pan(masks[k]["pan"]);
                }
            var scroll = Pan(x?["scroll"]);
            mat.SetVector(ID_Pan12, new Vector4(pans[0].x, pans[0].y, pans[1].x, pans[1].y));
            mat.SetVector(ID_Pan3, new Vector4(pans[2].x, pans[2].y, scroll.x, scroll.y));
            mat.SetFloat(ID_Boost, Mathf.Clamp((float?)x?["fx"]?["boost"] ?? 1f, 0f, 16f));
            mat.SetFloat(ID_DstBlend, additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat(ID_Cull, g.DoubleSided ? (float)CullMode.Off : (float)CullMode.Back);
            return mat;
        }

        private static Vector2 Pan(JToken t) =>
            t is JArray a && a.Count >= 2 ? new Vector2((float)a[0], -(float)a[1]) : Vector2.zero;

        private static void Tiling(Material mat, int id, JToken t)
        {
            if (!(t is JArray a) || a.Count < 4) return;
            float su = (float)a[0], sv = (float)a[1], ou = (float)a[2], ov = (float)a[3];
            mat.SetTextureScale(id, new Vector2(su, sv));
            mat.SetTextureOffset(id, new Vector2(ou, 1f - sv - ov));
        }

        private Material Own(Material m) { _owned.Add(m); return m; }

        public void Dispose()
        {
            foreach (var o in _owned) if (o != null) Object.Destroy(o);
            _owned.Clear();
        }
    }
}
