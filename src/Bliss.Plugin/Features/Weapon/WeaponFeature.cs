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
            Patch(typeof(EFT.Animations.NewRecoil.NewRecoilShotEffect), "AddRecoilForce", prefix: nameof(NewRecoilPrefix));
            Patch(typeof(EFT.Animations.OldRecoilShotEffect), "AddRecoilForce", prefix: nameof(OldRecoilPrefix));
            Patch(typeof(ObjectInHandsAnimator), "SetPlayerState", prefix: nameof(HandsStatePrefix));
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
                var cyl = AccessTools.TypeByName("EFT.Player+FirearmController+FireCylinderMagOperation");
                var fire = AccessTools.TypeByName("EFT.Player+FirearmController+FireOperation");
                _shotData = fire != null ? AccessTools.Field(fire, "_singleShotData") : null;
                _ammoToFire = _shotData != null ? AccessTools.Field(_shotData.FieldType, "AmmoToFire") : null;
                if (cyl == null || _ammoToFire == null || _opPlayer == null) Log.Error("Weapon: cylinder fire not found; infinite ammo skips revolvers");
                else
                {
                    Patch(typeof(CylinderMagazine), "RemoveAmmoInCamora", prefix: nameof(CamoraPrefix), postfix: nameof(CamoraPostfix));
                    Patch(cyl, "PrepareShot", prefix: nameof(CylinderPrefix), finalizer: nameof(CylinderFinalizer));
                }
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.init.cylinder", ex); }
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

        private static FieldInfo _shotData, _ammoToFire;
        [ThreadStatic] private static bool _cylinderShot;
        [ThreadStatic] private static Ammo _kept, _split;

        private static void CylinderPrefix(object __instance)
        {
            _cylinderShot = false;
            _kept = _split = null;
            try { _cylinderShot = _cfg.InfiniteAmmo && Allowed && ReferenceEquals(_opPlayer.GetValue(__instance), GameState.Local); }
            catch (Exception ex) { Log.ErrorOnce("weapon.ammo.cylinder", ex); }
        }

        private static void CamoraPrefix(Item item)
        {
            if (!_cylinderShot || !(item is Ammo ammo) || ammo.IsUsed || ammo.StackObjectsCount != 1) return;
            _cylinderShot = false;
            ammo.StackObjectsCount++;
            _kept = ammo;
        }

        private static void CamoraPostfix(CylinderMagazine __instance, Item item, ItemController itemController,
            ref Diz.LanguageExtensions.OperationResult<IItemOperationResult> __result)
        {
            if (_kept == null || !ReferenceEquals(item, _kept)) return;
            try
            {
                if (__result.Succeeded) { _split = (__result.Value as InternalSplitResult)?.ResultItem as Ammo; return; }
                _kept.StackObjectsCount--;
                _kept = null;
                __result = __instance.RemoveAmmoInCamora(item, itemController);
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.ammo.camora", ex); }
        }

        private static Exception CylinderFinalizer(object __instance, Exception __exception)
        {
            var kept = _kept;
            var split = _split;
            _cylinderShot = false;
            _kept = _split = null;
            if (kept == null) return __exception;
            kept.IsUsed = false;
            if (split == null) return __exception;
            try
            {
                var data = _shotData.GetValue(__instance);
                if (!ReferenceEquals(_ammoToFire.GetValue(data), kept)) return __exception;
                split.IsUsed = true;
                _ammoToFire.SetValue(data, split);
                _shotData.SetValue(__instance, data);
            }
            catch (Exception ex) { Log.ErrorOnce("weapon.ammo.swap", ex); }
            return __exception;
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

        // No recoil

        private static readonly AccessTools.FieldRef<EFT.Animations.NewRecoil.NewRecoilShotEffect, Player.FirearmController> NewFc =
            RecoilField<EFT.Animations.NewRecoil.NewRecoilShotEffect>();
        private static readonly AccessTools.FieldRef<EFT.Animations.OldRecoilShotEffect, Player.FirearmController> OldFc =
            RecoilField<EFT.Animations.OldRecoilShotEffect>();

        private static AccessTools.FieldRef<T, Player.FirearmController> RecoilField<T>()
        {
            try { return AccessTools.FieldRefAccess<T, Player.FirearmController>("_firearmController"); }
            catch (Exception ex) { Log.ErrorOnce("weapon.recoilfield." + typeof(T).Name, ex); return null; }
        }

        private static bool NewRecoilPrefix(EFT.Animations.NewRecoil.NewRecoilShotEffect __instance, ref float incomingForce) =>
            Recoil(NewFc != null ? NewFc(__instance) : null, ref incomingForce);

        private static bool OldRecoilPrefix(EFT.Animations.OldRecoilShotEffect __instance, ref float incomingForce) =>
            Recoil(OldFc != null ? OldFc(__instance) : null, ref incomingForce);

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

        private static bool HandsStatePrefix(ObjectInHandsAnimator __instance, ObjectInHandsAnimator.PlayerState state)
        {
            try
            {
                if (state != ObjectInHandsAnimator.PlayerState.Jump || !SwayWanted || !GameState.InRaid) return true;
                var me = GameState.Local;
                return me == null || !ReferenceEquals(me.HandsAnimator, __instance);
            }
            catch { return true; }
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
            ui.Tip("Your magazine never runs down");
            ui.Toggle("Infinite ammo", ref _cfg.InfiniteAmmo);
            ui.Tip("Bullets land the moment you fire");
            ui.Toggle("Instant hit", ref _cfg.InstantHit);
            ui.Tip("Bullets fly straight with full damage at any range");
            ui.Toggle("No drop off", ref _cfg.NoDropOff);
        }
    }
}
