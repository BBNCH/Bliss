using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Animations;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Movement
{
    [Phase(8)]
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
        private static AccessTools.FieldRef<MovementContext, float> _freefall;
        private static AccessTools.FieldRef<MovementState, MovementContext> _stateContext;
        private static AccessTools.FieldRef<JumpPlayerState, float> _liftDelay, _timeDescending;
        private static FieldInfo _jumpState;
        private static AccessTools.FieldRef<JumpPlayerState, Vector2> _moveDir;
        private static AccessTools.FieldRef<JumpPlayerState, Vector3> _airDir;
        private static AccessTools.FieldRef<JumpPlayerState, float> _curMag, _initMag;
        private static FieldInfo _sameDir, _minSpeed;
        private static bool _airOn;
        private static float _airSpeed;

        public override void Init()
        {
            Patch(AccessTools.PropertyGetter(typeof(Player), "StateIsSuitableForHandInput"), postfix: nameof(HandInputPostfix));
            Patch(AccessTools.Method(typeof(MovementContext), "ApplyGravity"), nameof(GravityPrefix));
            Patch(AccessTools.Method(typeof(MovementContext), "ApplyMotion"), nameof(MotionPrefix));
            Patch(AccessTools.Method(typeof(JumpPlayerState), "ManualAnimatorMoveUpdate"), nameof(JumpUpdatePrefix));
            Patch(AccessTools.Method(typeof(JumpPlayerState), "Enter"), postfix: nameof(JumpEnterPostfix));
            Patch(AccessTools.Method(typeof(JumpPlayerState), "ProcessJumpMovement"), nameof(AirPrefix));
            Patch(AccessTools.Method(typeof(Player), "VisualPass"), nameof(VisualPassPrefix), nameof(VisualPassPostfix));
            Patch(AccessTools.Method(typeof(Player.BaseGrenadeHandsController), "CheckHandsToBodyObstacles"), nameof(HandsObstaclePrefix));
            Patch(AccessTools.Method(typeof(Player.BaseGrenadeHandsController), "FindThrowPosition"), postfix: nameof(ThrowPositionPostfix));
            try
            {
                _freefall = AccessTools.FieldRefAccess<MovementContext, float>("FreefallTime");
                _stateContext = AccessTools.FieldRefAccess<MovementState, MovementContext>("MovementContext");
                _liftDelay = AccessTools.FieldRefAccess<JumpPlayerState, float>("_liftDelay");
                _timeDescending = AccessTools.FieldRefAccess<JumpPlayerState, float>("_timeDescending");
                _jumpState = AccessTools.Field(typeof(JumpPlayerState), "_jumpState");
                _moveDir = AccessTools.FieldRefAccess<JumpPlayerState, Vector2>("_moveDirection");
                _airDir = AccessTools.FieldRefAccess<JumpPlayerState, Vector3>("_initialNormalizedDirection");
                _curMag = AccessTools.FieldRefAccess<JumpPlayerState, float>("_currentMagnitude");
                _initMag = AccessTools.FieldRefAccess<JumpPlayerState, float>("_initialMagnitude");
                _sameDir = AccessTools.Field(typeof(EFTHardSettings), "AIR_CONTROL_SAME_DIR");
                _minSpeed = AccessTools.Field(typeof(EFTHardSettings), "AIR_MIN_SPEED");
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.fields", ex); }
            Overlay.BeforeDraw += PlaceCamera;
        }

        private static void Patch(MethodBase m, string prefix = null, string postfix = null)
        {
            try
            {
                if (m == null) { Log.Error($"Movement: a patch target for {prefix ?? postfix} was not found"); return; }
                Plugin.Harmony.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(MovementExtrasFeature), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(MovementExtrasFeature), postfix) : null);
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.patch." + m?.Name, ex); }
        }

        private static bool MyContext(MovementContext mc) => mc != null && ReferenceEquals(GameState.Local?.MovementContext, mc);

        // Run and gun

        private static void HandInputPostfix(Player __instance, ref bool __result)
        {
            if (__result || !_cfg.RunAndGun) return;
            try
            {
                if (!ReferenceEquals(__instance, GameState.Local) || !Allowed) return;
                var st = __instance.MovementContext?.CurrentState;
                if (st != null && st.Name == EPlayerState.Sprint) __result = true;
            }
            catch { }
        }

        // Air stuck

        private static bool GravityPrefix(MovementContext __instance)
        {
            try
            {
                if (!_stuck || !MyContext(__instance)) return true;
                if (_freefall != null) _freefall(__instance) = 0f;
                return false;
            }
            catch { return true; }
        }

        private static void MotionPrefix(MovementContext __instance, ref Vector3 motion)
        {
            try { if (_stuck && motion.y > 0f && MyContext(__instance)) motion.y = 0f; }
            catch { }
        }

        // Bunnyhop

        private static void JumpUpdatePrefix(JumpPlayerState __instance)
        {
            if (!_bhopHeld || _stateContext == null || _jumpState == null) return;
            try
            {
                var mc = _stateContext(__instance);
                if (!MyContext(mc) || !mc.IsGrounded) return;
                if (Convert.ToInt32(_jumpState.GetValue(__instance)) != 1 || _timeDescending(__instance) <= 0f) return;
                var me = GameState.Local;
                if (!mc.CanJump || me.Physical == null || !me.Physical.CanJump) return;
                __instance.Enter(true);
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.bhop", ex); }
        }

        private static void JumpEnterPostfix(JumpPlayerState __instance)
        {
            if (_stateContext == null) return;
            try
            {
                var mc = _stateContext(__instance);
                if (!MyContext(mc)) return;
                if (_airOn && _initMag != null) _airSpeed = Mathf.Max(_initMag(__instance), Hard(_minSpeed, 0.5f));
                if (!_bhopHeld) return;
                if (_liftDelay != null) _liftDelay(__instance) = 0f;
                mc.RemoveStateSpeedLimit(Player.ESpeedLimit.Fall);
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.bhop.enter", ex); }
        }

        private static float Hard(FieldInfo f, float fallback)
        {
            try { return f != null && EFTHardSettings.Instance != null ? (float)f.GetValue(EFTHardSettings.Instance) : fallback; }
            catch { return fallback; }
        }

        private static void AirPrefix(JumpPlayerState __instance)
        {
            if (!_airOn || _moveDir == null || _stateContext == null || _airSpeed <= 0f) return;
            try
            {
                var mc = _stateContext(__instance);
                if (!MyContext(mc)) return;
                float same = Mathf.Max(0.01f, Hard(_sameDir, 1f));
                _initMag(__instance) = _airSpeed;
                Vector2 keys = _moveDir(__instance);
                if (keys.sqrMagnitude < 0.01f) return;
                Vector3 dir = mc.TransformRotation * new Vector3(keys.x, 0f, keys.y);
                dir.y = 0f;
                if (dir.sqrMagnitude < 1e-4f) return;
                _airDir(__instance) = dir.normalized;
                _curMag(__instance) = _airSpeed;
                _initMag(__instance) = _airSpeed / same;
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.air", ex); }
        }

        // Extended lean

        private struct Shifted { public Transform T; public Vector3 Local, Written; }
        private static readonly List<Shifted> _shifted = new List<Shifted>(8);
        private static Vector3 _leanWorld;
        private static int _leanFrame = -10;
        private static bool _camMoved, _logged;
        private static float _tiltSign = 1f;

        private static bool LeanLive => _leanWorld != Vector3.zero && Time.frameCount - _leanFrame <= 2;

        private static void VisualPassPrefix(Player __instance)
        {
            if (_shifted.Count == 0 || !ReferenceEquals(__instance, GameState.Local)) return;
            foreach (var sh in _shifted)
                try { if (sh.T != null && sh.T.localPosition == sh.Written) sh.T.localPosition -= sh.Local; } catch { }
            _shifted.Clear();
        }

        private static void VisualPassPostfix(Player __instance)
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
                if (!_logged) { _logged = true; LogLean(__instance, cam); }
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

        private static bool HandsObstaclePrefix(object[] __args, ref bool __result)
        {
            try
            {
                if (!LeanLive || __args == null || __args.Length == 0 || !ReferenceEquals(__args[0], GameState.Local)) return true;
                __result = false;
                return false;
            }
            catch { return true; }
        }

        private static void ThrowPositionPostfix(Player.BaseGrenadeHandsController __instance, ref Vector3 __result)
        {
            try
            {
                var me = GameState.Local;
                if (!LeanLive || me == null || !ReferenceEquals(__instance, me.HandsController)) return;
                var cam = GameCamera.Current;
                if (cam == null) return;
                Vector3 eye = cam.transform.position + (_camMoved ? Vector3.zero : _leanWorld);
                Vector3 dir = _leanWorld.normalized;
                float past = Vector3.Dot(__result - eye, dir);
                if (past < 0f) __result -= dir * past;
            }
            catch (Exception ex) { Log.ErrorOnce("movement2.throwpos", ex); }
        }

        private static void LogLean(Player me, Camera cam)
        {
            var root = me.Transform?.Original;
            string Path(Transform t)
            {
                string p = "";
                for (int i = 0; t != null && t != root && i < 24; i++, t = t.parent) p = "/" + t.name + p;
                return p;
            }
            var sb = new System.Text.StringBuilder("Extended lean moves:");
            foreach (var sh in _shifted) sb.Append(' ').Append(Path(sh.T)).Append(';');
            sb.Append(" camera ").Append(cam != null ? Path(cam.transform) : "none").Append(", moved with them: ").Append(_camMoved);
            Log.Info(sb.ToString());
        }

        // Frame

        public override void Update()
        {
            if (_cfg.AirStuckMode == StuckMode.Toggle && Hotkey.Down(_cfg.AirStuckKey))
            {
                _stuckToggled = !_stuckToggled;
                if (_cfg.AirStuck && Allowed) MenuSystem.Toast(_stuckToggled ? "Air stuck" : "Air stuck off");
            }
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
            ui.Tip("Fire while sprinting: from the hip with the gun lowered,\nyou keep sprinting (pair it with silent aim)");
            ui.Toggle("Run and gun", ref _cfg.RunAndGun);
            ui.Tip("Sprint whenever you move forward (not while aiming)");
            ui.Toggle("Always sprint", ref _cfg.AlwaysSprint);
            ui.Tip("Hold the bind to keep hopping: each jump starts the moment\nyou touch down, with no landing delay and no slowdown");
            ui.Toggle("Bunnyhop", ref _cfg.Bunnyhop, ref _cfg.BunnyhopKey);
            ui.Tip("In a jump, the way you press is the way you go at once,\nat the jump's speed (no inertia in the air)");
            using (ui.Disabled(!_cfg.Bunnyhop)) ui.Toggle("Air control", ref _cfg.AirControl);
            ui.Tip("Hang in the air at your current height while the bind is\nheld (or toggled); you can still move sideways");
            ui.Toggle("Air stuck", ref _cfg.AirStuck, ref _cfg.AirStuckKey);
            using (ui.Disabled(!_cfg.AirStuck)) ui.Enum("Air stuck mode", ref _cfg.AirStuckMode);
            ui.Tip("Lean your view further out: camera, gun and hands go further\nto the side while your body stays. Grenades leave from out there,\nso you can throw them past the cover you lean out of");
            ui.Toggle("Extended lean", ref _cfg.ExtendedLean);
            using (ui.Disabled(!_cfg.ExtendedLean)) ui.Slider("Lean modifier", ref _cfg.LeanExtra, 0f, 100f, 0, "%");
        }
    }
}
