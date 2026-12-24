using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using Comfort.Common;
using EFT;
using EFT.Animations;
using EFT.CameraControl;
using EFT.InventoryLogic;
using HarmonyLib;
using RenderStackStructure.Core;
using RenderStackStructure.ThermalVisionStructure;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using FX = RenderStackStructure.ImageEffects;

namespace Bliss.Features.Cameras
{
    [Order(180)]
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

        private static readonly Type[] ScreenEffects =
        {
            typeof(FX.FastVignetteStructure.FastVignette), typeof(FX.DoubleVisionStructure.DoubleVision), typeof(FX.HueFocusStructure.HueFocus),
            typeof(FX.RadialBlurStructure.RadialBlur), typeof(FX.BlendStructure.Blend), typeof(FX.WiggleStructure.Wiggle),
            typeof(FX.BloodOnScreenStructure.BloodOnScreen), typeof(FX.GrenadeFlashEffectStructure.GrenadeFlashScreenEffect),
            typeof(FX.EyeBurnStructure.EyeBurn), typeof(FX.FrostbiteStructure.FrostbiteEffect), typeof(FX.ScreenWaterStructure.ScreenWater),
            typeof(FX.RainScreenDropsStructure.RainScreenDrops), typeof(FX.TearsEffectStructure.TearsEffect), typeof(FX.InfectionEffectStructure.InfectionEffect),
        };

        public override void Init()
        {
            foreach (var effect in ScreenEffects) Hooks.Enable(new EffectPatch(effect));
            Hooks.Enable(new VisorPatch(typeof(FX.VisorEffectStructure.VisorEffect)));
            Hooks.Enable(new VisorPatch(typeof(FX.TextureMaskStructure.TextureMask)));
            Hooks.Enable(new NightPatch());
            Hooks.Enable(new HeadBobPatch());
            Hooks.Enable(new FlakesPatch());
        }

        private sealed class EffectPatch : ModulePatch
        {
            private readonly Type _effect;
            public EffectPatch(Type effect) : base("EffectPatch " + effect.Name) => _effect = effect;
            protected override MethodBase GetTargetMethod() => AccessTools.Method(_effect, "Render");

            [PatchPrefix]
            private static bool Prefix(ref RenderResult __result)
            {
                if (_hideEffects) __result = RenderResult.Skip;
                return !_hideEffects;
            }
        }

        private sealed class VisorPatch : ModulePatch
        {
            private readonly Type _effect;
            public VisorPatch(Type effect) : base("VisorPatch " + effect.Name) => _effect = effect;
            protected override MethodBase GetTargetMethod() => AccessTools.Method(_effect, "Render");

            [PatchPrefix]
            private static bool Prefix(ref RenderResult __result)
            {
                if (_hideVisor) __result = RenderResult.Skip;
                return !_hideVisor;
            }
        }

