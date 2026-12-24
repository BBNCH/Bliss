using System.Collections.Generic;
using System.Linq;
using Bliss.Core;
using Bliss.Render;
using TMPro;
using UnityEngine;

namespace Bliss.Menu
{
    public static class MenuSystem
    {
        public const int SlotCount = 4;

        private sealed class Panel
        {
            public int Slot;
            public string Id;
            public DrawLayer Frame, Body;
            public float ContentH;
            public float Scroll;
            public Rect Rect;
        }

        internal static readonly string[] KnownCards = { "General", "Aim", "Rage", "Weapon", "Combat", "Visuals", "HUD", "Grenade", "World", "Quests", "Loot", "Movement", "Player", "Camera", "Fun", "Unlocks", "Menu" };
        private static readonly Dictionary<string, string> RenamedSections = new Dictionary<string, string> { { "Trajectories", "Grenade" } };
        private static readonly string[] DefaultSlots = { "General", "Movement", "Camera", "Configuration" };
        public const string ConfigurationCard = "Configuration";
        public const string SearchSection = "Search", KeybindsSection = "Keybinds";

        private const int LayerBase = 1000;

        private static readonly List<Panel> _panels = new List<Panel>();
        private static readonly Ui _ui = new Ui();
        private static DrawLayer _windowLayer, _toastLayer, _popupLayer, _tipLayer;
        private static MenuFeature.Config _cfg;
        private static bool _dirty;
        private static float _dirtyAt;
        private static bool _savedCursorVisible;
        private static CursorLockMode _savedLock;

        private static Rect _window;
        private static float _layoutW = -1f, _layoutH = -1f;
        private static bool _resizing;
        private static Vector2 _resizeStart;
        private static bool _dragging;
        private static Vector2 _dragOffset;
        private static Panel _hoverPanel;
        private static Panel _armed;
        private static Vector2 _armPos;
        private static string[] _sections = new string[0];

        private static float _scale = 1f;
        private static float _openedAt, _closedAt;
        private static bool _closing;
        private const float BaseDuration = 0.18f;
        private const float BaseScale = 0.88f;

        internal static float Scale => _scale;
        private static float SW => Screen.width / _scale;
        private static float SH => Screen.height / _scale;

        internal static float AnimDuration =>
            _cfg == null || _cfg.AnimationSpeed <= 0.5f ? 0f : BaseDuration * 100f / _cfg.AnimationSpeed;

        internal static float EaseOut(float t) { t = Mathf.Clamp01(t); return 1f - (1f - t) * (1f - t) * (1f - t); }

        public static bool IsOpen { get; private set; }
        public static bool IsCapturingKey => _ui.WantsKeyboard;
        internal static MenuTheme Theme => _cfg?.Theme ?? _fallbackTheme;
        private static readonly MenuTheme _fallbackTheme = new MenuTheme();

        internal static void Init(MenuFeature.Config cfg)
        {
            _cfg = cfg;
            _windowLayer = DrawLayer.Create("Menu.Window", LayerBase);
            for (int i = 0; i < SlotCount; i++)
                _panels.Add(new Panel
                {
                    Slot = i,
                    Frame = DrawLayer.Create("Menu.Panel" + i + ".Frame", LayerBase + 1 + i * 2),
                    Body = DrawLayer.Create("Menu.Panel" + i + ".Body", LayerBase + 2 + i * 2),
                });
            _toastLayer = DrawLayer.Create("Menu.Toast", 99999);
            _popupLayer = DrawLayer.Create("Menu.Popup", 100000);
            _tipLayer = DrawLayer.Create("Menu.Tooltip", 100001);
            Overlay.AfterFeatures += Draw;
        }

        public static void MarkDirty() { _dirty = true; _dirtyAt = Time.unscaledTime; }

        private static void SaveNow()
        {
            _dirty = false;
            try { Profiles.AutoSave(); }
            catch (System.Exception ex) { Log.ErrorOnce("menu.save", ex); }
        }

        public static void Toggle() { if (IsOpen) Close(); else Open(); }

        public static void OpenSearch()
        {
            if (_cfg == null) return;
            Open();
            SyncSlots();
            if (_cfg.Slots.IndexOf(SearchSection) < 0) AssignSection(_panels[0], SearchSection);
            _focusSearch = true;
        }

        private static bool _focusSearch;

        public static void ToggleFromClick() { _swallowPress = !IsOpen; Toggle(); }

        private static bool _swallowPress;

