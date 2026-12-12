using System;
using System.Collections.Generic;
using Bliss.Core;
using UnityEngine;

namespace Bliss.Menu
{
    [Phase(2)]
    public sealed class MenuFeature : Feature
    {
        public sealed class Config
        {
            public KeyCode MenuKey = KeyCode.Insert;
            public KeyCode PanicKey = KeyCode.None;
            public KeyCode SearchKey = KeyCode.None;
            public KeyCode ReloadProfileKey = KeyCode.F10;
            public KeyCode SaveProfileKey = KeyCode.None;
            public bool EscCloses = true;
            public bool HotkeyToasts = true;
            public float X = -1f;
            public float Y = -1f;
            public float Width = DefaultWidth;
            public float Height = DefaultHeight;
            public float Scale = 1f;
            public float AnimationSpeed = 100f;
            public VisualsFont VisualsFont = VisualsFont.Inter;
            public int PixelFontFor = 0;
            public MenuTheme Theme = new MenuTheme();
            public List<string> Slots = new List<string> { "General", "Movement", "Camera", "Configuration" };
        }

        public enum VisualsFont { Inter, Pixel }

        public const float DefaultWidth = 800f;
        public const float DefaultHeight = 1000f;

        private readonly Config _cfg = new Config();
        public override string Id => "menu";
        public override object Settings => _cfg;
        public override string MenuCard => MenuSystem.ConfigurationCard;
        public override int MenuOrder => 0;

        private static readonly string[] ScopeNames = { "Player info", "Container items", "Loot", "Exfils", "Feature list", "Watermark and radar", "Quests" };
        private static readonly int[] DpiValues = { 75, 90, 100, 110, 125, 150, 175, 200 };
        private static readonly string[] DpiNames = Array.ConvertAll(DpiValues, v => v + "%");

        private string[] _profiles = new string[0];
        private static readonly string[] KeepNames = MenuSystem.KnownCards;
        private float _profilesAt = -100f;

        public override void Init()
        {
            Cfg = _cfg;
            MenuSystem.Init(_cfg);
            InputBlockPatch.Apply();
        }

        public override void Update()
        {
            Render.Fonts.PixelEverywhere = _cfg.VisualsFont == VisualsFont.Pixel;
            Render.Fonts.PixelScopes = _cfg.PixelFontFor;

            if (Hotkey.Down(_cfg.MenuKey)) MenuSystem.Toggle();
            else if (_cfg.EscCloses && MenuSystem.IsOpen && Input.GetKeyDown(KeyCode.Escape) && !MenuSystem.IsCapturingKey) MenuSystem.Close();
            if (Hotkey.Down(_cfg.SearchKey)) MenuSystem.OpenSearch();
            if (Hotkey.Down(_cfg.ReloadProfileKey)) { Profiles.Load(); MenuSystem.Toast($"Reloaded '{Profiles.Active}'"); }
            if (Hotkey.Down(_cfg.SaveProfileKey)) { Profiles.Save(); MenuSystem.Toast($"Saved '{Profiles.Active}'"); }
            foreach (var kv in Profiles.Switching.Keys)
            {
                if (kv.Value == KeyCode.None || !Hotkey.Down(kv.Value)) continue;
                if (kv.Key == Profiles.Active) { MenuSystem.Toast($"Already on '{kv.Key}'"); break; }
                if (Profiles.SwitchTo(kv.Key)) { _profilesAt = -100f; MenuSystem.Toast($"Profile '{Profiles.Active}'"); }
                else MenuSystem.Toast($"Profile '{kv.Key}' not found", error: true);
                break;
            }
            if (Hotkey.Down(_cfg.PanicKey))
            {
                Game.GameState.Panic = !Game.GameState.Panic;
                Log.Info(Game.GameState.Panic ? "Panic key: Bliss hidden" : "Panic key: Bliss back");
                MenuSystem.Toast(Game.GameState.Panic ? "Hidden: combat and visuals off (panic key again to bring back)" : "Bliss is back");
            }
            MenuSystem.KeepCursorFree();
        }

        public override void LateUpdate() => MenuSystem.KeepCursorFree();

        private float _deleteArmedUntil;

