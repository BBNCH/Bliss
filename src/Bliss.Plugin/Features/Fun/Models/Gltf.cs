using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Bliss.Core;

namespace Bliss.Features.Fun.Models
{
    internal sealed class GltfNode
    {
        public string Name = "";
        public int Parent = -1;
        public int[] Children = Array.Empty<int>();
        public float[] T = { 0f, 0f, 0f };
        public float[] R = { 0f, 0f, 0f, 1f };
        public float[] S = { 1f, 1f, 1f };
        public int Mesh = -1, Skin = -1;
        public JObject Bliss;
    }

    internal sealed class GltfMesh
    {
        public string Name = "";
        public int VertexCount;
        public float[] Positions, Normals, Uvs;
        public int[] Joints;
        public float[] Weights;
        public readonly List<int[]> Triangles = new List<int[]>();
        public readonly List<int> Materials = new List<int>();
    }

    internal sealed class GltfSkin
    {
        public int[] Joints;
        public float[] InverseBind;
    }

    internal sealed class GltfMaterial
    {
        public string Name = "";
        public float[] BaseColor = { 1f, 1f, 1f, 1f };
        public float[] Emissive = { 0f, 0f, 0f };
        public int BaseTex = -1, NormalTex = -1, MrTex = -1, OcclusionTex = -1, EmissiveTex = -1;
        public float Metallic = 1f, Roughness = 1f, NormalScale = 1f, Cutoff = 0.5f;
        public string AlphaMode = "OPAQUE";
        public bool DoubleSided;
        public JObject Bliss;
    }

    internal sealed class GltfModel
    {
        public string Path = "";
        public readonly List<GltfNode> Nodes = new List<GltfNode>();
        public readonly List<int> Roots = new List<int>();
        public readonly List<GltfMesh> Meshes = new List<GltfMesh>();
        public readonly List<GltfSkin> Skins = new List<GltfSkin>();
        public readonly List<GltfMaterial> Materials = new List<GltfMaterial>();
        public readonly List<int> TextureImages = new List<int>();
        public readonly List<byte[]> Images = new List<byte[]>();
        public readonly List<string> ImageNames = new List<string>();

        public int ImageOf(int texture) => texture >= 0 && texture < TextureImages.Count ? TextureImages[texture] : -1;

        public static bool FirstPerson(GltfMesh m) => m.Name.StartsWith("firstperson.", StringComparison.OrdinalIgnoreCase);

        public static bool Skipped(GltfMesh m) => !FirstPerson(m) && m.Name.IndexOf("firstperson", StringComparison.OrdinalIgnoreCase) >= 0;

        public float[] NodeWeights()
        {
            var w = new float[Nodes.Count];
            foreach (var n in Nodes)
            {
                if (n.Mesh < 0 || n.Skin < 0) continue;
                var m = Meshes[n.Mesh];
                if (FirstPerson(m) || Skipped(m) || m.Joints == null) continue;
                var joints = Skins[n.Skin].Joints;
                for (int i = 0; i < m.Joints.Length; i++)
                {
                    int j = m.Joints[i];
                    if (j >= 0 && j < joints.Length) w[joints[j]] += m.Weights[i];
                }
            }
            return w;
        }

        public int Depth(int node)
        {
            int d = 0;
            for (int p = Nodes[node].Parent; p >= 0; p = Nodes[p].Parent) d++;
            return d;
        }

        public static GltfModel Load(string path)
        {
            var bytes = File.ReadAllBytes(path);
            JObject json;
            byte[] glbBin = null;
            if (bytes.Length >= 12 && bytes[0] == 'g' && bytes[1] == 'l' && bytes[2] == 'T' && bytes[3] == 'F')
            {
                int off = 12;
                json = null;
                while (off + 8 <= bytes.Length)
                {
                    int len = BitConverter.ToInt32(bytes, off);
                    uint type = BitConverter.ToUInt32(bytes, off + 4);
                    off += 8;
                    if (type == 0x4E4F534A) json = JObject.Parse(Encoding.UTF8.GetString(bytes, off, len));
                    else if (type == 0x004E4942) { glbBin = new byte[len]; Buffer.BlockCopy(bytes, off, glbBin, 0, len); }
                    off += len;
                }
                if (json == null) throw new InvalidDataException("No JSON chunk");
            }
            else json = JObject.Parse(Encoding.UTF8.GetString(bytes));

            var model = new GltfModel { Path = path };
            new Reader(model, json, glbBin, System.IO.Path.GetDirectoryName(path)).Read();
            return model;
        }

        private sealed class Reader
        {
            private readonly GltfModel _m;
            private readonly JObject _j;
            private readonly string _dir;
            private readonly List<byte[]> _buffers = new List<byte[]>();
            private readonly JArray _views, _accessors;

