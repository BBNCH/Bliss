using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Diz.LanguageExtensions;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using CheckMagazineProcess = EFT.Player.PlayerInventoryController.CheckMagazineProcess;

namespace Bliss.Features.Loot
{
    [Order(340)]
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
        public override int MenuOrder => 30;

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;

        public override void Init()
        {
            Hooks.Enable(new MagazinePatch());
            Hooks.Enable(new SpecialSlotPatch());
            Hooks.Enable(new ShowSlotPatch());
            Hooks.Enable(new DiscardLimitPatch());
            Hooks.Enable(new StashDiscardPatch());
        }

        // Patches

        private sealed class MagazinePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredConstructor(typeof(CheckMagazineProcess),
                new[] { typeof(EFT.InventoryLogic.Magazine), typeof(float), typeof(Comfort.Common.Callback) });

            [PatchPrefix]
            private static void Prefix(ref float duration)
            {
                if (_cfg.QuickMagCheck && Allowed && duration > 0.05f) duration = 0.05f;
            }
        }

        private static bool MyDogtag(Slot slot) => _cfg.ThrowDogtag && Allowed && slot != null && slot.ID == "Dogtag" &&
            Bridge.Same(slot.ParentItem, GameState.Local?.Profile?.Inventory?.Equipment);

        private sealed class SpecialSlotPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(SlotItemAddress), nameof(SlotItemAddress.IsSpecialSlotAddress));

            [PatchPostfix]
            private static void Postfix(SlotItemAddress __instance, ref bool __result)
            {
                if (!__result || !_cfg.ThrowDogtag) return;
                try { if (MyDogtag(__instance.Slot)) __result = false; }
                catch (Exception ex) { Log.ErrorOnce("invtools.dogtag", ex); }
            }
        }

        private sealed class ShowSlotPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(InventoryController), nameof(InventoryController.IsAllowedToSeeSlot));

            [PatchPostfix]
            private static void Postfix(Slot slot, EquipmentSlot slotName, ref bool __result)
            {
                if (__result || slotName != EquipmentSlot.Dogtag || !_cfg.ThrowDogtag) return;
                try { if (MyDogtag(slot) && !slot.Deleted) __result = true; }
                catch (Exception ex) { Log.ErrorOnce("invtools.seeslot", ex); }
            }
        }

        // Past the discard limit
        private sealed class DiscardLimitPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemManipulator), nameof(ItemManipulator.DestroyOverLimitAndChangeLimits));

            [PatchPrefix]
            private static bool Prefix(Item item, ref OperationResult<IDestroyResult> __result)
            {
                try
                {
                    if (!_cfg.ThrowDogtag || !Allowed || item == null) return true;
                    if (!Bridge.Same(item.Owner, GameState.Local?.InventoryController)) return true;
                    if (!item.TryGetItemComponent(out DogtagComponent _)) return true;
                    __result = new OperationResult<IDestroyResult>(new IDestroyResult.Il2CppProxy(new IgnoreDiscardLimitsResult().Pointer));
                    return false;
                }
                catch (Exception ex) { Log.ErrorOnce("invtools.discardlimit", ex); return true; }
            }
        }

        private sealed class StashDiscardPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemContextInteractionsSwitcher), nameof(ItemContextInteractionsSwitcher.IsActive));

            [PatchPostfix]
            private static void Postfix(ItemContextInteractionsSwitcher __instance, EItemInfoButton button, ref bool __result)
            {
                if (__result || button != EItemInfoButton.Discard || !_cfg.StashDiscard || GameState.InRaid) return;
                try
                {
                    var item = __instance._item;
                    if (item == null || item.IsUnremovable || !__instance.Examined || __instance._itemContext?.Searched == false) return;
                    foreach (var b in item.ItemInteractionButtons)
                        if (b == EItemInfoButton.Discard) { __result = true; return; }
                }
                catch (Exception ex) { Log.ErrorOnce("invtools.discard", ex); }
            }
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

            if (want && me.MovementContext.CurrentState is DoorInteractState opening)
                opening._enterTime -= Time.unscaledDeltaTime * (_cfg.OpenSpeed - 1f);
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
            ui.Tip("Magazine checks finish at once");
            ui.Toggle("Quick magazine check", ref _cfg.QuickMagCheck);
            ui.Tip("Open containers faster");
            ui.Toggle("Quick container opening", ref _cfg.QuickOpen);
            using (ui.Disabled(!_cfg.QuickOpen)) ui.Slider("Opening speed", ref _cfg.OpenSpeed, 1.5f, 6f, 1, "x");
            ui.Tip("Your own dogtag shows in your inventory (reopen it after)");
            ui.Toggle("Allow throwing your dogtag", ref _cfg.ThrowDogtag);
            ui.Tip("Discard in the stash again (deletes the item for good)");
            ui.Toggle("Discard items from stash", ref _cfg.StashDiscard);
        }
    }
}
