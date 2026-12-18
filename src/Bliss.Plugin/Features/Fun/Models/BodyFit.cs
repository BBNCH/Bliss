using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.Fun.Models
{
    internal sealed class BodyFit : IDisposable
    {
        public sealed class Part
        {
            public Mesh Mesh;
            public Transform[] Bones;
            public Material[] Materials;
            public Matrix4x4[] Poses;
            public Transform Root;
            public Bounds Bounds;
            public int Triangles;
        }

        public static bool Readable { get; set; }

        public Part Whole, Upper, Legs, Head, Arms, Empty;
        public int Mapped, Named;
        public string ModelMap = "", EftMap = "", Note = "";
        public readonly Transform[] HandBone = new Transform[2];
        public readonly Vector3[] HandPoint = new Vector3[2];
        public Sway Sway;

        private readonly ModelAsset _a;
        private readonly List<Mesh> _owned = new List<Mesh>();

        private int _n;
        private int[] _order;
        private Matrix4x4[] _world, _fit, _fitN;
        private Transform[] _to;
        private bool[] _headNode, _armNode, _legNode;
        private readonly bool[][] _fingerNode = new bool[2][];
        private bool[] _foreNode;
        private int[] _leader;
        private Matrix4x4[] _pose;
        private bool _twin;
        private bool[] _swing;
        private float _size = 1f;
        private float _thick = 1f;
        private readonly List<GameObject> _made = new List<GameObject>();
        private readonly HashSet<Transform> _madeSet = new HashSet<Transform>();

        private readonly List<Transform> _eBones = new List<Transform>();
        private readonly Dictionary<Transform, int> _eIndex = new Dictionary<Transform, int>();
        private int[] _eParents;
        private Dictionary<Transform, Matrix4x4> _bind;
        private Transform _eHips;
        private readonly Dictionary<string, Transform> _eByName = new Dictionary<string, Transform>();
        private float _meter = 1f;

        private Vector3[] _pos, _nrm;
        private Vector2[] _uv;
        private bool _hasUv, _needNormals;
        private int[] _vn; private float[] _vw;
        private Transform[] _vt; private float[] _vtw;
        private bool[] _vHead, _vArm, _vLeg, _vFp, _vFore;
        private readonly int[] _fpFingers = new int[2];
        private sealed class Twist { public Transform[] Bones; public float[] At; public Vector3 Start, Run; }
        private readonly List<Twist> _twists = new List<Twist>();
        private readonly Transform[] _st = new Transform[8];
        private readonly float[] _sw = new float[8];
        private readonly List<int[]> _tris = new List<int[]>();
        private readonly List<Material> _mats = new List<Material>();

        private BodyFit(ModelAsset a) { _a = a; }

        public static BodyFit Build(ModelAsset a, IEnumerable<KeyValuePair<string, Transform>> skeleton, List<SkinnedMeshRenderer> body,
            List<SkinnedMeshRenderer> hands, out string error, float size = 1f)
        {
            var f = new BodyFit(a) { _thick = Mathf.Clamp(size, 0.1f, 4f) };
            try { if (f.Make(skeleton, body, hands, out error)) return f; }
            catch (Exception ex) { error = ex.Message; Core.Log.ErrorOnce("model.fit", ex); }
            f.Dispose();
            return null;
        }

        public void Dispose()
        {
            foreach (var m in _owned) if (m != null) UnityEngine.Object.Destroy(m);
            _owned.Clear();
            foreach (var g in _made)
                if (g != null) { if (Application.isPlaying) UnityEngine.Object.Destroy(g); else UnityEngine.Object.DestroyImmediate(g); }
            _made.Clear();
            _madeSet.Clear();
            Sway = null;
        }

        private bool Make(IEnumerable<KeyValuePair<string, Transform>> skeleton, List<SkinnedMeshRenderer> body, List<SkinnedMeshRenderer> hands, out string error)
        {
            error = null;

            var eNames = new List<string>();
            void AddBone(Transform t)
            {
                if (t == null || _eIndex.ContainsKey(t)) return;
                _eIndex[t] = _eBones.Count;
                _eBones.Add(t);
                eNames.Add(t.name);
            }
            if (skeleton != null) foreach (var kv in skeleton) AddBone(kv.Value);
            foreach (var smr in body) foreach (var b in smr.bones) AddBone(b);
            _eParents = new int[_eBones.Count];
            for (int i = 0; i < _eBones.Count; i++)
            {
                _eParents[i] = -1;
                for (var p = _eBones[i].parent; p != null; p = p.parent)
                    if (_eIndex.TryGetValue(p, out int pi)) { _eParents[i] = pi; break; }
            }
            var eWeights = new float[_eBones.Count];
            foreach (var smr in body)
                foreach (var b in smr.bones)
                    if (b != null && _eIndex.TryGetValue(b, out int bi)) eWeights[bi] = 1f;
            var ec = BoneChoice.Choose(eNames, _eParents, eWeights);
            EftMap = ec.Describe(eNames);
            for (int s = 0; s < 2; s++) Anchor(ec, s);

            _bind = EftBind(body);
            if (_bind.Count == 0) { error = "player bind pose unreadable"; return false; }
            foreach (var smr in body) foreach (var b in smr.bones) if (HasE(b) && !_eByName.ContainsKey(Key(b.name))) _eByName[Key(b.name)] = b;
            Transform ET(int slot) => ec.Slot[slot] >= 0 && _bind.ContainsKey(_eBones[ec.Slot[slot]]) ? _eBones[ec.Slot[slot]] : null;
            _eHips = ET(BoneMap.Hips);
            if (_eHips == null) { error = "player hips not found"; return false; }

            var mc = BoneChoice.Choose(_a.Names, _a.Parents, _a.Weights);
            ModelMap = mc.Describe(_a.Names);
            if (mc.Slot[BoneMap.Hips] < 0) { error = "no hips bone found"; return false; }

            Nodes();
            _swing = Swinging();
            Fit(mc, ec, ET);
            if (Mapped == 0) { error = "no bones matched"; return false; }
            if (!Gather(out error)) return false;

            bool H(int a, int b, int c) => _vHead[a] || _vHead[b] || _vHead[c];
            bool L(int a, int b, int c) => _vLeg[a] && _vLeg[b] && _vLeg[c];
            var id = Matrix4x4.identity;
            Whole = MakePart("body", (a, b, c) => !_vFp[a] && !H(a, b, c), null, id, _bind, _eHips);
            if (Whole == null) { error = "model has no body"; return false; }
            Head = MakePart("head", (a, b, c) => !_vFp[a] && H(a, b, c), null, id, _bind, _eHips);
            Legs = MakePart("legs", (a, b, c) => !_vFp[a] && !H(a, b, c) && L(a, b, c), null, id, _bind, _eHips);
            Upper = Legs == null ? Whole : MakePart("upper", (a, b, c) => !_vFp[a] && !H(a, b, c) && !L(a, b, c), null, id, _bind, _eHips);
            Empty = new Part { Mesh = Own(new Mesh { name = "Bliss empty", bindposes = Whole.Poses }), Bones = Whole.Bones, Poses = Whole.Poses, Materials = new Material[0], Root = Whole.Root, Bounds = Whole.Bounds };
            if (hands != null && hands.Count > 0) MakeArms(hands);
            return true;
        }

        private Mesh Own(Mesh m) { _owned.Add(m); return m; }

        private void Anchor(BoneChoice ec, int side)
        {
            int h = ec.Slot[BoneMap.Limb(side, BoneMap.Hand)];
            if (h < 0) return;
            var hand = _eBones[h];
            Vector3 Knuckle(int f) { var c = ec.Fingers[side * 5 + f]; return c != null && c.Length > 0 ? _eBones[c[0]].position : hand.position; }
            Vector3 middle = Knuckle(2), index = Knuckle(1), pinky = Knuckle(4);
            Vector3 centre = Vector3.Lerp(hand.position, middle, 0.5f);
            Vector3 n = Vector3.Cross(middle - hand.position, pinky - index);
            if (side == 1) n = -n;
            float len = (middle - hand.position).magnitude;
            if (n.sqrMagnitude > 1e-10f) centre += n.normalized * Mathf.Max(0.02f, len * 0.35f);
            HandBone[side] = hand;
            HandPoint[side] = hand.InverseTransformPoint(centre);
        }

        public string Describe()
        {
            string T(Part p) => p == null ? "none" : p.Triangles.ToString();
            string named = Named > 0 ? $", {Named} bones on the game's own by name" : "";
            int twists = 0;
            foreach (var t in _twists) twists += t.Bones.Length - 1;
            return $"body {T(Whole)} tris (upper {T(Upper)}, legs {T(Legs)}), head {T(Head)}, arms {T(Arms)}, {Sway?.Count ?? 0} swaying bones, {twists} twist bones{named}";
        }

        // Model nodes

        private void Nodes()
        {
            var g = _a.Data.Nodes;
            _n = g.Count;
            var depth = new int[_n];
            for (int i = 0; i < _n; i++) for (int p = _a.Parents[i]; p >= 0; p = _a.Parents[p]) depth[i]++;
            _order = new int[_n];
            for (int i = 0; i < _n; i++) _order[i] = i;
            Array.Sort(_order, (x, y) => depth[x].CompareTo(depth[y]));

            var rest = new Matrix4x4[_n];
            _world = new Matrix4x4[_n];
            foreach (int i in _order)
            {
                var local = Matrix4x4.TRS(new Vector3(-g[i].T[0], g[i].T[1], g[i].T[2]), ModelAsset.Rot(g[i].R), new Vector3(g[i].S[0], g[i].S[1], g[i].S[2]));
                int p = _a.Parents[i];
                rest[i] = p >= 0 ? rest[p] * local : local;
                if (_a.Bind[i] is Matrix4x4 b) _world[i] = b;
                else _world[i] = p >= 0 ? _world[p] * rest[p].inverse * rest[i] : rest[i];
            }
        }

        private Vector3 J(int i) => _world[i].GetColumn(3);
        private Vector3 P(int i) => _pose[i].GetColumn(3);
        private Vector3 E(Transform t) => _bind[t].GetColumn(3);
        private bool HasE(Transform t) => t != null && _bind.ContainsKey(t);
        private Transform EB(int index) => index >= 0 && HasE(_eBones[index]) ? _eBones[index] : null;

        // Fit

        private void Fit(BoneChoice mc, BoneChoice ec, Func<int, Transform> ET)
        {
            int n = _n;
            int M(int slot) => mc.Slot[slot];
            int mHips = M(BoneMap.Hips);
            int mHead = M(BoneMap.Head) >= 0 ? M(BoneMap.Head) : M(BoneMap.Neck);
            var eHead = ET(BoneMap.Head) ?? ET(BoneMap.Neck);

            int mL = M(BoneMap.Limb(0, BoneMap.UpperLeg)), mR = M(BoneMap.Limb(1, BoneMap.UpperLeg));
            Transform eL = ET(BoneMap.Limb(0, BoneMap.UpperLeg)), eR = ET(BoneMap.Limb(1, BoneMap.UpperLeg));
            var fm = mL >= 0 && mR >= 0 && mHead >= 0 ? Facing(J(mL), J(mR), J(mHead), J(mHips)) : Quaternion.identity;
            var fe = eL != null && eR != null && eHead != null ? Facing(E(eL), E(eR), E(eHead), E(_eHips)) : Quaternion.identity;
            float lm = Length(mHead >= 0 ? J(mHead) : (Vector3?)null, J(mHips),
                Opt(M(BoneMap.Limb(0, BoneMap.UpperLeg))), Opt(M(BoneMap.Limb(0, BoneMap.LowerLeg))), Opt(M(BoneMap.Limb(0, BoneMap.Foot))));
            float le = Length(eHead != null ? E(eHead) : (Vector3?)null, E(_eHips),
                OptE(ET(BoneMap.Limb(0, BoneMap.UpperLeg))), OptE(ET(BoneMap.Limb(0, BoneMap.LowerLeg))), OptE(ET(BoneMap.Limb(0, BoneMap.Foot))));
            float scale = (lm > 1e-6f && le > 1e-6f ? le / lm : 1f) * _thick;
            if (le > 1e-6f) _meter = le / 1.5f;
            var sim = Matrix4x4.TRS(E(_eHips), fe * Quaternion.Inverse(fm), Vector3.one * scale) * Matrix4x4.Translate(-J(mHips));

            var tgt = new Vector3[n];
            var has = new bool[n];
            var nxt = new int[n];
            var eb = new Transform[n];
            for (int i = 0; i < n; i++) nxt[i] = -1;
            void Pair(int m, Transform e)
            {
                if (m < 0 || !HasE(e) || has[m]) return;
                has[m] = true; tgt[m] = E(e); eb[m] = e;
            }
            for (int s = 0; s < BoneMap.FingerBase; s++) if (s != BoneMap.Spine) Pair(M(s), ET(s));
            for (int f = 0; f < 10; f++)
                if (mc.Fingers[f] != null && ec.Fingers[f] != null)
                    for (int j = 0; j < mc.Fingers[f].Length && j < ec.Fingers[f].Length; j++) Pair(mc.Fingers[f][j], EB(ec.Fingers[f][j]));

            int mTop = M(BoneMap.Neck) >= 0 ? M(BoneMap.Neck) : M(BoneMap.Head);
            var eTop = ET(BoneMap.Neck) ?? ET(BoneMap.Head);
            var eSpine = new List<Transform>();
            foreach (int k in ec.SpineChain) if (EB(k) != null) eSpine.Add(EB(k));
            if (mTop >= 0 && eTop != null && mc.SpineChain.Count > 0 && eSpine.Count > 0)
            {
                var mp = new List<Vector3> { J(mHips) };
                foreach (int k in mc.SpineChain) mp.Add(J(k));
                mp.Add(J(mTop));
                var ep = new List<Vector3> { E(_eHips) };
                foreach (var t in eSpine) ep.Add(E(t));
                ep.Add(E(eTop));
                float[] mcum = Cumulative(mp), ecum = Cumulative(ep);
                float mT = mcum[mcum.Length - 1], eT = ecum[ecum.Length - 1];
                if (mT > 1e-6f && eT > 1e-6f)
                    for (int i = 0; i < mc.SpineChain.Count; i++)
                    {
                        int node = mc.SpineChain[i];
                        if (has[node]) continue;
                        float t = mcum[i + 1] / mT;
                        has[node] = true;
                        tgt[node] = Along(ep, ecum, t * eT);
                        int best = 0; float bd = float.MaxValue;
                        for (int k = 0; k < eSpine.Count; k++) { float d = Mathf.Abs(ecum[k + 1] / eT - t); if (d < bd) { bd = d; best = k; } }
                        eb[node] = eSpine[best];
                    }
            }

            void Link(int a, int b) { if (a >= 0 && b >= 0 && has[a] && has[b] && nxt[a] < 0) nxt[a] = b; }
            var back = new List<int> { mHips };
            back.AddRange(mc.SpineChain);
            if (M(BoneMap.Neck) >= 0) back.Add(M(BoneMap.Neck));
            if (M(BoneMap.Head) >= 0) back.Add(M(BoneMap.Head));
            back.RemoveAll(k => !has[k]);
            for (int i = 0; i + 1 < back.Count; i++) Link(back[i], back[i + 1]);
            int Root(int f) => mc.Fingers[f] != null && mc.Fingers[f].Length > 0 ? mc.Fingers[f][0] : -1;
            for (int s = 0; s < 2; s++)
            {
                int L(int part) => M(BoneMap.Limb(s, part));
                Link(L(BoneMap.Shoulder), L(BoneMap.UpperArm));
                Link(L(BoneMap.UpperArm), L(BoneMap.LowerArm));
                Link(L(BoneMap.LowerArm), L(BoneMap.Hand));
                foreach (int f in new[] { 2, 1, 3, 4 })
                {
                    int r = Root(s * 5 + f);
                    if (r >= 0 && has[r] && L(BoneMap.Hand) >= 0 && has[L(BoneMap.Hand)]) { Link(L(BoneMap.Hand), r); break; }
                }
                for (int f = 0; f < 5; f++)
                {
                    var ch = mc.Fingers[s * 5 + f];
                    if (ch != null) for (int j = 0; j + 1 < ch.Length; j++) Link(ch[j], ch[j + 1]);
                }
                Link(L(BoneMap.UpperLeg), L(BoneMap.LowerLeg));
                Link(L(BoneMap.LowerLeg), L(BoneMap.Foot));
                Link(L(BoneMap.Foot), L(BoneMap.Toes));
            }

            _fit = new Matrix4x4[n];
            var rot = new Quaternion[n];
            int[] hands = { M(BoneMap.Limb(0, BoneMap.Hand)), M(BoneMap.Limb(1, BoneMap.Hand)) };
            foreach (int i in _order)
            {
                if (!has[i]) continue;
                Mapped++;
                Vector3 m0 = sim.MultiplyPoint3x4(J(i));
                var r = Quaternion.identity;
                for (int p = _a.Parents[i]; p >= 0; p = _a.Parents[p]) if (has[p]) { r = rot[p]; break; }
                var k = Matrix4x4.identity;
                int c = nxt[i];
                if (c >= 0)
                {
                    Vector3 dm = sim.MultiplyPoint3x4(J(c)) - m0, de = tgt[c] - tgt[i];
                    if (dm.sqrMagnitude > 1e-12f && de.sqrMagnitude > 1e-12f)
                    {
                        r = Quaternion.FromToRotation(dm, de);
                        int side = i == hands[0] ? 0 : i == hands[1] ? 1 : -1;
                        if (side >= 0) r = Palm(mc, ec, side, sim, r, de.normalized) * r;
                        k = Stretch(dm.normalized, Mathf.Clamp(de.magnitude / dm.magnitude, 0.2f, 5f));
                    }
                }
                rot[i] = r;
                _fit[i] = Matrix4x4.Translate(tgt[i]) * Matrix4x4.Rotate(r) * k * Matrix4x4.Translate(-m0) * sim;
            }

            var eMapped = new HashSet<int>();
            for (int s = 0; s < BoneMap.FingerBase; s++) if (s != BoneMap.Spine && ec.Slot[s] >= 0) eMapped.Add(ec.Slot[s]);
            foreach (int k in ec.SpineChain) eMapped.Add(k);
            foreach (var f in ec.Fingers) if (f != null) foreach (int k in f) eMapped.Add(k);
            var limbs = new HashSet<int>();
            for (int s = 0; s < 2; s++)
                foreach (int part in new[] { BoneMap.UpperArm, BoneMap.LowerArm, BoneMap.UpperLeg, BoneMap.LowerLeg })
                    if (M(BoneMap.Limb(s, part)) >= 0) limbs.Add(M(BoneMap.Limb(s, part)));
            var leader = new int[n];
            for (int i = 0; i < n; i++) leader[i] = -1;
            foreach (var kv in mc.Followers) leader[kv.Key] = kv.Value;
            _leader = leader;
            Repose(has, lm, nxt, new[] { M(BoneMap.Limb(0, BoneMap.UpperArm)), M(BoneMap.Limb(1, BoneMap.UpperArm)) },
                new[] { M(BoneMap.Limb(0, BoneMap.LowerArm)), M(BoneMap.Limb(1, BoneMap.LowerArm)) });
            _size = _meter > 1e-6f ? scale / _meter : 1f;
            for (int s = 0; s < 2; s++)
            {
                AddTwist(ET(BoneMap.Limb(s, BoneMap.LowerArm)), ET(BoneMap.Limb(s, BoneMap.Hand)));
                AddTwist(ET(BoneMap.Limb(s, BoneMap.UpperLeg)), ET(BoneMap.Limb(s, BoneMap.LowerLeg)));
            }
            _to = new Transform[n];
            foreach (int i in _order)
            {
                var same = _eByName.TryGetValue(Key(_a.Names[i]), out var sb) ? sb : null;
                if (same != null) Named++;
                if (has[i]) { _to[i] = same ?? eb[i]; continue; }
                int l = leader[i], p = _a.Parents[i];
                if (l >= 0 && has[l]) { _fit[i] = _fit[l]; _to[i] = same ?? eb[l]; continue; }
                if (p < 0) { _fit[i] = sim; _to[i] = same ?? _eHips; continue; }
                _fit[i] = _fit[p];
                _to[i] = _to[p];
                int lp = has[p] ? p : _twin && leader[p] >= 0 && has[leader[p]] ? leader[p] : -1;
                if (lp >= 0 && nxt[lp] >= 0 && limbs.Contains(lp) && IsTwist(_a.Names[i]))
                {
                    var seg = J(nxt[lp]) - J(lp);
                    float along = seg.sqrMagnitude > 1e-12f ? Vector3.Dot(P(i) - J(lp), seg) / seg.sqrMagnitude : 0f;
                    var t = EftTwist(eb[lp], eb[nxt[lp]], along, eMapped);
                    if (t != null) _to[i] = t;
                }
                if (same != null) _to[i] = same;
                if (_swing[i]) _to[i] = Swinger(i, _to[i]);
            }

            _fitN = new Matrix4x4[n];
            for (int i = 0; i < n; i++) _fitN[i] = _fit[i].inverse.transpose;

            int headTop = M(BoneMap.Head);
            _headNode = Subtree(new[] { headTop }, leader);
            _armNode = Subtree(new[] { M(BoneMap.Limb(0, BoneMap.UpperArm)), M(BoneMap.Limb(1, BoneMap.UpperArm)) }, leader);
            for (int s = 0; s < 2; s++)
            {
                var roots = new List<int>();
                for (int f = 0; f < 5; f++) { var ch = mc.Fingers[s * 5 + f]; if (ch != null && ch.Length > 0) roots.Add(ch[0]); }
                _fingerNode[s] = Subtree(roots.ToArray(), leader);
            }
            _foreNode = Subtree(new[] { M(BoneMap.Limb(0, BoneMap.LowerArm)), M(BoneMap.Limb(1, BoneMap.LowerArm)) }, leader);

            var up = new List<int> { mc.SpineChain.Count > 0 ? mc.SpineChain[0] : M(BoneMap.Neck) >= 0 ? M(BoneMap.Neck) : headTop };
            for (int s = 0; s < 2; s++) { up.Add(M(BoneMap.Limb(s, BoneMap.Shoulder))); up.Add(M(BoneMap.Limb(s, BoneMap.UpperArm))); }
            var above = Subtree(up.ToArray(), leader);
            var low = Subtree(new[] { mHips, M(BoneMap.Limb(0, BoneMap.UpperLeg)), M(BoneMap.Limb(1, BoneMap.UpperLeg)) }, leader);
            _legNode = new bool[n];
            for (int i = 0; i < n; i++) _legNode[i] = low[i] && !above[i];
        }

        private void Repose(bool[] has, float size, int[] nxt, int[] upperArms, int[] forearms)
        {
            _pose = (Matrix4x4[])_world.Clone();
            var lead = new bool[_n];
            float far = 0f;
            for (int i = 0; i < _n; i++)
                if (_leader[i] >= 0) { lead[_leader[i]] = true; far = Mathf.Max(far, (J(i) - J(_leader[i])).magnitude); }
            _twin = size > 1e-6f && far > 0.03f * size;
            if (!_twin) return;

            var arm = new[] { Subtree(new[] { upperArms[0] }, _leader), Subtree(new[] { upperArms[1] }, _leader) };
            var girth = new float[2];
            for (int s = 0; s < 2; s++)
            {
                girth[s] = 1f;
                if (forearms[s] < 0) continue;
                for (int i = 0; i < _n; i++)
                    if (_leader[i] == forearms[s] && Segment(i, nxt, out float along, out _, out _)) { girth[s] = Mathf.Clamp(along, 0.5f, 1.5f); break; }
            }

            var moved = new bool[_n];
            foreach (int i in _order)
            {
                if (has[i] || lead[i]) continue;
                int l = _leader[i], p = _a.Parents[i];
                if (l >= 0)
                {
                    _pose[i] = _world[l];
                    int s = arm[0][i] ? 0 : arm[1][i] ? 1 : -1;
                    if (s >= 0) _pose[i] *= Resize(i, nxt, girth[s]);
                }
                else if (p >= 0 && moved[p]) _pose[i] = _pose[p] * _world[p].inverse * _world[i];
                else continue;
                moved[i] = true;
            }
        }

        private bool Segment(int i, int[] nxt, out float along, out Vector3 mine, out Vector3 theirs)
        {
            along = 1f; mine = theirs = Vector3.zero;
            int l = _leader[i], c = l >= 0 ? nxt[l] : -1;
            if (c < 0) return false;
            for (int f = 0; f < _n; f++)
            {
                if (_leader[f] != c || !Below(f, i)) continue;
                Vector3 dm = J(f) - J(i), dt = J(c) - J(l);
                if (dm.sqrMagnitude < 1e-10f || dt.sqrMagnitude < 1e-10f) return false;
                along = Mathf.Clamp(dt.magnitude / dm.magnitude, 0.3f, 3f);
                mine = _world[i].inverse.MultiplyVector(dm).normalized;
                theirs = _world[l].inverse.MultiplyVector(dt).normalized;
                return mine.sqrMagnitude > 0.5f && theirs.sqrMagnitude > 0.5f;
            }
            return false;
        }

        private bool Below(int i, int top)
        {
            for (int p = _a.Parents[i]; p >= 0; p = _a.Parents[p]) if (p == top) return true;
            return false;
        }

        private Matrix4x4 Resize(int i, int[] nxt, float girth)
        {
            var m = Matrix4x4.Scale(Vector3.one * girth);
            if (!Segment(i, nxt, out float along, out var a, out var b)) return m;
            float extra = along - girth;
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++) m[r, c] += extra * a[r] * a[c];
            return Matrix4x4.Rotate(Quaternion.FromToRotation(a, b)) * m;
        }

        private bool[] Swinging()
        {
            var d = _a.Data;
            var carry = new bool[_n];
            foreach (var list in new[] { _a.Drawn, _a.FirstPerson })
                foreach (int node in list)
                {
                    var g = d.Nodes[node];
                    var m = d.Meshes[g.Mesh];
                    if (g.Skin < 0 || m.Joints == null || m.Weights == null) continue;
                    var joints = d.Skins[g.Skin].Joints;
                    for (int k = 0; k < m.Joints.Length; k++)
                    {
                        int j = m.Joints[k];
                        if (j >= 0 && j < joints.Length && m.Weights[k] > 0f) carry[joints[j]] = true;
                    }
                }
            var swing = new bool[_n];
            for (int k = _order.Length - 1; k >= 0; k--)
            {
                int i = _order[k], p = _a.Parents[i];
                swing[i] = carry[i] && Sway.Flexible(d.Nodes[i].Bliss?["jiggle"] as JObject);
                if (p >= 0 && carry[i]) carry[p] = true;
            }
            return swing;
        }

        private Transform Swinger(int i, Transform parent)
        {
            if (parent == null || !_bind.TryGetValue(parent, out var pb)) return parent;
            var m = _fit[i] * _pose[i];
            Vector3 x = m.GetColumn(0), up = m.GetColumn(1), fwd = m.GetColumn(2);
            if (x.sqrMagnitude < 1e-12f || up.sqrMagnitude < 1e-12f || fwd.sqrMagnitude < 1e-12f) return parent;
            var rot = Quaternion.LookRotation(fwd, up);
            var local = pb.inverse * Matrix4x4.TRS(m.GetColumn(3), rot, Vector3.one);
            var go = new GameObject("Bliss.Sway." + _a.Names[i]);
            _made.Add(go);
            var t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = local.GetColumn(3);
            t.localRotation = local.rotation;
            t.localScale = local.lossyScale;
            _bind[t] = pb * Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale);
            _madeSet.Add(t);
            var axis = Quaternion.Inverse(rot) * -x.normalized;
            (Sway ?? (Sway = new Sway())).Add(t, axis, _a.Data.Nodes[i].Bliss?["jiggle"] as JObject, _size);
            return t;
        }

        private Quaternion Palm(BoneChoice mc, BoneChoice ec, int s, Matrix4x4 sim, Quaternion r, Vector3 axis)
        {
            int MR(int f) => mc.Fingers[f] != null && mc.Fingers[f].Length > 0 ? mc.Fingers[f][0] : -1;
            Transform ER(int f) => ec.Fingers[f] != null && ec.Fingers[f].Length > 0 ? EB(ec.Fingers[f][0]) : null;
            int mi = MR(s * 5 + 1), mp = MR(s * 5 + 4) >= 0 ? MR(s * 5 + 4) : MR(s * 5 + 3);
            Transform ei = ER(s * 5 + 1), ep = ER(s * 5 + 4) ?? ER(s * 5 + 3);
            if (mi < 0 || mp < 0 || ei == null || ep == null) return Quaternion.identity;
            var vm = Vector3.ProjectOnPlane(r * sim.MultiplyVector(J(mp) - J(mi)), axis);
            var ve = Vector3.ProjectOnPlane(E(ep) - E(ei), axis);
            if (vm.sqrMagnitude < 1e-12f || ve.sqrMagnitude < 1e-12f) return Quaternion.identity;
            return Quaternion.AngleAxis(Vector3.SignedAngle(vm, ve, axis), axis);
        }

        private Transform EftTwist(Transform e, Transform e1, float along, HashSet<int> mapped)
        {
            if (along < 0.02f || along > 0.98f || !_eIndex.TryGetValue(e, out int ei)) return null;
            foreach (var tw in _twists) if (tw.Bones[0] == e) return null;
            Vector3 a = E(e), seg = E(e1) - a;
            if (seg.sqrMagnitude < 1e-12f) return null;
            Transform best = null;
            float bd = 0.5f;
            for (int c = 0; c < _eBones.Count; c++)
            {
                var t = _eBones[c];
                if (_eParents[c] != ei || t == e1 || mapped.Contains(c) || !HasE(t)) continue;
                var q = E(t) - a;
                float u = Vector3.Dot(q, seg) / seg.sqrMagnitude;
                if (u < 0.02f || u > 0.98f || (q - seg * u).magnitude > 0.3f * seg.magnitude) continue;
                float d = Mathf.Abs(u - along);
                if (d < bd) { bd = d; best = t; }
            }
            return best;
        }

        private void AddTwist(Transform e, Transform end)
        {
            if (!HasE(e) || !HasE(end)) return;
            Vector3 a = E(e), run = E(end) - a;
            if (run.sqrMagnitude < 1e-10f) return;
            var mid = new List<Transform>();
            var t = Parent(end);
            for (; t != null && t != e; t = Parent(t)) mid.Insert(0, t);
            if (t != e) return;
            var bones = new List<Transform> { e };
            var at = new List<float> { 0f };
            foreach (var m in mid)
            {
                if (!HasE(m)) continue;
                float u = Vector3.Dot(E(m) - a, run) / run.sqrMagnitude;
                if (u <= at[at.Count - 1] + 0.05f || u > 0.95f) continue;
                bones.Add(m);
                at.Add(u);
            }
            if (bones.Count > 1) _twists.Add(new Twist { Bones = bones.ToArray(), At = at.ToArray(), Start = a, Run = run });
        }

        private void Spread(int o, int cnt, Vector3 p)
        {
            int m = 0;
            bool changed = false;
            void Add(Transform t, float w)
            {
                if (t == null || w <= 0f) return;
                for (int k = 0; k < m; k++) if (_st[k] == t) { _sw[k] += w; return; }
                _st[m] = t; _sw[m] = w; m++;
            }
            for (int q = 0; q < cnt; q++)
            {
                Transform t = _vt[o + q];
                float w = _vtw[o + q];
                Twist tw = null;
                foreach (var x in _twists) if (x.Bones[0] == t) { tw = x; break; }
                if (tw == null) { Add(t, w); continue; }
                float u = Vector3.Dot(p - tw.Start, tw.Run) / tw.Run.sqrMagnitude;
                int k = 0;
                while (k + 1 < tw.At.Length && u >= tw.At[k + 1]) k++;
                if (k + 1 >= tw.At.Length) { Add(tw.Bones[k], w); changed = true; continue; }
                float f = Mathf.Clamp01((u - tw.At[k]) / (tw.At[k + 1] - tw.At[k]));
                Add(tw.Bones[k], w * (1f - f));
                Add(tw.Bones[k + 1], w * f);
                changed |= f > 0f || k > 0;
            }
            if (!changed) return;
            while (m > 4)
            {
                int low = 0;
                for (int k = 1; k < m; k++) if (_sw[k] < _sw[low]) low = k;
                m--;
                _st[low] = _st[m]; _sw[low] = _sw[m];
            }
            for (int k = 0; k < 4; k++) { _vt[o + k] = k < m ? _st[k] : null; _vtw[o + k] = k < m ? _sw[k] : 0f; }
        }

        private static string Key(string name)
        {
            var sb = new System.Text.StringBuilder(name?.Length ?? 0);
            if (name != null) foreach (char c in name) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        private static bool IsTwist(string name) =>
            name.IndexOf("twist", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("roll", StringComparison.OrdinalIgnoreCase) >= 0;

        private bool[] Subtree(int[] tops, int[] leader)
        {
            var f = new bool[_n];
            for (int pass = 0; pass < 2; pass++)
                foreach (int i in _order)
                {
                    int p = _a.Parents[i];
                    if (Array.IndexOf(tops, i) >= 0 || (p >= 0 && f[p]) || (leader[i] >= 0 && f[leader[i]])) f[i] = true;
                }
            return f;
        }

        // Vertices

        private bool Gather(out string error)
        {
            error = null;
            var d = _a.Data;
            var nodes = new List<int>(_a.Drawn);
            nodes.AddRange(_a.FirstPerson);
            int total = 0;
            foreach (int node in nodes) total += d.Meshes[d.Nodes[node].Mesh].VertexCount;
            if (total == 0 || _a.Drawn.Count == 0) { error = "model has nothing to draw"; return false; }
            _pos = new Vector3[total]; _nrm = new Vector3[total]; _uv = new Vector2[total];
            _vn = new int[total * 4]; _vw = new float[total * 4];
            _vt = new Transform[total * 4]; _vtw = new float[total * 4];
            _vHead = new bool[total]; _vArm = new bool[total]; _vLeg = new bool[total]; _vFp = new bool[total]; _vFore = new bool[total];

            int baseV = 0;
            foreach (int node in nodes)
            {
                bool own = _a.FirstPerson.Contains(node);
                var g = d.Nodes[node];
                var src = d.Meshes[g.Mesh];
                bool skinned = g.Skin >= 0 && src.Joints != null && src.Weights != null;
                var skin = skinned ? d.Skins[g.Skin] : null;
                Matrix4x4[] jm = null;
                if (skinned)
                {
                    jm = new Matrix4x4[skin.Joints.Length];
                    for (int j = 0; j < jm.Length; j++) jm[j] = _pose[skin.Joints[j]] * ModelAsset.Mat(skin.InverseBind, j * 16);
                }
                if (src.Normals == null) _needNormals = true;
                if (src.Uvs != null) _hasUv = true;

                for (int v = 0; v < src.VertexCount; v++)
                {
                    int gv = baseV + v, o = gv * 4;
                    var p = ModelAsset.Pos(src.Positions, v);
                    var nn = src.Normals != null ? ModelAsset.Pos(src.Normals, v) : Vector3.up;
                    Vector3 pc = Vector3.zero, nc = Vector3.zero;
                    if (skinned)
                    {
                        float sum = 0f;
                        for (int k = 0; k < 4; k++)
                        {
                            int j = src.Joints[v * 4 + k];
                            bool ok = j >= 0 && j < jm.Length;
                            _vn[o + k] = skin.Joints[ok ? j : 0];
                            _vw[o + k] = ok ? Mathf.Max(0f, src.Weights[v * 4 + k]) : 0f;
                            sum += _vw[o + k];
                        }
                        if (sum <= 1e-6f) { _vw[o] = 1f; sum = 1f; }
                        for (int k = 0; k < 4; k++)
                        {
                            float w = _vw[o + k] /= sum;
                            if (w <= 0f) continue;
                            var m = jm[Array.IndexOf(skin.Joints, _vn[o + k])];
                            pc += w * m.MultiplyPoint3x4(p);
                            nc += w * m.MultiplyVector(nn);
                        }
                    }
                    else
                    {
                        pc = _pose[node].MultiplyPoint3x4(p);
                        nc = _pose[node].MultiplyVector(nn);
                        for (int k = 0; k < 4; k++) { _vn[o + k] = node; _vw[o + k] = k == 0 ? 1f : 0f; }
                    }

                    Vector3 fp = Vector3.zero, fn = Vector3.zero;
                    float head = 0f, arm = 0f, leg = 0f, fore = 0f, f0 = 0f, f1 = 0f;
                    for (int k = 0; k < 4; k++)
                    {
                        float w = _vw[o + k];
                        if (w <= 0f) continue;
                        int b = _vn[o + k];
                        fp += w * _fit[b].MultiplyPoint3x4(pc);
                        fn += w * _fitN[b].MultiplyVector(nc);
                        if (_headNode[b]) head += w;
                        if (_armNode[b]) arm += w;
                        if (_legNode[b]) leg += w;
                        if (_fingerNode[0][b]) f0 += w;
                        if (_fingerNode[1][b]) f1 += w;
                        if (_foreNode[b]) fore += w;
                    }
                    _pos[gv] = fp;
                    _nrm[gv] = fn.sqrMagnitude > 1e-20f ? fn.normalized : Vector3.up;
                    if (src.Uvs != null) _uv[gv] = new Vector2(src.Uvs[v * 2], 1f - src.Uvs[v * 2 + 1]);
                    _vHead[gv] = head >= 0.5f;
                    _vArm[gv] = arm >= 0.5f;
                    _vLeg[gv] = leg >= 0.5f;
                    _vFp[gv] = own;
                    if (own && f0 >= 0.5f) _fpFingers[0]++;
                    if (own && f1 >= 0.5f) _fpFingers[1]++;
                    _vFore[gv] = fore >= 0.5f;

                    int cnt = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        float w = _vw[o + k];
                        var t = w > 0f ? _to[_vn[o + k]] : null;
                        if (t == null) continue;
                        int at = -1;
                        for (int q = 0; q < cnt; q++) if (_vt[o + q] == t) at = q;
                        if (at >= 0) _vtw[o + at] += w;
                        else { _vt[o + cnt] = t; _vtw[o + cnt] = w; cnt++; }
                    }
                    if (_twists.Count > 0) Spread(o, cnt, fp);
                }

                for (int prim = 0; prim < src.Triangles.Count; prim++)
                {
                    var t = src.Triangles[prim];
                    var tri = new int[t.Length - t.Length % 3];
                    for (int k = 0; k + 2 < t.Length; k += 3) { tri[k] = baseV + t[k]; tri[k + 1] = baseV + t[k + 2]; tri[k + 2] = baseV + t[k + 1]; }
                    _tris.Add(tri);
                    _mats.Add(_a.MaterialOf(g.Mesh, prim));
                }
                baseV += src.VertexCount;
            }
            return true;
        }

        // Parts

        private void MakeArms(List<SkinnedMeshRenderer> hands)
        {
            bool shared = true, same = true;
            foreach (var smr in hands)
                foreach (var b in smr.bones)
                    if (b != null) { if (!_bind.ContainsKey(b)) shared = false; if (!_eIndex.ContainsKey(b)) same = false; }
            bool own = _fpFingers[0] >= 30 && _fpFingers[1] >= 30;
            string whose = own ? "author's first person arms" : "arms";
            bool Keep(int a, int b, int c)
            {
                if (!_vArm[a] || !_vArm[b] || !_vArm[c]) return false;
                if (_vFp[a]) return own;
                return !own || !(_vFore[a] && _vFore[b] && _vFore[c]);
            }
            if (shared)
            {
                Arms = MakePart("arms", Keep, null, Matrix4x4.identity, _bind, _eHips);
                Note = whose + " on the body skeleton";
                return;
            }

            var hb = EftBind(hands);
            var byName = new Dictionary<string, Transform>();
            foreach (var t in hb.Keys) if (t != null) byName[t.name] = t;
            Transform Map(Transform t) => t != null && byName.TryGetValue(t.name, out var h) ? h : null;
            Transform common = null, check = null;
            foreach (var t in _eBones)
            {
                if (!HasE(t) || Map(t) == null) continue;
                if (common == null) common = t;
                else if ((E(t) - E(common)).magnitude > _meter * 0.2f) { check = t; break; }
            }
            string where = same ? "the body skeleton with extra bones" : "their own skeleton";
            if (common == null) { Note = whose + " skeleton has no bones in common"; return; }
            var frame = hb[Map(common)] * _bind[common].inverse;
            if (check != null)
            {
                float off = (frame.MultiplyPoint3x4(E(check)) - (Vector3)hb[Map(check)].GetColumn(3)).magnitude;
                float unit = frame.MultiplyVector(new Vector3(_meter, 0f, 0f)).magnitude;
                Note = $"{whose} on {where}, bind offset {(unit > 1e-6f ? off / unit * 100f : -1f):F1} cm";
            }
            else Note = whose + " on " + where;
            Arms = MakePart("arms", Keep, Map, frame, hb, null);
        }

        private Transform Parent(Transform t)
        {
            if (t == null) return null;
            if (_eIndex.TryGetValue(t, out int i)) return _eParents[i] >= 0 ? _eBones[_eParents[i]] : null;
            return _madeSet.Contains(t) ? t.parent : null;
        }

        private Transform Target(Transform t, Func<Transform, Transform> map, Dictionary<Transform, Matrix4x4> bind)
        {
            for (var x = t; x != null; x = Parent(x))
            {
                var m = map == null ? x : map(x);
                if (m != null && bind.ContainsKey(m)) return m;
            }
            return null;
        }

        private Part MakePart(string name, Func<int, int, int, bool> keep, Func<Transform, Transform> map, Matrix4x4 frame,
            Dictionary<Transform, Matrix4x4> bind, Transform root)
        {
            var remap = new int[_pos.Length];
            for (int i = 0; i < remap.Length; i++) remap[i] = -1;
            var used = new List<int>();
            var subs = new List<int[]>();
            var mats = new List<Material>();
            var list = new List<int>();
            for (int s = 0; s < _tris.Count; s++)
            {
                list.Clear();
                var t = _tris[s];
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    if (!keep(t[k], t[k + 1], t[k + 2])) continue;
                    for (int q = 0; q < 3; q++)
                    {
                        int v = t[k + q];
                        if (remap[v] < 0) { remap[v] = used.Count; used.Add(v); }
                        list.Add(remap[v]);
                    }
                }
                if (list.Count == 0) continue;
                subs.Add(list.ToArray());
                mats.Add(_mats[s]);
            }
            if (subs.Count == 0) return null;

            var fallback = Target(_eHips, map, bind);
            if (fallback == null) foreach (var t in bind.Keys) { fallback = t; break; }
            var bones = new List<Transform>();
            var index = new Dictionary<Transform, int>();
            int Index(Transform t)
            {
                if (index.TryGetValue(t, out int i)) return i;
                index[t] = bones.Count; bones.Add(t);
                return bones.Count - 1;
            }
            int nv = used.Count;
            var verts = new Vector3[nv];
            var norms = new Vector3[nv];
            var uvs = _hasUv ? new Vector2[nv] : null;
            var weights = new BoneWeight[nv];
            var tw = new Transform[4];
            var ww = new float[4];
            for (int i = 0; i < nv; i++)
            {
                int v = used[i], o = v * 4;
                verts[i] = frame.MultiplyPoint3x4(_pos[v]);
                norms[i] = frame.MultiplyVector(_nrm[v]).normalized;
                if (uvs != null) uvs[i] = _uv[v];
                int cnt = 0;
                for (int k = 0; k < 4; k++)
                {
                    float w = _vtw[o + k];
                    if (w <= 0f || _vt[o + k] == null) continue;
                    var t = Target(_vt[o + k], map, bind);
                    if (t == null) continue;
                    int at = Array.IndexOf(tw, t, 0, cnt);
                    if (at >= 0) ww[at] += w;
                    else { tw[cnt] = t; ww[cnt] = w; cnt++; }
                }
                if (cnt == 0) { tw[0] = fallback; ww[0] = 1f; cnt = 1; }
                float sum = 0f;
                for (int k = 0; k < cnt; k++) sum += ww[k];
                var bw = new BoneWeight();
                for (int k = 0; k < cnt; k++)
                {
                    int bi = Index(tw[k]);
                    float w = ww[k] / sum;
                    switch (k)
                    {
                        case 0: bw.boneIndex0 = bi; bw.weight0 = w; break;
                        case 1: bw.boneIndex1 = bi; bw.weight1 = w; break;
                        case 2: bw.boneIndex2 = bi; bw.weight2 = w; break;
                        default: bw.boneIndex3 = bi; bw.weight3 = w; break;
                    }
                }
                weights[i] = bw;
                Array.Clear(tw, 0, 4);
            }

            var poses = new Matrix4x4[bones.Count];
            for (int i = 0; i < poses.Length; i++) poses[i] = bind[bones[i]].inverse;
            var mesh = Own(new Mesh { name = "Bliss " + name });
            if (nv > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.normals = norms;
            if (uvs != null) mesh.uv = uvs;
            mesh.boneWeights = weights;
            mesh.bindposes = poses;
            mesh.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s, false);
            if (_needNormals) mesh.RecalculateNormals();
            if (uvs != null) mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            if (!Readable) mesh.UploadMeshData(true);

            int tris = 0;
            foreach (var t in subs) tris += t.Length / 3;
            var part = new Part { Mesh = mesh, Bones = bones.ToArray(), Poses = poses, Materials = mats.ToArray(), Triangles = tris };
            if (root != null && bind.ContainsKey(root))
            {
                var inv = bind[root].inverse;
                var b = new Bounds(inv.MultiplyPoint3x4(verts[0]), Vector3.zero);
                for (int i = 1; i < nv; i++) b.Encapsulate(inv.MultiplyPoint3x4(verts[i]));
                b.Expand(inv.MultiplyVector(frame.MultiplyVector(new Vector3(_meter, 0f, 0f))).magnitude * 0.8f);
                part.Root = root;
                part.Bounds = b;
            }
            return part;
        }

        // Helpers

        private Vector3? Opt(int node) => node >= 0 ? J(node) : (Vector3?)null;
        private Vector3? OptE(Transform t) => HasE(t) ? E(t) : (Vector3?)null;

        private static float Length(Vector3? head, Vector3 hips, Vector3? thigh, Vector3? calf, Vector3? foot)
        {
            float l = head.HasValue ? (head.Value - hips).magnitude : 0f;
            if (thigh.HasValue && calf.HasValue && foot.HasValue) l += (calf.Value - thigh.Value).magnitude + (foot.Value - calf.Value).magnitude;
            return l;
        }

        private static float[] Cumulative(List<Vector3> pts)
        {
            var c = new float[pts.Count];
            for (int i = 1; i < pts.Count; i++) c[i] = c[i - 1] + (pts[i] - pts[i - 1]).magnitude;
            return c;
        }

        private static Vector3 Along(List<Vector3> pts, float[] cum, float d)
        {
            for (int i = 1; i < pts.Count; i++)
                if (d <= cum[i] || i == pts.Count - 1)
                {
                    float len = cum[i] - cum[i - 1];
                    return len > 1e-9f ? Vector3.Lerp(pts[i - 1], pts[i], Mathf.Clamp01((d - cum[i - 1]) / len)) : pts[i];
                }
            return pts[pts.Count - 1];
        }

        private static Matrix4x4 Stretch(Vector3 u, float k)
        {
            var m = Matrix4x4.identity;
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    m[r, c] += (k - 1f) * u[r] * u[c];
            return m;
        }

        private static Quaternion Facing(Vector3 l, Vector3 r, Vector3 head, Vector3 hips)
        {
            var up = head - hips;
            var fwd = Vector3.Cross(r - l, up);
            if (up.sqrMagnitude < 1e-10f || fwd.sqrMagnitude < 1e-10f) return Quaternion.identity;
            return Quaternion.LookRotation(fwd, up);
        }

        internal static Dictionary<Transform, Matrix4x4> EftBind(List<SkinnedMeshRenderer> smrs)
        {
            var bind = new Dictionary<Transform, Matrix4x4>();
            var data = new List<KeyValuePair<Transform[], Matrix4x4[]>>();
            foreach (var smr in smrs)
            {
                try
                {
                    var bones = smr.bones;
                    var poses = smr.sharedMesh != null ? smr.sharedMesh.bindposes : null;
                    if (bones != null && poses != null && poses.Length == bones.Length && bones.Length > 0) data.Add(new KeyValuePair<Transform[], Matrix4x4[]>(bones, poses));
                }
                catch (Exception ex) { Core.Log.ErrorOnce("model.bindposes", ex); }
            }
            data.Sort((x, y) => y.Key.Length.CompareTo(x.Key.Length));
            for (int d = 0; d < data.Count; d++)
            {
                var bones = data[d].Key; var poses = data[d].Value;
                var q = Matrix4x4.identity;
                if (bind.Count > 0)
                {
                    int shared = -1;
                    for (int i = 0; i < bones.Length && shared < 0; i++) if (bones[i] != null && bind.ContainsKey(bones[i])) shared = i;
                    if (shared < 0) continue;
                    q = bind[bones[shared]] * poses[shared];
                }
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i] != null && !bind.ContainsKey(bones[i])) bind[bones[i]] = q * poses[i].inverse;
            }
            return bind;
        }
    }
}
