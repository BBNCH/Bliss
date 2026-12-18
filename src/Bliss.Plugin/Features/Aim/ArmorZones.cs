using System;
using System.Collections.Generic;
using Bliss.Core;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace Bliss.Features.Aim
{
    internal static class ArmorZones
    {
        private sealed class Entry
        {
            public float Time;
            public readonly float[] Resist = new float[Hitboxes.ZoneTypes];
        }

        private static readonly Dictionary<Player, Entry> _cache = new Dictionary<Player, Entry>();
        private static readonly EquipmentSlot[] Slots =
            { EquipmentSlot.Headwear, EquipmentSlot.FaceCover, EquipmentSlot.ArmorVest, EquipmentSlot.TacticalVest };

        private const EArmorPlateCollider Front = EArmorPlateCollider.Plate_Granit_SAPI_chest | EArmorPlateCollider.Plate_Korund_chest;
        private const EArmorPlateCollider Back = EArmorPlateCollider.Plate_Granit_SAPI_back | EArmorPlateCollider.Plate_6B13_back;
        private const EArmorPlateCollider LeftHigh = EArmorPlateCollider.Plate_Granit_SSAPI_side_left_high | EArmorPlateCollider.Plate_Korund_side_left_high;
        private const EArmorPlateCollider LeftLow = EArmorPlateCollider.Plate_Granit_SSAPI_side_left_low | EArmorPlateCollider.Plate_Korund_side_left_low;
        private const EArmorPlateCollider RightHigh = EArmorPlateCollider.Plate_Granit_SSAPI_side_right_high | EArmorPlateCollider.Plate_Korund_side_right_high;
        private const EArmorPlateCollider RightLow = EArmorPlateCollider.Plate_Granit_SSAPI_side_right_low | EArmorPlateCollider.Plate_Korund_side_right_low;

        public static float[] Of(Player p)
        {
            float now = Time.time;
            if (_cache.TryGetValue(p, out var e) && now - e.Time <= 0.5f) return e.Resist;
            if (e == null)
            {
                if (_cache.Count > 64) _cache.Clear();
                e = new Entry();
                _cache[p] = e;
            }
            e.Time = now;
            Array.Clear(e.Resist, 0, e.Resist.Length);
            try { Read(p, e.Resist); }
            catch (Exception ex) { Log.ErrorOnce("aim.armorzones", ex); }
            return e.Resist;
        }

        public static void Clear() => _cache.Clear();

        public static float Get(float[] armor, EBodyPartColliderType t)
        {
            int i = (int)t;
            return armor != null && i >= 0 && i < armor.Length ? armor[i] : 0f;
        }

        private static void Read(Player p, float[] into)
        {
            var eq = p.Equipment;
            if (eq == null) return;
            foreach (var slot in Slots)
            {
                var item = eq.GetSlot(slot)?.ContainedItem;
                if (item == null) continue;
                foreach (var it in item.GetAllItems())
                {
                    if (!it.TryGetItemComponent(out ArmorComponent a) || a.ArmorClass <= 0) continue;
                    float r = Resistance(a);
                    if (r <= 0f) continue;
                    var zones = a.ArmorColliders;
                    if (zones != null) foreach (var z in zones) Cover(into, z, r);
                    var plates = a.ArmorPlateCollidersMask;
                    if ((plates & Front) != 0) Cover(into, EBodyPartColliderType.RibcageUp, r);
                    if ((plates & Back) != 0) Cover(into, EBodyPartColliderType.SpineTop, r);
                    if ((plates & LeftHigh) != 0) Cover(into, EBodyPartColliderType.LeftSideChestUp, r);
                    if ((plates & LeftLow) != 0) Cover(into, EBodyPartColliderType.LeftSideChestDown, r);
                    if ((plates & RightHigh) != 0) Cover(into, EBodyPartColliderType.RightSideChestUp, r);
                    if ((plates & RightLow) != 0) Cover(into, EBodyPartColliderType.RightSideChestDown, r);
                }
            }
        }

        private static void Cover(float[] into, EBodyPartColliderType t, float r)
        {
            int i = (int)t;
            if (i >= 0 && i < into.Length && r > into[i]) into[i] = r;
        }

        private static float Resistance(ArmorComponent a)
        {
            float pct = 100f;
            var r = a.Repairable;
            if (r != null && r.MaxDurability > 0.01f) pct = Mathf.Clamp(r.Durability / r.MaxDurability * 100f, 0f, 100f);
            if (r != null && r.Durability <= 0f) return 0f;
            float f = (121f - 5000f / (45f + 2f * pct)) / 100f;
            return a.ArmorClass * 10f * Mathf.Max(0f, f);
        }
    }
}
