using System;
using SPTushonka.Reflection.Patching;

namespace Bliss.Core
{
    internal static class Hooks
    {
        public static bool Enable(ModulePatch patch)
        {
            try
            {
                patch.Enable();
                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"{FeatureRegistry.Current ?? "core"}: {patch.GetType().Name} not applied ({ex.GetBaseException().Message})");
                return false;
            }
        }
    }
}
