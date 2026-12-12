using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    [Phase(7)]
    public sealed class ZoomFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.Z;
            public float Fov = 20f;
            public bool SlowMouse = true;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "zoom";
        public override object Settings => _cfg;
        public override string MenuCard => "Camera";
        public override int MenuOrder => 30;

        private static float _t;
        private static float _lookScale = 1f;

        public override void Init()
        {
            Overlay.BeforeDraw += Apply;
            try
            {
                var rotate = AccessTools.Method(typeof(Player), "Rotate");
                if (rotate == null) Log.Error("Zoom: Player.Rotate not found");
                else Plugin.Harmony.Patch(rotate, prefix: new HarmonyMethod(typeof(ZoomFeature), nameof(RotatePrefix)));
            }
            catch (Exception ex) { Log.ErrorOnce("zoom.patch", ex); }
        }

        public override void ListActive(List<string> into)
        {
            if (_cfg.Enabled) into.Add("zoom");
        }

        private static void RotatePrefix(Player __instance, ref Vector2 deltaRotation)
        {
            try
            {
                if (_lookScale < 0.999f && _cfg.SlowMouse && ReferenceEquals(__instance, GameState.Local)) deltaRotation *= _lookScale;
            }
            catch { }
        }

        private static void Apply()
        {
            try
            {
                bool held = _cfg.Enabled && GameState.InRaid && !MenuSystem.IsOpen && Hotkey.Held(_cfg.Key);
                _t = Mathf.MoveTowards(_t, held ? 1f : 0f, Time.unscaledDeltaTime / 0.12f);
                _lookScale = 1f;
                var cam = GameCamera.Current;
                if (_t <= 0f || cam == null) return;

                float game = CameraOverride.GameFov(cam);
                float target = Mathf.Min(_cfg.Fov, game);
                float e = _t * _t * (3f - 2f * _t);
                float fov = Mathf.Lerp(game, target, e);
                CameraOverride.Fov(cam, fov);
                _lookScale = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(game * 0.5f * Mathf.Deg2Rad);
            }
            catch (Exception ex) { Log.ErrorOnce("zoom", ex); }
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Hold the key to zoom in");
            ui.Toggle("Zoom", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Slider("Zoom FOV", ref _cfg.Fov, 5f, 60f, 0, "°");
                ui.Tip("Slows mouse look while zoomed, so aiming feels the same");
                ui.Toggle("Slow mouse while zoomed", ref _cfg.SlowMouse);
            }
        }
    }
}
