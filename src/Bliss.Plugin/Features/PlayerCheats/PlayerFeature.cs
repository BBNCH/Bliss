using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.PlayerCheats
{
    [Phase(8)]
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
        private static bool Mine(ActiveHealthController hc) => hc != null && ReferenceEquals(hc.Player, GameState.Local);

        private static readonly EBodyPart[] Parts =
            { EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg };

        public override void Init()
        {
            var hc = typeof(ActiveHealthController);
            int n = 0;
            n += PatchAll(hc, "ApplyDamage", nameof(DamagePrefix));
            n += PatchAll(hc, "Kill", nameof(BlockPrefix));
            n += PatchAll(hc, "DestroyBodyPart", nameof(BlockPrefix));
            n += PatchAll(hc, "DoBleed", nameof(BlockPrefix));
            n += PatchAll(hc, "DoFracture", nameof(BlockPrefix));
            n += PatchAll(hc, "DoContusion", nameof(BlockPrefix));
            n += PatchAll(hc, "DoStun", nameof(BlockPrefix));
            n += PatchAll(hc, "ChangeHealth", nameof(ChangeHealthPrefix));
            n += PatchAll(typeof(Player), "ShotReactions", nameof(ShotReactionsPrefix));
            var fe = AccessTools.TypeByName("ForceEffector");
            if (fe != null)
            {
                n += PatchAll(fe, "AddForce", nameof(ForcePrefix));
                n += PatchAll(fe, "GrenadeShake", nameof(ForcePrefix));
                n += PatchAll(fe, "HardShake", nameof(ForcePrefix));
            }
            else Log.Error("Player: ForceEffector not found; no aim punch won't stop explosion shakes");
            _healthChanged = AccessTools.Field(hc, "HealthChangedEvent");
            if (_healthChanged == null) Log.Error("Player: HealthChangedEvent not found; perfect state leaves black limb penalties");
            Log.Detail($"Player: {n} methods patched");
        }

        private static int PatchAll(Type type, string name, string prefix)
        {
            int n = 0, found = 0;
            foreach (var m in AccessTools.GetDeclaredMethods(type))
            {
                if (m.Name != name || m.IsAbstract) continue;
                found++;
                try
                {
                    Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(PlayerFeature), prefix));
                    n++;
                }
                catch (Exception ex)
                {
                    var inner = ex;
                    while (inner.InnerException != null) inner = inner.InnerException;
                    Log.Detail($"Player: {type.Name}.{name}({m.GetParameters().Length} args) can't be patched ({inner.GetType().Name}); skipped");
                }
            }
            if (found == 0) Log.Error($"Player: {type.Name}.{name} not found");
            return n;
        }

        // Patches

        private static bool DamagePrefix(ActiveHealthController __instance, ref float __result)
        {
            try
            {
                if (!God || !Mine(__instance)) return true;
                __result = 0f;
                return false;
            }
            catch { return true; }
        }

        private static bool BlockPrefix(ActiveHealthController __instance)
        {
            try { return !(God && Mine(__instance)); }
            catch { return true; }
        }

        private static bool ChangeHealthPrefix(ActiveHealthController __instance, float value)
        {
            try { return !(value < 0f && God && Mine(__instance)); }
            catch { return true; }
        }

        private static bool ShotReactionsPrefix(Player __instance)
        {
            try { return !(_cfg.NoAimPunch && Allowed && ReferenceEquals(__instance, GameState.Local)); }
            catch { return true; }
        }

        private static bool ForcePrefix(object __instance)
        {
            try
            {
                if (!_cfg.NoAimPunch || !Allowed) return true;
                var pwa = GameState.Local?.ProceduralWeaponAnimation;
                return pwa == null || !ReferenceEquals(pwa.ForceReact, __instance);
            }
            catch { return true; }
        }

        // Frame

        private float _nextHeal;
        private static FieldInfo _healthChanged;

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
                    (_healthChanged?.GetValue(hc) as Action<EBodyPart, float, DamageInfo>)?.Invoke(part, missing, DamageHelper.Existence);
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