        private static void Status(string text, bool error = false) => MenuSystem.Toast(text, error);

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Font for ESP and other visuals text");
            ui.Enum("Visuals font", ref _cfg.VisualsFont);
            using (ui.Disabled(_cfg.VisualsFont == VisualsFont.Pixel))
            {
                ui.Tip("Kinds of visuals text that use the pixel font anyway");
                ui.MultiSelect("Use pixel font for", ref _cfg.PixelFontFor, ScopeNames);
            }
            switch (ui.Buttons("Save", "Load"))
            {
                case 0: Profiles.Save(); Status($"Saved '{Profiles.Active}'"); break;
                case 1: Profiles.Load(); Status($"Loaded '{Profiles.Active}'"); break;
            }
            switch (ui.Buttons("Export to clipboard", "Import from clipboard"))
            {
                case 0:
                    GUIUtility.systemCopyBuffer = Profiles.Export();
                    Status("Profile copied to clipboard");
                    break;
                case 1:
                    if (Profiles.Import(GUIUtility.systemCopyBuffer, out var error)) { MenuSystem.MarkDirty(); Status("Imported from clipboard"); }
                    else Status(error, error: true);
                    break;
            }

            ui.Separator();
            if (Time.realtimeSinceStartup - _profilesAt > 2f)
            {
                _profiles = Profiles.List();
                _profilesAt = Time.realtimeSinceStartup;
            }
            int current = Array.IndexOf(_profiles, Profiles.Active);
            if (ui.Dropdown("Profile", ref current, _profiles) && current >= 0)
            {
                if (Profiles.SwitchTo(_profiles[current])) Status($"Switched to '{Profiles.Active}'");
                else Status("Profile not found", error: true);
            }

            Profiles.Switching.Keys.TryGetValue(Profiles.Active, out var switchKey);
            ui.Tip("Switches to this profile from anywhere, in raid too");
            if (ui.Keybind("Switch key", ref switchKey))
            {
                if (switchKey == KeyCode.None) Profiles.Switching.Keys.Remove(Profiles.Active);
                else Profiles.Switching.Keys[Profiles.Active] = switchKey;
                Profiles.SaveSwitching();
            }
            int keepMask = 0;
            for (int i = 0; i < KeepNames.Length; i++) if (Profiles.Switching.Keep.Contains(KeepNames[i])) keepMask |= 1 << i;
            ui.Tip("Sections a switch leaves as they are, in every profile.\nE.g. keep Visuals and World for a legit / rage pair.\nMenu also keeps the menu look, keys and layout");
            if (ui.MultiSelect("Switching keeps", ref keepMask, KeepNames))
            {
                Profiles.Switching.Keep.Clear();
                for (int i = 0; i < KeepNames.Length; i++) if ((keepMask & (1 << i)) != 0) Profiles.Switching.Keep.Add(KeepNames[i]);
                Profiles.SaveSwitching();
            }

            string name = Profiles.Active;
            ui.Tip("Click to rename the profile, Enter to apply");
            if (ui.TextField("Name", ref name))
            {
                if (Profiles.Rename(name)) { _profilesAt = -100f; Status($"Renamed to '{Profiles.Active}'"); }
                else Status("That name is taken", error: true);
            }

            bool armed = Time.unscaledTime < _deleteArmedUntil;
            switch (ui.Buttons("New profile", armed ? "Click again to delete" : "Delete profile"))
            {
                case 0:
                    Status($"Created '{Profiles.CreateNew()}'");
                    _profilesAt = -100f;
                    break;
                case 1:
                    if (!armed) { _deleteArmedUntil = Time.unscaledTime + 3f; break; }
                    _deleteArmedUntil = 0f;
                    string old = Profiles.Active;
                    if (Profiles.Delete(old)) { Status($"Deleted '{old}'"); _profilesAt = -100f; }
                    else Status("Can't delete the only profile", error: true);
                    break;
            }

            ui.Separator();
            ui.Label("Menu look and menu keys: the Menu section.");
        }

        // The Menu section

        internal static Config Cfg;
        internal static readonly int[] Dpis = DpiValues;
        internal static readonly string[] DpiLabels = DpiNames;
    }
}
