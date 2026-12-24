using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.InputSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Bliss.Features.Movement
{
    [Order(120)]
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

        public override void Init()
        {
            Hooks.Enable(new TotalWeightPatch());
            Hooks.Enable(new EliteWeightPatch());
            Hooks.Enable(new InertiaPatch());
            Hooks.Enable(new SpeedPatch());
            Hooks.Enable(new TopSpeedPatch());
            Hooks.Enable(new HighJumpPatch());
            Hooks.Enable(new ReversePatch());
            Hooks.Enable(new LandingPatch());
            Hooks.Enable(new LandingJumpPatch());
            Hooks.Enable(new FallPatch());
            Hooks.Enable(new SlowdownPatch());

            SilentSteps.On = () => _cfg.SilentSteps && Allowed;
            SilentSteps.Init();
        }

        private static bool Mine(MovementContext mc) => mc != null && Bridge.Same(GameState.Local?.MovementContext, mc);

        private static bool NoInertiaFor(MovementState state, out MovementContext mc)
        {
            mc = null;
            if (!_cfg.NoInertia || !Allowed) return false;
            mc = state.MovementContext;
            return Mine(mc);
        }

        private sealed class ReversePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MovePlayerState), nameof(MovePlayerState.UpdateMovementDirection));

            [PatchPrefix]
            private static void Prefix(MovePlayerState __instance)
            {
                try
                {
                    if (!NoInertiaFor(__instance, out _)) return;
                    __instance.moveTime = 0f;
                    Vector2 d = __instance.Direction;
                    if (d.sqrMagnitude > 0f) __instance.prevDirection = d;
                }
                catch (Exception ex) { Log.ErrorOnce("movement.direction", ex); }
            }
        }

        private sealed class LandingPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(JumpLandingState), nameof(JumpLandingState.ManualAnimatorMoveUpdate));

            [PatchPrefix]
            private static void Prefix(JumpLandingState __instance, out float __state)
            {
                __state = -1f;
                try { if (NoInertiaFor(__instance, out var mc)) __state = mc.SmoothedCharacterMovementSpeed; }
                catch (Exception ex) { Log.ErrorOnce("movement.landing", ex); }
            }

            [PatchPostfix]
            private static void Postfix(JumpLandingState __instance, float __state)
            {
                if (__state < 0f) return;
                try
                {
                    var mc = __instance.MovementContext;
                    if (mc.SmoothedCharacterMovementSpeed < __state) mc.SmoothedCharacterMovementSpeed = __state;
                }
                catch (Exception ex) { Log.ErrorOnce("movement.landing", ex); }
            }
        }

        private sealed class LandingJumpPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MoveInputTranslator), nameof(MoveInputTranslator.TranslateCommand));

            [PatchPrefix]
            private static void Prefix(MoveInputTranslator __instance, ECommand command)
            {
                if (command != ECommand.Jump || !_cfg.NoInertia || !Allowed) return;
                try
                {
                    var me = __instance._controller;
                    if (me != null && ReferenceEquals(me, GameState.Local) && me.CurrentManagedState is JumpLandingState) me.MovementContext.TryJump();
                }
                catch (Exception ex) { Log.ErrorOnce("movement.landingjump", ex); }
            }
        }

        private static bool Weightless(Inventory inventory) =>
            _cfg.NoWeight && Allowed && Bridge.Same(GameState.Local.InventoryController?.Inventory, inventory);

        private sealed class TotalWeightPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(Inventory), nameof(Inventory.__ctor_b__24_0));

            [PatchPostfix]
            private static void Postfix(Inventory __instance, ref float __result)
            {
                try { if (Weightless(__instance)) __result = 0f; }
                catch (Exception ex) { Log.ErrorOnce("movement.weight", ex); }
            }
        }

        private sealed class EliteWeightPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(Inventory), nameof(Inventory.__ctor_b__24_1));

            [PatchPostfix]
            private static void Postfix(Inventory __instance, ref float __result)
            {
                try { if (Weightless(__instance)) __result = 0f; }
                catch (Exception ex) { Log.ErrorOnce("movement.weight", ex); }
            }
        }

        private static void Weigh(Inventory inventory, bool tell)
        {
            if (inventory == null) return;
            inventory.TotalWeight.SetDirty();
            inventory.TotalWeightEliteSkill.SetDirty();
            if (tell) inventory._onWeightUpdated.Invoke();
        }

        private sealed class InertiaPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(Physical), nameof(Physical.OnWeightUpdated));

            [PatchPostfix]
            private static void Postfix(Physical __instance)
            {
                try
                {
                    if (!_cfg.NoInertia || !Allowed || !Bridge.Same(GameState.Local?.Physical, __instance)) return;
                    SetInertia(__instance, 0f);
                    __instance.InvokeWeightRelatedValuesUpdate();
                }
                catch (Exception ex) { Log.ErrorOnce("movement.inertia", ex); }
            }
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

        private sealed class SlowdownPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MovementContext), nameof(MovementContext.AddStateSpeedLimit),
                new[] { typeof(float), typeof(Player.ESpeedLimit) });

            [PatchPrefix]
            private static bool Prefix(MovementContext __instance)
            {
                try { return !(_cfg.NoSlowdown && Allowed && Mine(__instance)); }
                catch { return true; }
            }
        }

        internal static float Faster => _cfg.SpeedHack && _cfg.Method == SpeedMethod.Speed && Allowed ? _cfg.Speed : 1f;

        private sealed class SpeedPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(MovementContext), nameof(MovementContext.ApplyMotion));

            [PatchPrefix]
            private static void Prefix(MovementContext __instance, ref UnityEngine.Vector3 motion)
            {
                try
                {
                    float faster = Faster;
                    if (faster == 1f || !Mine(__instance)) return;
                    motion.x *= faster;
                    motion.z *= faster;
                }
                catch (Exception ex) { Log.ErrorOnce("movement.speed", ex); }
            }
        }

        private sealed class TopSpeedPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(MovementContext), nameof(MovementContext.DirectApplyMotion));

            [PatchPrefix]
            private static void Prefix(MovementContext __instance, UnityEngine.Vector3 motion, float deltaTime, out float __state)
            {
                __state = -1f;
                try
                {
                    float faster = Faster;
                    if ((faster == 1f && !(_cfg.HighJump && Allowed)) || !Mine(__instance)) return;
                    var body = __instance.CharacterController;
                    float limit = body.SpeedLimit;
                    if (limit < 0f) return;
                    __state = limit;
                    body.SpeedLimit = new Vector2(limit * faster, deltaTime > 0f ? Mathf.Max(0f, motion.y / deltaTime) : 0f).magnitude;
                }
                catch (Exception ex) { Log.ErrorOnce("movement.topspeed", ex); }
            }

            [PatchFinalizer]
            private static Exception Finalizer(MovementContext __instance, float __state, Exception __exception)
            {
                if (__state >= 0f) __instance.CharacterController.SpeedLimit = __state;
                return __exception;
            }
        }

        private sealed class HighJumpPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(JumpPlayerState), nameof(JumpPlayerState.Enter));

            [PatchPostfix]
            private static void Postfix(JumpPlayerState __instance)
            {
                try
                {
                    if (!_cfg.HighJump || !Allowed || !Mine(__instance.MovementContext)) return;
                    __instance._skilledBoost *= Mathf.Sqrt(Mathf.Max(1f, _cfg.Jump));
                }
                catch (Exception ex) { Log.ErrorOnce("movement.jump", ex); }
            }
        }

        private sealed class FallPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(EFT.HealthSystem.ActiveHealthController), nameof(EFT.HealthSystem.ActiveHealthController.HandleFall));

            [PatchPrefix]
            private static bool Prefix(EFT.HealthSystem.ActiveHealthController __instance, ref float __result)
            {
                try
                {
                    if (!_cfg.NoFallDamage || !Allowed || !ReferenceEquals(__instance.Player, GameState.Local)) return true;
                    __result = 0f;
                    return false;
                }
                catch { return true; }
            }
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
        private Inventory _carried;
        private int _weightState = -1;
        private bool _slowOff;

        public override void Update()
        {
            if (Hotkey.Down(_cfg.SpeedKey))
            {
                if (_cfg.Method == SpeedMethod.Teleport && _cfg.SpeedHack) Teleport();
                else Hotkey.Flip(ref _cfg.SpeedHack, "Speed hack");
            }
            Hotkey.Toggle(_cfg.JumpKey, ref _cfg.HighJump, "High jump");
            Hotkey.Toggle(_cfg.SilentKey, ref _cfg.SilentSteps, "Silent steps");

            var me = GameState.InRaid ? GameState.Local : null;
            bool allowed = Allowed;

            try
            {
                if (!ReferenceEquals(me, _player))
                {
                    _player = me;
                    _weightState = -1;
                    _slowOff = false;
                    Weigh(_carried, false);
                    _carried = null;
                }
                if (me == null) return;

                int state = allowed ? (_cfg.NoWeight ? 1 : 0) | (_cfg.NoInertia ? 2 : 0) : 0;
                if (state != _weightState)
                {
                    _weightState = state;
                    var inventory = me.InventoryController?.Inventory;
                    _carried = (state & 1) != 0 ? inventory : null;
                    Weigh(inventory, true);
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
                ? "Each press moves you forward the distance below"
                : "Move faster");
            ui.Toggle("Speed hack", ref _cfg.SpeedHack, ref _cfg.SpeedKey);
            using (ui.Disabled(!_cfg.SpeedHack))
            {
                ui.Tip("Speed moves you faster, Teleport steps you forward");
                ui.Enum("Method", ref _cfg.Method);
                if (_cfg.Method == SpeedMethod.Teleport) ui.Slider("Teleport distance", ref _cfg.TeleportDistance, 1f, 10f, 1, "m");
                else ui.Slider("Speed", ref _cfg.Speed, 1f, 6f, 1, "x");
            }
            ui.Tip("Jump higher");
            ui.Toggle("High jump", ref _cfg.HighJump, ref _cfg.JumpKey);
            using (ui.Disabled(!_cfg.HighJump)) ui.Slider("Jump height", ref _cfg.Jump, 1f, 6f, 1, "x");

            ui.Separator();
            ui.Tip("Stamina and breath stay full");
            ui.Toggle("Infinite stamina", ref _cfg.InfiniteStamina);
            ui.Tip("Everything you carry weighs nothing");
            ui.Toggle("No weight", ref _cfg.NoWeight);
            ui.Tip("Start, stop and turn as if you carried nothing");
            ui.Toggle("No inertia", ref _cfg.NoInertia);
            ui.Tip("Nothing slows you down");
            ui.Toggle("No slowdown", ref _cfg.NoSlowdown);
            ui.Tip("Falls never hurt you");
            ui.Toggle("No fall damage", ref _cfg.NoFallDamage);
            ui.Tip("Bots can't hear you move");
            ui.Toggle("Silent steps", ref _cfg.SilentSteps, ref _cfg.SilentKey);
        }
    }
}
