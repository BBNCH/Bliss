using System;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.InventoryLogic;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Hud
{
    [Phase(8)]
    public sealed class AmmoInfoFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled = true;
            public KeyCode Key = KeyCode.None;
            public bool PixelFont = true;
            public float Size = 10f;
            public float Below = 2.5f;
            public bool HideWhenAiming;
            public Color Color = Hex.Parse("#7DB4E6");
            public Color EmptyColor = Hex.Parse("#FF6B6B");
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "ammoinfo";
        public override object Settings => _cfg;
        public override string MenuCard => "HUD";
        public override int MenuOrder => 30;

        private int _lastCount = -1, _lastMax = -1;
        private Weapon.EFireMode _lastMode;
        private string _text = "";

        public override void Update()
        {
            if (Hotkey.Down(_cfg.Key))
            {
                _cfg.Enabled = !_cfg.Enabled;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.Enabled ? "Ammo info on" : "Ammo info off");
            }
        }

        public override void Draw2D()
        {
            if (!_cfg.Enabled || !GameState.InRaid || Cameras.FreeCamFeature.Active) return;
            var me = GameState.Local;
            if (!(me?.HandsController is Player.FirearmController fc)) return;
            try
            {
                if (_cfg.HideWhenAiming && fc.IsAiming) return;
                var w = fc.Item;
                if (w == null) return;

                int count = w.GetCurrentMagazineCount() + w.ChamberAmmoCount;
                int max = w.GetCurrentMagazine()?.MaxCount ?? 0;
                var mode = w.SelectedFireMode;
                if (count != _lastCount || max != _lastMax || mode != _lastMode)
                {
                    _lastCount = count; _lastMax = max; _lastMode = mode;
                    string m = GameState.FireModeName(mode);
                    _text = count + " / " + max + (m.Length > 0 ? " | " + m : "");
                }

                Vector2 c = Overlay2D.Center;
                float y = Mathf.Round(c.y - Overlay2D.Height * _cfg.Below / 100f);
                bool pixel = _cfg.PixelFont && Fonts.Get(Weight.Pixel) != null;
                var font = pixel ? Weight.Pixel : Fonts.For(TextScope.Hud, Weight.SemiBold);
                using (HudLayer.Get().Use())
                    Text2D.Draw(_text, new Vector2(Mathf.Round(c.x), y), pixel ? Fonts.PixelSize : _cfg.Size,
                        count > 0 ? _cfg.Color : _cfg.EmptyColor, TextAlignmentOptions.Top, font);
            }
            catch (Exception ex) { Log.ErrorOnce("ammoinfo.draw", ex); }
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Your rounds left, magazine size and fire mode,\nin the middle of the screen below the crosshair");
            ui.Toggle("Ammo info", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Toggle("Ammo info pixel font", ref _cfg.PixelFont);
                using (ui.Disabled(_cfg.PixelFont)) ui.Slider("Ammo info size", ref _cfg.Size, 8f, 16f, 0, "px");
                ui.Slider("Height below center", ref _cfg.Below, 1f, 45f, 1, "%");
                ui.Toggle("Hide ammo info when aiming", ref _cfg.HideWhenAiming);
                ui.ColorPicker("Ammo info color", ref _cfg.Color);
                ui.ColorPicker("Empty color", ref _cfg.EmptyColor);
            }
        }
    }
}
