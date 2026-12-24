using System;
using System.Reflection;
using Bliss.Core;
using EFT.InputSystem;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;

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
            Hooks.Enable(new InputPatch());
        }

        private sealed class InputPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(InputNodeAbstract), nameof(InputNodeAbstract.TranslateInput));

            [PatchPrefix]
            private static bool Prefix(InputNodeAbstract __instance, Il2CppSystem.Collections.Generic.List<ECommand> commands,
                ref Il2CppStructArray<float> axes, ref ECursorResult shouldLockCursor)
            {
                bool menu = MenuSystem.IsOpen;
                if ((!menu && !BlockForCamera) || !(__instance is InputTree)) return true;
                try
                {
                    commands?.Clear();
                    if (axes != null) axes.AsSpan().Clear();
                }
                catch (Exception ex) { Log.ErrorOnce("input-block", ex); }
                shouldLockCursor = menu ? ECursorResult.ShowCursor : ECursorResult.LockCursor;
                return false;
            }
        }
    }
}
