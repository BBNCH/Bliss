using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using UnityEngine;

namespace Bliss.Features.Fun
{
    [Phase(9)]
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
            public Transform Bone;
            public Vector3 BoneScale;
            public Transform[] Hitboxes;
            public Vector3[] HitboxScales;
            public Vector3[] HitboxLocal;
            public Vector3[] HitboxInBone;
        }

        private readonly Dictionary<int, Head> _heads = new Dictionary<int, Head>();
        private readonly List<int> _gone = new List<int>();

        public override void Update()
        {
            if (Hotkey.Down(_cfg.Key))
            {
                _cfg.Enabled = !_cfg.Enabled;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.Enabled ? "Big heads on" : "Big heads off");
            }
        }

        public override void LateUpdate()
        {
            if (!_cfg.Enabled || !GameState.InRaid) { RestoreAll(); return; }
            try
            {
                var me = GameState.Local;
                foreach (var s in GameState.Players)
                {
                    if (s?.Player == null || s.Player == me) continue;
                    var bone = s.Head;
                    if (bone == null) continue;
                    int key = bone.GetInstanceID();
                    if (!_heads.TryGetValue(key, out var h)) _heads[key] = h = Track(bone);
                }

                float size = Mathf.Clamp(_cfg.Size, 1f, 6f);
                _gone.Clear();
                foreach (var kv in _heads)
                {
                    var h = kv.Value;
                    if (h.Bone == null) { _gone.Add(kv.Key); continue; }
                    h.Bone.localScale = h.BoneScale * size;
                    for (int i = 0; i < h.Hitboxes.Length; i++)
                    {
                        var t = h.Hitboxes[i];
                        if (t == null) continue;
                        if (_cfg.Hitboxes) { t.localScale = h.HitboxScales[i]; t.localPosition = h.HitboxLocal[i]; }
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

        private static readonly List<Transform> _boxes = new List<Transform>(16);

        private static Head Track(Transform bone)
        {
            var h = new Head { Bone = bone, BoneScale = bone.localScale };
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
            h.HitboxScales = Array.ConvertAll(h.Hitboxes, t => t.localScale);
            h.HitboxLocal = Array.ConvertAll(h.Hitboxes, t => t.localPosition);
            h.HitboxInBone = Array.ConvertAll(h.Hitboxes, t => bone.InverseTransformPoint(t.position));
            return h;
        }

        private void RestoreAll()
        {
            if (_heads.Count == 0) return;
            foreach (var h in _heads.Values)
            {
                if (h.Bone != null) h.Bone.localScale = h.BoneScale;
                for (int i = 0; i < h.Hitboxes.Length; i++)
                    if (h.Hitboxes[i] != null) { h.Hitboxes[i].localScale = h.HitboxScales[i]; h.Hitboxes[i].localPosition = h.HitboxLocal[i]; }
            }
            _heads.Clear();
        }

        public override void ListActive(List<string> into) { if (_cfg.Enabled) into.Add("big heads"); }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Everyone else gets a giant head (helmets grow too)");
            ui.Toggle("Big heads", ref _cfg.Enabled, ref _cfg.Key);
            ui.Slider("Head size", ref _cfg.Size, 1.2f, 5f, 1, "x");
            ui.Tip("The head hitbox grows with the head");
            ui.Toggle("Bigger hitboxes", ref _cfg.Hitboxes);
        }
    }
}