            public Reader(GltfModel m, JObject j, byte[] glbBin, string dir)
            {
                _m = m; _j = j; _dir = dir ?? "";
                _views = j["bufferViews"] as JArray ?? new JArray();
                _accessors = j["accessors"] as JArray ?? new JArray();
                if (j["buffers"] is JArray buffers)
                    for (int i = 0; i < buffers.Count; i++)
                    {
                        string uri = (string)buffers[i]["uri"];
                        _buffers.Add(uri == null ? glbBin : Fetch(uri));
                    }
            }

            private byte[] Fetch(string uri)
            {
                if (uri.StartsWith("data:", StringComparison.Ordinal))
                {
                    int comma = uri.IndexOf(',');
                    return Convert.FromBase64String(uri.Substring(comma + 1));
                }
                return File.ReadAllBytes(System.IO.Path.Combine(_dir, Uri.UnescapeDataString(uri)));
            }

            // No compression
            private static readonly string[] Unreadable =
            {
                "KHR_draco_mesh_compression", "EXT_meshopt_compression", "KHR_meshopt_compression", "KHR_texture_basisu", "EXT_texture_webp", "EXT_texture_avif",
            };

            public void Read()
            {
                if (_j["extensionsRequired"] is JArray required)
                    foreach (var e in required)
                        if (Array.IndexOf(Unreadable, (string)e) >= 0)
                            throw new InvalidDataException($"the file uses {(string)e}, export it again without mesh or texture compression");
                ReadNodes();
                if (_j["meshes"] is JArray meshes) foreach (JObject mesh in meshes) _m.Meshes.Add(ReadMesh(mesh));
                if (_j["skins"] is JArray skins)
                    foreach (JObject s in skins)
                    {
                        var joints = s["joints"].ToObject<int[]>();
                        float[] ibm = s["inverseBindMatrices"] != null ? Floats((int)s["inverseBindMatrices"], 16) : null;
                        if (ibm == null)
                        {
                            ibm = new float[joints.Length * 16];
                            for (int i = 0; i < joints.Length; i++) { ibm[i * 16] = ibm[i * 16 + 5] = ibm[i * 16 + 10] = ibm[i * 16 + 15] = 1f; }
                        }
                        _m.Skins.Add(new GltfSkin { Joints = joints, InverseBind = ibm });
                    }
                if (_j["materials"] is JArray mats) foreach (JObject mat in mats) _m.Materials.Add(ReadMaterial(mat));
                if (_j["textures"] is JArray texs) foreach (JObject t in texs) _m.TextureImages.Add(t["source"] != null ? (int)t["source"] : -1);
                if (_j["images"] is JArray imgs)
                    foreach (JObject img in imgs)
                    {
                        byte[] data = null;
                        try
                        {
                            if (img["bufferView"] != null) data = View((int)img["bufferView"]);
                            else if (img["uri"] != null) data = Fetch((string)img["uri"]);
                        }
                        catch (Exception) { data = null; }
                        _m.Images.Add(data);
                        _m.ImageNames.Add((string)img["uri"] ?? (string)img["name"] ?? "image");
                    }
            }

            private void ReadNodes()
            {
                if (!(_j["nodes"] is JArray nodes)) return;
                foreach (JObject n in nodes)
                {
                    var node = new GltfNode { Name = (string)n["name"] ?? "" };
                    if (n["children"] is JArray ch) node.Children = ch.ToObject<int[]>();
                    if (n["mesh"] != null) node.Mesh = (int)n["mesh"];
                    if (n["skin"] != null) node.Skin = (int)n["skin"];
                    node.Bliss = n["extras"]?["bliss"] as JObject;
                    if (n["matrix"] is JArray mat) Decompose(mat.ToObject<float[]>(), node);
                    else
                    {
                        if (n["translation"] is JArray t) node.T = t.ToObject<float[]>();
                        if (n["rotation"] is JArray r) node.R = r.ToObject<float[]>();
                        if (n["scale"] is JArray s) node.S = s.ToObject<float[]>();
                    }
                    _m.Nodes.Add(node);
                }
                for (int i = 0; i < _m.Nodes.Count; i++)
                    foreach (int c in _m.Nodes[i].Children) if (c >= 0 && c < _m.Nodes.Count) _m.Nodes[c].Parent = i;

                var scenes = _j["scenes"] as JArray;
                int scene = _j["scene"] != null ? (int)_j["scene"] : 0;
                if (scenes != null && scene < scenes.Count && scenes[scene]["nodes"] is JArray roots) _m.Roots.AddRange(roots.ToObject<int[]>());
                else for (int i = 0; i < _m.Nodes.Count; i++) if (_m.Nodes[i].Parent < 0) _m.Roots.Add(i);
            }

