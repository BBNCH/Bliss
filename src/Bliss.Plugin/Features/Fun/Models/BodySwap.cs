using System;
using System.Collections.Generic;
using Bliss.Core;
using EFT;
using UnityEngine;

namespace Bliss.Features.Fun.Models
{
    internal sealed class BodySwap
    {
        private struct Original
        {
            public Mesh Mesh;
            public Transform[] Bones;
            public Transform Root;
            public Material[] Materials;
            public Bounds Bounds;
        }

        private static readonly Dictionary<SkinnedMeshRenderer, BodySwap> _owner = new Dictionary<SkinnedMeshRenderer, BodySwap>();

        private readonly Dictionary<SkinnedMeshRenderer, Original> _orig = new Dictionary<SkinnedMeshRenderer, Original>();
        private readonly Dictionary<SkinnedMeshRenderer, BodyFit.Part> _part = new Dictionary<SkinnedMeshRenderer, BodyFit.Part>();
        private readonly List<SkinnedMeshRenderer> _smrs = new List<SkinnedMeshRenderer>();

        internal static bool Any => _owner.Count > 0;
        public int Count => _part.Count;

        private static BodyFit.Part PartFor(EBodyModelPart slot, BodyFit fit, bool firstPerson, bool seen)
        {
            bool split = firstPerson && !seen;
            switch (slot)
            {
                case EBodyModelPart.Body: return split ? fit.Upper ?? fit.Empty : fit.Whole;
                case EBodyModelPart.Feet: return split ? fit.Legs ?? fit.Empty : fit.Empty;
                case EBodyModelPart.Head: return fit.Head ?? fit.Empty;
                case EBodyModelPart.Hands: return seen ? fit.Empty : firstPerson ? fit.Arms : null;
                default: return null;
            }
        }

        public void Apply(PlayerBody body, BodyFit fit, bool firstPerson, bool seen)
        {
            foreach (var kv in body.BodySkins)
            {
                var part = kv.Value != null ? PartFor(kv.Key, fit, firstPerson, seen) : null;
                if (part == null) continue;
                kv.Value.GetComponentsInChildren(true, _smrs);
                foreach (var smr in _smrs) if (smr != null) Put(smr, part);
            }
        }

        public bool Intact(PlayerBody body, BodyFit fit, bool firstPerson, bool seen)
        {
            foreach (var kv in body.BodySkins)
            {
                var part = kv.Value != null ? PartFor(kv.Key, fit, firstPerson, seen) : null;
                if (part == null) continue;
                kv.Value.GetComponentsInChildren(true, _smrs);
                foreach (var smr in _smrs)
                {
                    if (smr == null) continue;
                    if (!_part.TryGetValue(smr, out var p) || p != part || smr.sharedMesh != part.Mesh) return false;
                    if (smr.bones.Length != part.Bones.Length) return false;
                }
            }
            return true;
        }

        public void Restore()
        {
            foreach (var kv in _orig)
            {
                _owner.Remove(kv.Key);
                if (kv.Key != null) Back(kv.Key, kv.Value, false);
            }
            _orig.Clear();
            _part.Clear();
        }

        private void Put(SkinnedMeshRenderer smr, BodyFit.Part part)
        {
            if (!_orig.ContainsKey(smr))
                _orig[smr] = new Original { Mesh = smr.sharedMesh, Bones = smr.bones, Root = smr.rootBone, Materials = smr.sharedMaterials, Bounds = smr.localBounds };
            smr.sharedMesh = part.Mesh;
            smr.bones = part.Bones;
            if (part.Root != null) { smr.rootBone = part.Root; smr.localBounds = part.Bounds; }
            smr.sharedMaterials = part.Materials;
            _part[smr] = part;
            _owner[smr] = this;
        }

        private static void Back(SkinnedMeshRenderer smr, Original o, bool keepBones)
        {
            try
            {
                smr.sharedMesh = o.Mesh;
                if (!keepBones) { smr.bones = o.Bones; smr.rootBone = o.Root; }
                smr.localBounds = o.Bounds;
                smr.sharedMaterials = o.Materials;
            }
            catch (Exception ex) { Log.ErrorOnce("model.restore", ex); }
        }

        private void Drop(SkinnedMeshRenderer smr, bool keepBones)
        {
            _owner.Remove(smr);
            if (_orig.TryGetValue(smr, out var o)) Back(smr, o, keepBones);
            _orig.Remove(smr);
            _part.Remove(smr);
        }

        internal static void Rebound(SkinnedMeshRenderer smr)
        {
            if (smr == null || !_owner.TryGetValue(smr, out var swap)) return;
            if (!swap._orig.TryGetValue(smr, out var o) || !swap._part.TryGetValue(smr, out var part)) { swap.Drop(smr, true); return; }
            if (smr.rootBone != o.Root) { swap.Drop(smr, true); return; }
            o.Bones = smr.bones;
            swap._orig[smr] = o;
            smr.bones = part.Bones;
            if (part.Root != null) smr.rootBone = part.Root;
        }

        internal static void Released(SkinnedMeshRenderer smr)
        {
            if (smr != null && _owner.TryGetValue(smr, out var swap)) swap.Drop(smr, false);
        }
    }
}
