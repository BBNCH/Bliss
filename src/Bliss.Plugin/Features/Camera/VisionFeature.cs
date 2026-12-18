using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT.Animations;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    [Phase(7)]
    public sealed class VisionFeature : Feature
    {
        public enum ThermalStyle { Light, Fusion, Rainbow, WhiteHot, BlackHot }

        public sealed class Config
        {
            public bool NoEffects;
            public bool NoVisor;
            public bool Thermal;
            public KeyCode ThermalKey = KeyCode.None;
            public ThermalStyle Style = ThermalStyle.Light;
            public float Brightness = 60f;
            public bool NoFog = true;
            public bool NightVision;
            public KeyCode NightVisionKey = KeyCode.None;
            public bool NoHeadBob;
            public bool Fullbright;
            public KeyCode FullbrightKey = KeyCode.None;
            public float FullbrightLevel = 50f;
            public float FullbrightAmbient;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "vision";
        public override object Settings => _cfg;
        public override string MenuCard => "Camera";
        public override int MenuOrder => 0;

        private static bool _hideEffects, _hideVisor;

        private static readonly string[] EffectTypes =
        {
            "CC_FastVignette", "CC_DoubleVision", "CC_HueFocus", "CC_RadialBlur", "CC_Blend", "CC_Wiggle",
            "BloodOnScreen", "GrenadeFlashScreenEffect", "EyeBurn", "FrostbiteEffect", "ScreenWater", "RainScreenDrops",
        };
        private static readonly string[] VisorTypes = { "VisorEffect", "BSG.CameraEffects.TextureMask" };

        private static Action<ThermalVision, bool> _thermalSwitch;
        private static Action<BSG.CameraEffects.NightVision, bool> _nightSwitch;
        private static Action<BSG.CameraEffects.TextureMask, BSG.CameraEffects.ITextureMaskHolder, bool> _maskHold;

        public override void Init()
        {
            int patched = Patch(EffectTypes, nameof(EffectPrefix)) + Patch(VisorTypes, nameof(VisorPrefix));
            Log.Detail($"Vision: {patched} screen effects patched");

            try
            {
                var nvType = typeof(BSG.CameraEffects.NightVision);
                var preCull = AccessTools.Method(nvType, "OnPreCull");
                var idField = AccessTools.Field(nvType, "_nightVisionOn");
                if (preCull == null || idField == null) Log.Warn("Vision: NightVision.OnPreCull not found, no visor keeps the goggle picture");
                else
                {
                    _nvOnId = (int)idField.GetValue(null);
                    _nvCB = AccessTools.FieldRefAccess<BSG.CameraEffects.NightVision, UnityEngine.Rendering.CommandBuffer>("_nightVisionCB");
                    _nvSsaa = AccessTools.Field(nvType, "_ssaaPropagator");
                    _nvSetMat = _nvSsaa != null ? AccessTools.Method(_nvSsaa.FieldType, "SetNightVisionMaterial") : null;
                    Plugin.Harmony.Patch(preCull, prefix: new HarmonyMethod(typeof(VisionFeature), nameof(NightPreCullPrefix)));
                }
            }
            catch (Exception ex) { Log.ErrorOnce("vision.nvpatch", ex); }

            try
            {
                _thermalSwitch = Delegate<Action<ThermalVision, bool>>(typeof(ThermalVision), "Switch");
                _nightSwitch = Delegate<Action<BSG.CameraEffects.NightVision, bool>>(typeof(BSG.CameraEffects.NightVision), "Switch");
                _maskHold = Delegate<Action<BSG.CameraEffects.TextureMask, BSG.CameraEffects.ITextureMaskHolder, bool>>(
                    typeof(BSG.CameraEffects.TextureMask), "TryToEnable");
            }
            catch (Exception ex) { Log.ErrorOnce("vision.init", ex); }

            try
            {
                _isHeadBob = AccessTools.FieldRefAccess<EFT.Animations.ValProcessor, bool>("_isHeadBobbing");
                var getter = AccessTools.PropertyGetter(typeof(EFT.Animations.ValProcessor), "HeadBobbing");
                if (getter == null) Log.Error("Vision: EFT.Animations.ValProcessor.HeadBobbing not found");
                else Plugin.Harmony.Patch(getter, postfix: new HarmonyMethod(typeof(VisionFeature), nameof(HeadBobPostfix)));
            }
            catch (Exception ex) { Log.ErrorOnce("vision.headbob.patch", ex); }
        }

        private static T Delegate<T>(Type type, string name) where T : Delegate
        {
            var m = AccessTools.Method(type, name);
            if (m == null) { Log.Error($"Vision: {type.Name}.{name} not found"); return null; }
            return AccessTools.MethodDelegate<T>(m);
        }

        private static int Patch(string[] types, string prefix)
        {
            int n = 0;
            foreach (var name in types)
            {
                try
                {
                    var t = AccessTools.TypeByName(name);
                    var m = t != null ? AccessTools.Method(t, "OnRenderImage") : null;
                    if (m == null) { Log.Warn($"Vision: {name}.OnRenderImage not found"); continue; }
                    Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(VisionFeature), prefix));
                    n++;
                }
                catch (Exception ex) { Log.ErrorOnce("vision.patch." + name, ex); }
            }
            return n;
        }

        private static int _nvOnId;
        private static AccessTools.FieldRef<BSG.CameraEffects.NightVision, UnityEngine.Rendering.CommandBuffer> _nvCB;
        private static System.Reflection.FieldInfo _nvSsaa;
        private static System.Reflection.MethodInfo _nvSetMat;
        private static readonly object[] _nullMaterial = { null };

        private static bool NightPreCullPrefix(BSG.CameraEffects.NightVision __instance)
        {
            if (!_hideVisor || _nOurs || __instance == null) return true;
            try
            {
                if (!__instance.On) return true;
                Shader.SetGlobalFloat(_nvOnId, 0f);
                _nvCB(__instance)?.Clear();
                var prop = _nvSsaa?.GetValue(__instance) as UnityEngine.Object;
                if (prop != null) _nvSetMat?.Invoke(prop, _nullMaterial);
                return false;
            }
            catch (Exception ex) { Log.ErrorOnce("vision.nvskip", ex); return true; }
        }

        private static bool EffectPrefix(object[] __args) => !_hideEffects || !Pass(__args);
        private static bool VisorPrefix(object[] __args) => !_hideVisor || !Pass(__args);

        private static bool Pass(object[] args)
        {
            try
            {
                Graphics.Blit(args[0] as RenderTexture, args[1] as RenderTexture);
                return true;
            }
            catch { return false; }
        }

        // Frame

        public override void Update()
        {
            Hotkey.Toggle(_cfg.ThermalKey, ref _cfg.Thermal, "Thermal vision");
            Hotkey.Toggle(_cfg.NightVisionKey, ref _cfg.NightVision, "Night vision");
            Hotkey.Toggle(_cfg.FullbrightKey, ref _cfg.Fullbright, "Fullbright");

            bool raid = GameState.InRaid;
            bool allowed = raid && GameState.CombatAllowed;
            _hideEffects = _cfg.NoEffects && allowed;
            _hideVisor = _cfg.NoVisor && raid && !GameState.Panic;
            WeaponBob();

            Camera cam = null;
            try { cam = raid ? EFT.CameraControl.CameraManager.Instance?.Camera : null; } catch { }
            if (cam != _cam) Forget(cam);

            bool light = _cfg.Style == ThermalStyle.Light;
            Thermal(_cfg.Thermal && !light && allowed);
            LightVision.Apply(cam, _cfg.Thermal && light && allowed, _cfg.Brightness / 100f * LightVision.FullIntensity, _cfg.NoFog);
            Night(_cfg.NightVision && !_cfg.Thermal && allowed);
        }

        public override void LateUpdate()
        {
            WeaponBob();
            UpdateFullbright();
        }

        public override void ListActive(List<string> into)
        {
            if (_tOurs || LightVision.Active) into.Add("thermal vision");
            if (_nOurs) into.Add("night vision");
            if (_hideVisor) into.Add("no visor");
            if (_hideEffects) into.Add("no effects");
            if (_cfg.NoHeadBob) into.Add("no head bob");
            if (_cfg.Fullbright) into.Add("fullbright");
        }

        // No head bob

        private static AccessTools.FieldRef<EFT.Animations.ValProcessor, bool> _isHeadBob;
        private static bool BobWanted => _cfg.NoHeadBob && !GameState.Panic;

        private static void HeadBobPostfix(EFT.Animations.ValProcessor __instance, ref float __result)
        {
            try
            {
                if (BobWanted && GameState.InRaid && _isHeadBob != null && _isHeadBob(__instance)) __result = 0f;
            }
            catch { }
        }

        private ProceduralWeaponAnimation _bobPwa;
        private bool _walkOff;

        private void WeaponBob()
        {
            ProceduralWeaponAnimation pwa = null;
            try { pwa = GameState.InRaid ? GameState.Local?.ProceduralWeaponAnimation : null; } catch { }
            if (!ReferenceEquals(pwa, _bobPwa))
            {
                if (_walkOff) RestoreWalk();
                _bobPwa = pwa;
            }
            if (_bobPwa == null) return;
            try
            {
                if (BobWanted)
                {
                    if ((_bobPwa.Mask & EProceduralAnimationMask.Walking) != 0) { _bobPwa.WalkEffectorEnabled = false; _walkOff = true; }
                }
                else if (_walkOff) RestoreWalk();
            }
            catch (Exception ex) { Log.ErrorOnce("vision.walk", ex); }
        }

        private void RestoreWalk()
        {
            _walkOff = false;
            try { if (_bobPwa != null) _bobPwa.WalkEffectorEnabled = true; }
            catch { }
        }

        // Fullbright

        private const float FullbrightIntensity = 0.6f;
        private Light _light;
        private TOD_Sky _ambientSky;
        private float _dayAmbient, _nightAmbient;

        private void UpdateFullbright()
        {
            var cam = GameCamera.Current;
            bool want = _cfg.Fullbright && GameState.InRaid && GameState.CombatAllowed && cam != null;
            try
            {
                if (!want) { LightOff(); AmbientOff(); return; }
                if (_light == null)
                {
                    var go = new GameObject("Bliss.Fullbright");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _light = go.AddComponent<Light>();
                    _light.type = LightType.Directional;
                    _light.shadows = LightShadows.None;
                    _light.color = new Color(1f, 0.97f, 0.92f);
                    _light.renderMode = LightRenderMode.ForcePixel;
                }
                _light.intensity = Mathf.Clamp(_cfg.FullbrightLevel, 0f, 100f) / 100f * FullbrightIntensity;
                _light.transform.rotation = GameCamera.FillLightRotation(cam);

                if (_cfg.FullbrightAmbient > 0.5f) AmbientOn();
                else AmbientOff();
            }
            catch (Exception ex) { Log.ErrorOnce("vision.fullbright", ex); LightOff(); }
        }

        private void LightOff()
        {
            if (_light != null) UnityEngine.Object.Destroy(_light.gameObject);
            _light = null;
        }

        private void AmbientOn()
        {
            var sky = Bliss.Features.World.AtmosphereFeature.Sky();
            if (sky == null || sky.Day == null || sky.Night == null) return;
            if (_ambientSky != sky)
            {
                AmbientOff();
                _ambientSky = sky;
                _dayAmbient = sky.Day.AmbientMultiplier;
                _nightAmbient = sky.Night.AmbientMultiplier;
            }
            float k = 1f + Mathf.Clamp(_cfg.FullbrightAmbient, 0f, 100f) / 100f * 4f;
            sky.Day.AmbientMultiplier = _dayAmbient * k;
            sky.Night.AmbientMultiplier = Mathf.Max(_nightAmbient, 0.2f) * k;
        }

        private void AmbientOff()
        {
            if (_ambientSky == null) return;
            try
            {
                if (_ambientSky.Day != null) _ambientSky.Day.AmbientMultiplier = _dayAmbient;
                if (_ambientSky.Night != null) _ambientSky.Night.AmbientMultiplier = _nightAmbient;
            }
            catch { }
            _ambientSky = null;
        }

        // Thermal night vision

        private Camera _cam;
        private ThermalVision _tv;
        private BSG.CameraEffects.NightVision _nv;
        private static bool _tOurs, _nOurs;
        private bool _noisy, _stuck, _blurred, _glitch, _pixelated;
        private EFT.InventoryLogic.ThermalVisionComponent.SelectablePalette _palette;

        private void Forget(Camera cam)
        {
            _cam = cam;
            _tv = cam != null ? cam.GetComponent<ThermalVision>() : null;
            _nv = cam != null ? cam.GetComponent<BSG.CameraEffects.NightVision>() : null;
            _tOurs = _nOurs = false;
        }

        private void Thermal(bool want)
        {
            var tv = _tv;
            if (tv == null || _thermalSwitch == null) { _tOurs = false; return; }
            try
            {
                if (want)
                {
                    if (!tv.On)
                    {
                        if (!_tOurs)
                        {
                            _noisy = tv.IsNoisy; _stuck = tv.IsFpsStuck; _blurred = tv.IsMotionBlurred;
                            _glitch = tv.IsGlitch; _pixelated = tv.IsPixelated;
                            _palette = tv.ThermalVisionUtilities.CurrentRampPalette;
                        }
                        _thermalSwitch(tv, true);
                        _maskHold?.Invoke(tv.TextureMask, tv, false);
                        _tOurs = true;
                    }
                    if (_tOurs)
                    {
                        tv.IsNoisy = tv.IsFpsStuck = tv.IsMotionBlurred = tv.IsGlitch = tv.IsPixelated = false;
                        tv.ThermalVisionUtilities.CurrentRampPalette = (EFT.InventoryLogic.ThermalVisionComponent.SelectablePalette)((int)_cfg.Style - 1);
                    }
                }
                else if (_tOurs)
                {
                    _tOurs = false;
                    if (tv.On) _thermalSwitch(tv, false);
                    tv.IsNoisy = _noisy; tv.IsFpsStuck = _stuck; tv.IsMotionBlurred = _blurred;
                    tv.IsGlitch = _glitch; tv.IsPixelated = _pixelated;
                    tv.ThermalVisionUtilities.CurrentRampPalette = _palette;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("vision.thermal", ex); _tv = null; _tOurs = false; }
        }

        private void Night(bool want)
        {
            var nv = _nv;
            if (nv == null || _nightSwitch == null) { _nOurs = false; return; }
            try
            {
                if (want)
                {
                    if (!nv.On)
                    {
                        _nightSwitch(nv, true);
                        _maskHold?.Invoke(nv.TextureMask, nv, false);
                        _nOurs = true;
                    }
                }
                else if (_nOurs)
                {
                    _nOurs = false;
                    if (nv.On) _nightSwitch(nv, false);
                }
            }
            catch (Exception ex) { Log.ErrorOnce("vision.night", ex); _nv = null; _nOurs = false; }
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Hides pain, blur, blood, flashbang and other screen effects");
            ui.Toggle("No effects", ref _cfg.NoEffects);
            ui.Tip("Hides visor glass, mask overlays and the night vision tint");
            ui.Toggle("No visor", ref _cfg.NoVisor);
            ui.Tip("No camera or weapon bob");
            ui.Toggle("No head bob", ref _cfg.NoHeadBob);
            ui.Tip("Lights up whatever you look at");
            ui.Toggle("Fullbright", ref _cfg.Fullbright, ref _cfg.FullbrightKey);
            using (ui.Disabled(!_cfg.Fullbright))
            {
                ui.Slider("Fullbright level", ref _cfg.FullbrightLevel, 10f, 100f, 0, "%");
                ui.Tip("Brighter sky light too (night maps)");
                ui.Slider("Ambient boost", ref _cfg.FullbrightAmbient, 0f, 100f, 0, "%");
            }
            ui.Tip("Light brightens dark maps, the others are thermal palettes");
            ui.Toggle("Thermal vision", ref _cfg.Thermal, ref _cfg.ThermalKey);
            using (ui.Disabled(!_cfg.Thermal))
            {
                ui.Enum("Style", ref _cfg.Style);
                using (ui.Disabled(!_cfg.Thermal || _cfg.Style != ThermalStyle.Light))
                {
                    ui.Slider("Brightness", ref _cfg.Brightness, 10f, 150f, 0, "%");
                    ui.Toggle("No fog", ref _cfg.NoFog);
                }
            }
            using (ui.Disabled(_cfg.Thermal))
            {
                ui.Tip("Thermal wins when both are on");
                ui.Toggle("Night vision", ref _cfg.NightVision, ref _cfg.NightVisionKey);
            }
        }
    }
}