            private static void Decompose(float[] m, GltfNode node)
            {
                node.T = new[] { m[12], m[13], m[14] };
                float sx = Len(m[0], m[1], m[2]), sy = Len(m[4], m[5], m[6]), sz = Len(m[8], m[9], m[10]);
                node.S = new[] { sx, sy, sz };
                if (sx < 1e-8f || sy < 1e-8f || sz < 1e-8f) return;
                float r00 = m[0] / sx, r10 = m[1] / sx, r20 = m[2] / sx;
                float r01 = m[4] / sy, r11 = m[5] / sy, r21 = m[6] / sy;
                float r02 = m[8] / sz, r12 = m[9] / sz, r22 = m[10] / sz;
                float tr = r00 + r11 + r22, x, y, z, w;
                if (tr > 0f) { float s = (float)Math.Sqrt(tr + 1f) * 2f; w = 0.25f * s; x = (r21 - r12) / s; y = (r02 - r20) / s; z = (r10 - r01) / s; }
                else if (r00 > r11 && r00 > r22) { float s = (float)Math.Sqrt(1f + r00 - r11 - r22) * 2f; w = (r21 - r12) / s; x = 0.25f * s; y = (r01 + r10) / s; z = (r02 + r20) / s; }
                else if (r11 > r22) { float s = (float)Math.Sqrt(1f + r11 - r00 - r22) * 2f; w = (r02 - r20) / s; x = (r01 + r10) / s; y = 0.25f * s; z = (r12 + r21) / s; }
                else { float s = (float)Math.Sqrt(1f + r22 - r00 - r11) * 2f; w = (r10 - r01) / s; x = (r02 + r20) / s; y = (r12 + r21) / s; z = 0.25f * s; }
                node.R = new[] { x, y, z, w };
            }

            private static float Len(float a, float b, float c) => (float)Math.Sqrt(a * a + b * b + c * c);

            private GltfMesh ReadMesh(JObject mesh)
            {
                var m = new GltfMesh { Name = (string)mesh["name"] ?? "" };
                var prims = mesh["primitives"] as JArray ?? new JArray();
                var pos = new List<float>(); var nrm = new List<float>(); var uv = new List<float>();
                var joints = new List<int>(); var weights = new List<float>();
                bool anyNormals = true, anyUv = false, anySkin = false;
                foreach (JObject p in prims)
                {
                    int mode = p["mode"] != null ? (int)p["mode"] : 4;
                    var attr = p["attributes"] as JObject;
                    if (mode != 4 || attr?["POSITION"] == null) continue;
                    int baseVertex = pos.Count / 3;
                    var P = Floats((int)attr["POSITION"], 3);
                    int count = P.Length / 3;
                    pos.AddRange(P);
                    if (attr["NORMAL"] != null) nrm.AddRange(Floats((int)attr["NORMAL"], 3)); else { anyNormals = false; nrm.AddRange(new float[count * 3]); }
                    if (attr["TEXCOORD_0"] != null) { uv.AddRange(Floats((int)attr["TEXCOORD_0"], 2)); anyUv = true; } else uv.AddRange(new float[count * 2]);
                    if (attr["JOINTS_0"] != null && attr["WEIGHTS_0"] != null)
                    {
                        joints.AddRange(Ints((int)attr["JOINTS_0"], 4));
                        weights.AddRange(Floats((int)attr["WEIGHTS_0"], 4));
                        anySkin = true;
                    }
                    else { joints.AddRange(new int[count * 4]); var w = new float[count * 4]; for (int i = 0; i < count; i++) w[i * 4] = 1f; weights.AddRange(w); }

                    int[] idx = p["indices"] != null ? Ints((int)p["indices"], 1) : Sequence(count);
                    for (int i = 0; i < idx.Length; i++) idx[i] += baseVertex;
                    m.Triangles.Add(idx);
                    m.Materials.Add(p["material"] != null ? (int)p["material"] : -1);
                }
                m.VertexCount = pos.Count / 3;
                m.Positions = pos.ToArray();
                m.Normals = anyNormals ? nrm.ToArray() : null;
                m.Uvs = anyUv ? uv.ToArray() : null;
                if (anySkin) { m.Joints = joints.ToArray(); m.Weights = weights.ToArray(); }
                return m;
            }

            private static int[] Sequence(int n) { var a = new int[n]; for (int i = 0; i < n; i++) a[i] = i; return a; }