        public static bool Covers(Vector2 pixel) => IsOpen && _window.Contains(pixel / _scale);

        public static void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            _closing = false;
            _openedAt = Time.unscaledTime;
            _savedCursorVisible = Cursor.visible;
            _savedLock = Cursor.lockState;
            Overlay.BlockGameUi = true;
        }

        public static void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            _armed = null;
            _resizing = false;
            _closing = AnimDuration > 0f;
            _closedAt = Time.unscaledTime;
            _ui.CloseAll();
            EndDrag();
            Overlay.BlockGameUi = false;
            Cursor.visible = _savedCursorVisible;
            Cursor.lockState = _savedLock;
            if (_dirty) SaveNow();
        }

        public static void ResetLayout()
        {
            _cfg.X = _cfg.Y = -1f;
            _cfg.Width = MenuFeature.DefaultWidth;
            _cfg.Height = MenuFeature.DefaultHeight;
            foreach (var p in _panels) p.Scroll = 0f;
            MarkDirty();
        }

        internal static void KeepCursorFree()
        {
            if (!IsOpen) return;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        // Drawing

        private static void Draw()
        {
            if (_cfg == null) return;
            if (_dirty && !IsOpen && Time.unscaledTime - _dirtyAt > 3f) SaveNow();
            if (!IsOpen && !_closing)
            {
                if (_cfg.HotkeyToasts && _toast != null)
                {
                    _scale = Mathf.Clamp(_cfg.Scale, 0.5f, 3f) * BaseScale;
                    _toastLayer.Scale = _scale;
                    DrawToast(closed: true);
                }
                else _toast = null;
                return;
            }

            SyncSlots();
            ScanKeys();
            if (!_ui.IsDragging) _scale = Mathf.Clamp(_cfg.Scale, 0.5f, 3f) * BaseScale;
            _windowLayer.Scale = _toastLayer.Scale = _popupLayer.Scale = _tipLayer.Scale = _scale;
            foreach (var p in _panels) { p.Frame.Scale = _scale; p.Body.Scale = _scale; }

            _ui.Interactive = IsOpen;
            _ui.BeginFrame();
            if (_swallowPress) { _swallowPress = false; _ui.UsePress(); }
            Layout();
            if (IsOpen) HandleMouse(); else _hoverPanel = null;

            float dur = AnimDuration;
            Animate(dur);
            DrawWindow();
            foreach (var p in _panels) DrawPanel(p);
            DrawToast(closed: false);
            if (IsOpen)
            {
                _ui.DrawPopup(_popupLayer);
                _ui.DrawTooltip(_tipLayer, SW, SH);
            }

            if (_closing && (dur <= 0f || Time.unscaledTime - _closedAt >= dur * 0.8f)) _closing = false;
        }

        private static void Animate(float dur)
        {
            float alpha = 1f, dy = 0f;
            if (dur > 0f)
            {
                float now = Time.unscaledTime;
                if (!IsOpen)
                {
                    float t = Mathf.Clamp01((now - _closedAt) / (dur * 0.8f));
                    alpha = 1f - t;
                    dy = -6f * t;
                }
                else
                {
                    float e = EaseOut((now - _openedAt) / (dur * 1.2f));
                    alpha = e;
                    dy = -10f * (1f - e);
                }
            }
            var offset = new Vector2(0f, dy);
            _windowLayer.Alpha = alpha;
            _windowLayer.Offset = offset;
            foreach (var p in _panels)
            {
                p.Frame.Alpha = p.Body.Alpha = alpha;
                p.Frame.Offset = p.Body.Offset = offset;
            }
        }

        private static void SyncSlots()
        {
            var slots = _cfg.Slots ?? (_cfg.Slots = new List<string>());
            // Renamed sections
            for (int i = 0; i < slots.Count; i++)
                if (slots[i] != null && RenamedSections.TryGetValue(slots[i], out var renamed)) { slots[i] = renamed; MarkDirty(); }
            if (slots.Count != SlotCount || slots.Distinct().Count() != slots.Count || slots.Any(string.IsNullOrEmpty))
            {
                var fixedSlots = slots.Where(x => !string.IsNullOrEmpty(x)).Distinct().Take(SlotCount).ToList();
                foreach (var d in DefaultSlots.Concat(AllSections()))
                    if (fixedSlots.Count < SlotCount && !fixedSlots.Contains(d)) fixedSlots.Add(d);
                _cfg.Slots = slots = fixedSlots;
            }

            foreach (var p in _panels)
            {
                string section = slots[p.Slot];
                if (p.Id == section) continue;
                p.Id = section;
                p.Scroll = 0f;
            }
        }

        private static string[] AllSections()
        {
            var extra = FeatureRegistry.MenuCards
                .Where(c => c != ConfigurationCard && System.Array.IndexOf(KnownCards, c) < 0)
                .OrderBy(c => c, System.StringComparer.Ordinal);
            return KnownCards.Concat(extra).Concat(new[] { SearchSection, KeybindsSection, ConfigurationCard }).ToArray();
        }

        private static void AssignSection(Panel panel, string section)
        {
            if (panel.Id == section) return;
            int other = _cfg.Slots.IndexOf(section);
            if (other >= 0) _cfg.Slots[other] = panel.Id;
            _cfg.Slots[panel.Slot] = section;
            MarkDirty();
        }

        // Layout

        private static void Layout()
        {
            if (_layoutW < 0f || !_ui.IsDragging || _resizing)
            {
                _layoutW = Mathf.Clamp(_cfg.Width, MinW, 1600f);
                _layoutH = Mathf.Clamp(_cfg.Height, MinH, 1600f);
            }
            float w = Mathf.Min(_layoutW, SW - 8f);
            float h = Mathf.Min(_layoutH, SH - 8f);

            Vector2 tl;
            if (_dragging) tl = _ui.Mouse - _dragOffset;
            else
            {
                float x = _cfg.X >= 0f ? _cfg.X / _scale : (SW - w) * 0.5f;
                float yFromTop = _cfg.Y >= 0f ? _cfg.Y / _scale : (SH - h) * 0.5f;
                tl = new Vector2(x, SH - yFromTop);
            }
            float left = Mathf.Round(Mathf.Clamp(tl.x, 0f, SW - w));
            float top = Mathf.Round(Mathf.Clamp(tl.y, h, SH));
            _window = new Rect(left, top - h, w, h);

            float pad = Metrics.WindowPad, gap = Metrics.PanelGap;
            float pw = Mathf.Floor((w - pad * 2f - gap) * 0.5f);
            float ph = Mathf.Floor((h - pad - Metrics.HandleH - pad - gap) * 0.5f);
            for (int i = 0; i < SlotCount; i++)
            {
                int col = i % 2, row = i / 2;
                float x = left + pad + col * (pw + gap);
                float yTop = top - pad - row * (ph + gap);
                _panels[i].Rect = new Rect(x, yTop - ph, pw, ph);
            }
        }

        private const float MinW = 520f, MinH = 400f;

        private static Rect Grip => new Rect(_window.xMax - 16f, _window.y, 16f, 16f);

        private static Rect Header(Rect panel) => new Rect(panel.x, panel.yMax - Metrics.TitleH, panel.width, Metrics.TitleH);

        private static Rect View(Rect panel) => new Rect(panel.x, panel.y, panel.width, panel.height - Metrics.TitleH);

        private static Rect Handle => new Rect(_window.center.x - 12f, _window.y, 24f, Metrics.HandleH + Metrics.WindowPad - 2f);

        private static int PickerId(Panel p) => Ui.ListId("menu.slot." + p.Slot);

        private static void HandleMouse()
        {
            var mouse = _ui.Mouse;
            _hoverPanel = null;
            if (_ui.MouseFree)
                foreach (var p in _panels)
                    if (p.Rect.Contains(mouse)) { _hoverPanel = p; break; }

            foreach (var p in _panels)
                if (_ui.TakeResult(PickerId(p), out int pick) && pick >= 0 && pick < _sections.Length)
                    AssignSection(p, _sections[pick]);

            if (_dragging)
            {
                if (!_ui.Held) EndDrag();
                return;
            }
            if (_resizing)
            {
                var corner = mouse - _resizeStart;
                _cfg.Width = Mathf.Round(Mathf.Clamp(corner.x - _window.x, MinW, SW - _window.x));
                _cfg.Height = Mathf.Round(Mathf.Clamp(_window.yMax - corner.y, MinH, _window.yMax));
                if (!_ui.Held) { _resizing = false; MarkDirty(); }
                return;
            }
            if (_armed != null)
            {
                if (!_ui.Held)
                {
                    _sections = AllSections();
                    _ui.OpenList(PickerId(_armed), _sections, System.Array.IndexOf(_sections, _armed.Id));
                    _armed = null;
                }
                else if ((mouse - _armPos).sqrMagnitude > 9f)
                {
                    _armed = null;
                    _dragging = true;
                    Layout();
                }
                return;
            }
            if (!_ui.Pressed || !_ui.MouseFree) return;

            if (Grip.Contains(mouse))
            {
                _ui.UsePress();
                _resizing = true;
                _resizeStart = mouse - new Vector2(_window.xMax, _window.y);
                return;
            }
            if (_hoverPanel != null)
            {
                if (!Header(_hoverPanel.Rect).Contains(mouse)) return;
                _ui.UsePress();
                _armed = _hoverPanel;
                _armPos = mouse;
                _dragOffset = mouse - new Vector2(_window.x, _window.yMax);
                return;
            }
            if (_window.Contains(mouse))
            {
                _ui.UsePress();
                _dragging = true;
                _dragOffset = mouse - new Vector2(_window.x, _window.yMax);
            }
        }

        private static void EndDrag()
        {
            if (!_dragging) return;
            _dragging = false;
            _cfg.X = _window.x * _scale;
            _cfg.Y = (SH - _window.yMax) * _scale;
            MarkDirty();
        }

        // Drawing

        private static readonly List<Vector2> _tri = new List<Vector2>(3);

        private static void DrawWindow()
        {
            var t = Theme;
            using (_windowLayer.Use())
            {
                if (t.Dim > 0.001f)
                    Overlay2D.FilledRect(new Rect(-SW, -SH, SW * 3f, SH * 3f), new Color(0f, 0f, 0f, Mathf.Clamp(t.Dim, 0f, 0.7f)));
                Overlay2D.FilledRoundedRect(_window, Metrics.WindowRadius, t.Faded(t.Window));

                var hr = Handle;
                bool hot = _dragging || (IsOpen && _ui.MouseFree && _hoverPanel == null && hr.Contains(_ui.Mouse));
                Color c = t.Accent;
                if (!hot) c.a *= 0.85f;
                var mid = new Vector2(_window.center.x, _window.y + (Metrics.WindowPad + Metrics.HandleH) * 0.5f - 1f);
                float s = hot ? 4.5f : 4f;
                Overlay2D.Triangle(mid + new Vector2(-s, -s * 0.6f), mid + new Vector2(s, -s * 0.6f), mid + new Vector2(0f, s * 0.8f), c);

                bool gripHot = _resizing || (IsOpen && _ui.MouseFree && Grip.Contains(_ui.Mouse));
                Color g = gripHot ? t.Accent : t.TextDim;
                if (!gripHot) g.a *= 0.6f;
                var br = new Vector2(_window.xMax - 3f, _window.y + 3f);
                Overlay2D.Line(br + new Vector2(-9f, 0f), br + new Vector2(0f, 9f), g, 1.2f);
                Overlay2D.Line(br + new Vector2(-5f, 0f), br + new Vector2(0f, 5f), g, 1.2f);
            }
        }

        // Toast

        private static string _toast;
        private static bool _toastError;
        private static float _toastAt = -100f;
        private const float ToastHold = 1.8f;
        private static float _toastHold = ToastHold;

        public static void Toast(string text, bool error = false, float hold = ToastHold)
        {
            _toast = text;
            _toastHold = hold;
            _toastError = error;
            _toastAt = Time.unscaledTime;
        }

        private static void DrawToast(bool closed)
        {
            if (_toast == null) return;
            float age = Time.unscaledTime - _toastAt;
            float inDur = Mathf.Max(AnimDuration, 0.001f), outDur = Mathf.Max(AnimDuration * 1.4f, 0.001f);
            if (age > inDur + _toastHold + outDur) { _toast = null; return; }

            float a = age < inDur ? EaseOut(age / inDur) : age > inDur + _toastHold ? 1f - EaseOut((age - inDur - _toastHold) / outDur) : 1f;
            float rise = age < inDur ? 8f * (1f - EaseOut(age / inDur)) : 0f;
            float pop = age < inDur ? 1f + 0.06f * Mathf.Sin(Mathf.Clamp01(age / inDur) * Mathf.PI) : 1f;

            var t = Theme;
            float textW = Text2D.Measure(_toast, Metrics.SmallSize, Weight.Medium).x;
            float w = (textW + 40f) * pop, h = 26f * pop;
            var center = closed ? new Vector2(SW * 0.5f, SH * 0.14f - rise)
                                : new Vector2(_window.center.x, _window.y + Metrics.WindowPad + Metrics.HandleH + 26f - rise);
            var r = new Rect(Mathf.Round(center.x - w * 0.5f), Mathf.Round(center.y - h * 0.5f), Mathf.Round(w), Mathf.Round(h));

            _toastLayer.Alpha = closed ? a : a * _windowLayer.Alpha;
            _toastLayer.Offset = closed ? Vector2.zero : _windowLayer.Offset;
            using (_toastLayer.Use())
            {
                Overlay2D.FilledRoundedRect(r, h * 0.5f, t.Popup);
                Color edge = _toastError ? t.Warn : t.Accent; edge.a *= 0.7f;
                Overlay2D.RoundedRect(r, h * 0.5f, edge, 1f);
                var mark = new Rect(r.x + 11f, r.center.y - 4.5f, 9f, 9f);
                if (_toastError) Text2D.Draw("!", mark.center, Metrics.SmallSize, t.Warn, TextAlignmentOptions.Center, Weight.Bold, shadow: false);
                else Overlay2D.Check(mark, t.Accent, 1.5f);
                Text2D.Draw(_toast, new Vector2(r.x + 26f, r.center.y), Metrics.SmallSize, t.Text, TextAlignmentOptions.Left, Weight.Medium, shadow: false);
            }
        }

        private static string IconFor(string card)
        {
            switch (card)
            {
                case "General": return Icons.Gear;
                case "Movement": return Icons.PersonRun;
                case "Camera": return Icons.Mountains;
                case "Visuals": return Icons.Eye;
                case "Aim": return Icons.Crosshair;
                case "Trajectories": case "Grenade": return Icons.Bomb;
                case "Weapon": return Icons.Target;
                case "Combat": return Icons.Skull;
                case "HUD": return Icons.Layout;
                case "Player": return Icons.Heartbeat;
                case "World": return Icons.Map;
                case "Quests": return Icons.Scroll;
                case "Fun": return Icons.Confetti;
                case "Unlocks": return Icons.Lock;
                case "Rage": return Icons.Fire;
                case SearchSection: return Icons.MagnifyingGlass;
                case "Menu": return Icons.PaintBrush;
                case KeybindsSection: return Icons.Keyboard;
                case "Loot": return Icons.Package;
                case ConfigurationCard: return Icons.GearSix;
                default: return Icons.SquaresFour;
            }
        }

        private static void DrawSection(string section)
        {
            if (section == SearchSection) DrawSearch();
            else if (section == KeybindsSection) DrawKeybinds();
            else if (FeatureRegistry.MenuCards.Contains(section)) FeatureRegistry.DrawMenu(section, _ui);
            else
            {
                _ui.Label("No features here yet.");
                _ui.Label("Click the header to show another section.");
            }
        }

        // Search and keybinds

        private static string _query = "";

        private static void DrawSearch()
        {
            if (_focusSearch) { _focusSearch = false; _ui.FocusText("Search", _query); }
            _ui.Tip("Find settings by name (Esc clears)");
            _ui.TextField("Search", ref _query, 40, live: true);
            string q = _query?.Trim();
            if (string.IsNullOrEmpty(q))
            {
                _ui.Label("Type part of a setting's name.");
                return;
            }
            int found = DrawFiltered(q, keysOnly: false);
            if (found == 0) _ui.Label("Nothing matches \"" + q + "\".");
        }

        private static void DrawKeybinds()
        {
            int dup = _dupKeys.Count;
            _ui.Label(dup == 0 ? "Every hotkey, from every section." :
                dup == 1 ? "1 key is bound twice (shown in orange)." : dup + " keys are bound twice (shown in orange).");
            DrawFiltered("", keysOnly: true);
        }

        private static int DrawFiltered(string query, bool keysOnly)
        {
            string own = CurrentCard;
            _ui.Matches = 0;
            foreach (var card in AllSections())
            {
                if (card == SearchSection || card == KeybindsSection || !FeatureRegistry.MenuCards.Contains(card)) continue;
                _ui.Filter = query;
                _ui.KeysOnly = keysOnly;
                _ui.BeginFiltered(card);
                FeatureRegistry.DrawMenu(card, _ui);
            }
            int n = _ui.Matches;
            _ui.EndFiltered(own);
            return n;
        }

        private static string CurrentCard;

        private static readonly HashSet<KeyCode> _dupKeys = new HashSet<KeyCode>();
        private static readonly HashSet<KeyCode> _keysSeen = new HashSet<KeyCode>();
        private static float _nextKeyScan;

        private static void ScanKeys()
        {
            if (Time.unscaledTime < _nextKeyScan) return;
            _nextKeyScan = Time.unscaledTime + 0.5f;
            _dupKeys.Clear();
            _keysSeen.Clear();
            foreach (var f in FeatureRegistry.All)
            {
                try { CollectKeys(f.Settings, 0); }
                catch (System.Exception ex) { Log.ErrorOnce("menu.keys." + f.Id, ex); }
            }
            _ui.DuplicateKeys = _dupKeys;
        }

        private static void CollectKeys(object o, int depth)
        {
            if (o == null || depth > 3) return;
            foreach (var fi in o.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                var t = fi.FieldType;
                if (t == typeof(KeyCode))
                {
                    var k = (KeyCode)fi.GetValue(o);
                    if (k != KeyCode.None && !Hotkey.Synthetic(k) && !_keysSeen.Add(k)) _dupKeys.Add(k);
                }
                else if (t.IsClass && t != typeof(string) && !typeof(System.Collections.IEnumerable).IsAssignableFrom(t))
                    CollectKeys(fi.GetValue(o), depth + 1);
            }
        }

        private static readonly List<Vector2> _chev = new List<Vector2>(3);

        private static void DrawPanel(Panel p)
        {
            var t = Theme;
            var r = p.Rect;
            var header = Header(r);
            var view = View(r);
            bool owned = p == _hoverPanel && !_dragging && _armed == null;
            int pid = PickerId(p);
            bool listOpen = _ui.IsListOpen(pid);

            using (p.Frame.Use())
            {
                Overlay2D.FilledRoundedRect(r, Metrics.Radius, t.Faded(t.Panel));

                float rad = Metrics.Radius;
                Color ht = t.Faded(t.HeaderTop), hb = t.Faded(t.HeaderBottom);
                Overlay2D.FilledRoundedRect(header, rad, ht);
                Overlay2D.GradientRect(new Rect(header.x, header.y, header.width, header.height - rad), hb, hb, ht, ht);
                Overlay2D.FilledRect(new Rect(r.x, header.y - 1f, r.width, 2f), t.Accent);
                Overlay2D.RoundedRect(r, rad, t.PanelEdge, 1f);

                float textX = r.x + Metrics.Pad;
                if (Fonts.Get(Weight.Icons) != null)
                {
                    Text2D.Icon(IconFor(p.Id), new Vector2(textX + 7f, header.center.y), 15f, t.Accent);
                    textX += 23f;
                }
                Text2D.Draw(p.Id, new Vector2(textX, header.center.y), Metrics.TitleSize, t.Text,
                    TextAlignmentOptions.Left, Weight.SemiBold);

                bool hot = listOpen || p == _armed || (p == _hoverPanel && !_dragging && header.Contains(_ui.Mouse));
                if (hot)
                {
                    var c = new Vector2(r.xMax - Metrics.Pad - 4f, header.center.y);
                    float d = listOpen ? -1f : 1f;
                    _chev.Clear();
                    _chev.Add(c + new Vector2(-4f, 2f * d));
                    _chev.Add(c + new Vector2(0f, -2f * d));
                    _chev.Add(c + new Vector2(4f, 2f * d));
                    Overlay2D.Stroke(_chev, false, t.TextDim, 1.4f);
                }
                if (listOpen)
                    _ui.PlaceList(new Rect(r.x + Metrics.Pad, header.y, 170f, header.height), _sections);
            }

            float maxScroll = Mathf.Max(0f, p.ContentH - view.height);
            p.Scroll = Mathf.Clamp(p.Scroll, 0f, maxScroll);
            if (maxScroll > 0f && owned && !_ui.WheelUsed && view.Contains(_ui.Mouse) && Mathf.Abs(_ui.Wheel) > 0.01f)
            {
                p.Scroll = Mathf.Clamp(p.Scroll - _ui.Wheel * Metrics.ScrollStep, 0f, maxScroll);
                _ui.WheelUsed = true;
            }

            using (p.Body.Use())
            {
                p.Body.Clip = Rect.MinMaxRect(view.x + 1f, view.y + 1f, view.xMax - 1f, view.yMax - 2f);
                _ui.BeginCard(p.Id, view, p.Scroll, dry: false, mouseOwned: owned);
                CurrentCard = p.Id;
                DrawSection(p.Id);
                p.ContentH = _ui.EndCard();

                if (maxScroll > 0f) _ui.Scrollbar(view, p.ContentH, p.Scroll, owned && view.Contains(_ui.Mouse));
            }
        }
    }
}
