using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Render;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.Fun
{
    internal sealed class KillGhost
    {
        private const int Most = 8;
        private const int LastSolid = 2500;

        private static readonly List<KillGhost> _all = new List<KillGhost>();
        private static readonly Il2CppSystem.Collections.Generic.List<Renderer> _body = new Il2CppSystem.Collections.Generic.List<Renderer>();
        private static readonly List<Renderer> _hands = new List<Renderer>(), _use = new List<Renderer>();
        private static readonly List<Material> _mats = new List<Material>();
        private static readonly HashSet<IntPtr> _seen = new HashSet<IntPtr>(), _groups = new HashSet<IntPtr>(), _other = new HashSet<IntPtr>();
        private static readonly Dictionary<IntPtr, Transform> _bones = new Dictionary<IntPtr, Transform>();
        private static bool _light, _ready;
        private static Shader _dustShader, _shellShader;
        private static MaterialPropertyBlock _block;

        private struct Part { public Renderer R; public int Subs; }

        private readonly List<Part> _parts = new List<Part>();
        private GameObject _root;
        private Material _dust, _shell;
        private Vector3 _middle;
        private float _age, _life, _size;

        public static int Count => _all.Count;

        public static void Add(Player who, bool dust, bool shell, Color tint, float amount, float size, float life)
        {
            _dustShader ??= BlissAssets.Get<Shader>("ghostdust");
            _shellShader ??= BlissAssets.Get<Shader>("ghostshell");
            if (_dustShader == null || _shellShader == null || (!dust && !shell)) return;

            Collect(who, light: !shell);
            if (_use.Count == 0) return;
            while (_all.Count >= Most) Remove(0);
            var g = new KillGhost { _life = life, _size = size, _root = new GameObject("Bliss.Ghost") };
            _all.Add(g);
            try { g.Build(who, dust, shell, tint, amount); }
            finally { _use.Clear(); _bones.Clear(); }
        }

        public static void Prepare(Player who)
        {
            if (_ready) return;
            _ready = true;
            int before = _all.Count;
            Add(who, true, true, Color.white, 1f, 1f, 1f);
            if (_all.Count > before) Remove(_all.Count - 1);
        }

        // Meshes

        private static void Collect(Player who, bool light)
        {
            _light = light;
            _use.Clear(); _seen.Clear(); _groups.Clear(); _other.Clear(); _body.Clear();
            who.PlayerBody.GetRenderersNonAlloc(_body);
            for (int i = 0; i < _body.Count; i++) Consider(_body[i]);
            var gun = who.HandsController?.ControllerGameObject;
            if (gun != null)
            {
                Bridge.Find(gun, false, _hands);
                foreach (var r in _hands) Consider(r);
            }
            _use.RemoveAll(r => _other.Contains(r.Pointer));
        }

        private static void Consider(Renderer r)
        {
            if (r == null || !_seen.Add(r.Pointer)) return;
            if (!(r is SkinnedMeshRenderer) && !(r is MeshRenderer)) return;
            if (!r.enabled || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly || !r.gameObject.activeInHierarchy) return;

            if (r.bounds.extents.sqrMagnitude < 0.0012f || !Solid(r)) return;

            var g = r.GetComponentInParent<LODGroup>();
            if (g != null && _groups.Add(g.Pointer)) Sort(g);
            _use.Add(r);
        }

        private static bool Solid(Renderer r)
        {
            Bridge.Materials(r, _mats);
            foreach (var m in _mats) if (m != null && m.renderQueue <= LastSolid) return true;
            return false;
        }

        private static void Sort(LODGroup g)
        {
            var levels = g.GetLODs();
            int keep = 0;
            for (int i = 0; i < levels.Length; i++)
            {
                if (_light ? !Drawn(levels[i].renderers) : !InView(levels[i].renderers)) continue;
                keep = i;
                if (!_light) break;
            }
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < levels.Length; i++)
                {
                    if ((i == keep) != (pass == 1) || levels[i].renderers == null) continue;
                    foreach (var r in levels[i].renderers)
                    {
                        if (r == null) continue;
                        if (pass == 0) _other.Add(r.Pointer); else _other.Remove(r.Pointer);
                    }
                }
        }

        private static bool InView(Il2CppReferenceArray<Renderer> all)
        {
            if (all != null)
                foreach (var r in all) if (r != null && r.isVisible) return true;
            return false;
        }

        private static bool Drawn(Il2CppReferenceArray<Renderer> all)
        {
            if (all != null)
                foreach (var r in all) if (r != null && r.enabled && r.gameObject.activeInHierarchy) return true;
            return false;
        }

        // Copy

        private void Build(Player who, bool dust, bool shell, Color tint, float amount)
        {
            float foot = who.Position.y, tall = Mathf.Max(0.4f, who.PlayerBones.Head.position.y + 0.2f - foot);
            _middle = new Vector3(who.Position.x, foot + tall * 0.5f, who.Position.z);

            _dust = Make(_dustShader, tint, foot, tall);
            _dust.SetVector("_Middle", new Vector4(_middle.x, _middle.y, _middle.z, 0f));
            _dust.SetFloat("_Amount", amount);
            _dust.SetFloat("_Size", _size);
            _dust.SetFloat("_Edge", dust ? 0f : 1f);
            if (shell)
            {
                _shell = Make(_shellShader, tint, foot, tall);
                _shell.SetFloat("_Glow", 0.45f * amount);
            }

            _block ??= new MaterialPropertyBlock();
            for (int i = 0; i < _use.Count; i++) Copy(_use[i], i);
            Animate();
        }

        private static Material Make(Shader shader, Color tint, float foot, float tall)
        {
            var m = new Material(shader) { name = "Bliss.Ghost", hideFlags = HideFlags.DontSave };
            m.SetColor("_Color", tint);
            m.SetFloat("_Foot", foot);
            m.SetFloat("_Tall", tall);
            return m;
        }

        private void Copy(Renderer from, int seed)
        {
            var skin = from as SkinnedMeshRenderer;
            var mesh = skin != null ? skin.sharedMesh : from.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null || mesh.vertexCount == 0) return;

            var go = new GameObject("Part");
            Place(go.transform, from.transform);
            Renderer to;
            if (skin != null)
            {
                var s = go.AddComponent<SkinnedMeshRenderer>();
                s.sharedMesh = mesh;
                s.bones = Freeze(skin.bones);
                if (skin.rootBone != null) s.rootBone = Freeze(skin.rootBone);
                s.localBounds = skin.localBounds;
                s.quality = skin.quality;
                s.skinnedMotionVectors = false;
                to = s;
            }
            else
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                to = go.AddComponent<MeshRenderer>();
            }

            int subs = mesh.subMeshCount;
            var mats = new Material[subs];
            for (int i = 0; i < subs; i++) mats[i] = _dust;
            to.sharedMaterials = mats;
            to.shadowCastingMode = ShadowCastingMode.Off;
            to.receiveShadows = false;
            to.lightProbeUsage = LightProbeUsage.Off;
            to.reflectionProbeUsage = ReflectionProbeUsage.Off;
            to.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            to.allowOcclusionWhenDynamic = false;
            _block.SetFloat("_Seed", seed * 97 + 13);
            to.SetPropertyBlock(_block);
            _parts.Add(new Part { R = to, Subs = subs });
        }

        private Il2CppReferenceArray<Transform> Freeze(Il2CppReferenceArray<Transform> bones)
        {
            var still = new Transform[bones.Length];
            for (int i = 0; i < still.Length; i++) if (bones[i] != null) still[i] = Freeze(bones[i]);
            return still;
        }

        private Transform Freeze(Transform bone)
        {
            if (_bones.TryGetValue(bone.Pointer, out var t)) return t;
            t = new GameObject("Bone").transform;
            Place(t, bone);
            _bones[bone.Pointer] = t;
            return t;
        }

        private void Place(Transform t, Transform like)
        {
            t.SetParent(_root.transform, false);
            t.SetPositionAndRotation(like.position, like.rotation);
            t.localScale = like.lossyScale;
        }

        // Drawing

        private static readonly int DustRT = Shader.PropertyToID("_BlissGhostDust"), ShapeRT = Shader.PropertyToID("_BlissGhostShape");
        private static readonly int LineWidth = Shader.PropertyToID("_BlissGhostLine"), Cover = Shader.PropertyToID("_BlissGhostCover");
        private static readonly ScreenPasses.Layer _draw = (cmd, cam, dst, w, h) => Draw(cmd, cam, dst, w, h, 1f);
        private static readonly ScreenPasses.Layer _drawScope = (cmd, cam, dst, w, h) => Draw(cmd, cam, dst, w, h, 0.35f);

        private static void Draw(CommandBuffer cmd, Camera cam, RenderTargetIdentifier dst, int w, int h, float cover)
        {
            KillGhost outlined = null, last = null;
            float near = float.MaxValue;
            Vector3 eye = cam.transform.position;
            foreach (var g in _all)
            {
                if (!g.Visible()) continue;
                last = g;
                if (g._shell != null) outlined = g;
                near = Mathf.Min(near, (g._middle - eye).magnitude);
            }
            if (last == null) return;

            CameraGlobals.Write(cmd, cam, w, h);
            if (outlined != null)
            {
                float pixel = 2f * Mathf.Max(near, 0.3f) / (h * cam.nonJitteredProjectionMatrix.m11);
                cmd.SetGlobalFloat(LineWidth, Mathf.Clamp(0.006f / pixel, Mathf.Max(h / 1500f, 0.6f), h / 540f) * Mathf.Sqrt(outlined._size));
                cmd.GetTemporaryRT(ShapeRT, w, h, 24, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
                cmd.SetRenderTarget(ShapeRT);
                cmd.ClearRenderTarget(true, true, Color.clear);
                foreach (var g in _all) if (g._shell != null) g.Record(cmd, g._shell);
                cmd.Blit(ShapeRT, dst, outlined._shell, 1);
                cmd.ReleaseTemporaryRT(ShapeRT);
            }

            cmd.GetTemporaryRT(DustRT, w, h, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf);
            cmd.SetRenderTarget(DustRT);
            cmd.ClearRenderTarget(false, true, Color.clear);
            foreach (var g in _all) g.Record(cmd, g._dust);
            cmd.SetGlobalFloat(Cover, cover);
            cmd.Blit(DustRT, dst, last._dust, 1);
            cmd.ReleaseTemporaryRT(DustRT);
        }

        private bool Visible()
        {
            foreach (var p in _parts) if (p.R != null && p.R.isVisible) return true;
            return false;
        }

        private void Record(CommandBuffer cmd, Material m)
        {
            foreach (var p in _parts)
                if (p.R != null && p.R.isVisible)
                    for (int i = 0; i < p.Subs; i++) cmd.DrawRenderer(p.R, m, i, 0);
        }

        // Life

        public static void Tick()
        {
            for (int i = _all.Count - 1; i >= 0; i--)
            {
                var g = _all[i];
                g._age += Time.deltaTime;
                if (g._root == null || g._age >= g._life) Remove(i);
                else g.Animate();
            }
            if (_all.Count == 0) return;
            ScreenPasses.Main.Set(ScreenPasses.Ghosts, _draw);
            ScreenPasses.Scope.Set(ScreenPasses.Ghosts, _drawScope);
        }

        private void Animate()
        {
            Set(_dust); Set(_shell);
        }

        private void Set(Material m)
        {
            if (m == null) return;
            m.SetFloat("_Age", _age);
            m.SetFloat("_Life", _life);
        }

        public static void Clear()
        {
            while (_all.Count > 0) Remove(_all.Count - 1);
        }

        private static void Remove(int i)
        {
            var g = _all[i];
            _all.RemoveAt(i);
            if (g._root != null) UnityEngine.Object.Destroy(g._root);
            if (g._dust != null) UnityEngine.Object.Destroy(g._dust);
            if (g._shell != null) UnityEngine.Object.Destroy(g._shell);
        }
    }
}
