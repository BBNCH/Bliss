using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using UnityEngine;

namespace Bliss.Features.Hud
{
    [Order(210)]
    public sealed class RadarFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public float Size = 240f;
            public float Range = 150f;
            public float X = -1f, Y = -1f;
            public float Opacity = 80f;
            public bool Rotate = true;
            public bool Distances = true;
            public bool Edge = true;
            public float Dot = 7f;
            public Color PmcColor = Hex.Parse("#E0525A");
            public Color ScavColor = Hex.Parse("#E6D27A");
            public Color BossColor = Hex.Parse("#FF8A3D");
            public Color OtherColor = Hex.Parse("#7DB4E6");
            public Color PlayerColor = Hex.Parse("#59D97A");
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "radar";
        public override object Settings => _cfg;
        public override string MenuCard => "HUD";
        public override int MenuOrder => 10;

        private const float Radius = 8f;
        private bool _drag;
        private Vector2 _grab;

        internal static Rect? Shown => _cfg.Enabled && GameState.InRaid ? Box() : (Rect?)null;

        private static Rect Box()
        {
            float size = Mathf.Round(_cfg.Size);
            float x = _cfg.X >= 0f ? _cfg.X : 8f;
            float yTop = _cfg.Y >= 0f ? _cfg.Y : Mathf.Max(8f, WatermarkFeature.BottomFromTop + 8f);
            x = Mathf.Clamp(x, 0f, Mathf.Max(0f, Overlay2D.Width - size));
            yTop = Mathf.Clamp(yTop, 0f, Mathf.Max(0f, Overlay2D.Height - size));
            return new Rect(Mathf.Round(x), Mathf.Round(Overlay2D.Height - yTop - size), size, size);
        }

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Radar");
            Drag();
        }

        private void Drag()
        {
            if (!_cfg.Enabled || !GameState.InRaid || !MenuSystem.IsOpen) { _drag = false; return; }
            Vector2 mouse = Input.mousePosition;
            var box = Box();
            if (!_drag && Input.GetMouseButtonDown(0) && box.Contains(mouse) && !MenuSystem.Covers(mouse))
            {
                _drag = true;
                _grab = mouse - new Vector2(box.x, box.yMax);
            }
            if (!_drag) return;
            if (!Input.GetMouseButton(0)) { _drag = false; MenuSystem.MarkDirty(); return; }
            Vector2 corner = mouse - _grab;
            _cfg.X = Mathf.Max(0f, corner.x);
            _cfg.Y = Mathf.Max(0f, Overlay2D.Height - corner.y);
        }

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (_cfg.Enabled && GameState.InRaid) into.Add("radar");
        }

        public override void Draw2D()
        {
            if (!_cfg.Enabled || !GameState.InRaid) return;
            var me = GameState.Local;
            var cam = GameCamera.Current;
            if (me == null || cam == null) return;

            var box = Box();
            Vector2 c = box.center;
            float half = box.width * 0.5f;
            Color accent = MenuSystem.Theme.Accent;

            Vector3 fwd = cam.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = cam.transform.up;
            fwd.y = 0f; fwd.Normalize();
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            Vector3 origin = me.Position;

            using (HudLayer.Get().Use())
            {
                Overlay2D.FilledRoundedRect(box, Radius, new Color(0.07f, 0.07f, 0.07f, _cfg.Opacity / 100f));
                bool hot = MenuSystem.IsOpen && (_drag || (box.Contains(Input.mousePosition) && !MenuSystem.Covers(Input.mousePosition)));
                Overlay2D.RoundedRect(box, Radius, WithAlpha(accent, hot ? 0.9f : 0.35f), 1f);

                Color line = WithAlpha(Color.Lerp(Color.white, accent, 0.35f), 0.35f);
                Overlay2D.Line(new Vector2(box.x + 1f, c.y), new Vector2(box.xMax - 1f, c.y), line, 1f);
                Overlay2D.Line(new Vector2(c.x, box.y + 1f), new Vector2(c.x, box.yMax - 1f), line, 1f);
                Overlay2D.Circle(c, half * 0.5f, WithAlpha(line, 0.18f), 1f);

                Vector2 myDir = _cfg.Rotate ? Vector2.up : new Vector2(fwd.x, fwd.z);
                Overlay2D.Arrow(c, myDir, 5f, Color.white);

                float scale = (half - _cfg.Dot - 3f) / Mathf.Max(1f, _cfg.Range);
                float limit = half - _cfg.Dot - 3f;
                var font = Fonts.For(TextScope.Hud, Weight.Bold);
                foreach (var s in GameState.Players)
                {
                    var p = s.Player;
                    if (p == null) continue;
                    Vector3 d = p.Position - origin;
                    Vector2 v = _cfg.Rotate ? new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, fwd)) : new Vector2(d.x, d.z);
                    float dist = new Vector2(d.x, d.z).magnitude;
                    Vector2 pos = v * scale;
                    float m = Mathf.Max(Mathf.Abs(pos.x), Mathf.Abs(pos.y));
                    if (m > limit)
                    {
                        if (!_cfg.Edge) continue;
                        pos *= limit / m;
                    }
                    pos += c;

                    Color col = ColorOf(s.Kind);
                    Vector3 look = p.LookDirection; look.y = 0f;
                    if (look.sqrMagnitude > 1e-4f)
                    {
                        look.Normalize();
                        Vector2 l = _cfg.Rotate ? new Vector2(Vector3.Dot(look, right), Vector3.Dot(look, fwd)) : new Vector2(look.x, look.z);
                        Overlay2D.Line(pos + l * (_cfg.Dot - 1f), pos + l * (_cfg.Dot + 6f), Color.white, 1.5f, false);
                    }
                    Overlay2D.FilledCircle(pos, _cfg.Dot, col);
                    if (s.Visible) Overlay2D.Circle(pos, _cfg.Dot + 1.5f, new Color(1f, 1f, 1f, 0.9f), 1.25f, 0, false);
                    if (_cfg.Distances)
                        Text2D.Draw(Number(Mathf.RoundToInt(dist)), pos, Mathf.Max(6f, _cfg.Dot * 1.1f), Color.white,
                            TMPro.TextAlignmentOptions.Center, font);
                }
            }
        }

        private static Color WithAlpha(Color c, float a) { c.a *= a; return c; }

        private static readonly string[] _numbers = new string[2000];

        private static string Number(int n) =>
            n >= 0 && n < _numbers.Length ? _numbers[n] ?? (_numbers[n] = n.ToString()) : n.ToString();

        private static Color ColorOf(PlayerKind k)
        {
            switch (k)
            {
                case PlayerKind.Pmc: return _cfg.PmcColor;
                case PlayerKind.Scav:
                case PlayerKind.PlayerScav: return _cfg.ScavColor;
                case PlayerKind.Boss:
                case PlayerKind.Follower: return _cfg.BossColor;
                case PlayerKind.Human: return _cfg.PlayerColor;
                default: return _cfg.OtherColor;
            }
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Players around you as dots (drag it with the menu open)");
            ui.Toggle("Radar", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Slider("Radar range", ref _cfg.Range, 25f, 500f, 0, "m");
                ui.Slider("Radar size", ref _cfg.Size, 120f, 480f, 0, "px");
                ui.Slider("Radar opacity", ref _cfg.Opacity, 0f, 100f, 0, "%");
                ui.Slider("Dot size", ref _cfg.Dot, 4f, 12f, 0, "px");
                ui.Tip("Up is where you look (off: north up)");
                ui.Toggle("Turn with view", ref _cfg.Rotate);
                ui.Toggle("Show distances", ref _cfg.Distances);
                ui.Tip("Players out of range sit on the edge");
                ui.Toggle("Out of range on edge", ref _cfg.Edge);
                ui.ColorPicker("PMCs", ref _cfg.PmcColor);
                ui.ColorPicker("Scavs", ref _cfg.ScavColor);
                ui.ColorPicker("Bosses and guards", ref _cfg.BossColor);
                ui.ColorPicker("Raiders, cultists", ref _cfg.OtherColor);
                ui.ColorPicker("Players", ref _cfg.PlayerColor);
                if (ui.Button("Reset radar position")) { _cfg.X = _cfg.Y = -1f; MenuSystem.MarkDirty(); }
            }
        }
    }
}
