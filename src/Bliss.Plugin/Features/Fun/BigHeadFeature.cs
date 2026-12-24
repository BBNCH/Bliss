using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT.Interactive;
using UnityEngine;

namespace Bliss.Features.Fun
{
    [Order(320)]
    public sealed class BigHeadFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public float Size = 2.5f;
            public bool Hitboxes;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "bighead";
        public override object Settings => _cfg;
        public override string MenuCard => "Fun";
        public override int MenuOrder => 20;

        private sealed class Head
        {
            public bool Mine;
            public Transform Bone;
            public Vector3 BoneScale;
            public SphereCollider Ball;
            public float BallRadius, BallShrunk = 1f;
            public Vector3 BallCenter;
            public Transform[] Hitboxes;
            public Vector3[] HitboxScales;
            public Vector3[] HitboxLocal;
            public Vector3[] HitboxInBone;
        }

        private readonly Dictionary<int, Head> _heads = new Dictionary<int, Head>();
        private readonly List<int> _gone = new List<int>();
        private readonly HashSet<int> _bodies = new HashSet<int>();
        private float _nextBodies;

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Big heads");
        }

        public override void LateUpdate()
        {
            if (!_cfg.Enabled || !GameState.InRaid || GameState.Panic) { RestoreAll(); return; }
            try
            {
                Add(GameState.Local.PlayerBones?.Head?.Original, true);
                foreach (var s in GameState.Players) Add(s.Head);
                if (Time.unscaledTime >= _nextBodies) { _nextBodies = Time.unscaledTime + 1f; AddBodies(); }

                float size = Mathf.Clamp(_cfg.Size, 1f, 6f);
                _gone.Clear();
                foreach (var kv in _heads)
                {
                    var h = kv.Value;
                    if (h.Bone == null) { _gone.Add(kv.Key); continue; }
                    h.Bone.localScale = h.BoneScale * size;
                    bool grow = _cfg.Hitboxes && !h.Mine;
                    Shrink(h, grow ? 1f : size);
                    for (int i = 0; i < h.Hitboxes.Length; i++)
                    {
                        var t = h.Hitboxes[i];
                        if (t == null) continue;
                        if (grow) { t.localScale = h.HitboxScales[i]; t.localPosition = h.HitboxLocal[i]; }
                        else
                        {
                            t.localScale = h.HitboxScales[i] / size;
                            t.position = h.Bone.TransformPoint(h.HitboxInBone[i] / size);
                        }
                    }
                }
                foreach (var k in _gone) _heads.Remove(k);
            }
            catch (Exception ex) { Log.ErrorOnce("bighead.update", ex); }
        }

        private void Add(Transform bone, bool mine = false)
        {
            if (bone == null) return;
            int key = bone.GetInstanceID();
            if (!_heads.ContainsKey(key)) _heads[key] = Track(bone, mine);
        }

        private void AddBodies()
        {
            var list = GameState.World.LootItems;
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list.GetByIndex(i) is Corpse c) || c == null || !_bodies.Add(c.GetInstanceID())) continue;
                var bones = c.PlayerBody?.SkeletonRootJoint?.Bones;
                if (bones == null) continue;
                foreach (var kv in bones)
                    if (kv.Key.EndsWith("HumanHead", StringComparison.Ordinal)) { Add(kv.Value); break; }
            }
        }

        private static void Shrink(Head h, float times)
        {
            if (h.BallShrunk == times || h.Ball == null) return;
            h.BallShrunk = times;
            h.Ball.radius = h.BallRadius / times;
            h.Ball.center = h.BallCenter / times;
        }

        private static readonly List<Transform> _boxes = new List<Transform>(16);

        private static Head Track(Transform bone, bool mine)
        {
            var h = new Head { Bone = bone, BoneScale = bone.localScale, Mine = mine, Ball = bone.GetComponent<SphereCollider>() };
            if (h.Ball != null) { h.BallRadius = h.Ball.radius; h.BallCenter = h.Ball.center; }
            _boxes.Clear();
            foreach (var c in bone.GetComponentsInChildren<BodyPartCollider>(true))
            {
                if (c == null || c.transform == bone || _boxes.Contains(c.transform)) continue;
                _boxes.Add(c.transform);
            }
            for (int i = _boxes.Count - 1; i >= 0; i--)
                for (int j = 0; j < _boxes.Count; j++)
                    if (j != i && _boxes[i].IsChildOf(_boxes[j])) { _boxes.RemoveAt(i); break; }
            h.Hitboxes = _boxes.ToArray();
            h.HitboxScales = Array.ConvertAll<Transform, Vector3>(h.Hitboxes, t => t.localScale);
            h.HitboxLocal = Array.ConvertAll<Transform, Vector3>(h.Hitboxes, t => t.localPosition);
            h.HitboxInBone = Array.ConvertAll<Transform, Vector3>(h.Hitboxes, t => bone.InverseTransformPoint(t.position));
            return h;
        }

        private void RestoreAll()
        {
            _bodies.Clear();
            _nextBodies = 0f;
            if (_heads.Count == 0) return;
            foreach (var h in _heads.Values)
            {
                if (h.Bone != null) h.Bone.localScale = h.BoneScale;
                Shrink(h, 1f);
                for (int i = 0; i < h.Hitboxes.Length; i++)
                    if (h.Hitboxes[i] != null) { h.Hitboxes[i].localScale = h.HitboxScales[i]; h.Hitboxes[i].localPosition = h.HitboxLocal[i]; }
            }
            _heads.Clear();
        }

        public override void ListActive(List<string> into) { if (_cfg.Enabled) into.Add("big heads"); }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("You and everyone else get a giant head");
            ui.Toggle("Big heads", ref _cfg.Enabled, ref _cfg.Key);
            ui.Slider("Head size", ref _cfg.Size, 1.2f, 5f, 1, "x");
            ui.Tip("The head hitbox grows with the head");
            ui.Toggle("Bigger hitboxes", ref _cfg.Hitboxes);
        }
    }
}
