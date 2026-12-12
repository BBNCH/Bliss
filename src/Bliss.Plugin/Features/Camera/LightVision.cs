using System;
using System.Collections.Generic;
using Bliss.Core;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    internal static class LightVision
    {
        private static Camera _cam;
        private static Light _light;
        private static bool _on, _fogOff, _unityFog;
        private static readonly List<Behaviour> _disabled = new List<Behaviour>();
        private static readonly List<PrismEffects> _prism = new List<PrismEffects>();

        public static bool Active => _on;
        public static bool FogHidden => _on && _fogOff;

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
                    _light.renderMode = LightRenderMode.ForcePixel;
                }

                _light.intensity = brightness;
                _light.transform.rotation = Bliss.Render.GameCamera.FillLightRotation(cam);

                if (noFog && !_fogOff) FogOff(cam);
                else if (!noFog && _fogOff) FogOn();
                if (_fogOff) RenderSettings.fog = false;
            }
            catch (Exception ex) { Log.ErrorOnce("vision.light", ex); Off(); }
        }

        private static void FogOff(Camera cam)
        {
            _fogOff = true;
            _unityFog = RenderSettings.fog;
            foreach (var b in cam.GetComponents<Behaviour>())
            {
                if (b == null || !b.enabled) continue;
                if (b is TOD_Scattering || b is MBOIT_Scattering) { b.enabled = false; _disabled.Add(b); }
            }
            foreach (var p in cam.GetComponents<PrismEffects>())
                if (p != null && p.useFog) { p.useFog = false; _prism.Add(p); }
        }

        private static void FogOn()
        {
            _fogOff = false;
            foreach (var b in _disabled) if (b != null) b.enabled = true;
            foreach (var p in _prism) if (p != null) p.useFog = true;
            _disabled.Clear();
            _prism.Clear();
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
