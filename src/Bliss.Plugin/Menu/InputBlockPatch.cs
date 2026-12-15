using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using EFT.InputSystem;
using HarmonyLib;

namespace Bliss.Menu
{
    internal static class InputBlockPatch
    {
        private static bool _applied;

        internal static bool BlockForCamera;

        internal static void Apply()
        {
            if (_applied) return;
            _applied = true;
            try
            {
                MethodInfo target = AccessTools.Method(typeof(InputNodeAbstract), "TranslateInput");
                if (target == null) { Log.Error("Input block: InputNodeAbstract.TranslateInput not found; menu won't block game input"); return; }
                Plugin.Harmony.Patch(target, prefix: new HarmonyMethod(typeof(InputBlockPatch), nameof(Prefix)));
                Log.Detail("Input block patch applied");
            }
            catch (Exception ex) { Log.ErrorOnce("input-block.patch", ex); }
        }

        private static bool Prefix(InputNodeAbstract __instance, List<ECommand> commands, ref float[] axes, ref ECursorResult shouldLockCursor)
        {
            if (!(__instance is InputTree)) return true;
            bool menu = MenuSystem.IsOpen;
            if (!menu && !BlockForCamera) return true;
            commands?.Clear();
            if (axes != null) Array.Clear(axes, 0, axes.Length);
            shouldLockCursor = menu ? ECursorResult.ShowCursor : ECursorResult.LockCursor;
            return false;
        }
    }
}
