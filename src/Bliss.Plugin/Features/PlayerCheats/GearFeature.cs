using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.PlayerCheats
{
    [Phase(9)]
    public sealed class GearFeature : Feature
    {
        public sealed class Config
        {
            public bool InfiniteUses;
            public KeyCode InfiniteUsesKey = KeyCode.None;
            public bool InfiniteKeys = true;
            public bool RestoreMax;
            public KeyCode RepairKey = KeyCode.None;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "gear";
        public override object Settings => _cfg;
        public override string MenuCard => "Player";
        public override int MenuOrder => 10;

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;
        private static bool Uses => _cfg.InfiniteUses && Allowed;

        private static FieldInfo _effHealth, _effMedKit, _effFood;

        private struct Saved { public MedKitComponent Med; public float MedValue; public FoodDrinkComponent Food; public float FoodValue; }
        private static readonly Dictionary<object, Saved> _saved = new Dictionary<object, Saved>();
        private static int _inResidue;
        private static int _keyDepth;
        private static KeyComponent _key;
        private static int _keyCount;

        public override void Init()
        {
            int n = 0;
            var med = AccessTools.Inner(typeof(ActiveHealthController), "MedEffect");
            var eff = AccessTools.Inner(typeof(ActiveHealthController), "Effect");
            if (med == null || eff == null) Log.Error("Gear: ActiveHealthController.MedEffect not found; infinite item uses off");
            else
            {
                _effHealth = AccessTools.Field(eff, "_healthController");
                _effMedKit = AccessTools.Field(med, "_medKit");
                _effFood = AccessTools.Field(med, "_foodDrink");
                if (_effHealth == null || _effMedKit == null || _effFood == null)
                    Log.Error("Gear: MedEffect fields not found; infinite item uses off");
                else
                {
                    n += Patch(med, "Added", prefix: nameof(RememberPrefix));
                    n += Patch(med, "Started", prefix: nameof(RememberPrefix));
                    n += Patch(med, "Residue", prefix: nameof(ResiduePrefix), finalizer: nameof(ResidueFinalizer));
                    n += Patch(typeof(MedEffectHelper), "RemoveItem", prefix: nameof(RemoveItemPrefix));
                }
            }
            n += Patch(typeof(WorldInteractiveObject), "UnlockOperation", prefix: nameof(UnlockPrefix), finalizer: nameof(UnlockFinalizer));
            n += Patch(typeof(KeycardDoor), "UnlockOperation", prefix: nameof(UnlockPrefix), finalizer: nameof(UnlockFinalizer));
            Log.Info($"Gear: {n} methods patched");
        }

        private static int Patch(Type type, string name, string prefix = null, string finalizer = null)
        {
            try
            {
                var m = AccessTools.DeclaredMethod(type, name);
                if (m == null) { Log.Error($"Gear: {type.Name}.{name} not found"); return 0; }
                Plugin.Harmony.Patch(m,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(GearFeature), prefix),
                    finalizer: finalizer == null ? null : new HarmonyMethod(typeof(GearFeature), finalizer));
                return 1;
            }
            catch (Exception ex) { Log.ErrorOnce("gear.patch." + name, ex); return 0; }
        }

        // Meds food drinks stims

        private static bool Mine(object effect) =>
            _effHealth.GetValue(effect) is ActiveHealthController hc && ReferenceEquals(hc.Player, GameState.Local);

        private static void RememberPrefix(object __instance)
        {
            try
            {
                if (!Uses || _saved.ContainsKey(__instance) || !Mine(__instance)) return;
                var s = new Saved
                {
                    Med = _effMedKit.GetValue(__instance) as MedKitComponent,
                    Food = _effFood.GetValue(__instance) as FoodDrinkComponent,
                };
                if (s.Med != null) s.MedValue = s.Med.HpResource;
                if (s.Food != null) s.FoodValue = s.Food.HpPercent;
                _saved[__instance] = s;
                if (_saved.Count > 64) _saved.Clear();
            }
            catch (Exception ex) { Log.ErrorOnce("gear.remember", ex); }
        }

        private static void ResiduePrefix(object __instance, out bool __state)
        {
            __state = false;
            try
            {
                if (!Uses || !Mine(__instance)) return;
                if (!_saved.ContainsKey(__instance)) RememberPrefix(__instance);
                __state = true;
                _inResidue++;
            }
            catch (Exception ex) { Log.ErrorOnce("gear.residue", ex); }
        }

        private static Exception ResidueFinalizer(object __instance, bool __state, Exception __exception)
        {
            if (!__state) return __exception;
            _inResidue--;
            try
            {
                if (_saved.TryGetValue(__instance, out var s))
                {
                    _saved.Remove(__instance);
                    if (s.Med != null) { s.Med.HpResource = s.MedValue; s.Med.Item.RaiseRefreshEvent(false, false); }
                    if (s.Food != null) { s.Food.HpPercent = s.FoodValue; s.Food.Item.RaiseRefreshEvent(false, false); }
                }
            }
            catch (Exception ex) { Log.ErrorOnce("gear.restore", ex); }
            return __exception;
        }

        private static bool RemoveItemPrefix(ref bool __result)
        {
            if (_inResidue <= 0) return true;
            __result = false;
            return false;
        }

        // Keys and keycards

        private static void UnlockPrefix(KeyComponent key, Player player, out bool __state)
        {
            __state = false;
            try
            {
                if (_keyDepth++ > 0) return;
                if (!Uses || !_cfg.InfiniteKeys || key == null || !ReferenceEquals(player, GameState.Local)) return;
                _key = key; _keyCount = key.NumberOfUsages;
                key.NumberOfUsages = _keyCount - 1;
                __state = true;
            }
            catch (Exception ex) { Log.ErrorOnce("gear.key", ex); }
        }

        private static Exception UnlockFinalizer(bool __state, Exception __exception)
        {
            _keyDepth--;
            if (__state && _key != null)
            {
                try { _key.NumberOfUsages = _keyCount; _key.Item.RaiseRefreshEvent(false, false); }
                catch (Exception ex) { Log.ErrorOnce("gear.keyrestore", ex); }
                _key = null;
            }
            return __exception;
        }

        // Repair

        private static void Repair()
        {
            if (!Allowed) { MenuSystem.Toast("Not in a raid (or other players present)"); return; }
            var eq = GameState.Local?.Profile?.Inventory?.Equipment;
            if (eq == null) { MenuSystem.Toast("No equipment found"); return; }
            int items = 0;
            try
            {
                var seen = new HashSet<Item>();
                foreach (var slot in eq.AllSlots) RepairIn(slot?.ContainedItem, seen, ref items, 0);
            }
            catch (Exception ex) { Log.ErrorOnce("gear.repair", ex); }
            MenuSystem.Toast(items == 0 ? "Gear already at full durability" : $"Repaired {items} item{(items == 1 ? "" : "s")}");
            Log.Info($"Gear: repaired {items} items");
        }

        private static void RepairIn(Item item, HashSet<Item> seen, ref int count, int depth)
        {
            if (item == null || depth > 12 || !seen.Add(item)) return;
            if (item.TryGetItemComponent(out RepairableComponent r))
            {
                float max = r.TemplateDurability > 0 ? Mathf.Max(r.MaxDurability, r.TemplateDurability) : r.MaxDurability;
                if (r.Durability < max - 0.01f || r.MaxDurability < max - 0.01f)
                {
                    r.MaxDurability = max;
                    r.Durability = max;
                    item.RaiseRefreshEvent(false, false);
                    count++;
                }
            }
            if (item is CompoundItem c)
                foreach (var slot in c.AllSlots) RepairIn(slot?.ContainedItem, seen, ref count, depth + 1);
        }

        // Frame and menu

        public override void Update()
        {
            if (Hotkey.Down(_cfg.InfiniteUsesKey))
            {
                _cfg.InfiniteUses = !_cfg.InfiniteUses;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.InfiniteUses ? "Infinite item uses on" : "Infinite item uses off");
            }
            if (Hotkey.Down(_cfg.RepairKey)) Repair();
            if (!GameState.InRaid && _saved.Count > 0) _saved.Clear();
        }

        public override void ListActive(List<string> into)
        {
            if (Allowed && _cfg.InfiniteUses) into.Add("infinite item uses");
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Meds, food, drinks and stims work as usual\nbut keep their uses (single-use ones stay too)");
            ui.Toggle("Infinite item uses", ref _cfg.InfiniteUses, ref _cfg.InfiniteUsesKey);
            using (ui.Disabled(!_cfg.InfiniteUses))
            {
                ui.Tip("Keys and keycards don't lose uses either");
                ui.Toggle("Keys too", ref _cfg.InfiniteKeys);
            }
            ui.Keybind("Repair key", ref _cfg.RepairKey);
            ui.Tip("Everything you're wearing or holding back to new: armor, plates,\nhelmet parts, weapons. Max durability too (no red bar)");
            if (ui.Button("Repair equipped gear")) Repair();
        }
    }
}
