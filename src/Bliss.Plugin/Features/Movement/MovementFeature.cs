using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Movement
{
    [Phase(7)]
    public sealed class MovementFeature : Feature
    {
        public enum SpeedMethod { Speed, Teleport }

        public sealed class Config
        {
            public bool SpeedHack;
            public SpeedMethod Method = SpeedMethod.Speed;
            public float TeleportDistance = 3f;
            public KeyCode SpeedKey = KeyCode.None;
            public float Speed = 1.5f;
            public bool HighJump;
            public KeyCode JumpKey = KeyCode.None;
            public float Jump = 2f;
            public bool InfiniteStamina;
            public bool NoWeight;
            public bool NoInertia;
            public bool NoSlowdown;
            public bool NoFallDamage;
            public bool SilentSteps;
            public KeyCode SilentKey = KeyCode.None;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "movement";
        public override object Settings => _cfg;
        public override string MenuCard => "Movement";

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;

        private static AccessTools.FieldRef<JumpPlayerState, float> _jumpBoost;
        private static Action<PhysicalBase> _invokeWeightUpdated;
        private static Func<PhysicalBase, Vector3, float, float> _calculateValue;
        private static AccessTools.FieldRef<MovementState, MovementContext> _stateContext;
        private static AccessTools.FieldRef<MovePlayerState, Vector2> _prevDirection;
        private static AccessTools.FieldRef<MovePlayerState, float> _moveTime;

        // Setup

        public override void Init()
        {
            Patch(typeof(Physical), "OnWeightUpdated", postfix: nameof(WeightPostfix));
            Patch(typeof(MovementContext), "ApplyMotion", prefix: nameof(MotionPrefix));
            Patch(typeof(JumpPlayerState), "Enter", postfix: nameof(JumpPostfix));
            Patch(typeof(MovePlayerState), "UpdateMovementDirection", prefix: nameof(DirectionPrefix));
            Patch(typeof(JumpLandingState), "ManualAnimatorMoveUpdate", prefix: nameof(LandingPrefix), postfix: nameof(LandingPostfix));
            Patch(typeof(MovementState), "Jump", prefix: nameof(LandingJumpPrefix));
            Patch(typeof(EFT.HealthSystem.ActiveHealthController), "HandleFall", prefix: nameof(FallPrefix));
            try
            {
                int n = 0;
                foreach (var m in AccessTools.GetDeclaredMethods(typeof(MovementContext)))
                    if (m.Name == "AddStateSpeedLimit")
                    {
                        Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(MovementFeature), nameof(SpeedLimitPrefix)));
                        n++;
                    }
                if (n == 0) Log.Error("Movement: MovementContext.AddStateSpeedLimit not found");
            }
            catch (Exception ex) { Log.ErrorOnce("movement.patch.speedlimit", ex); }

            try
            {
                _jumpBoost = AccessTools.FieldRefAccess<JumpPlayerState, float>("_skilledBoost");
                _stateContext = AccessTools.FieldRefAccess<MovementState, MovementContext>("MovementContext");
                _prevDirection = AccessTools.FieldRefAccess<MovePlayerState, Vector2>("prevDirection");
                _moveTime = AccessTools.FieldRefAccess<MovePlayerState, float>("moveTime");
                var inv = AccessTools.Method(typeof(PhysicalBase), "InvokeWeightRelatedValuesUpdate");
                if (inv != null) _invokeWeightUpdated = AccessTools.MethodDelegate<Action<PhysicalBase>>(inv);
                var calc = AccessTools.Method(typeof(PhysicalBase), "CalculateValue");
                if (calc != null) _calculateValue = AccessTools.MethodDelegate<Func<PhysicalBase, Vector3, float, float>>(calc);
            }
            catch (Exception ex) { Log.ErrorOnce("movement.init", ex); }

            SilentSteps.On = () => _cfg.SilentSteps && Allowed;
            SilentSteps.Init();
        }

        private static void Patch(Type type, string method, string prefix = null, string postfix = null)
        {
            try
            {
                var m = AccessTools.Method(type, method);
                if (m == null) { Log.Error($"Movement: {type.Name}.{method} not found"); return; }
                Plugin.Harmony.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(MovementFeature), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(MovementFeature), postfix) : null);
            }
            catch (Exception ex) { Log.ErrorOnce("movement.patch." + method, ex); }
        }

        // Patches

        private static bool IsMe(Player p) => p != null && ReferenceEquals(p, GameState.Local);

        private static bool NoInertiaFor(MovementState state, out MovementContext mc)
        {
            mc = null;
            if (!_cfg.NoInertia || _stateContext == null || !Allowed) return false;
            mc = _stateContext(state);
            return mc != null && ReferenceEquals(mc, GameState.Local?.MovementContext);
        }

        private static void DirectionPrefix(MovePlayerState __instance)
        {
            try
            {
                if (_moveTime == null || !NoInertiaFor(__instance, out _)) return;
                _moveTime(__instance) = 0f;
                Vector2 d = __instance.Direction;
                if (d.sqrMagnitude > 0f) _prevDirection(__instance) = d;
            }
            catch (Exception ex) { Log.ErrorOnce("movement.direction", ex); }
        }

        private static void LandingPrefix(JumpLandingState __instance, out float __state)
        {
            __state = -1f;
            try { if (NoInertiaFor(__instance, out var mc)) __state = mc.SmoothedCharacterMovementSpeed; }
            catch { }
        }

        private static void LandingPostfix(JumpLandingState __instance, float __state)
        {
            if (__state < 0f) return;
            try
            {
                var mc = _stateContext(__instance);
                if (mc.SmoothedCharacterMovementSpeed < __state) mc.SmoothedCharacterMovementSpeed = __state;
            }
            catch (Exception ex) { Log.ErrorOnce("movement.landing", ex); }
        }

        private static void LandingJumpPrefix(MovementState __instance)
        {
            try { if (__instance is JumpLandingState && NoInertiaFor(__instance, out var mc)) mc.TryJump(); }
            catch (Exception ex) { Log.ErrorOnce("movement.landingjump", ex); }
        }

        private static void WeightPostfix(Physical __instance)
        {
            try
            {
                var me = GameState.Local;
                if (me == null || !ReferenceEquals(me.Physical, __instance) || !Allowed) return;
                bool noWeight = _cfg.NoWeight, noInertia = _cfg.NoInertia;
                if (!noWeight && !noInertia) return;

                if (noWeight)
                {
                    __instance.Overweight = 0f;
                    __instance.WalkOverweight = 0f;
                    __instance.SprintOverweight = 0f;
                    __instance.WalkSpeedLimit = 1f;
                }
                float inertia = __instance.Inertia;
                if (noInertia) inertia = 0f;
                else if (noWeight && _calculateValue != null) inertia = _calculateValue(__instance, __instance.BaseInertiaLimits, 0f);
                SetInertia(__instance, inertia);
                _invokeWeightUpdated?.Invoke(__instance);
            }
            catch (Exception ex) { Log.ErrorOnce("movement.weight", ex); }
        }

        private static void SetInertia(PhysicalBase p, float inertia)
        {
            var s = Comfort.Common.Singleton<GlobalConfiguration>.Instance.Inertia;
            p.Inertia = inertia;
            p.SprintAcceleration = VectorTools.InverseLerp(s.SprintAccelerationLimits, inertia);
            p.PreSprintAcceleration = VectorTools.Evaluate(s.PreSprintAccelerationLimits, inertia);
            p.MoveSideInertia = VectorTools.Evaluate(s.SideTime, inertia);
            p.MoveDiagonalInertia = VectorTools.Evaluate(s.DiagonalTime, inertia);
        }

        private static bool SpeedLimitPrefix(MovementContext __instance)
        {
            try { return !(_cfg.NoSlowdown && Allowed && ReferenceEquals(GameState.Local?.MovementContext, __instance)); }
            catch { return true; }
        }

        private static void MotionPrefix(MovementContext __instance, ref Vector3 motion)
        {
            try
            {
                if (!_cfg.SpeedHack || _cfg.Method != SpeedMethod.Speed || !Allowed || !ReferenceEquals(GameState.Local?.MovementContext, __instance)) return;
                float k = _cfg.Speed;
                motion.x *= k;
                motion.z *= k;
            }
            catch { }
        }

        private static void JumpPostfix(JumpPlayerState __instance)
        {
            try
            {
                if (!_cfg.HighJump || !Allowed || _jumpBoost == null) return;
                if (!ReferenceEquals(GameState.Local?.MovementContext, __instance.MovementContext)) return;
                _jumpBoost(__instance) *= Mathf.Sqrt(Mathf.Max(1f, _cfg.Jump));
            }
            catch { }
        }

        private static bool FallPrefix(EFT.HealthSystem.ActiveHealthController __instance, ref float __result)
        {
            try
            {
                if (!_cfg.NoFallDamage || !Allowed || !IsMe(__instance.Player)) return true;
                __result = 0f;
                return false;
            }
            catch { return true; }
        }

        // Teleport

        private static int _solidMask;

        private static void Teleport()
        {
            var me = GameState.Local;
            if (me == null || !Allowed || MenuSystem.IsOpen) return;
            try
            {
                if (_solidMask == 0) _solidMask = LayerMask.GetMask("LowPolyCollider", "HighPolyCollider", "Terrain");
                Vector3 dir = me.LookDirection; dir.y = 0f;
                if (dir.sqrMagnitude < 1e-4f) dir = me.Transform.forward;
                dir.y = 0f; dir.Normalize();

                Vector3 pos = me.Position;
                const float radius = 0.3f;
                float dist = Mathf.Clamp(_cfg.TeleportDistance, 0.5f, 10f);
                Vector3 low = pos + Vector3.up * 0.5f, high = pos + Vector3.up * 1.4f;
                if (Physics.CapsuleCast(low, high, radius, dir, out var hit, dist, _solidMask, QueryTriggerInteraction.Ignore))
                    dist = Mathf.Max(0f, hit.distance - 0.1f);
                if (dist < 0.2f) { MenuSystem.Toast("Teleport: blocked"); return; }

                Vector3 to = pos + dir * dist;
                if (Physics.Raycast(to + Vector3.up * 1f, Vector3.down, out var ground, 3f, _solidMask, QueryTriggerInteraction.Ignore))
                    to.y = ground.point.y + 0.02f;
                me.Teleport(to, false);
            }
            catch (Exception ex) { Log.ErrorOnce("movement.teleport", ex); }
        }

        // Frame

        private Player _player;
        private int _weightState = -1;
        private bool _slowOff;

        public override void Update()
        {
            if (Hotkey.Down(_cfg.SpeedKey))
            {
                if (_cfg.Method == SpeedMethod.Teleport && _cfg.SpeedHack) Teleport();
                else Flip(ref _cfg.SpeedHack, "Speed hack");
            }
            if (Hotkey.Down(_cfg.JumpKey)) Flip(ref _cfg.HighJump, "High jump");
            if (Hotkey.Down(_cfg.SilentKey)) Flip(ref _cfg.SilentSteps, "Silent steps");

            var me = GameState.InRaid ? GameState.Local : null;
            if (!ReferenceEquals(me, _player)) { _player = me; _weightState = -1; _slowOff = false; }
            if (me == null) return;
            bool allowed = Allowed;

            try
            {
                int state = allowed ? (_cfg.NoWeight ? 1 : 0) | (_cfg.NoInertia ? 2 : 0) : 0;
                if (state != _weightState)
                {
                    _weightState = state;
                    me.Physical?.OnWeightUpdated();
                }

                if (_cfg.InfiniteStamina && allowed && me.Physical != null)
                {
                    var ph = me.Physical;
                    Fill(ph.Stamina);
                    Fill(ph.HandsStamina);
                    Fill(ph.Oxygen);
                }

                bool slowOff = _cfg.NoSlowdown && allowed;
                if (slowOff && !_slowOff)
                {
                    var mc = me.MovementContext;
                    if (mc != null)
                        foreach (Player.ESpeedLimit cause in Enum.GetValues(typeof(Player.ESpeedLimit)))
                            mc.RemoveStateSpeedLimit(cause);
                }
                _slowOff = slowOff;
            }
            catch (Exception ex) { Log.ErrorOnce("movement.update", ex); }
        }

        private static void Fill(Stamina s)
        {
            if (s == null) return;
            float cap = s.TotalCapacity.Value;
            if (s.Current < cap) s.Current = cap;
            if (s.Overuse > 0f) s.Overuse = 0f;
        }

        private static void Flip(ref bool on, string name)
        {
            on = !on;
            MenuSystem.MarkDirty();
            MenuSystem.Toast(name + (on ? " on" : " off"));
        }

        public override void ListActive(List<string> into)
        {
            if (!Allowed) return;
            if (_cfg.SpeedHack)
                into.Add(_cfg.Method == SpeedMethod.Teleport ? "teleport " + _cfg.TeleportDistance.ToString("0.#") + "m" : "speed x" + _cfg.Speed.ToString("0.#"));
            if (_cfg.HighJump) into.Add("high jump");
            if (_cfg.InfiniteStamina) into.Add("infinite stamina");
            if (_cfg.NoWeight) into.Add("no weight");
            if (_cfg.NoInertia) into.Add("no inertia");
            if (_cfg.NoSlowdown) into.Add("no slowdown");
            if (_cfg.NoFallDamage) into.Add("no fall damage");
            if (_cfg.SilentSteps) into.Add("silent steps");
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Warning();
            ui.Tip(_cfg.Method == SpeedMethod.Teleport
                ? "While it's on, each press of the bind moves you\nforward the distance below, stopping short of walls"
                : "Moves you faster (walking, running and in the air)");
            ui.Toggle("Speed hack", ref _cfg.SpeedHack, ref _cfg.SpeedKey);
            using (ui.Disabled(!_cfg.SpeedHack))
            {
                ui.Tip("Speed: you move faster.\nTeleport: the bind moves you forward (it no longer switches it off)");
                ui.Enum("Method", ref _cfg.Method);
                if (_cfg.Method == SpeedMethod.Teleport) ui.Slider("Teleport distance", ref _cfg.TeleportDistance, 1f, 10f, 1, "m");
                else ui.Slider("Speed", ref _cfg.Speed, 1f, 4f, 1, "x");
            }
            ui.Tip("Jump higher (pairs well with no fall damage)");
            ui.Toggle("High jump", ref _cfg.HighJump, ref _cfg.JumpKey);
            using (ui.Disabled(!_cfg.HighJump)) ui.Slider("Jump height", ref _cfg.Jump, 1f, 6f, 1, "x");

            ui.Separator();
            ui.Tip("Stamina, arm stamina and breath stay full: no fatigue");
            ui.Toggle("Infinite stamina", ref _cfg.InfiniteStamina);
            ui.Tip("Carry anything without being overweight");
            ui.Toggle("No weight", ref _cfg.NoWeight);
            ui.Tip("Start, stop and turn as if you carried nothing");
            ui.Toggle("No inertia", ref _cfg.NoInertia);
            ui.Tip("Injuries, aiming, slopes, swamps, getting shot, armor\nand landings don't slow you down");
            ui.Toggle("No slowdown", ref _cfg.NoSlowdown);
            ui.Toggle("No fall damage", ref _cfg.NoFallDamage);
            ui.Tip("Your steps, sprints, jumps and gear rustle make no sound and raise\nno noise, so bots (and hearing mods like SAIN) can't hear you move");
            ui.Toggle("Silent steps", ref _cfg.SilentSteps, ref _cfg.SilentKey);
        }
    }
}
