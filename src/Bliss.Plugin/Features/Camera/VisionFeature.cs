using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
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
            Log.Info($"Vision: {patched} screen effects patched");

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
            if (Hotkey.Down(_cfg.ThermalKey)) Flip(ref _cfg.Thermal, "Thermal vision");
            if (Hotkey.Down(_cfg.NightVisionKey)) Flip(ref _cfg.NightVision, "Night vision");

            bool raid = GameState.InRaid;
            bool allowed = raid && GameState.CombatAllowed;
            _hideEffects = _cfg.NoEffects && allowed;
            _hideVisor = _cfg.NoVisor && raid;

            Camera cam = null;
            try { cam = raid ? EFT.CameraControl.CameraManager.Instance?.Camera : null; } catch { }
            if (cam != _cam) Forget(cam);

            bool light = _cfg.Style == ThermalStyle.Light;
            Thermal(_cfg.Thermal && !light && allowed);
            LightVision.Apply(cam, _cfg.Thermal && light && allowed, _cfg.Brightness / 100f * LightVision.FullIntensity, _cfg.NoFog);
            Night(_cfg.NightVision && !_cfg.Thermal && allowed);
        }

        private static void Flip(ref bool on, string name)
        {
            on = !on;
            MenuSystem.MarkDirty();
            MenuSystem.Toast(name + (on ? " on" : " off"));
        }

        public override void ListActive(List<string> into)
        {
            if (_tOurs || LightVision.Active) into.Add("thermal vision");
            if (_nOurs) into.Add("night vision");
            if (_hideVisor) into.Add("no visor");
            if (_hideEffects) into.Add("no effects");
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
            ui.Tip("Hides injury and status screen effects: pain, double vision,\nblur, tremor, blood, flashbang whiteout, frost, water");
            ui.Toggle("No effects", ref _cfg.NoEffects);
            ui.Tip("Hides face shield and visor glass, goggle and gas mask overlays,\nand the green picture of your night vision goggles");
            ui.Toggle("No visor", ref _cfg.NoVisor);
            ui.Tip("Light: dark maps lit up and no fog, colours kept.\nThe others are the game's thermal palettes");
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
