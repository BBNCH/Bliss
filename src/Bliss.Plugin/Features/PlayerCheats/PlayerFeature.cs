using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.HealthSystem;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Bliss.Features.PlayerCheats
{
    [Order(310)]
    public sealed class PlayerFeature : Feature
    {
        public sealed class Config
        {
            public bool GodMode;
            public KeyCode GodKey = KeyCode.None;
            public bool PerfectState;
            public bool NoAimPunch;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "player";
        public override object Settings => _cfg;
        public override string MenuCard => "Player";

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;
        private static bool God => _cfg.GodMode && Allowed;
        private static bool Safe(ActiveHealthController hc) => God && hc != null && ReferenceEquals(hc.Player, GameState.Local);

        private static readonly EBodyPart[] Parts =
            { EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg };

        public override void Init()
        {
            Hooks.Enable(new DamagePatch());
            Hooks.Enable(new HealthPatch());
            foreach (var name in new[] { "Kill", "DestroyBodyPart", "DoFracture", "DoContusion", "DoStun" }) Hooks.Enable(new HarmPatch(name));
            Hooks.Enable(new FlinchPatch());
            var one = new[] { typeof(UnityEngine.Vector3), typeof(float), typeof(float), typeof(float) };
            Hooks.Enable(new ShakePatch("AddForce", one));
            Hooks.Enable(new ShakePatch("AddForce", typeof(float), typeof(float), typeof(float)));
            Hooks.Enable(new ShakePatch("GrenadeShake", typeof(UnityEngine.Vector3), typeof(float)));
            Hooks.Enable(new ShakePatch("HardShake", typeof(float), typeof(float)));
            Hooks.Enable(new ShakePatch("HardShake", typeof(float)));
        }

        private sealed class DamagePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.ApplyDamage));

            [PatchPrefix]
            private static bool Prefix(ActiveHealthController __instance, ref float __result)
            {
                try
                {
                    if (!Safe(__instance)) return true;
                    __result = 0f;
                    return false;
                }
                catch { return true; }
            }
        }

        private sealed class HarmPatch : ModulePatch
        {
            private readonly string _name;
            public HarmPatch(string name) : base("HarmPatch " + name) => _name = name;
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ActiveHealthController), _name);

            [PatchPrefix]
            private static bool Prefix(ActiveHealthController __instance)
            {
                try { return !Safe(__instance); }
                catch { return true; }
            }
        }

        private sealed class HealthPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.ChangeHealth));

            [PatchPrefix]
            private static bool Prefix(ActiveHealthController __instance, float value)
            {
                try { return !(value < 0f && Safe(__instance)); }
                catch { return true; }
            }
        }

        private sealed class FlinchPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.ShotReactions));

            [PatchPrefix]
            private static bool Prefix(Player __instance)
            {
                try { return !(_cfg.NoAimPunch && Allowed && ReferenceEquals(__instance, GameState.Local)); }
                catch { return true; }
            }
        }

        private sealed class ShakePatch : ModulePatch
        {
            private readonly string _name;
            private readonly Type[] _args;
            public ShakePatch(string name, params Type[] args) : base($"ShakePatch {name} {args.Length}") { _name = name; _args = args; }
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ForceEffector), _name, _args);

            [PatchPrefix]
            private static bool Prefix(ForceEffector __instance)
            {
                try { return !(_cfg.NoAimPunch && Allowed && Bridge.Same(GameState.Local?.ProceduralWeaponAnimation?.ForceReact, __instance)); }
                catch { return true; }
            }
        }

        // Frame

        private float _nextHeal;

        public override void Update()
        {
            Hotkey.Toggle(_cfg.GodKey, ref _cfg.GodMode, "God mode");

            if (!_cfg.PerfectState || !Allowed) return;
            float now = Time.unscaledTime;
            if (now < _nextHeal) return;
            _nextHeal = now + 0.5f;
            try
            {
                var hc = GameState.Local?.ActiveHealthController;
                if (hc == null || !hc.IsAlive) return;
                var e = hc.Energy;
                if (e.Current < e.Maximum) hc.ChangeEnergy(e.Maximum - e.Current);
                var h = hc.Hydration;
                if (h.Current < h.Maximum) hc.ChangeHydration(h.Maximum - h.Current);
                foreach (var part in Parts)
                {
                    hc.RemoveNegativeEffects(part);
                    var v = hc.GetBodyPartHealth(part, false);
                    if (v.Current >= v.Maximum) continue;
                    float missing = v.Maximum - v.Current;
                    if (!hc.IsBodyPartDestroyed(part)) { hc.ChangeHealth(part, missing, DamageHelper.Existence); continue; }
                    hc.FullRestoreBodyPart(part);
                    hc.HealthChangedEventField?.Invoke(part, missing, DamageHelper.Existence);
                }
            }
            catch (Exception ex) { Log.ErrorOnce("player.perfect", ex); }
        }

        public override void ListActive(List<string> into)
        {
            if (!Allowed) return;
            if (_cfg.GodMode) into.Add("god mode");
            if (_cfg.PerfectState) into.Add("perfect state");
            if (_cfg.NoAimPunch) into.Add("no aim punch");
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Nothing hurts you and you can't die");
            ui.Toggle("God mode", ref _cfg.GodMode, ref _cfg.GodKey);
            ui.Tip("Energy and hydration stay full and you heal");
            ui.Toggle("Perfect physical state", ref _cfg.PerfectState);
            ui.Tip("Hits and explosions don't shake your view");
            ui.Toggle("No aim punch", ref _cfg.NoAimPunch);
        }
    }
}
