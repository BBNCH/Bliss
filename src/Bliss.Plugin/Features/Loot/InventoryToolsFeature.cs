using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Loot
{
    [Phase(9)]
    public sealed class InventoryToolsFeature : Feature
    {
        public sealed class Config
        {
            public bool QuickMagCheck;
            public bool QuickOpen;
            public float OpenSpeed = 3f;
            public bool ThrowDogtag;
            public bool StashDiscard;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "inventorytools";
        public override object Settings => _cfg;
        public override string MenuCard => "Loot";
        public override int MenuOrder => 20;

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;

        private static FieldInfo _swItem, _swContext;
        private static PropertyInfo _swExamined;

        public override void Init()
        {
            int n = 0;
            var pic = AccessTools.Inner(typeof(Player), "PlayerInventoryController");
            var proc = pic == null ? null : AccessTools.Inner(pic, "CheckMagazineProcess");
            var ctor = proc == null ? null : AccessTools.DeclaredConstructor(proc, new[] { typeof(EFT.InventoryLogic.Magazine), typeof(float), typeof(Comfort.Common.Callback) });
            if (ctor == null && proc != null) ctor = proc.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(c => c.GetParameters().Length == 3);
            n += Patch(ctor, "CheckMagazineProcess(...)", prefix: nameof(MagCheckPrefix));

            n += Patch(AccessTools.DeclaredMethod(typeof(SlotItemAddress), "IsSpecialSlotAddress"), "SlotItemAddress.IsSpecialSlotAddress",
                postfix: nameof(SpecialSlotPostfix));
            n += Patch(AccessTools.DeclaredMethod(typeof(InventoryController), "IsAllowedToSeeSlot"), "InventoryController.IsAllowedToSeeSlot",
                postfix: nameof(SeeSlotPostfix));
            n += Patch(AccessTools.DeclaredMethod(typeof(ItemManipulator), "DestroyOverLimitAndChangeLimits"), "ItemManipulator.DestroyOverLimitAndChangeLimits",
                prefix: nameof(DiscardLimitPrefix));

            var sw = AccessTools.TypeByName("EFT.UI.ItemContextInteractionsSwitcher");
            if (sw != null)
            {
                _swItem = AccessTools.Field(sw, "_item");
                _swContext = AccessTools.Field(sw, "_itemContext");
                _swExamined = AccessTools.Property(sw, "Examined");
                n += Patch(AccessTools.DeclaredMethod(sw, "IsActive", new[] { typeof(EItemInfoButton) }), "ItemContextInteractionsSwitcher.IsActive",
                    postfix: nameof(IsActivePostfix));
            }
            else Log.Error("Inventory tools: ItemContextInteractionsSwitcher not found; discard from stash off");
            Log.Info($"Inventory tools: {n} methods patched");
        }

        private static int Patch(MethodBase m, string name, string prefix = null, string postfix = null)
        {
            if (m == null) { Log.Error($"Inventory tools: {name} not found"); return 0; }
            try
            {
                Plugin.Harmony.Patch(m,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(InventoryToolsFeature), prefix),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(InventoryToolsFeature), postfix));
                return 1;
            }
            catch (Exception ex) { Log.ErrorOnce("invtools.patch." + name, ex); return 0; }
        }

        // Patches

        private static void MagCheckPrefix(ref float duration)
        {
            try { if (_cfg.QuickMagCheck && Allowed && duration > 0.05f) duration = 0.05f; }
            catch { }
        }

        private static void SpecialSlotPostfix(SlotItemAddress __instance, ref bool __result)
        {
            try
            {
                if (!__result || !_cfg.ThrowDogtag || !Allowed) return;
                var slot = __instance.Slot;
                if (slot == null || slot.ID != "Dogtag") return;
                var eq = GameState.Local?.Profile?.Inventory?.Equipment;
                if (eq != null && ReferenceEquals(slot.ParentItem, eq)) __result = false;
            }
            catch (Exception ex) { Log.ErrorOnce("invtools.dogtag", ex); }
        }

        private static void SeeSlotPostfix(Slot slot, EquipmentSlot slotName, ref bool __result)
        {
            try
            {
                if (__result || slotName != EquipmentSlot.Dogtag || !_cfg.ThrowDogtag || !Allowed || slot == null || slot.Deleted) return;
                var eq = GameState.Local?.Profile?.Inventory?.Equipment;
                if (eq != null && ReferenceEquals(slot.ParentItem, eq)) __result = true;
            }
            catch (Exception ex) { Log.ErrorOnce("invtools.seeslot", ex); }
        }

        private static bool DiscardLimitPrefix(Item item, ref Diz.LanguageExtensions.OperationResult<IDestroyResult> __result)
        {
            try
            {
                if (!_cfg.ThrowDogtag || !Allowed || item == null) return true;
                var me = GameState.Local;
                if (me == null || !ReferenceEquals(item.Owner, me.InventoryController)) return true;
                if (!item.TryGetItemComponent(out DogtagComponent _)) return true;
                __result = new IgnoreDiscardLimitsResult();
                return false;
            }
            catch (Exception ex) { Log.ErrorOnce("invtools.discardlimit", ex); return true; }
        }

        private static void IsActivePostfix(object __instance, EItemInfoButton button, ref bool __result)
        {
            try
            {
                if (__result || button != EItemInfoButton.Discard || !_cfg.StashDiscard || GameState.InRaid) return;
                if (!(_swItem.GetValue(__instance) is Item item) || item.IsUnremovable) return;
                if (!item.ItemInteractionButtons.Contains(EItemInfoButton.Discard)) return;
                if (_swExamined != null && !(bool)_swExamined.GetValue(__instance)) return;
                if (_swContext?.GetValue(__instance) is ItemContext ctx && !ctx.Searched) return;
                __result = true;
            }
            catch (Exception ex) { Log.ErrorOnce("invtools.discard", ex); }
        }

        // Quick container opening

        private IAnimator _body, _arms;
        private float _bodySpeed = 1f, _armsSpeed = 1f;

        public override void Update()
        {
            bool want = false;
            Player me = null;
            try
            {
                me = GameState.Local;
                if (_cfg.QuickOpen && Allowed && me != null)
                {
                    var mc = me.MovementContext;
                    want = mc != null && mc.IsAnimatorInteractionOn && mc.InteractionInfo.WorldInteractiveObject is LootableContainer;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("invtools.open", ex); }

            if (want && _body == null)
            {
                try
                {
                    _body = me.BodyAnimatorCommon; _arms = me.ArmsAnimatorCommon;
                    if (_body != null) { _bodySpeed = _body.speed; _body.speed = _bodySpeed * _cfg.OpenSpeed; }
                    if (_arms != null) { _armsSpeed = _arms.speed; _arms.speed = _armsSpeed * _cfg.OpenSpeed; }
                }
                catch (Exception ex) { Log.ErrorOnce("invtools.speedup", ex); Restore(); }
            }
            else if (!want && _body != null) Restore();
        }

        private void Restore()
        {
            try
            {
                if (_body != null) _body.speed = _bodySpeed;
                if (_arms != null) _arms.speed = _armsSpeed;
            }
            catch { }
            _body = null; _arms = null;
        }

        // Menu

        public override void ListActive(List<string> into)
        {
            if (_cfg.StashDiscard) into.Add("stash discard");
            if (!Allowed) return;
            if (_cfg.QuickMagCheck) into.Add("quick mag check");
            if (_cfg.QuickOpen) into.Add("quick open");
            if (_cfg.ThrowDogtag) into.Add("throwable dogtag");
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Checking a magazine from the inventory finishes at once");
            ui.Toggle("Quick magazine check", ref _cfg.QuickMagCheck);
            ui.Tip("Your character opens containers faster (the animation\nbefore the search)");
            ui.Toggle("Quick container opening", ref _cfg.QuickOpen);
            using (ui.Disabled(!_cfg.QuickOpen)) ui.Slider("Opening speed", ref _cfg.OpenSpeed, 1.5f, 6f, 1, "x");
            ui.Tip("Your own dogtag shows in your inventory (next to the special\nslots) and can be taken out, dropped or discarded in raid.\nReopen the inventory after turning it on");
            ui.Toggle("Allow throwing your dogtag", ref _cfg.ThrowDogtag);
            ui.Tip("Out of raid: the right-click menu in the stash offers\nDiscard again (the item is deleted for good)");
            ui.Toggle("Discard items from stash", ref _cfg.StashDiscard);
        }
    }
}
