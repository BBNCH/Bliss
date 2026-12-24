using System;
using Bliss.Core;
using Bliss.Game;
using UnityEngine;

namespace Bliss.Features.Aim
{
    internal static class Hitboxes
    {
        private static readonly Vector3[] _learned = new Vector3[22];
        private static readonly bool[] _known = new bool[22];

        // Parked outside the map
        public static Collider Of(PlayerState s, Bone b)
        {
            var all = Find(s);
            var c = all != null ? all[(int)b] : null;
            if (c == null) return null;
            var bone = s.Bones?[(int)b];
            if (bone == null) return c;
            Bounds bounds = c.bounds;
            Vector3 center = bounds.center;
            if ((center - bone.position).sqrMagnitude > 1.5f * 1.5f) return null;
            _learned[(int)b] = bone.InverseTransformPoint(center);
            _known[(int)b] = true;
            return c;
        }

        // Off with sleep mods
        public static bool Hittable(PlayerState s)
        {
            var all = Find(s);
            if (all == null) return true;
            Collider c = all[(int)Bone.Head];
            if (c == null) c = all[(int)Bone.Spine3];
            if (c == null) return true;
            return c.enabled && c.gameObject.activeInHierarchy;
        }

        public static Vector3 Center(PlayerState s, Bone b)
        {
            var c = Of(s, b);
            if (c != null)
            {
                Bounds bounds = c.bounds;
                if (bounds.extents.sqrMagnitude > 1e-6f) return bounds.center;
            }
            var bone = s.Bones?[(int)b];
            if (bone != null && _known[(int)b]) return bone.TransformPoint(_learned[(int)b]);
            return s.BonePos(b);
        }

        public const int ZoneTypes = 27;
        private static readonly Vector3[] _zoneLearned = new Vector3[ZoneTypes * 2];
        private static readonly bool[] _zoneKnown = new bool[ZoneTypes * 2];

        public static int ZoneCount(PlayerState s, EBodyPartColliderType t)
        {
            Find(s);
            int i = (int)t * 2;
            var all = s.Zones;
            if (all == null || i < 0 || i >= all.Length) return 0;
            return all[i] == null ? 0 : all[i + 1] == null ? 1 : 2;
        }

        public static Vector3 ZoneCenter(PlayerState s, EBodyPartColliderType t, int n = 0)
        {
            Find(s);
            Bone b = BoneOf(t) ?? Bone.Head;
            var bone = s.Bones?[(int)b];
            int i = (int)t * 2 + n;
            var all = s.Zones;
            var c = all != null && i >= 0 && i < all.Length ? all[i] : null;
            if (c != null)
            {
                Bounds bounds = c.bounds;
                if (bounds.extents.sqrMagnitude > 1e-6f && (bone == null || (bounds.center - bone.position).sqrMagnitude <= 1.5f * 1.5f))
                {
                    if (bone != null) { _zoneLearned[i] = bone.InverseTransformPoint(bounds.center); _zoneKnown[i] = true; }
                    return bounds.center;
                }
            }
            if (bone != null && i >= 0 && i < _zoneKnown.Length && _zoneKnown[i]) return bone.TransformPoint(_zoneLearned[i]);
            return Center(s, b);
        }

        public static Vector3 EndOf(PlayerState s, Bone limb, Bone end, out Vector3 center)
        {
            Vector3 e = s.BonePos(end);
            var c = Of(s, limb);
            if (c != null)
            {
                Bounds bounds = c.bounds;
                if (bounds.extents.sqrMagnitude > 1e-6f)
                {
                    center = bounds.center;
                    return Vector3.Lerp(c.ClosestPoint(e), center, 0.25f);
                }
            }
            center = e;
            return e;
        }

        public static Bone? BoneOf(BodyPartCollider c) => c == null ? null : BoneOf(c.BodyPartColliderType);