        private sealed class NightPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(FX.NightVisionStructure.NightVision), "Render");

            [PatchPrefix]
            private static bool Prefix(ref RenderResult __result)
            {
                if (!_hideVisor || _nOurs) return true;
                __result = RenderResult.Skip;
                return false;
            }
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
            HideNightLight();
        }

        public override void LateUpdate()
        {
            WeaponBob();
            UpdateFullbright();
            _flakes = FlakeShare * (LightVision.Level + (_light != null ? _light.intensity : 0f));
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

        private static bool BobWanted => _cfg.NoHeadBob && !GameState.Panic;

        private sealed class HeadBobPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.PropertyGetter(typeof(EFT.Animations.ValProcessor), nameof(EFT.Animations.ValProcessor.HeadBobbing));

            [PatchPostfix]
            private static void Postfix(EFT.Animations.ValProcessor __instance, ref float __result)
            {
                if (BobWanted && GameState.InRaid && __instance._isHeadBobbing) __result = 0f;
            }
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

        private void UpdateFullbright()
        {
            var cam = GameCamera.Current;
            bool want = _cfg.Fullbright && GameState.InRaid && GameState.CombatAllowed && cam != null;
            WorldSky.AmbientBoost = want ? 1f + Mathf.Clamp(_cfg.FullbrightAmbient, 0f, 100f) / 100f * 4f : 1f;
            try
            {
                if (!want) { LightOff(); return; }
                if (_light == null)
                {
                    var go = new GameObject("Bliss.Fullbright");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _light = go.AddComponent<Light>();
                    _light.type = LightType.Directional;
                    _light.shadows = LightShadows.None;
                    _light.color = new Color(1f, 0.97f, 0.92f);
                }
                _light.renderMode = LightVision.Mode;
                _light.intensity = Mathf.Clamp(_cfg.FullbrightLevel, 0f, 100f) / 100f * FullbrightIntensity;
                _light.transform.rotation = GameCamera.FillLightRotation(cam);
            }
            catch (Exception ex) { Log.ErrorOnce("vision.fullbright", ex); LightOff(); }
        }

        private void LightOff()
        {
            if (_light != null) UnityEngine.Object.Destroy(_light.gameObject);
            _light = null;
        }

        // Snowflakes

        private const float FlakeShare = 0.55f;
        private static float _flakes;

        private sealed class FlakesPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(SnowFlakes), nameof(SnowFlakes.UpdateLightProperties));

            [PatchPostfix]
            private static void Postfix(SnowFlakes __instance)
            {
                try
                {
                    LightVision.Snow = __instance;
                    var lights = __instance._lightsProperties;
                    if (_flakes <= 0f || lights == null || lights.Length == 0) return;
                    var first = lights[0];
                    first.color = (Vector3)first.color + Vector3.one * _flakes;
                    lights[0] = first;
                }
                catch (Exception ex) { Log.ErrorOnce("vision.flakes", ex); }
            }
        }

        // Thermal and night vision

        private Camera _cam;
        private EFT.CameraControl.ThermalVisionController _tv;
        private NightVisionController _nv;
        private static bool _tOurs, _nOurs;
        private ThermalStyle _tStyle;
        private ThermalVisionState _tWas;

        private void Forget(Camera cam)
        {
            _cam = cam;
            _tv = null;
            _nv = null;
            _tWas = null;
            _tOurs = _nOurs = _nightDark = false;
        }

        private static EmptyEffectController Controllers() => CameraManager.Instance?.EffectsController as EmptyEffectController;

        private void Thermal(bool want)
        {
            if (!want && !_tOurs) return;
            try
            {
                _tv ??= Controllers()?._thermalVisionController;
                var tv = _tv;
                if (tv?._thermalVision == null) { _tOurs = false; return; }
                if (want)
                {
                    if (!tv.On)
                    {
                        if (!_tOurs) _tWas = RenderStackInstance.FindRenderer(tv._cameraType)?.GetFeatureRenderer<ThermalVisionRenderer>()?._activeState;
                        tv.Switch(true);
                        tv._textureMaskEffect?.TryToEnable(tv, false);
                        _tOurs = true;
                        _tStyle = ThermalStyle.Light;
                    }
                    if (_tOurs && _tStyle != _cfg.Style)
                    {
                        _tStyle = _cfg.Style;
                        tv._thermalVision.ApplyState(tv._cameraType, Goggles(_tStyle));
                    }
                }
                else
                {
                    _tOurs = false;
                    if (tv.On) tv.Switch(false);
                    if (_tWas != null) tv._thermalVision.ApplyState(tv._cameraType, _tWas);
                    _tWas = null;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("vision.thermal", ex); _tv = null; _tOurs = false; }
        }

        private static ThermalVisionState Goggles(ThermalStyle style) => new ThermalVisionState(new ThermalVisionStateParameters
        {
            CurrentRampPalette = (SelectablePalette)((int)style - 1),
            DepthFade = 0.03f,
            ValuesCoefs = new RenderStackStructure.ThermalVisionStructure.ValuesCoefs(0.2f, 0.25f, -0.059f),
        });

        private void Night(bool want)
        {
            if (!want && !_nOurs) return;
            try
            {
                _nv ??= Controllers()?._nightVisionController;
                var nv = _nv;
                if (nv == null) { _nOurs = false; return; }
                if (want)
                {
                    if (!nv.On)
                    {
                        FillNight(nv);
                        nv.Switch(true);
                        nv._textureMaskEffect?.TryToEnable(nv, false);
                        _nOurs = true;
                    }
                }
                else
                {
                    _nOurs = false;
                    if (nv.On) nv.Switch(false);
                }
            }
            catch (Exception ex) { Log.ErrorOnce("vision.night", ex); _nv = null; _nOurs = false; }
        }

        private static void FillNight(NightVisionController nv)
        {
            if (nv._nightVisionEffect == null || nv._nightVisionEffect.Intensity > 0f) return;
            var templates = Singleton<ItemFactory>.Instance?.ItemTemplates;
            if (templates == null || !templates.TryGetValue(new MongoID(BaseGoggles), out var item)) return;
            var look = item.TryCast<INightVisionComponentTemplate>();
            if (look != null) nv.ApplySettings(look);
        }

        private const string BaseGoggles = "5a2c3a9486f774688b05e574";

        private bool _nightDark;

        private void HideNightLight()
        {
            if (!_hideVisor && !_nightDark) return;
            try
            {
                _nv ??= Controllers()?._nightVisionController;
                var effect = _nv?._nightVisionEffect;
                bool hide = effect != null && _hideVisor && !_nOurs && effect.IsEnabled;
                if (hide) effect._setupCommandBuffer?.Clear();
                else if (_nightDark) effect?.RebuildSetupCommandBuffer();
                _nightDark = hide;
            }
            catch (Exception ex) { Log.ErrorOnce("vision.nightlight", ex); }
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
