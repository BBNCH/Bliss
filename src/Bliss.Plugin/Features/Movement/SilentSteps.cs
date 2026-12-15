using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Bliss.Core;
using Bliss.Game;
using CommonAssets.Scripts.Audio;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Movement
{
    internal static class SilentSteps
    {
        public static Func<bool> On = () => false;

        private static readonly List<KeyValuePair<MethodInfo, MethodInfo>> _gates = new List<KeyValuePair<MethodInfo, MethodInfo>>();
        private static readonly HashSet<string> _logged = new HashSet<string>();

        private static Action<Player> _playStep;
        private static Action<Player, float, bool> _gear;
        private static Action<Player, SoundBank, float, EAudioMovementState> _defaultPlay;
        private static Action<MovementContext, Vector3> _emitStep;
        private static Action<MovementContext, float> _emitJump;
        private static AccessTools.FieldRef<Player, Audio.AudioWeatherSystem.IPlayerStepAudioController> _stepLayer;
        private static AccessTools.FieldRef<Player, BetterSource> _stepSource;

        public static void Init()
        {
            try
            {
                var player = typeof(Player);
                var mc = typeof(MovementContext);
                var playStep = AccessTools.Method(player, "PlayStepSound");
                var gear = AccessTools.Method(player, "PlayGearSound", new[] { typeof(float), typeof(bool) });
                var defaultPlay = AccessTools.Method(player, "DefaultPlay");
                var playBank = AccessTools.Method(player, "PlaySoundBank", new[] { typeof(string) });
                var emitStep = AccessTools.Method(mc, "EmitStepNoise");
                var emitJump = AccessTools.Method(mc, "EmitJumpNoise");
                var bankPlay = AccessTools.Method(typeof(SoundBank), "Play");
                var layerPlay = AccessTools.Method(typeof(Audio.AudioWeatherSystem.IPlayerStepAudioController), "Play");
                if (playStep == null || gear == null || defaultPlay == null || emitStep == null || emitJump == null || bankPlay == null || layerPlay == null)
                {
                    Log.Error("Silent steps: a step sound method wasn't found");
                    return;
                }

                _playStep = AccessTools.MethodDelegate<Action<Player>>(playStep);
                _gear = AccessTools.MethodDelegate<Action<Player, float, bool>>(gear);
                _defaultPlay = AccessTools.MethodDelegate<Action<Player, SoundBank, float, EAudioMovementState>>(defaultPlay);
                _emitStep = AccessTools.MethodDelegate<Action<MovementContext, Vector3>>(emitStep);
                _emitJump = AccessTools.MethodDelegate<Action<MovementContext, float>>(emitJump);
                _stepLayer = AccessTools.FieldRefAccess<Player, Audio.AudioWeatherSystem.IPlayerStepAudioController>("_specificStepAudioController");
                _stepSource = AccessTools.FieldRefAccess<Player, BetterSource>("NestedStepSoundSource");

                Map(playStep, nameof(StepGate));
                Map(gear, nameof(GearGate));
                Map(defaultPlay, nameof(DefaultPlayGate));
                Map(emitStep, nameof(StepNoiseGate));
                Map(emitJump, nameof(JumpNoiseGate));
                Map(bankPlay, nameof(BankGate));
                Map(layerPlay, nameof(StepLayerGate));

                var transpiler = new HarmonyMethod(typeof(SilentSteps), nameof(GateTranspiler));
                var callers = new[]
                {
                    MoveNext(player, "CG_Run"), MoveNext(player, "CG_Sprint"), MoveNext(player, "CG_Gear"),
                    AccessTools.Method(player, "StateChangedHandler"),
                    AccessTools.Method(player, "PlayTurnSound"),
                    AccessTools.Method(mc, "DirectApplyMotion"),
                    AccessTools.Method(mc, "TryJump"),
                };
                foreach (var c in callers)
                {
                    if (c == null) { Log.Warn("Silent steps: a step sound caller wasn't found"); continue; }
                    Plugin.Harmony.Patch(c, transpiler: transpiler);
                }

                var playerPrefix = new HarmonyMethod(typeof(SilentSteps), nameof(PlayerPrefix)) { priority = Priority.First };
                foreach (var m in new[] { playStep, gear, defaultPlay, playBank })
                    if (m != null) Plugin.Harmony.Patch(m, prefix: playerPrefix);
                var noisePrefix = new HarmonyMethod(typeof(SilentSteps), nameof(NoisePrefix)) { priority = Priority.First };
                Plugin.Harmony.Patch(emitStep, prefix: noisePrefix);
                Plugin.Harmony.Patch(emitJump, prefix: noisePrefix);
            }
            catch (Exception ex) { Log.ErrorOnce("silentsteps.patch", ex); }
        }

        private static MethodBase MoveNext(Type outer, string coroutine)
        {
            var t = AccessTools.Inner(outer, coroutine);
            return t != null ? AccessTools.Method(t, "MoveNext") : null;
        }

        private static void Map(MethodInfo original, string gate) =>
            _gates.Add(new KeyValuePair<MethodInfo, MethodInfo>(original, AccessTools.Method(typeof(SilentSteps), gate)));

        // Whos silent

        private static bool Me(Player p) => p != null && ReferenceEquals(p, GameState.Local) && On();
        private static bool Me(MovementContext mc) => mc != null && ReferenceEquals(mc, GameState.Local?.MovementContext) && On();

        // Gates

        private static void StepGate(Player p) { if (!Me(p)) _playStep(p); }
        private static void GearGate(Player p, float volume, bool fast) { if (!Me(p)) _gear(p, volume, fast); }
        private static void DefaultPlayGate(Player p, SoundBank bank, float volume, EAudioMovementState state) { if (!Me(p)) _defaultPlay(p, bank, volume, state); }
        private static void StepNoiseGate(MovementContext mc, Vector3 motion) { if (!Me(mc)) _emitStep(mc, motion); }
        private static void JumpNoiseGate(MovementContext mc, float power) { if (!Me(mc)) _emitJump(mc, power); }

        private static void BankGate(SoundBank bank, BetterSource source, EnvironmentType env, float distance, float volume,
            float blend, bool forceStereo, bool oneShot)
        {
            var me = GameState.Local;
            if (me != null && source != null && _stepSource != null && ReferenceEquals(source, _stepSource(me)) && On()) return;
            bank.Play(source, env, distance, volume, blend, forceStereo, oneShot);
        }

        private static void StepLayerGate(Audio.AudioWeatherSystem.IPlayerStepAudioController layer, EAudioMovementState state,
            EnvironmentType env, float distance, float volume, float blend, bool forceStereo)
        {
            var me = GameState.Local;
            if (me != null && layer != null && _stepLayer != null && ReferenceEquals(layer, _stepLayer(me)) && On()) return;
            layer.Play(state, env, distance, volume, blend, forceStereo);
        }

        private static bool PlayerPrefix(Player __instance) => !Me(__instance);
        private static bool NoisePrefix(MovementContext __instance) => !Me(__instance);

        private static IEnumerable<CodeInstruction> GateTranspiler(IEnumerable<CodeInstruction> code, MethodBase original)
        {
            int n = 0;
            foreach (var ins in code)
            {
                if ((ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && ins.operand is MethodInfo m)
                {
                    foreach (var kv in _gates)
                        if (kv.Key.Equals(m))
                        {
                            ins.opcode = OpCodes.Call;
                            ins.operand = kv.Value;
                            n++;
                            break;
                        }
                }
                yield return ins;
            }
            string where = (original.DeclaringType?.Name ?? "?") + "." + original.Name;
            if (n == 0) Log.Warn("Silent steps: no step calls found in " + where);
            else if (_logged.Add(where)) Log.Detail($"Silent steps: gated {n} call(s) in {where}");
        }
    }
}
