using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using HarmonyLib;
using RenderStackStructure.Core;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Bliss.Features.Loot
{
    [Order(160)]
    public sealed class LootingFeature : Feature
    {
        public sealed class Config
        {
            public bool InstantSearch;
            public bool InstantExamine;
            public bool LongReach;
            public KeyCode ReachKey = KeyCode.None;
            public float Reach = 3f;
            public bool ThroughWalls;
            public KeyCode WallsKey = KeyCode.None;
            public bool NoInventoryBlur;
            public bool SilentLoot;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "looting";
        public override object Settings => _cfg;
        public override string MenuCard => "Loot";
        public override int MenuOrder => 10;

        private static bool Allowed => GameState.CombatAllowed;

        // Setup

        public override void Init()
        {
            Hooks.Enable(new SearchPatch());
            Hooks.Enable(new ExaminePatch());
            Hooks.Enable(new MyRayPatch());
            Hooks.Enable(new WallsPatch());
            Hooks.Enable(new OpenPatch());
            Hooks.Enable(new LidPatch());
            Hooks.Enable(new BlurPatch());
        }

        // Instant search and examine

        private sealed class SearchPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredConstructor(typeof(ActiveSearchContentOperation),
                new[] { typeof(ushort), typeof(ItemController), typeof(IPlayerSearchController), typeof(Profile), typeof(SearchableItem) });

            [PatchPostfix]
            private static void Postfix(ActiveSearchContentOperation __instance)
            {
                try
                {
                    if (_cfg.InstantSearch && Allowed && Bridge.Same(__instance._profile, GameState.Local?.Profile)) __instance.Instant = true;
                }
                catch (Exception ex) { Log.ErrorOnce("looting.search", ex); }
            }
        }

        private sealed class ExaminePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredConstructor(typeof(ExamineOperation),
                new[] { typeof(ushort), typeof(ItemController), typeof(IInventoryProfileInfo), typeof(Item) });

            [PatchPrefix]
            private static void Prefix(Item item, out float __state)
            {
                __state = -1f;
                if (!_cfg.InstantExamine || !Allowed || item == null) return;
                try
                {
                    var t = item.Template;
                    __state = t.ExamineTime;
                    t.ExamineTime = 0f;
                }
                catch (Exception ex) { Log.ErrorOnce("looting.examine", ex); }
            }

            [PatchFinalizer]
            private static Exception Finalizer(Item item, float __state, Exception __exception)
            {
                if (__state >= 0f) item.Template.ExamineTime = __state;
                return __exception;
            }
        }

        // Loot through walls

        private static bool _myRay;

        private sealed class MyRayPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.UpdateInteractionCache));

            [PatchPrefix]
            private static void Prefix(Player __instance) => _myRay = _cfg.ThroughWalls && ReferenceEquals(__instance, GameState.Local);

            [PatchFinalizer]
            private static Exception Finalizer(Exception __exception) { _myRay = false; return __exception; }
        }

        private sealed class WallsPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorld), nameof(GameWorld.FindInteractable));

            [PatchPostfix]
            private static void Postfix(Ray ray, ref RaycastHit hit, ref GameObject __result)
            {
                if (!_myRay || __result != null || !GameState.InRaid || !Allowed) return;
                try
                {
                    var hs = EFTHardSettings.Instance;
                    float far = Mathf.Max(hs.LOOT_RAYCAST_DISTANCE, hs.PLAYER_RAYCAST_DISTANCE + hs.BEHIND_CAST);
                    if (PhysicsExtensions.Raycast(ray, out hit, far, GameWorld.InteractiveLootMaskWPlayer)) __result = hit.collider.gameObject;
                }
                catch (Exception ex) { Log.ErrorOnce("looting.walls", ex); }
            }
        }

        // Silent loot

        private static readonly HashSet<EFT.Interactive.WorldInteractiveObject> _quiet = new HashSet<EFT.Interactive.WorldInteractiveObject>();
        private static GameWorld _quietWorld;
        private static GlobalEventDispatcher.SoundDelegate _ears;

        private static bool SilentNow => _cfg.SilentLoot && GameState.InRaid && Allowed;

        private static void Listen()
        {
            if (_ears == null) return;
            var events = Comfort.Common.Singleton<GlobalEventDispatcher>.Instance;
            if (events != null) events.OnSoundPlayedField = _ears;
            _ears = null;
        }

        private sealed class OpenPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MovementContext), nameof(MovementContext.StartInteraction));

            [PatchPrefix]
            private static void Prefix(MovementContext __instance, EFT.Interactive.WorldInteractiveObject interactive)
            {
                try
                {
                    if (!SilentNow || !(interactive is EFT.Interactive.LootableContainer) || !Bridge.Same(__instance, GameState.Local?.MovementContext)) return;
                    if (_quietWorld != GameState.World) { _quiet.Clear(); _quietWorld = GameState.World; }
                    _quiet.Add(interactive);
                    var events = Comfort.Common.Singleton<GlobalEventDispatcher>.Instance;
                    if (events == null || _ears != null) return;
                    _ears = events.OnSoundPlayedField;
                    events.OnSoundPlayedField = null;
                }
                catch (Exception ex) { Log.ErrorOnce("looting.silent.start", ex); }
            }

            [PatchFinalizer]
            private static Exception Finalizer(Exception __exception) { Listen(); return __exception; }
        }

        private sealed class LidPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.Interactive.WorldInteractiveObject), nameof(EFT.Interactive.WorldInteractiveObject.PlaySound));

            [PatchPrefix]
            private static bool Prefix(EFT.Interactive.WorldInteractiveObject __instance) => !(SilentNow && _quiet.Contains(__instance));
        }

        // No inventory blur

        private sealed class BlurPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(RenderStackStructure.ImageEffects.InventoryBlurStructure.InventoryBlur), "Render");

            [PatchPrefix]
            private static bool Prefix(ref RenderResult __result)
            {
                if (!_cfg.NoInventoryBlur) return true;
                __result = RenderResult.Skip;
                return false;
            }
        }

        // Long reach

        private float _lootDefault = -1f, _doorDefault = -1f;
        private bool _reachOn;

        private void UpdateReach()
        {
            EFTHardSettings hs = null;
            try { hs = EFTHardSettings.Instance; } catch { }
            if (hs == null) return;
            try
            {
                if (_cfg.LongReach && GameState.InRaid && Allowed)
                {
                    if (!_reachOn)
                    {
                        _lootDefault = hs.LOOT_RAYCAST_DISTANCE;
                        _doorDefault = hs.DOOR_RAYCAST_DISTANCE;
                        _reachOn = true;
                    }
                    float r = Mathf.Clamp(_cfg.Reach, 1f, 10f);
                    hs.LOOT_RAYCAST_DISTANCE = Mathf.Max(r, _lootDefault);
                    hs.DOOR_RAYCAST_DISTANCE = Mathf.Max(r, _doorDefault);
                }
                else if (_reachOn)
                {
                    _reachOn = false;
                    hs.LOOT_RAYCAST_DISTANCE = _lootDefault;
                    hs.DOOR_RAYCAST_DISTANCE = _doorDefault;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("looting.reach", ex); }
        }

        // Frame

        public override void Update()
        {
            Hotkey.Toggle(_cfg.ReachKey, ref _cfg.LongReach, "Long reach");
            Hotkey.Toggle(_cfg.WallsKey, ref _cfg.ThroughWalls, "Loot through walls");
            UpdateReach();
            Listen();
        }

        public override void ListActive(List<string> into)
        {
            if (_cfg.InstantSearch) into.Add("instant search");
            if (_cfg.InstantExamine) into.Add("instant examine");
            if (_cfg.LongReach) into.Add("reach " + Mathf.RoundToInt(_cfg.Reach) + "m");
            if (_cfg.ThroughWalls) into.Add("loot through walls");
            if (_cfg.NoInventoryBlur) into.Add("no inventory blur");
            if (_cfg.SilentLoot) into.Add("silent loot");
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("No searching containers and bodies");
            ui.Toggle("Instant search", ref _cfg.InstantSearch);
            ui.Tip("Examining items finishes at once");
            ui.Toggle("Instant examine", ref _cfg.InstantExamine);
            ui.Tip("Pick up loot and open doors from further away");
            ui.Toggle("Long reach", ref _cfg.LongReach, ref _cfg.ReachKey);
            using (ui.Disabled(!_cfg.LongReach)) ui.Slider("Reach", ref _cfg.Reach, 1f, 6f, 1, " m");
            ui.Tip("Loot and open doors through walls");
            ui.Toggle("Loot through walls", ref _cfg.ThroughWalls, ref _cfg.WallsKey);
            ui.Tip("Opening containers makes no noise");
            ui.Toggle("Silent loot", ref _cfg.SilentLoot);
            ui.Tip("No blur behind the inventory");
            ui.Toggle("No inventory blur", ref _cfg.NoInventoryBlur);
        }
    }
}
