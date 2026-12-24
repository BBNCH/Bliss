using System;
using System.Reflection;
using Audio.AmbientSubsystem;
using Bliss.Core;
using Bliss.Game;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Bliss.Features.Movement
{
    internal static class SilentSteps
    {
        public static Func<bool> On = () => false;

        public static void Init()
        {
            foreach (var name in new[] { "PlayStepSound", "DefaultPlay", "PlayLandingSound", "PlaySoundBank" }) Hooks.Enable(new StepPatch(name));
            Hooks.Enable(new GearPatch());
            Hooks.Enable(new SprintPatch());
            Hooks.Enable(new SurfacePatch());
            foreach (var name in new[] { "EmitStepNoise", "EmitJumpNoise" }) Hooks.Enable(new NoisePatch(name));
        }

        private static bool Me(Player p) => On() && p != null && ReferenceEquals(p, GameState.Local);

        private sealed class StepPatch : ModulePatch
        {
            private readonly string _name;
            public StepPatch(string name) : base("StepPatch " + name) => _name = name;
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), _name);

            [PatchPrefix, HarmonyPriority(Priority.First)]
            private static bool Prefix(Player __instance) => !Me(__instance);
        }

        private sealed class GearPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player), nameof(Player.PlayGearSound), new[] { typeof(SoundBank), typeof(float) });

            [PatchPrefix, HarmonyPriority(Priority.First)]
            private static bool Prefix(Player __instance, SoundBank bank) =>
                !(Me(__instance) && (bank == __instance._gearSoundBank || bank == __instance._gearFastSoundBank));
        }

        private sealed class SprintPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(SoundBank), nameof(SoundBank.Play));

            [PatchPrefix, HarmonyPriority(Priority.First)]
            private static bool Prefix(BetterSource source) => !(On() && source != null && source == GameState.Local?.NestedStepSoundSource);
        }

        private sealed class SurfacePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(PlayerStepLayerAudioController), nameof(PlayerStepLayerAudioController.Play));

            [PatchPrefix, HarmonyPriority(Priority.First)]
            private static bool Prefix(PlayerStepLayerAudioController __instance) => !(On() && Bridge.Same(GameState.Local?._specificStepAudioController, __instance));
        }

        private sealed class NoisePatch : ModulePatch
        {
            private readonly string _name;
            public NoisePatch(string name) : base("NoisePatch " + name) => _name = name;
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(MovementContext), _name);

            [PatchPrefix, HarmonyPriority(Priority.First)]
            private static bool Prefix(MovementContext __instance) => !(On() && Bridge.Same(GameState.Local?.MovementContext, __instance));
        }
    }
}
