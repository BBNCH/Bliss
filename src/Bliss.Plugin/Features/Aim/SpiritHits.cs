using System;
using System.Reflection;
using Bliss.Core;
using EFT.Ballistics;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Bliss.Features.Aim
{
    // Far bots are spirits

    internal static class SpiritHits
    {
        private static bool _installed;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            Hooks.Enable(new SpiritPatch());
        }

        private sealed class SpiritPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Shot), nameof(Shot.CheckCollision),
                new[] { typeof(UnityEngine.Vector3), typeof(UnityEngine.Vector3) });

            [PatchPrefix]
            private static void Prefix(Shot __instance, UnityEngine.Vector3 prevPosition, UnityEngine.Vector3 nextPosition)
            {
                if (!AimFeature.SilentAimOn) return;
                try
                {
                    if (!Ballistics.Mine(__instance)) return;
                    var spirit = __instance.CheckCollisionWithSpirit(prevPosition, nextPosition, BallisticsCalculatorConstants.SpiritHitMask);
                    if (spirit != null) spirit.PlayerSync();
                }
                catch (Exception ex) { Log.ErrorOnce("spirit.sync", ex); }
            }
        }
    }
}
