using System;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.General
{
    [Phase(4)]
    public sealed class GeneralFeature : Feature
    {
        public enum CrossStyle { Cross, CrossDot, Dot, Circle }

        public sealed class Config
        {
            public bool Crosshair;
            public KeyCode CrosshairKey = KeyCode.None;
            public CrossStyle Style = CrossStyle.Cross;
            public float Size = 6f;
            public float Gap = 3f;
            public float Thickness = 2f;
            public Color Color = Hex.Parse("#A66FFE");
            public bool Outline = true;
            public bool HideWhenAiming = true;
            public bool FollowBarrel;

            public bool NoAfk;
        }

        private static Config _cfg = new Config();
        public override string Id => "general";
        public override object Settings => _cfg;
        public override string MenuCard => "General";

        // Setup

        public override void Init()
        {
            foreach (var name in new[] { "TryQuitApplication", "QuitApplication" })
            {
                try
                {
                    var m = AccessTools.Method(typeof(AFKMonitor), name);
                    if (m == null) Log.Error($"General: AFKMonitor.{name} not found");
                    else Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(GeneralFeature), nameof(AfkPrefix)));
                }
                catch (Exception ex) { Log.ErrorOnce("general.afk." + name, ex); }
            }
        }

        private static bool AfkPrefix()
        {
            if (!_cfg.NoAfk) return true;
            Log.Detail("General: AFK quit skipped");
            return false;
        }

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (_cfg.Crosshair) into.Add("crosshair");
            if (_cfg.NoAfk) into.Add("anti-afk");
        }

        public override void Update()
        {
            Hotkey.Toggle(_cfg.CrosshairKey, ref _cfg.Crosshair, "Crosshair");
        }

        // Crosshair

        private static readonly Color32 OutlineColor = new Color32(0, 0, 0, 190);

        public override void Draw2D()
        {
            if (!_cfg.Crosshair || !GameState.InRaid || Cameras.FreeCamFeature.Active) return;
            var me = GameState.Local;
            if (me == null) return;
            try
            {
                var fc = me.HandsController as Player.FirearmController;
                if (_cfg.HideWhenAiming && fc != null && fc.IsAiming) return;

                Vector2 c = Overlay2D.Center;
                if ((_cfg.FollowBarrel || Cameras.ThirdPersonFeature.Active) && fc != null && BarrelPoint(fc, out var sp)) c = sp;
                DrawCrosshair(c);
            }
            catch (Exception ex) { Log.ErrorOnce("general.crosshair", ex); }
        }

        private static bool BarrelPoint(Player.FirearmController fc, out Vector2 screen)
        {
            screen = default;
            var fp = fc.CurrentFireport;
            if (fp == null) return false;
            Vector3 o = fp.position, d = fc.WeaponDirection;
            if (d.sqrMagnitude < 0.5f) return false;
            Vector3 p = Physics.Raycast(o, d, out var hit, 1000f, GameState.LineOfSightMask) ? hit.point : o + d * 300f;
            return GameCamera.WorldToScreen(p, out screen);
        }

        private static void DrawCrosshair(Vector2 c)
        {
            float t = Mathf.Max(1f, Mathf.Round(_cfg.Thickness));
            float size = Mathf.Round(_cfg.Size), gap = Mathf.Round(_cfg.Gap);
            c = Overlay2D.SnapStroke(c, t);
            Color32 col = _cfg.Color;
            bool cross = _cfg.Style == CrossStyle.Cross || _cfg.Style == CrossStyle.CrossDot;
            bool dot = _cfg.Style == CrossStyle.CrossDot || _cfg.Style == CrossStyle.Dot;

            if (_cfg.Outline)
            {
                if (cross) Arms(c, size, gap, t, 1f, OutlineColor);
                if (dot) Square(c, DotSize(t) + 2f, OutlineColor);
                if (_cfg.Style == CrossStyle.Circle) Overlay2D.Circle(c, size, OutlineColor, t + 2f, 0, false);
            }
            if (cross) Arms(c, size, gap, t, 0f, col);
            if (dot) Square(c, DotSize(t), col);
            if (_cfg.Style == CrossStyle.Circle) Overlay2D.Circle(c, size, col, t, 0, false);
        }

        private static float DotSize(float t) => Mathf.Max(2f, t + (_cfg.Style == CrossStyle.Dot ? 2f : 0f));

        private static void Arms(Vector2 c, float len, float gap, float t, float grow, Color32 col)
        {
            float h = t * 0.5f;
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x + gap - grow, c.y - h - grow, c.x + gap + len + grow, c.y + h + grow), col);
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x - gap - len - grow, c.y - h - grow, c.x - gap + grow, c.y + h + grow), col);
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x - h - grow, c.y + gap - grow, c.x + h + grow, c.y + gap + len + grow), col);
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x - h - grow, c.y - gap - len - grow, c.x + h + grow, c.y - gap + grow), col);
        }

        private static void Square(Vector2 c, float s, Color32 col)
        {
            float h = s * 0.5f;
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x - h, c.y - h, c.x + h, c.y + h), col);
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Toggle("Crosshair", ref _cfg.Crosshair, ref _cfg.CrosshairKey);
            using (ui.Disabled(!_cfg.Crosshair))
            {
                ui.Enum("Style", ref _cfg.Style);
                bool hasArms = _cfg.Style != CrossStyle.Dot;
                using (ui.Disabled(!hasArms))
                    ui.Slider(_cfg.Style == CrossStyle.Circle ? "Radius" : "Size", ref _cfg.Size, 2f, 30f, 0, "px");
                using (ui.Disabled(_cfg.Style != CrossStyle.Cross && _cfg.Style != CrossStyle.CrossDot))
                    ui.Slider("Gap", ref _cfg.Gap, 0f, 20f, 0, "px");
                ui.Slider("Thickness", ref _cfg.Thickness, 1f, 6f, 0, "px");
                ui.ColorPicker("Color", ref _cfg.Color);
                ui.Toggle("Outline", ref _cfg.Outline);
                ui.Tip("Hide it while aiming down sights");
                ui.Toggle("Hide when aiming", ref _cfg.HideWhenAiming);
                ui.Tip("Follow where your barrel points");
                ui.Toggle("Follow barrel", ref _cfg.FollowBarrel);
            }

            ui.Separator();
            ui.Tip("Menus no longer quit after idling");
            ui.Toggle("Disable AFK timer", ref _cfg.NoAfk);
        }
    }
}
