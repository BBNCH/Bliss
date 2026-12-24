using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Hud
{
    [Order(130)]
    public sealed class FeatureListFeature : Feature
    {
        public enum Detail { Short, Full }
        private static readonly string[] DetailNames = { "Short", "Full" };

        private static readonly (string Name, string Line)[] Groups =
        {
            ("no head bob", "view"), ("fov ", "view"), ("viewmodel fov", "view"), ("crosshair", "view"),
            ("body aim", "aimbot"),
            ("no recoil", "weapon mods"), ("recoil -", "weapon mods"), ("no spread", "weapon mods"), ("no sway", "weapon mods"),
            ("no malfunctions", "weapon mods"), ("fast aim", "weapon mods"), ("infinite ammo", "weapon mods"), ("instant hit", "weapon mods"),
            ("hit markers", "combat info"), ("damage numbers", "combat info"), ("kill feed", "combat info"),
            ("bullet tracers", "trajectories"), ("grenade prediction", "trajectories"),
            ("instant search", "loot mods"), ("instant examine", "loot mods"), ("reach ", "loot mods"), ("no inventory blur", "loot mods"),
            ("loot vacuum", "loot mods"), ("loot through walls", "loot mods"),
            ("speed x", "speed"), ("teleport ", "speed"),
            ("high jump", "movement mods"), ("infinite stamina", "movement mods"), ("no weight", "movement mods"),
            ("no inertia", "movement mods"), ("no slowdown", "movement mods"), ("no fall damage", "movement mods"),
            ("silent steps", "movement mods"), ("run and gun", "movement mods"), ("always sprint", "movement mods"),
            ("air stuck", "movement mods"), ("bunnyhop", "movement mods"), ("extended lean", "movement mods"),
            ("silent fov", "rage"), ("auto shoot", "rage"), ("lethal shot", "rage"), ("lethal only", "rage"), ("min damage", "rage"), ("lightning storm", "atmosphere"), ("multipoint", "rage"), ("lethal body aim", "rage"), ("anti-aim", "rage"),
            ("perfect state", "player mods"), ("no aim punch", "player mods"), ("infinite item uses", "player mods"),
            ("quest zones", "quest helper"), ("quest items", "quest helper"), ("objectives", "quest helper"),
            ("fullbright", "world mods"), ("time ", "atmosphere"), ("weather", "atmosphere"),
            ("winter", "atmosphere"), ("particles", "atmosphere"), ("screen filter", "atmosphere"), ("sky colors", "atmosphere"), ("fog color", "atmosphere"), ("unlock doors", "world mods"),
            ("auto open doors", "world mods"), ("unmount stationary", "world mods"), ("anti-afk", "world mods"),
            ("claymores", "hazards"), ("minefields", "hazards"), ("border snipers", "hazards"), ("tripwires", "hazards"),
            ("aspect ", "view"), ("silent loot", "loot mods"), ("corpse chams", "chams"),
            ("stash discard", "loot mods"), ("quick mag check", "loot mods"), ("quick open", "loot mods"), ("throwable dogtag", "loot mods"),
            ("thermal vision", "vision"), ("night vision", "vision"), ("no visor", "vision"), ("no effects", "vision"),
        };

        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public Detail Detail = Detail.Short;
            public float Size = 12f;
            public float Top = 25f;
            public Color From = Hex.Parse("#A66FFE");
            public Color To = Hex.Parse("#D2BCFF");
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "featurelist";
        public override object Settings => _cfg;
        public override string MenuCard => "HUD";
        public override int MenuOrder => 20;

        private readonly List<string> _names = new List<string>(24);
        private readonly List<string> _lines = new List<string>(24);
        private readonly HashSet<string> _seenLines = new HashSet<string>();
        private readonly List<Feature> _features = new List<Feature>(32);
        private List<string> _show;
        private float _nextNames;

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Feature list");
        }

        public override void Draw2D()
        {
            if (!_cfg.Enabled || !GameState.InRaid) return;

            if (_features.Count == 0)
            {
                _features.AddRange(FeatureRegistry.All);
                _features.Sort((a, b) =>
                {
                    int c = CardIndex(a.MenuCard).CompareTo(CardIndex(b.MenuCard));
                    return c != 0 ? c : a.MenuOrder.CompareTo(b.MenuOrder);
                });
            }

            float now = Time.unscaledTime;
            if (_show == null || now >= _nextNames)
            {
                _nextNames = now + 0.25f;
                _names.Clear();
                foreach (var f in _features)
                {
                    try { f.ListActive(_names); }
                    catch (Exception ex) { Log.ErrorOnce("featurelist." + f.Id, ex); }
                }
                _show = _cfg.Detail == Detail.Full ? _names : Shorten(_names);
            }
            var lines = _show;
            if (lines.Count == 0) return;

            var font = Fonts.For(TextScope.FeatureList, Weight.SemiBold);
            float size = _cfg.Size;
            float line = Text2D.LineHeight(size);
            float x = Overlay2D.Width - 10f;
            float y = Overlay2D.Height * (1f - _cfg.Top / 100f);
            int n = lines.Count;
            for (int i = 0; i < n; i++)
            {
                float t = n > 1 ? i / (float)(n - 1) : 0f;
                Text2D.Draw(lines[i], new Vector2(x, y), size, Color.Lerp(_cfg.From, _cfg.To, t), TextAlignmentOptions.TopRight, font);
                y -= line;
            }
        }

        private List<string> Shorten(List<string> names)
        {
            _lines.Clear();
            _seenLines.Clear();
            foreach (var name in names)
            {
                string line = name;
                foreach (var g in Groups)
                    if (name.StartsWith(g.Name, StringComparison.Ordinal)) { line = g.Line; break; }
                if (_seenLines.Add(line)) _lines.Add(line);
            }
            return _lines;
        }

        private static int CardIndex(string card)
        {
            int i = Array.IndexOf(MenuSystem.KnownCards, card);
            return i < 0 ? 99 : i;
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Top right: what's switched on");
            ui.Toggle("Feature list", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Tip("Short groups related features, Full lists each one");
                int d = (int)_cfg.Detail;
                if (ui.Dropdown("List detail", ref d, DetailNames)) _cfg.Detail = (Detail)d;
                ui.Slider("List text size", ref _cfg.Size, 9f, 18f, 0, "px");
                ui.Slider("List position", ref _cfg.Top, 0f, 70f, 0, "%");
                ui.ColorPicker("List top color", ref _cfg.From);
                ui.ColorPicker("List bottom color", ref _cfg.To);
            }
        }
    }
}
