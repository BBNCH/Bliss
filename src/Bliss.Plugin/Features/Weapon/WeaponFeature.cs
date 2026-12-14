using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.Animations;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Weapons
{
    [Phase(7)]
    public sealed class WeaponFeature : Feature
    {
        public sealed class Config
        {
            public bool NoSpread;
            public KeyCode NoSpreadKey = KeyCode.None;
            public bool NoMalfunctions;
            public bool FastAim;
            public float AimSpeed = 2f;
            public bool InfiniteAmmo;
            public bool InstantHit;
            public bool NoDropOff;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "weapon";
        public override object Settings => _cfg;
        public override string MenuCard => "Weapon";

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;

        private static readonly Func<bool> NoOffset = () => true;
        private static AccessTools.FieldRef<ProceduralWeaponAnimation, float> _aimingSpeed;
        private static Action<ProceduralWeaponAnimation> _updateWeaponVariables;

        // Setup

        public override void Init()
        {
            var fc = typeof(Player.FirearmController);
            Patch(fc, "Shot", prefix: nameof(ShotPrefix), finalizer: nameof(ShotFinalizer));
            Patch(fc, "GetMalfunctionState", prefix: nameof(MalfunctionPrefix));
            Patch(typeof(ProceduralWeaponAnimation), "UpdateWeaponVariables", postfix: nameof(AimSpeedPostfix));
            Patch(typeof(EFT.Ballistics.Shot), "Tick", prefix: nameof(TickPrefix));
            try
            {
                var create = AccessTools.Method(typeof(EFT.Ballistics.Shot), "Create");
                if (create == null) Log.Error("Weapon: Shot.Create not found; no drop off is off");
                else Plugin.Harmony.Patch(create, postfix: new HarmonyMethod(typeof(WeaponFeature), nameof(CreatePostfix)) { priority = Priority.First });
                _gravity = AccessTools.FieldRefAccess<EFT.Ballistics.TrajectoryCalculator, Vector3>("gravity");
                _drag = AccessTools.FieldRefAccess<EFT.Ballistics.TrajectoryCalculator, float>("bulletBallisticCoefficient");
                _cursor = AccessTools.FieldRefAccess<EFT.Ballistics.TrajectoryCalculator, int>("cursorIndex");
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.init.dropoff", ex); }
            try
            {
                var op = AccessTools.TypeByName("EFT.Player+FirearmController+FireOperationBase");
                _opWeapon = op != null ? AccessTools.Field(op, "Weapon") : null;
                _opPlayer = op != null ? AccessTools.Field(op, "Player") : null;
                if (_opWeapon == null || _opPlayer == null) Log.Error("Weapon: FireOperationBase fields not found; infinite ammo is off");
                else Patch(op, "ProcessInventoryOperationsForSingleShot", prefix: nameof(AmmoPrefix));
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.init.ammo", ex); }
            try
            {
                _aimingSpeed = AccessTools.FieldRefAccess<ProceduralWeaponAnimation, float>("_aimingSpeed");
                var upd = AccessTools.Method(typeof(ProceduralWeaponAnimation), "UpdateWeaponVariables");
                if (upd != null) _updateWeaponVariables = AccessTools.MethodDelegate<Action<ProceduralWeaponAnimation>>(upd);
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.init", ex); }
        }

        private static void Patch(Type type, string method, string prefix = null, string postfix = null, string finalizer = null)
        {
            try
            {
                var m = AccessTools.Method(type, method);
                if (m == null) { Log.Error($"Weapon: {type.Name}.{method} not found"); return; }
                Plugin.Harmony.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(WeaponFeature), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(WeaponFeature), postfix) : null,
                    finalizer: finalizer != null ? new HarmonyMethod(typeof(WeaponFeature), finalizer) : null);
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.patch." + method, ex); }
        }

        private static bool Mine(Player.AbstractHandsController hands) =>
            hands != null && ReferenceEquals(hands, GameState.Local?.HandsController);

        // Infinite ammo instant hit

        private static FieldInfo _opWeapon, _opPlayer;

        private static void AmmoPrefix(object __instance)
        {
            try
            {
                if (!_cfg.InfiniteAmmo || !Allowed) return;
                if (!ReferenceEquals(_opPlayer.GetValue(__instance), GameState.Local)) return;
                var mag = (_opWeapon.GetValue(__instance) as Weapon)?.GetCurrentMagazine();
                if (mag == null || mag.Count <= 0) return;
                var top = mag.Cartridges?.Last;
                if (top != null) top.StackObjectsCount++;
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.ammo", ex); }
        }

        public static bool InstantHitOn => _cfg.InstantHit && Allowed;

        [ThreadStatic] private static bool _ticking;
        private const float FlightStep = 0.01f;

        private static bool TickPrefix(EFT.Ballistics.Shot __instance)
        {
            if (_ticking || !_cfg.InstantHit || !Allowed) return true;
            var me = GameState.Local;
            if (me == null || __instance.PlayerProfileID != me.ProfileId) return true;
            _ticking = true;
            try
            {
                for (int i = 0; i < 600 && !__instance.IsShotFinished; i++) __instance.Tick(FlightStep);
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.instant", ex); }
            finally { _ticking = false; }
            return false;
        }

        // No drop off

        public static bool NoDropOffOn => _cfg.NoDropOff && Allowed;

        private static AccessTools.FieldRef<EFT.Ballistics.TrajectoryCalculator, Vector3> _gravity;
        private static AccessTools.FieldRef<EFT.Ballistics.TrajectoryCalculator, float> _drag;
        private static AccessTools.FieldRef<EFT.Ballistics.TrajectoryCalculator, int> _cursor;

        private static void CreatePostfix(EFT.Ballistics.Shot __result, string player, Item weapon)
        {
            try
            {
                if (!_cfg.NoDropOff || !Allowed || _gravity == null || __result == null || !(weapon is Weapon)) return;
                var me = GameState.Local;
                if (me == null || player != me.ProfileId) return;
                var t = __result.TrajectoryInfo;
                if (t == null || _cursor(t) != 0) return;
                _gravity(t) = Vector3.zero;
                _drag(t) = 0f;
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.dropoff", ex); }
        }

        public static bool IsStraight(EFT.Ballistics.Shot s)
        {
            try
            {
                var t = s?.TrajectoryInfo;
                return t != null && _gravity != null && _gravity(t) == Vector3.zero && _drag(t) == 0f;
            }
            catch { return false; }
        }

        // No spread

        private static void ShotPrefix(Player.FirearmController __instance, ref Func<bool> __state)
        {
            __state = null;
            try
            {
                if (!_cfg.NoSpread || !Allowed || !Mine(__instance)) return;
                __state = __instance.IsNoOffsetShooting ?? NoOffset;
                __instance.IsNoOffsetShooting = NoOffset;
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.spread", ex); }
        }

        private static Exception ShotFinalizer(Player.FirearmController __instance, Func<bool> __state, Exception __exception)
        {
            if (__state != null)
            {
                try { __instance.IsNoOffsetShooting = ReferenceEquals(__state, NoOffset) ? null : __state; }
                catch { }
            }
            return __exception;
        }

        // No malfunctions

        private static bool MalfunctionPrefix(Player.FirearmController __instance, ref Weapon.EMalfunctionState __result)
        {
            try
            {
                if (!_cfg.NoMalfunctions || !Allowed || !Mine(__instance)) return true;
                __result = Weapon.EMalfunctionState.None;
                return false;
            }
            catch { return true; }
        }

        // Fast aim

        private static void AimSpeedPostfix(ProceduralWeaponAnimation __instance)
        {
            try
            {
                if (!_cfg.FastAim || !Allowed || _aimingSpeed == null) return;
                if (!ReferenceEquals(__instance, GameState.Local?.ProceduralWeaponAnimation)) return;
                _aimingSpeed(__instance) *= Mathf.Clamp(_cfg.AimSpeed, 1f, 10f);
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.aim", ex); }
        }

        private float _aimApplied = -1f;
        private ProceduralWeaponAnimation _aimPwa;

        private void UpdateAim()
        {
            ProceduralWeaponAnimation pwa = null;
            try { pwa = GameState.InRaid ? GameState.Local?.ProceduralWeaponAnimation : null; } catch { }
            float want = _cfg.FastAim && Allowed ? _cfg.AimSpeed : 1f;
            if (ReferenceEquals(pwa, _aimPwa) && Mathf.Approximately(want, _aimApplied)) return;
            _aimPwa = pwa;
            _aimApplied = want;
            if (pwa == null || _updateWeaponVariables == null) return;
            try { _updateWeaponVariables(pwa); }
            catch (Exception ex) { Log.ErrorOnce("weapon.aim.update", ex); }
        }

        // Frame

        public override void Update()
        {
            if (Hotkey.Down(_cfg.NoSpreadKey))
            {
                _cfg.NoSpread = !_cfg.NoSpread;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.NoSpread ? "No spread on" : "No spread off");
            }
            UpdateAim();
        }

        public override void ListActive(List<string> into)
        {
            if (_cfg.NoSpread) into.Add("no spread");
            if (_cfg.NoMalfunctions) into.Add("no malfunctions");
            if (_cfg.FastAim) into.Add("fast aim x" + _cfg.AimSpeed.ToString("0.#"));
            if (!Allowed) return;
            if (_cfg.InfiniteAmmo) into.Add("infinite ammo");
            if (_cfg.InstantHit) into.Add("instant hit");
            if (_cfg.NoDropOff) into.Add("no drop off");
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Shots go exactly where the barrel points");
            ui.Toggle("No spread", ref _cfg.NoSpread, ref _cfg.NoSpreadKey);
            ui.Tip("No misfires, jams, slide or feed failures");
            ui.Toggle("No malfunctions", ref _cfg.NoMalfunctions);
            ui.Tip("Aim down sights faster");
            ui.Toggle("Fast aim", ref _cfg.FastAim);
            using (ui.Disabled(!_cfg.FastAim)) ui.Slider("Aim speed", ref _cfg.AimSpeed, 1f, 5f, 1, "x");
            ui.Separator();
            ui.Tip("Your magazine never runs down");
            ui.Toggle("Infinite ammo", ref _cfg.InfiniteAmmo);
            ui.Tip("Bullets land the moment you fire");
            ui.Toggle("Instant hit", ref _cfg.InstantHit);
            ui.Tip("Bullets fly straight with full damage at any range");
            ui.Toggle("No drop off", ref _cfg.NoDropOff);
        }
    }
}
