using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx.Bootstrap;
using Bliss.Core;
using Bliss.Features.Loot;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT.InventoryLogic;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Hud
{
    [Phase(8)]
    public sealed class WatermarkFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled = true;
            public KeyCode Key = KeyCode.None;
            public float Size = 12f;
            public bool Counts = true;
            public bool SelfPrice = true;
            public Color Color = Hex.Parse("#E9DDFF");
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "watermark";
        public override object Settings => _cfg;
        public override string MenuCard => "HUD";
        public override int MenuOrder => 0;

        internal static float BottomFromTop { get; private set; }

        private static readonly Dictionary<string, string> MapNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "bigmap", "Customs" }, { "factory4_day", "Factory" }, { "factory4_night", "Night Factory" },
            { "Woods", "Woods" }, { "Shoreline", "Shoreline" }, { "Interchange", "Interchange" },
            { "laboratory", "The Lab" }, { "RezervBase", "Reserve" }, { "Lighthouse", "Lighthouse" },
            { "TarkovStreets", "Streets" }, { "Sandbox", "Ground Zero" }, { "Sandbox_high", "Ground Zero" },
            { "Labyrinth", "Labyrinth" }, { "hideout", "Hideout" },
        };

        private string _build, _mode;
        private int _frames;
        private float _fpsClock, _fps;
        private float _nextCount, _nextPrice;
        private string _countLine = "", _priceLine = "";

        public override void Init()
        {
            try
            {
                var when = File.GetLastWriteTime(typeof(WatermarkFeature).Assembly.Location);
                _build = when.ToString("MMM d yyyy", CultureInfo.InvariantCulture).ToLowerInvariant();
            }
            catch { _build = "?"; }
            _mode = "Local";
        }

        private static Rect _dropHit;
        private static int _dropFrame = -10;

        public override void Update()
        {
            if (Time.frameCount - _dropFrame <= 2 && Cursor.visible && Input.GetMouseButtonDown(0) &&
                _dropHit.Contains(Input.mousePosition))
                MenuSystem.ToggleFromClick();

            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Watermark");

            _frames++;
            _fpsClock += Time.unscaledDeltaTime;
            if (_fpsClock >= 0.5f) { _fps = _frames / _fpsClock; _frames = 0; _fpsClock = 0f; }

            if (!_cfg.Enabled || !GameState.InRaid) return;
            float now = Time.unscaledTime;
            if (_cfg.Counts && now >= _nextCount) { _nextCount = now + 0.5f; Count(); }
            if (_cfg.SelfPrice && now >= _nextPrice) { _nextPrice = now + 2f; Price(); }
        }

        private void Count()
        {
            int bosses = 0, pmcs = 0, scavs = 0, ai = 0, humans = 0;
            foreach (var s in GameState.Players)
            {
                if (s.IsAI) ai++; else humans++;
                switch (s.Kind)
                {
                    case PlayerKind.Boss: bosses++; break;
                    case PlayerKind.Pmc: pmcs++; break;
                    case PlayerKind.Scav:
                    case PlayerKind.PlayerScav: scavs++; break;
                }
            }
            _countLine = $"Bosses: {bosses} | PMCs: {pmcs} | Scavs: {scavs} | AIs: {ai}" + (humans > 0 ? $" | Players: {humans}" : "");
        }

        private void Price()
        {
            try
            {
                var eq = GameState.Local?.Profile?.Inventory?.Equipment;
                if (eq == null) { _priceLine = ""; return; }
                Prices.Ensure();
                float total = 0f;
                foreach (var item in eq.GetAllItems())
                    if (item != eq) total += Prices.Of(item);
                _priceLine = "Self price: " + Prices.Format(total);
            }
            catch (Exception ex) { Log.ErrorOnce("watermark.price", ex); _priceLine = ""; }
        }

        private static string MapName()
        {
            var id = GameState.World?.LocationId;
            if (string.IsNullOrEmpty(id)) return "Menu";
            return MapNames.TryGetValue(id, out var n) ? n : id;
        }

        private string _first, _firstMap, _firstMode;
        private int _firstFps = -1;

        private string FirstLine(bool raid)
        {
            int fps = Mathf.RoundToInt(_fps);
            string map = raid ? MapName() : "Menu";
            if (_first == null || fps != _firstFps || map != _firstMap || !ReferenceEquals(_mode, _firstMode))
            {
                _firstFps = fps; _firstMap = map; _firstMode = _mode;
                _first = $"Bliss.vip for SPT | Build date: {_build} | {fps} fps | {map} | {_mode}";
            }
            return _first;
        }

        public override void Draw2D()
        {
            BottomFromTop = 0f;
            if (!_cfg.Enabled) return;
            bool raid = GameState.InRaid;

            using (HudLayer.Get().Use())
            {
                var font = Fonts.For(TextScope.Hud, Weight.SemiBold);
                float size = _cfg.Size;
                float line = Text2D.LineHeight(size);
                float icon = Mathf.Round(line * 1.15f);
                float left = 8f, top = Overlay2D.Height - 6f;

                var drop = Images.Droplet;
                float x = left;
                if (drop != null)
                {
                    var dr = new Rect(left, top - icon, icon, icon);
                    _dropHit = new Rect(dr.x - 4f, dr.y - 4f, dr.width + 8f, dr.height + 8f);
                    _dropFrame = Time.frameCount;
                    bool hot = Cursor.visible && _dropHit.Contains(Input.mousePosition);
                    if (hot) dr = new Rect(dr.x - 1.5f, dr.y - 1.5f, dr.width + 3f, dr.height + 3f);
                    Overlay2D.Image(drop, dr, hot ? Color.white : new Color(1f, 1f, 1f, 0.92f));
                    x += icon + 5f;
                }

                Color c = _cfg.Color;
                float y = top - Mathf.Max(0f, (icon - line) * 0.5f);
                Text2D.Draw(FirstLine(raid), new Vector2(x, y), size, c, TextAlignmentOptions.TopLeft, font);
                y -= line;

                if (raid && _cfg.Counts && _countLine.Length > 0)
                {
                    Text2D.Draw(_countLine, new Vector2(x, y), size, c, TextAlignmentOptions.TopLeft, font);
                    y -= line;
                }
                if (raid && _cfg.SelfPrice && _priceLine.Length > 0)
                {
                    Text2D.Draw(_priceLine, new Vector2(x, y), size, c, TextAlignmentOptions.TopLeft, font);
                    y -= line;
                }
                BottomFromTop = Overlay2D.Height - Mathf.Min(y, top - icon);
            }
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Top left: build, FPS, map, bot counts and your gear value");
            ui.Toggle("Watermark", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Toggle("Bot counts", ref _cfg.Counts);
                ui.Toggle("Self price", ref _cfg.SelfPrice);
                ui.Slider("Watermark text size", ref _cfg.Size, 9f, 18f, 0, "px");
                ui.ColorPicker("Watermark color", ref _cfg.Color);
            }
        }
    }
}
