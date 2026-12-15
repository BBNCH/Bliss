using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.World
{
    internal static class RainSeasons
    {
        private static readonly FieldInfo _state = AccessTools.Field(typeof(RainController), "_state");
        private static readonly Type _start = AccessTools.Inner(typeof(RainController), "StateSummer");
        private static readonly Type _winter = AccessTools.Inner(typeof(RainController), "AbstractStateWinter");

        public static void Restart(RainController rc)
        {
            object state = _state?.GetValue(rc);
            if (state == null || state.GetType() == _start) return;

            if (_winter != null && _winter.IsInstanceOfType(state))
            {
                Enable(rc, "_wetRenderer", true);
                Enable(rc, "_rippleController", true);
                Activate(rc, "_rainFallDrops", true);
                Activate(rc, "_rainSplashController", true);
                Enable(rc, "_snowRippleController", false);
                if (Get(rc, "_snowFlakes") is Component flakes && flakes != null)
                {
                    Set(flakes, "StormFactor", 0f);
                    flakes.gameObject.SetActive(false);
                }
            }

            if (Get(rc, "_snowWetRenderer") is Behaviour snow && snow != null)
            {
                Set(snow, "WinterShow", false);
                Set(snow, "SpringSnowFactor", Vector3.zero);
                Set(snow, "StormEnabled", false);
                snow.enabled = false;
            }
            var wet = AccessTools.Field(typeof(RainController), "_wetRenderer")?.FieldType;
            if (wet != null) SetStatic(wet, "WetOffMaskUsed", false);

            Shader.DisableKeyword("WINTER_SNOW");
            Shader.SetGlobalVector("_SpringSnowFactor", Vector4.zero);
            Shader.SetGlobalFloat("_SurfaceSnowIntensity", 0f);
            Shader.SetGlobalFloat("_StormEnabled", 0f);

            AccessTools.Method(state.GetType(), "Dispose")?.Invoke(state, null);
            _state.SetValue(rc, null);
        }

        public static Vector3 SpringSnow()
        {
            try
            {
                var f = AccessTools.Field(typeof(EFT.Weather.SeasonsSettings), "SpringSnowFactorDefault");
                if (f?.GetValue(null) is Vector3 v) return v;
            }
            catch { }
            return Vector3.zero;
        }

        private static object Get(RainController rc, string field) => AccessTools.Field(typeof(RainController), field)?.GetValue(rc);

        private static void Enable(RainController rc, string field, bool on)
        {
            if (Get(rc, field) is Behaviour b && b != null) b.enabled = on;
        }

        private static void Activate(RainController rc, string field, bool on)
        {
            if (Get(rc, field) is Component c && c != null) c.gameObject.SetActive(on);
        }

        private static void Set(object o, string name, object value)
        {
            var t = o.GetType();
            var setter = AccessTools.Property(t, name)?.GetSetMethod(true);
            if (setter != null) { setter.Invoke(o, new[] { value }); return; }
            AccessTools.Field(t, name)?.SetValue(o, value);
        }

        private static void SetStatic(Type t, string name, object value)
        {
            var setter = AccessTools.Property(t, name)?.GetSetMethod(true);
            if (setter != null && setter.IsStatic) setter.Invoke(null, new[] { value });
        }
    }
}
