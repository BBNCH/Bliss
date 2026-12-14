using System;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Aim
{
    internal static class SpiritHits
    {
        private static bool _installed;
        private static Func<Shot, Vector3, Vector3, LayerMask, PlayerSpirit> _find;
        private static FieldInfo _maskField;
        private static LayerMask _mask;
        private static bool _haveMask;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            try
            {
                var find = AccessTools.Method(typeof(Shot), "CheckCollisionWithSpirit");
                var check = AccessTools.Method(typeof(Shot), "CheckCollision", new[] { typeof(Vector3), typeof(Vector3) });
                _maskField = AccessTools.Field(typeof(BallisticsCalculatorConstants), "SpiritHitMask");
                if (find == null || check == null || _maskField == null) { Log.Error("Aim: spirit hit check not found"); return; }
                _find = AccessTools.MethodDelegate<Func<Shot, Vector3, Vector3, LayerMask, PlayerSpirit>>(find);
                Plugin.Harmony.Patch(check, prefix: new HarmonyMethod(typeof(SpiritHits), nameof(CheckPrefix)));
            }
            catch (Exception ex) { Log.ErrorOnce("spirit.patch", ex); }
        }

        private static void CheckPrefix(Shot __instance, Vector3 prevPosition, Vector3 nextPosition)
        {
            if (_find == null || !AimFeature.SilentAimOn) return;
            try
            {
                var me = GameState.Local;
                if (me == null || __instance.PlayerProfileID != me.ProfileId) return;
                if (!_haveMask) { _mask = (LayerMask)_maskField.GetValue(null); _haveMask = true; }
                var spirit = _find(__instance, prevPosition, nextPosition, _mask);
                if (spirit != null) spirit.PlayerSync();
            }
            catch (Exception ex) { Log.ErrorOnce("spirit.sync", ex); }
        }
    }
}