        public static Bone? BoneOf(EBodyPartColliderType t)
        {
            switch (t)
            {
                case EBodyPartColliderType.HeadCommon: case EBodyPartColliderType.ParietalHead: case EBodyPartColliderType.BackHead:
                case EBodyPartColliderType.Ears: case EBodyPartColliderType.Eyes: case EBodyPartColliderType.Jaw:
                    return Bone.Head;
                case EBodyPartColliderType.NeckFront: case EBodyPartColliderType.NeckBack:
                    return Bone.Neck;
                case EBodyPartColliderType.RibcageUp: case EBodyPartColliderType.SpineTop:
                case EBodyPartColliderType.LeftSideChestUp: case EBodyPartColliderType.RightSideChestUp:
                    return Bone.Spine3;
                case EBodyPartColliderType.RibcageLow: case EBodyPartColliderType.SpineDown:
                case EBodyPartColliderType.LeftSideChestDown: case EBodyPartColliderType.RightSideChestDown:
                    return Bone.Spine1;
                case EBodyPartColliderType.Pelvis: case EBodyPartColliderType.PelvisBack: return Bone.Pelvis;
                case EBodyPartColliderType.LeftUpperArm: return Bone.LUpperarm;
                case EBodyPartColliderType.LeftForearm: return Bone.LForearm;
                case EBodyPartColliderType.RightUpperArm: return Bone.RUpperarm;
                case EBodyPartColliderType.RightForearm: return Bone.RForearm;
                case EBodyPartColliderType.LeftThigh: return Bone.LThigh2;
                case EBodyPartColliderType.LeftCalf: return Bone.LCalf;
                case EBodyPartColliderType.RightThigh: return Bone.RThigh2;
                case EBodyPartColliderType.RightCalf: return Bone.RCalf;
                default: return null;
            }
        }

        private static int Slot(EBodyPartColliderType t)
        {
            switch (t)
            {
                case EBodyPartColliderType.HeadCommon: return (int)Bone.Head;
                case EBodyPartColliderType.NeckFront: return (int)Bone.Neck;
                case EBodyPartColliderType.RibcageUp: return (int)Bone.Spine3;
                case EBodyPartColliderType.RibcageLow: return (int)Bone.Spine1;
                case EBodyPartColliderType.Pelvis: return (int)Bone.Pelvis;
                case EBodyPartColliderType.LeftUpperArm: return (int)Bone.LUpperarm;
                case EBodyPartColliderType.LeftForearm: return (int)Bone.LForearm;
                case EBodyPartColliderType.RightUpperArm: return (int)Bone.RUpperarm;
                case EBodyPartColliderType.RightForearm: return (int)Bone.RForearm;
                case EBodyPartColliderType.LeftThigh: return (int)Bone.LThigh2;
                case EBodyPartColliderType.LeftCalf: return (int)Bone.LCalf;
                case EBodyPartColliderType.RightThigh: return (int)Bone.RThigh2;
                case EBodyPartColliderType.RightCalf: return (int)Bone.RCalf;
                default: return -1;
            }
        }

        private static Collider[] Find(PlayerState s)
        {
            if (s.HitboxesFound) return s.Hitboxes;
            if (s.Player == null) { s.HitboxesFound = true; return null; }
            try
            {
                var parts = s.Player._hitColliders;
                if (parts == null || parts.Length == 0) return null;
                s.HitboxesFound = true;
                var all = new Collider[GameState.BoneNames.Length];
                var zones = new Collider[ZoneTypes * 2];
                foreach (var p in parts)
                {
                    if (p == null || p is ArmorPlateCollider) continue;
                    var c = p.Collider;
                    if (c == null) continue;
                    var type = p.BodyPartColliderType;
                    int i = Slot(type);
                    if (i >= 0 && all[i] == null) all[i] = c;
                    int z = (int)type * 2;
                    if (z < 0 || z >= zones.Length) continue;
                    if (zones[z] == null) zones[z] = c;
                    else if (zones[z + 1] == null && zones[z] != c) zones[z + 1] = c;
                }
                s.Hitboxes = all;
                s.Zones = zones;
            }
            catch (Exception ex) { s.HitboxesFound = true; Log.ErrorOnce("aim.hitboxes", ex); }
            return s.Hitboxes;
        }
    }
}
