using System;
using Bliss.Core;
using UnityEngine;

namespace Bliss.Menu
{
    [Phase(2)]
    public sealed class MenuStyleFeature : Feature
    {
        public override string Id => "menustyle";
        public override object Settings => null;
        public override string MenuCard => "Menu";

        private static string[] _presetItems;

        public override void DrawMenu(Ui ui)
        {
            var cfg = MenuFeature.Cfg;
            if (cfg == null) return;
            var t = cfg.Theme;

            if (_presetItems == null)
            {
                _presetItems = new string[MenuTheme.PresetNames.Length + 1];
                Array.Copy(MenuTheme.PresetNames, _presetItems, MenuTheme.PresetNames.Length);
                _presetItems[_presetItems.Length - 1] = MenuTheme.CustomName;
            }
            int preset = Array.IndexOf(_presetItems, t.Preset);
            if (preset < 0) preset = _presetItems.Length - 1;
            ui.Tip("Color presets. Changing any color below makes it Custom");
            if (ui.Dropdown("Theme", ref preset, _presetItems) && preset < MenuTheme.PresetNames.Length)
                t.ApplyPreset(MenuTheme.PresetNames[preset]);

            Color("Accent", ref t.Accent, t);
            Color("Text", ref t.Text, t);
            Color("Dim text", ref t.TextDim, t);
            Color("Window", ref t.Window, t);
            Color("Panels", ref t.Panel, t);
            Color("Panel edges", ref t.PanelEdge, t);
            Color("Header top", ref t.HeaderTop, t);
            Color("Header bottom", ref t.HeaderBottom, t);
            Color("Controls", ref t.Control, t);
            Color("Boxes and tracks", ref t.Box, t);
            Color("Hovered rows", ref t.Hover, t);
            Color("Popups", ref t.Popup, t);
            Color("Warnings", ref t.Warn, t);

            ui.Separator();
            Percent(ui, "Opacity", ref t.Opacity, 40f, 100f, "Window, panels and headers");
            Percent(ui, "Roundness", ref t.Roundness, 0f, 200f, "Corner radius of the window and panels");
            Percent(ui, "Text size", ref t.TextSize, 85f, 130f, null);
            Percent(ui, "Row spacing", ref t.Spacing, 80f, 130f, "Height of rows and panel headers");
            Percent(ui, "Background dim", ref t.Dim, 0f, 70f, "Darkens the game behind the open menu");
            ui.Toggle("Tooltips", ref t.Tooltips);
            using (ui.Disabled(!t.Tooltips))
                ui.Slider("Tooltip delay", ref t.TooltipDelay, 0f, 1.5f, 2, "s");
            ui.Tip("Bliss colors and default sizes");
            if (ui.Button("Reset look")) { t.ResetAll(); MenuSystem.MarkDirty(); }

            ui.Separator();
            int dpi = Array.IndexOf(MenuFeature.Dpis, Mathf.RoundToInt(cfg.Scale * 100f));
            if (ui.Dropdown("DPI scale", ref dpi, MenuFeature.DpiLabels) && dpi >= 0) cfg.Scale = MenuFeature.Dpis[dpi] / 100f;
            ui.Tip("0% turns animations off");
            ui.Slider("Animation speed", ref cfg.AnimationSpeed, 0f, 200f, 0, "%");
            ui.Slider("Menu width", ref cfg.Width, 560f, 1200f, 0);
            ui.Slider("Menu height", ref cfg.Height, 480f, 1400f, 0);
            ui.Tip("Centers the menu at its default size");
            if (ui.Button("Reset menu layout")) MenuSystem.ResetLayout();

            ui.Separator();
            ui.Tip("Click, then press a key.\nEsc cancels, Backspace clears.");
            ui.Keybind("Menu key", ref cfg.MenuKey);
            ui.Tip("Opens the menu with the Search box ready for typing");
            ui.Keybind("Search key", ref cfg.SearchKey);
            ui.Tip("Hides everything Bliss draws and pauses aim, ESP and chams.\nPress again to bring it all back. The menu still opens.");
            ui.Keybind("Panic key", ref cfg.PanicKey);
            ui.Tip("Reloads the active profile from disk (hand edits apply)");
            ui.Keybind("Reload profile key", ref cfg.ReloadProfileKey);
            ui.Keybind("Save profile key", ref cfg.SaveProfileKey);
            ui.Toggle("Esc closes the menu", ref cfg.EscCloses);
            ui.Tip("Messages from feature hotkeys (\"No recoil on\")\nshow at the bottom of the screen while the menu is closed");
            ui.Toggle("Hotkey messages", ref cfg.HotkeyToasts);

            void Color(string label, ref Color c, MenuTheme th)
            {
                if (ui.ColorPicker(label, ref c)) th.Preset = MenuTheme.CustomName;
            }
        }

        private static void Percent(Ui ui, string label, ref float value, float min, float max, string tip)
        {
            float p = value * 100f;
            if (tip != null) ui.Tip(tip);
            if (ui.Slider(label, ref p, min, max, 0, "%")) value = p / 100f;
        }
    }
}
