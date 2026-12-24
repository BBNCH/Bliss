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
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Bliss.Features.Weapons
{
    [Order(190)]
    public sealed class WeaponFeature : Feature
    {
        public sealed class Config
        {
            public bool NoSpread;
            public KeyCode NoSpreadKey = KeyCode.None;
            public bool NoRecoil;
            public KeyCode NoRecoilKey = KeyCode.None;
            public float RecoilReduction;
            public bool NoSway;
            public KeyCode NoSwayKey = KeyCode.None;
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

        private static readonly Il2CppSystem.Func<bool> NoOffset = new Func<bool>(() => true);

        // Setup

        public override void Init()
        {
            Hooks.Enable(new SpreadPatch());
            Hooks.Enable(new MalfunctionPatch());
            Hooks.Enable(new AimSpeedPatch());
            Hooks.Enable(new InstantHitPatch());
            Hooks.Enable(new NewRecoilPatch());
            Hooks.Enable(new OldRecoilPatch());
            Hooks.Enable(new HandsJumpPatch());
            Hooks.Enable(new DropOffPatch());
            Hooks.Enable(new DropOffPartsPatch());
            Hooks.Enable(new MagazinePatch());
            if (Hooks.Enable(new CamoraPatch())) Hooks.Enable(new CylinderPatch());
            Hooks.Enable(new BarrelPatch());
            Hooks.Enable(new LauncherPatch());
        }

        private static bool Mine(Player.AbstractHandsController hands) =>
            hands != null && ReferenceEquals(hands, GameState.Local?.HandsController);

        // Ammo and instant hit

        private sealed class MagazinePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player.FirearmController.FireOperationBase), "ProcessInventoryOperationsForSingleShot");

            [PatchPrefix]
            private static void Prefix(Player.FirearmController.FireOperationBase __instance)
            {
                try
                {
                    if (!_cfg.InfiniteAmmo || !Allowed || !ReferenceEquals(__instance.Player, GameState.Local)) return;
                    var mag = __instance.Weapon?.GetCurrentMagazine();
                    if (mag == null || mag.Count <= 0) return;
                    var top = mag.Cartridges?.Last;
                    if (top != null) top.StackObjectsCount++;
                }
                catch (Exception ex) { Log.ErrorOnce("weapon.ammo", ex); }
            }
        }

        private static bool _cylinderShot;
        private static Ammo _kept, _split;

        private sealed class CylinderPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(Player.FirearmController.FireCylinderMagOperation), "PrepareShot");

            [PatchPrefix]
            private static void Prefix(Player.FirearmController.FireCylinderMagOperation __instance)
            {
                _cylinderShot = false;
                _kept = _split = null;
                try { _cylinderShot = _cfg.InfiniteAmmo && Allowed && ReferenceEquals(__instance.Player, GameState.Local); }
                catch (Exception ex) { Log.ErrorOnce("weapon.ammo.cylinder", ex); }
            }

            [PatchFinalizer]
            private static Exception Finalizer(Player.FirearmController.FireCylinderMagOperation __instance, Exception __exception)
            {
                var kept = _kept;
                var split = _split;
                _cylinderShot = false;
                _kept = _split = null;
                if (kept == null) return __exception;
                try
                {
                    kept.IsUsed = false;
                    if (split == null) return __exception;
                    var data = __instance._singleShotData;
                    if (!Bridge.Same(data.AmmoToFire, kept)) return __exception;
                    split.IsUsed = true;
                    data.AmmoToFire = split;
                    __instance._singleShotData = data;
                }
                catch (Exception ex) { Log.ErrorOnce("weapon.ammo.swap", ex); }
                return __exception;
            }
        }

        private sealed class CamoraPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(CylinderMagazine), nameof(CylinderMagazine.RemoveAmmoInCamora));

            [PatchPrefix]
            private static void Prefix(Item item)
            {
                if (!_cylinderShot || !(item is Ammo ammo) || ammo.IsUsed || ammo.StackObjectsCount != 1) return;
                _cylinderShot = false;
                ammo.StackObjectsCount++;
                _kept = ammo;
            }

            [PatchPostfix]
            private static void Postfix(CylinderMagazine __instance, Item item, ItemController itemController,
                ref Diz.LanguageExtensions.OperationResult<IItemOperationResult> __result)
            {
                if (_kept == null || !Bridge.Same(item, _kept)) return;
                try
                {
                    if (__result.Succeeded) { _split = (__result.Value as InternalSplitResult)?.ResultItem as Ammo; return; }
                    _kept.StackObjectsCount--;
                    _kept = null;
                    __result = __instance.RemoveAmmoInCamora(item, itemController);
                }
                catch (Exception ex) { Log.ErrorOnce("weapon.ammo.camora", ex); }
            }
        }

        private static Ammo Fresh(Ammo fired) => new Ammo(MongoID.Generate(), fired.AmmoTemplate);

        private sealed class BarrelPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(Player.FirearmController.FireOnlyBarrelFireOperation), "OnFireEvent");

            [PatchPostfix]
            private static void Postfix(Player.FirearmController.FireOnlyBarrelFireOperation __instance)
            {
                if (!_cfg.InfiniteAmmo || !Allowed) return;
                try
                {
                    var op = __instance;
                    if (!ReferenceEquals(op.Player, GameState.Local)) return;
                    var gun = op.Weapon;
                    for (int i = 0; i < op._singleShotsData.Count && i < op._chambersForFire.Count; i++)
                    {
                        int c = op._chambersForFire[i];
                        if (gun.Chambers[c].ContainedItem != null) continue;
                        var fresh = Fresh(op._singleShotsData[i].AmmoToFire);
                        if (gun.Chambers[c].AddWithoutRestrictions(fresh).Failed) continue;
                        gun.ShellsInChambers[c] = null;
                        op.Firearms.DestroyShellInWeapon(c);
                        op.Firearms.SetRoundIntoWeapon(fresh, c);
                    }
                    op.FirearmsAnimator.SetAmmoInChamber(gun.ChamberAmmoCount);
                    op.FirearmsAnimator.SetShellsInWeapon(gun.ShellsInWeaponCount);
                }
                catch (Exception ex) { Log.ErrorOnce("weapon.ammo.barrel", ex); }
            }
        }

        private sealed class LauncherPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(Player.FirearmController.LauncherFire), "OnFireEvent");

            [PatchPrefix]
            private static void Prefix(Player.FirearmController.LauncherFire __instance, out Ammo __state)
            {
                __state = null;
                if (!_cfg.InfiniteAmmo || !Allowed) return;
                try { if (ReferenceEquals(__instance.Player, GameState.Local)) __state = __instance.Controller.UnderbarrelWeapon?.Chamber?.ContainedItem as Ammo; }
                catch (Exception ex) { Log.ErrorOnce("weapon.ammo.launcher", ex); }
            }

            [PatchPostfix]
            private static void Postfix(Player.FirearmController.LauncherFire __instance, Ammo __state)
            {
                if (__state == null || !__state.IsUsed) return;
                try
                {
                    var launcher = __instance.Controller.UnderbarrelWeapon;
                    if (launcher.Chamber.ContainedItem != null) return;
                    var fresh = Fresh(__state);
                    if (launcher.Chamber.AddWithoutRestrictions(fresh).Failed) return;
                    launcher.ShellsInChambers[0] = null;
                    __instance.Controller._underbarrelContainer.DestroyShellInWeapon();
                    __instance.Controller._underbarrelContainer.SetRoundIntoWeapon(fresh);
                    __instance.FirearmsAnimator.SetShellsInWeapon(0);
                    __instance.FirearmsAnimator.SetAmmoInChamber(1f);
                }
                catch (Exception ex) { Log.ErrorOnce("weapon.ammo.launcher", ex); }
            }
        }

        public static bool InstantHitOn => _cfg.InstantHit && Allowed;

        private static bool _ticking;
        private const float FlightStep = 0.01f;

        private sealed class InstantHitPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.Ballistics.Shot), nameof(EFT.Ballistics.Shot.Tick));

            [PatchPrefix]
            private static bool Prefix(EFT.Ballistics.Shot __instance)
            {
                if (_ticking || !_cfg.InstantHit || !Allowed || !Aim.Ballistics.Mine(__instance)) return true;
                _ticking = true;
                try
                {
                    for (int i = 0; i < 600 && !__instance.IsShotFinished; i++) __instance.Tick(FlightStep);
                }
                catch (Exception ex) { Log.ErrorOnce("weapon.instant", ex); }
                finally { _ticking = false; }
                return false;
            }
        }

        // No drop off

        public static bool NoDropOffOn => _cfg.NoDropOff && Allowed;

        private static void Straighten(EFT.Ballistics.Shot s)
        {
            var t = s?.TrajectoryInfo;
            if (t == null || t.cursorIndex != 0) return;
            t.gravity = Vector3.zero;
            t.bulletBallisticCoefficient = 0f;
        }

        private sealed class DropOffPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.Ballistics.BallisticsCalculator), nameof(EFT.Ballistics.BallisticsCalculator.CreateShot));

            [PatchPostfix, HarmonyPriority(Priority.First)]
            private static void Postfix(EFT.Ballistics.Shot __result, Item weapon)
            {
                try { if (_cfg.NoDropOff && Allowed && weapon is Weapon && Aim.Ballistics.Mine(__result)) Straighten(__result); }
                catch (Exception ex) { Log.ErrorOnce("weapon.dropoff", ex); }
            }

            [PatchFinalizer]
            private static Exception Finalizer(Exception __exception) => GameState.InRaid ? __exception : null;
        }

        private sealed class DropOffPartsPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.Ballistics.Shot), nameof(EFT.Ballistics.Shot.CreateFragments));

            [PatchPostfix, HarmonyPriority(Priority.First)]
            private static void Postfix(EFT.Ballistics.Shot __instance)
            {
                try
                {
                    if (!_cfg.NoDropOff || !Allowed || !(__instance.Weapon is Weapon) || !Aim.Ballistics.Mine(__instance)) return;
                    var parts = __instance.Fragments;
                    for (int i = 0; i < parts.Count; i++) Straighten(parts[i]);
                }
                catch (Exception ex) { Log.ErrorOnce("weapon.dropoff.parts", ex); }
            }
        }

        public static bool IsStraight(EFT.Ballistics.Shot s)
        {
            try
            {
                var t = s?.TrajectoryInfo;
                return t != null && t.gravity == Vector3.zero && t.bulletBallisticCoefficient == 0f;
            }
            catch { return false; }
        }

        // No spread

        private sealed class SpreadPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.Shot));

            [PatchPrefix]
            private static void Prefix(Player.FirearmController __instance, out Il2CppSystem.Func<bool> __state)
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

            [PatchFinalizer]
            private static Exception Finalizer(Player.FirearmController __instance, Il2CppSystem.Func<bool> __state, Exception __exception)
            {
                if (__state == null) return __exception;
                try { __instance.IsNoOffsetShooting = Bridge.Same(__state, NoOffset) ? null : __state; }
                catch (Exception ex) { Log.ErrorOnce("weapon.spread.back", ex); }
                return __exception;
            }
        }

        // No recoil

        private sealed class NewRecoilPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.Animations.NewRecoil.NewRecoilShotEffect), "AddRecoilForce");

            [PatchPrefix]
            private static bool Prefix(EFT.Animations.NewRecoil.NewRecoilShotEffect __instance, ref float incomingForce) =>
                Recoil(__instance._firearmController, ref incomingForce);
        }

        private sealed class OldRecoilPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(EFT.Animations.OldRecoilShotEffect), "AddRecoilForce");

            [PatchPrefix]
            private static bool Prefix(EFT.Animations.OldRecoilShotEffect __instance, ref float incomingForce) =>
                Recoil(__instance._firearmController, ref incomingForce);
        }

        private static bool Recoil(Player.FirearmController fc, ref float force)
        {
            try
            {
                if ((!_cfg.NoRecoil && _cfg.RecoilReduction <= 0.5f) || !GameState.CombatAllowed || !Mine(fc)) return true;
                if (_cfg.NoRecoil || _cfg.RecoilReduction >= 99.5f) return false;
                force *= 1f - _cfg.RecoilReduction / 100f;
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.recoil", ex); }
            return true;
        }

        // No sway

        private static bool SwayWanted => _cfg.NoSway && !GameState.Panic;

        private sealed class HandsJumpPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ObjectInHandsAnimator), nameof(ObjectInHandsAnimator.SetPlayerState));

            [PatchPrefix]
            private static bool Prefix(ObjectInHandsAnimator __instance, ObjectInHandsAnimator.PlayerState state)
            {
                try
                {
                    if (state != ObjectInHandsAnimator.PlayerState.Jump || !SwayWanted || !GameState.InRaid) return true;
                    var me = GameState.Local;
                    return me == null || !Bridge.Same(me.HandsAnimator, __instance);
                }
                catch { return true; }
            }
        }

        private ProceduralWeaponAnimation _pwa;
        private bool _swayOff;
        private float _breath, _motion;
        private Vector3 _swayFactors;
        private Vector3 _aimSwayMin, _aimSwayMax;
        private EProceduralAnimationMask _clearedBits;

        private void Sway()
        {
            ProceduralWeaponAnimation pwa = null;
            try { pwa = GameState.InRaid ? GameState.Local?.ProceduralWeaponAnimation : null; } catch { }

            if (!ReferenceEquals(pwa, _pwa))
            {
                if (_swayOff) RestoreSway();
                _pwa = pwa;
            }
            if (_pwa == null) return;

            if (!SwayWanted)
            {
                if (_swayOff) RestoreSway();
                return;
            }

            try
            {
                if (!_swayOff)
                {
                    _swayOff = true;
                    _breath = _motion = 0f;
                    _aimSwayMin = _aimSwayMax = _swayFactors = Vector3.zero;
                    _clearedBits = 0;
                }

                var breath = _pwa.Breath;
                if (breath != null && breath.Intensity != 0f) { _breath = breath.Intensity; breath.Intensity = 0f; }
                var motion = _pwa.MotionReact;
                if (motion != null && motion.Intensity != 0f) { _motion = motion.Intensity; motion.Intensity = 0f; }
                if (motion != null && motion.SwayFactors != Vector3.zero) { _swayFactors = motion.SwayFactors; motion.SwayFactors = Vector3.zero; }
                if (_pwa.AimSwayMin != Vector3.zero || _pwa.AimSwayMax != Vector3.zero)
                {
                    _aimSwayMin = _pwa.AimSwayMin; _aimSwayMax = _pwa.AimSwayMax;
                    _pwa.AimSwayMin = Vector3.zero; _pwa.AimSwayMax = Vector3.zero;
                }
                if ((_pwa.Mask & EProceduralAnimationMask.HandShake) != 0)
                {
                    _clearedBits |= EProceduralAnimationMask.HandShake;
                    _pwa.HandShakeEffectorEnabled = false;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.sway", ex); }
        }

        private void RestoreSway()
        {
            _swayOff = false;
            var pwa = _pwa;
            if (pwa == null) return;
            try
            {
                if (_breath != 0f && pwa.Breath != null && pwa.Breath.Intensity == 0f) pwa.Breath.Intensity = _breath;
                if (_motion != 0f && pwa.MotionReact != null && pwa.MotionReact.Intensity == 0f) pwa.MotionReact.Intensity = _motion;
                if (_swayFactors != Vector3.zero && pwa.MotionReact != null && pwa.MotionReact.SwayFactors == Vector3.zero) pwa.MotionReact.SwayFactors = _swayFactors;
                if (_aimSwayMin != Vector3.zero || _aimSwayMax != Vector3.zero)
                {
                    pwa.AimSwayMin = _aimSwayMin; pwa.AimSwayMax = _aimSwayMax;
                }
                if ((_clearedBits & EProceduralAnimationMask.HandShake) != 0) pwa.HandShakeEffectorEnabled = true;
            }
            catch { }
            _clearedBits = 0;
        }

        // No malfunctions

        private sealed class MalfunctionPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.GetMalfunctionState));

            [PatchPrefix]
            private static bool Prefix(Player.FirearmController __instance, ref Weapon.EMalfunctionSource malfunctionSource, ref Weapon.EMalfunctionState __result)
            {
                try
                {
                    if (!_cfg.NoMalfunctions || !Allowed || !Mine(__instance)) return true;
                    malfunctionSource = default;
                    __result = Weapon.EMalfunctionState.None;
                    return false;
                }
                catch { return true; }
            }
        }

        // Fast aim

        private sealed class AimSpeedPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ProceduralWeaponAnimation), nameof(ProceduralWeaponAnimation.UpdateWeaponVariables));

            [PatchPostfix]
            private static void Postfix(ProceduralWeaponAnimation __instance)
            {
                try
                {
                    if (!_cfg.FastAim || !Allowed || !ReferenceEquals(__instance, GameState.Local?.ProceduralWeaponAnimation)) return;
                    __instance._aimingSpeed *= Mathf.Clamp(_cfg.AimSpeed, 1f, 10f);
                }
                catch (Exception ex) { Log.ErrorOnce("weapon.aim", ex); }
            }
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
            if (pwa == null) return;
            try { pwa.UpdateWeaponVariables(); }
            catch (Exception ex) { Log.ErrorOnce("weapon.aim.update", ex); }
        }

        // Frame

        public override void Update()
        {
            Hotkey.Toggle(_cfg.NoSpreadKey, ref _cfg.NoSpread, "No spread");
            Hotkey.Toggle(_cfg.NoRecoilKey, ref _cfg.NoRecoil, "No recoil");
            Hotkey.Toggle(_cfg.NoSwayKey, ref _cfg.NoSway, "No sway");
            UpdateAim();
            Sway();
        }

        public override void LateUpdate() => Sway();

        public override void ListActive(List<string> into)
        {
            if (_cfg.NoSpread) into.Add("no spread");
            if (_cfg.NoRecoil) into.Add("no recoil");
            else if (_cfg.RecoilReduction > 0.5f) into.Add("recoil -" + Mathf.RoundToInt(_cfg.RecoilReduction) + "%");
            if (_cfg.NoSway) into.Add("no sway");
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
            ui.Tip("No kick and no climb");
            ui.Toggle("No recoil", ref _cfg.NoRecoil, ref _cfg.NoRecoilKey);
            using (ui.Disabled(_cfg.NoRecoil))
            {
                ui.Tip("How much recoil to remove");
                ui.Slider("Recoil reduction", ref _cfg.RecoilReduction, 0f, 100f, 0, "%");
            }
            ui.Tip("No weapon sway, shake or swing");
            ui.Toggle("No sway", ref _cfg.NoSway, ref _cfg.NoSwayKey);
            ui.Tip("No misfires, jams, slide or feed failures");
            ui.Toggle("No malfunctions", ref _cfg.NoMalfunctions);
            ui.Tip("Aim down sights faster");
            ui.Toggle("Fast aim", ref _cfg.FastAim);
            using (ui.Disabled(!_cfg.FastAim)) ui.Slider("Aim speed", ref _cfg.AimSpeed, 1f, 5f, 1, "x");
            ui.Separator();
            ui.Tip("Magazines, barrels and launchers never run dry");
            ui.Toggle("Infinite ammo", ref _cfg.InfiniteAmmo);
            ui.Tip("Bullets land the moment you fire");
            ui.Toggle("Instant hit", ref _cfg.InstantHit);
            ui.Tip("Bullets fly straight with full damage at any range");
            ui.Toggle("No drop off", ref _cfg.NoDropOff);
        }
    }
}
