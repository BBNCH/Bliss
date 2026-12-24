using System;
using Bliss.Core;
using RenderStackStructure.Core;
using RenderStackStructure.GlobalFogStructure;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    internal static class LightVision
    {
        private static Camera _cam;
        private static Light _light;
        private static bool _on, _fogOff, _unityFog;
        private static GlobalFog _levelFog;

        public static bool Active => _on;
        public static bool FogHidden => _on && _fogOff;
        public static float Level => _on && _light != null ? _light.intensity : 0f;

        public static SnowFlakes Snow;
        public static LightRenderMode Mode => Snow != null ? LightRenderMode.ForceVertex : LightRenderMode.ForcePixel;

        public const float FullIntensity = 0.4f;

        public static void Apply(Camera cam, bool want, float brightness, bool noFog)
        {
            try
            {
                if (!want || cam == null) { Off(); return; }
                if (_on && cam != _cam) Off();
                if (!_on)
                {
                    _on = true;
                    _cam = cam;
                    var go = new GameObject("Bliss.LightVision");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _light = go.AddComponent<Light>();
                    _light.type = LightType.Directional;
                    _light.shadows = LightShadows.None;
                    _light.color = Color.white;
                }

                _light.renderMode = Mode;
                _light.intensity = brightness;
                _light.transform.rotation = Bliss.Render.GameCamera.FillLightRotation(cam);

                if (noFog && !_fogOff) FogOff();
                else if (!noFog && _fogOff) FogOn();
                if (_fogOff) RenderSettings.fog = false;
            }
            catch (Exception ex) { Log.ErrorOnce("vision.light", ex); Off(); }
        }

        private static void FogOff()
        {
            _fogOff = true;
            _unityFog = RenderSettings.fog;
            var fog = RenderStackInstance.GetFeature<GlobalFog>();
            if (fog != null && fog.IsEnabled) { fog.IsEnabled = false; _levelFog = fog; }
        }

        private static void FogOn()
        {
            _fogOff = false;
            if (_levelFog != null) _levelFog.IsEnabled = true;
            _levelFog = null;
            RenderSettings.fog = _unityFog;
        }

        public static void Off()
        {
            if (!_on) return;
            _on = false;
            try
            {
                if (_fogOff) FogOn();
                if (_light != null) UnityEngine.Object.Destroy(_light.gameObject);
            }
            catch (Exception ex) { Log.ErrorOnce("vision.light.off", ex); }
            _light = null;
            _cam = null;
        }
    }
}
