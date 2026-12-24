using System;
using Bliss.Core;
using EFT.Weather;
using Il2CppInterop.Runtime.InteropTypes;
using RenderStackStructure.AmbientLightStructure;
using RenderStackStructure.CloudsStructure;
using RenderStackStructure.Core;
using RenderStackStructure.PbrSkyStructure;

namespace Bliss.Game
{
    internal static class WorldSky
    {
        private static IntPtr _at;
        private static WeatherControllerRs _weather;
        private static PbrSky _sky;
        private static CloudsProfile _clouds;

        public static WeatherControllerRs Weather { get { Find(); return _weather; } }
        public static PbrSky Sky { get { Find(); return _sky; } }
        public static CloudsProfile Clouds { get { Find(); return _clouds; } }

        public static float Night
        {
            get
            {
                var sky = Sky;
                return sky != null ? 1f - Mathf.Clamp01(sky._colorValues.LerpValue) : 0f;
            }
        }

        // Ambient light

        public delegate (float Keep, Color Add) AmbientChange(Color own, float night);

        public static AmbientChange AmbientTint;
        public static float AmbientBoost = 1f;
        private const float NightFloor = 0.004f;

        private static PbrSky _lit;
        private static PbrSkyOverrides _litWas;

        public static unsafe void UpdateAmbient()
        {
            try
            {
                var sky = AmbientTint != null || AmbientBoost > 1f ? Sky : null;
                var own = sky != null ? (PbrSkyAmbient*)sky._harmonicsResult.m_Buffer : null;
                if (_lit != null && (own == null || !Bridge.Same(sky, _lit))) AmbientBack();
                if (own == null) return;
                var light = sky.Lighting;
                var set = light.Baseline;
                if (_lit == null) { _lit = sky; _litWas = set.Overrides; }
                float night = Night, floor = NightFloor * night;
                ref var o = ref set.Overrides;
                o.TopAmbient = Changed(own->Top, night, floor);
                o.ForwardAmbient = Changed(own->Forward, night, floor);
                o.BackwardAmbient = Changed(own->Backward, night, floor);
                o.SideAmbient = Changed(((Color)own->Left + (Color)own->Right) * 0.5f, night, floor);
                o.BounceAmbient = Changed(own->Bounce, night, floor);
                o.AddAmbient = Changed(own->Uniform, night, 0f);
                o.AddTopAmbient = Changed(own->AdditionalTop, night, 0f);
                light.Baseline = set;
            }
            catch (Exception ex) { Log.ErrorOnce("sky.ambient", ex); }
        }

        private static AmbientOverride Changed(Color own, float night, float floor)
        {
            float keep = 1f;
            Color add = default;
            if (AmbientTint != null) (keep, add) = AmbientTint(own, night);
            if (AmbientBoost > 1f)
            {
                Color now = own * keep + add;
                float missing = floor - Mathf.Max(now.r, Mathf.Max(now.g, now.b));
                if (missing > 0f) add += new Color(missing, missing, missing, 0f);
                keep *= AmbientBoost;
                add *= AmbientBoost;
            }
            return new AmbientOverride(new Color(add.r, add.g, add.b, 1f), keep);
        }

        private static void AmbientBack()
        {
            var light = _lit.Lighting;
            _lit = null;
            var set = light.Baseline;
            set.Overrides = _litWas;
            light.Baseline = set;
        }

        // Lookup

        private static void Find()
        {
            IntPtr at = WeatherController.Instance is Il2CppObjectBase now ? now.Pointer : IntPtr.Zero;
            if (at != _at)
            {
                _at = at;
                _weather = at != IntPtr.Zero ? new WeatherControllerRs(at) : null;
                _sky = null;
                _clouds = null;
            }
            if (_weather is null) return;
            if (_weather == null) { _weather = null; _sky = null; _clouds = null; return; }
            if (_sky == null) _sky = _weather._sky?.TryCast<PbrSky>();
            if (_clouds is null) _clouds = RenderStackInstance.GetFeature<IClouds>()?.TryCast<Clouds>()?.Profile;
        }
    }
}
