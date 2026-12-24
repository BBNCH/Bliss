using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Bliss.Features.Movement
{
    [Order(260)]
    public sealed class MovementExtrasFeature : Feature
    {
        public enum StuckMode { Hold, Toggle }

        public sealed class Config
        {
            public bool RunAndGun;
            public bool AlwaysSprint;
            public bool Bunnyhop;
            public KeyCode BunnyhopKey = KeyCode.Space;
            public bool AirControl = true;
            public bool AirStuck;
            public KeyCode AirStuckKey = KeyCode.None;
            public StuckMode AirStuckMode = StuckMode.Hold;
            public bool ExtendedLean;
            public float LeanExtra = 50f;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "movement2";
        public override object Settings => _cfg;
        public override string MenuCard => "Movement";
        public override int MenuOrder => 10;

        private const float MaxLean = 1f;

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;
        private static bool _stuck, _stuckToggled, _bhopHeld;
        private static bool _airOn;
        private static float _airSpeed;

        public override void Init()
        {
            Hooks.Enable(new RunAndGunPatch());
            Hooks.Enable(new GravityPatch());
            Hooks.Enable(new RisePatch());
            Hooks.Enable(new HopPatch());
            Hooks.Enable(new TakeOffPatch());
            Hooks.Enable(new AirControlPatch());
            Hooks.Enable(new LeanPatch());
            Hooks.Enable(new ReachPatch());
            Hooks.Enable(new ThrowFromPatch());
            Overlay.BeforeDraw += PlaceCamera;
        }

        private static bool Mine(MovementContext mc) => mc != null && Bridge.Same(GameState.Local?.MovementContext, mc);

        // Run and gun

        private sealed class RunAndGunPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.PropertyGetter(typeof(Player), nameof(Player.StateIsSuitableForHandInput));

            [PatchPostfix]
            private static void Postfix(Player __instance, ref bool __result)
            {
                if (__result || !_cfg.RunAndGun) return;
                try
                {
                    if (!ReferenceEquals(__instance, GameState.Local) || !Allowed) return;
                    var st = __instance.MovementContext?.CurrentState;
                    if (st != null && st.Name == EPlayerState.Sprint) __result = true;
                }
                catch (Exception ex) { Log.ErrorOnce("movement2.gun", ex); }
            }
        }

        // Air stuck

        private sealed class GravityPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MovementContext), nameof(MovementContext.ApplyGravity));

            [PatchPrefix]
            private static bool Prefix(MovementContext __instance)
            {
                try
                {
                    if (!_stuck || !Mine(__instance)) return true;
                    __instance.FreefallTime = 0f;
                    return false;
                }
                catch { return true; }
            }
        }

        private sealed class RisePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(MovementContext), nameof(MovementContext.ApplyMotion));

            [PatchPrefix]
            private static void Prefix(MovementContext __instance, ref UnityEngine.Vector3 motion)
            {
                try { if (_stuck && motion.y > 0f && Mine(__instance)) motion.y = 0f; }
                catch (Exception ex) { Log.ErrorOnce("movement2.rise", ex); }
            }
        }

        // Bunnyhop

        private sealed class HopPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(JumpPlayerState), nameof(JumpPlayerState.ManualAnimatorMoveUpdate));

            [PatchPrefix]
            private static void Prefix(JumpPlayerState __instance)
            {
                if (!_bhopHeld) return;
                try
                {
                    var mc = __instance.MovementContext;
                    if (!Mine(mc) || !mc.IsGrounded) return;
                    if (__instance._jumpState != JumpPlayerState.EJumpState.Jump || __instance._timeDescending <= 0f) return;
                    var me = GameState.Local;
                    if (!mc.CanJump || me.Physical == null || !me.Physical.CanJump) return;
                    __instance.Enter(true);
                }
                catch (Exception ex) { Log.ErrorOnce("movement2.bhop", ex); }
            }
        }

        private sealed class TakeOffPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(JumpPlayerState), nameof(JumpPlayerState.Enter));

            [PatchPostfix]
            private static void Postfix(JumpPlayerState __instance)
            {
                try
                {
                    if (!_airOn && !_bhopHeld) return;
                    var mc = __instance.MovementContext;
                    if (!Mine(mc)) return;
                    if (_airOn) _airSpeed = Mathf.Max(__instance._initialMagnitude, EFTHardSettings.Instance.AIR_MIN_SPEED);
                    if (!_bhopHeld) return;
                    __instance._liftDelay = 0f;
                    mc.RemoveStateSpeedLimit(Player.ESpeedLimit.Fall);
                }
                catch (Exception ex) { Log.ErrorOnce("movement2.bhop.enter", ex); }
            }
        }

        private sealed class AirControlPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(JumpPlayerState), nameof(JumpPlayerState.ProcessJumpMovement));

            [PatchPrefix]
            private static void Prefix(JumpPlayerState __instance)
            {
                if (!_airOn || _airSpeed <= 0f) return;
                try
                {
                    var mc = __instance.MovementContext;
                    if (!Mine(mc)) return;
                    __instance._initialMagnitude = _airSpeed;
                    Vector2 keys = __instance._moveDirection;
                    if (keys.sqrMagnitude < 0.01f) return;
                    Vector3 dir = (Quaternion)mc.TransformRotation * new Vector3(keys.x, 0f, keys.y);
                    dir.y = 0f;
                    if (dir.sqrMagnitude < 1e-4f) return;
                    __instance._initialNormalizedDirection = dir.normalized;
                    __instance._currentMagnitude = _airSpeed;
                    __instance._initialMagnitude = _airSpeed / Mathf.Max(0.01f, EFTHardSettings.Instance.AIR_CONTROL_SAME_DIR);
                }
                catch (Exception ex) { Log.ErrorOnce("movement2.air", ex); }
            }
        }

        // Extended lean

        private struct Shifted { public Transform T; public Vector3 Local, Written; }
        private static readonly List<Shifted> _shifted = new List<Shifted>(8);
        private static Vector3 _leanWorld;
        private static int _leanFrame = -10;
        private static bool _camMoved;
        private static float _tiltSign = 1f;

        private static bool LeanLive => _leanWorld != Vector3.zero && Time.frameCount - _leanFrame <= 2;

        private sealed class LeanPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.VisualPass));

            [PatchPrefix]
            private static void Prefix(Player __instance) => Unlean(__instance);

            [PatchPostfix]
            private static void Postfix(Player __instance) => Lean(__instance);
        }

        private static void Unlean(Player __instance)
        {
            if (_shifted.Count == 0 || !ReferenceEquals(__instance, GameState.Local)) return;
            foreach (var sh in _shifted)
                try { if (sh.T != null && sh.T.localPosition == sh.Written) sh.T.localPosition -= sh.Local; } catch { }
            _shifted.Clear();
        }

        private static void Lean(Player __instance)
        {
            if (!ReferenceEquals(__instance, GameState.Local)) return;
            _leanWorld = Vector3.zero;
            if (!_cfg.ExtendedLean || !Allowed) return;
            try
            {
                Vector3 off = LeanOffset(__instance);
                if (off == Vector3.zero) return;
                var bones = __instance.PlayerBones;
                _candidates.Clear();
                if (bones?.Shoulders != null) _candidates.AddRange(bones.Shoulders);
                if (bones?.Upperarms != null) _candidates.AddRange(bones.Upperarms);
                _candidates.Add(__instance.ProceduralWeaponAnimation?.HandsContainer?.WeaponRootAnim);
                _candidates.RemoveAll(t => t == null);
                _candidates.Sort((x, y) => Depth(x).CompareTo(Depth(y)));
                foreach (var t in _candidates) Shift(t, off);
                if (_shifted.Count == 0) return;

                _leanWorld = off;
                _leanFrame = Time.frameCount;
                var cam = GameCamera.Current;
                _camMoved = cam != null && Moved(cam.transform);
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.lean", ex); }
        }

        private static readonly List<Transform> _candidates = new List<Transform>(8);

        private static int Depth(Transform t)
        {
            int d = 0;
            for (; t != null; t = t.parent) d++;
            return d;
        }

        private static void Shift(Transform t, Vector3 off)
        {
            if (t == null || t.parent == null || Moved(t)) return;
            Vector3 local = t.parent.InverseTransformVector(off);
            t.localPosition += local;
            _shifted.Add(new Shifted { T = t, Local = local, Written = t.localPosition });
        }

        private static bool Moved(Transform t)
        {
            foreach (var sh in _shifted) if (sh.T != null && t.IsChildOf(sh.T)) return true;
            return false;
        }

        private static Vector3 LeanOffset(Player me)
        {
            var mc = me.MovementContext;
            float tilt = mc != null ? mc.SmoothedTilt : 0f;
            if (Mathf.Abs(tilt) < 0.05f) return Vector3.zero;

            Vector3 right = me.Transform.right; right.y = 0f;
            if (right.sqrMagnitude < 1e-4f) return Vector3.zero;
            right.Normalize();

            if (Mathf.Abs(tilt) > 2.5f)
            {
                var bones = me.PlayerBones;
                float side = Vector3.Dot(bones.Head.position - bones.Pelvis.position, right);
                if (Mathf.Abs(side) > 0.05f) _tiltSign = Mathf.Sign(side) * Mathf.Sign(tilt);
            }
            float amount = Mathf.Clamp01(Mathf.Abs(tilt) / 5f) * MaxLean * _cfg.LeanExtra / 100f;
            return right * (Mathf.Sign(tilt) * _tiltSign * amount);
        }

        private static void PlaceCamera()
        {
            try
            {
                if (!LeanLive || _camMoved || !GameState.InRaid) return;
                if (Cameras.ThirdPersonFeature.Active || Cameras.FreeCamFeature.Active) return;
                var cam = GameCamera.Current;
                if (cam == null) return;
                CameraOverride.GamePose(cam, out var eye, out var rot);
                CameraOverride.Pose(cam, eye + _leanWorld, rot);
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.leancam", ex); }
        }

        private sealed class ReachPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(Player.BaseGrenadeHandsController), nameof(Player.BaseGrenadeHandsController.CheckHandsToBodyObstacles));

            [PatchPrefix]
            private static bool Prefix(Player player, UnityEngine.Vector3 point, ref RaycastHit hit, ref UnityEngine.Vector3 correctedPoint, ref bool __result)
            {
                if (!LeanLive || !ReferenceEquals(player, GameState.Local)) return true;
                hit = default;
                correctedPoint = point;
                __result = false;
                return false;
            }
        }

        private sealed class ThrowFromPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(Player.BaseGrenadeHandsController), nameof(Player.BaseGrenadeHandsController.FindThrowPosition));

            [PatchPostfix]
            private static void Postfix(Player.BaseGrenadeHandsController __instance, ref UnityEngine.Vector3 __result)
            {
                try
                {
                    var me = GameState.Local;
                    if (!LeanLive || me == null || !Bridge.Same(__instance, me.HandsController)) return;
                    var cam = GameCamera.Current;
                    if (cam == null) return;
                    Vector3 from = __result;
                    Vector3 eye = (Vector3)cam.transform.position + (_camMoved ? Vector3.zero : _leanWorld);
                    Vector3 dir = _leanWorld.normalized;
                    float past = Vector3.Dot(from - eye, dir);
                    if (past < 0f) __result = from - dir * past;
                }
                catch (Exception ex) { Log.ErrorOnce("movement2.throwpos", ex); }
            }
        }

        // Frame

        public override void Update()
        {
            if (_cfg.AirStuckMode == StuckMode.Toggle && Hotkey.Down(_cfg.AirStuckKey))
            {
                _stuckToggled = !_stuckToggled;
                if (_cfg.AirStuck && Allowed) MenuSystem.Toast(_stuckToggled ? "Air stuck" : "Air stuck off");
            }
            if (!GameState.InRaid || !_cfg.AirStuck) _stuckToggled = false;
            bool keyOn = _cfg.AirStuckMode == StuckMode.Hold ? _cfg.AirStuckKey != KeyCode.None && Hotkey.Held(_cfg.AirStuckKey) : _stuckToggled;
            _stuck = _cfg.AirStuck && keyOn && Allowed && !MenuSystem.IsOpen;

            _bhopHeld = _cfg.Bunnyhop && _cfg.BunnyhopKey != KeyCode.None && Allowed && !MenuSystem.IsOpen &&
                        !Cameras.FreeCamFeature.Active && Hotkey.Held(_cfg.BunnyhopKey);
            _airOn = _cfg.Bunnyhop && _cfg.AirControl && Allowed;
            if (!_cfg.ExtendedLean || !Allowed) _leanWorld = Vector3.zero;

            var me = Allowed ? GameState.Local : null;
            var mc = me?.MovementContext;
            if (mc == null || MenuSystem.IsOpen) return;

            try
            {
                if (_cfg.AlwaysSprint && !mc.IsSprintEnabled && mc.CanSprint && mc.MovementDirection.y > 0.1f &&
                    !(me.HandsController != null && me.HandsController.IsAiming))
                    me.EnableSprint(true);

                if (_bhopHeld && mc.IsGrounded && mc.CanJump) mc.TryJump();
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.update", ex); }
        }

        public override void ListActive(List<string> into)
        {
            if (!Allowed) return;
            if (_cfg.RunAndGun) into.Add("run and gun");
            if (_cfg.AlwaysSprint) into.Add("always sprint");
            if (_cfg.Bunnyhop) into.Add("bunnyhop");
            if (_stuck) into.Add("air stuck");
            if (_cfg.ExtendedLean) into.Add("extended lean");
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Fire while sprinting (pairs with silent aim)");
            ui.Toggle("Run and gun", ref _cfg.RunAndGun);
            ui.Tip("Sprint whenever you move forward");
            ui.Toggle("Always sprint", ref _cfg.AlwaysSprint);
            ui.Tip("Hold the bind to keep hopping with no slowdown");
            ui.Toggle("Bunnyhop", ref _cfg.Bunnyhop, ref _cfg.BunnyhopKey);
            ui.Tip("Full air control with no inertia");
            using (ui.Disabled(!_cfg.Bunnyhop)) ui.Toggle("Air control", ref _cfg.AirControl);
            ui.Tip("Hang in the air at your current height");
            ui.Toggle("Air stuck", ref _cfg.AirStuck, ref _cfg.AirStuckKey);
            using (ui.Disabled(!_cfg.AirStuck)) ui.Enum("Air stuck mode", ref _cfg.AirStuckMode);
            ui.Tip("Lean your view and gun further out");
            ui.Toggle("Extended lean", ref _cfg.ExtendedLean);
            using (ui.Disabled(!_cfg.ExtendedLean)) ui.Slider("Lean modifier", ref _cfg.LeanExtra, 0f, 100f, 0, "%");
        }
    }
}