            private GltfMaterial ReadMaterial(JObject j)
            {
                var m = new GltfMaterial { Name = (string)j["name"] ?? "" };
                if (j["pbrMetallicRoughness"] is JObject pbr)
                {
                    if (pbr["baseColorFactor"] is JArray bc) m.BaseColor = bc.ToObject<float[]>();
                    m.BaseTex = Tex(pbr["baseColorTexture"]);
                    m.MrTex = Tex(pbr["metallicRoughnessTexture"]);
                    if (pbr["metallicFactor"] != null) m.Metallic = (float)pbr["metallicFactor"];
                    if (pbr["roughnessFactor"] != null) m.Roughness = (float)pbr["roughnessFactor"];
                }
                m.NormalTex = Tex(j["normalTexture"]);
                if (j["normalTexture"]?["scale"] != null) m.NormalScale = (float)j["normalTexture"]["scale"];
                m.OcclusionTex = Tex(j["occlusionTexture"]);
                m.EmissiveTex = Tex(j["emissiveTexture"]);
                if (j["emissiveFactor"] is JArray ef) m.Emissive = ef.ToObject<float[]>();
                if (j["alphaMode"] != null) m.AlphaMode = (string)j["alphaMode"];
                if (j["alphaCutoff"] != null) m.Cutoff = (float)j["alphaCutoff"];
                if (j["doubleSided"] != null) m.DoubleSided = (bool)j["doubleSided"];
                m.Bliss = j["extras"]?["bliss"] as JObject;
                return m;
            }

            private static int Tex(JToken t) => t is JObject o && o["index"] != null ? (int)o["index"] : -1;

            private byte[] View(int view)
            {
                var v = (JObject)_views[view];
                var buf = _buffers[(int)v["buffer"]];
                int off = v["byteOffset"] != null ? (int)v["byteOffset"] : 0;
                int len = (int)v["byteLength"];
                var data = new byte[len];
                Buffer.BlockCopy(buf, off, data, 0, len);
                return data;
            }

            private static int Components(string type)
            {
                switch (type)
                {
                    case "SCALAR": return 1;
                    case "VEC2": return 2;
                    case "VEC3": return 3;
                    case "VEC4": return 4;
                    case "MAT4": return 16;
                    default: throw new InvalidDataException("Accessor type " + type);
                }
            }

            private static int Size(int componentType)
            {
                switch (componentType)
                {
                    case 5120: case 5121: return 1;
                    case 5122: case 5123: return 2;
                    case 5125: case 5126: return 4;
                    default: throw new InvalidDataException("Component type " + componentType);
                }
            }

            private double[] Raw(int index, int expected)
            {
                var a = (JObject)_accessors[index];
                int count = (int)a["count"], comps = Components((string)a["type"]), ct = (int)a["componentType"];
                if (comps != expected) throw new InvalidDataException($"Accessor {index} has {comps} components, expected {expected}");
                bool norm = a["normalized"] != null && (bool)a["normalized"];
                var outp = new double[count * comps];
                if (a["sparse"] != null) throw new InvalidDataException("Sparse accessors are not supported");
                if (a["bufferView"] == null) return outp;
                var v = (JObject)_views[(int)a["bufferView"]];
                var buf = _buffers[(int)v["buffer"]];
                int size = Size(ct);
                int stride = v["byteStride"] != null ? (int)v["byteStride"] : size * comps;
                int start = (v["byteOffset"] != null ? (int)v["byteOffset"] : 0) + (a["byteOffset"] != null ? (int)a["byteOffset"] : 0);
                for (int i = 0; i < count; i++)
                {
                    int p = start + i * stride;
                    for (int c = 0; c < comps; c++, p += size)
                    {
                        double x;
                        switch (ct)
                        {
                            case 5120: x = (sbyte)buf[p]; if (norm) x = Math.Max(x / 127.0, -1.0); break;
                            case 5121: x = buf[p]; if (norm) x /= 255.0; break;
                            case 5122: x = BitConverter.ToInt16(buf, p); if (norm) x = Math.Max(x / 32767.0, -1.0); break;
                            case 5123: x = BitConverter.ToUInt16(buf, p); if (norm) x /= 65535.0; break;
                            case 5125: x = BitConverter.ToUInt32(buf, p); break;
                            default: x = BitConverter.ToSingle(buf, p); break;
                        }
                        outp[i * comps + c] = x;
                    }
                }
                return outp;
            }

            private float[] Floats(int index, int comps)
            {
                var r = Raw(index, comps);
                var f = new float[r.Length];
                for (int i = 0; i < r.Length; i++) f[i] = (float)r[i];
                return f;
            }

            private int[] Ints(int index, int comps)
            {
                var r = Raw(index, comps);
                var n = new int[r.Length];
                for (int i = 0; i < r.Length; i++) n[i] = (int)r[i];
                return n;
            }
        }
    }
}
