using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Render;
using TMPro;
using UnityEngine;

namespace Bliss.Menu
{
    public sealed class Ui
    {
        private enum PopupKind { None, Single, Multi, Color }

        // Frame and card state
        private MenuTheme T => MenuSystem.Theme;
        private string _card;
        private float _x, _w, _y, _startY;
        private Rect _view;
        private bool _dry;
        private int _disabled;
        private bool _mouseOwned;
        private bool _warnNext, _rowWarn;

        // Input
        private Vector2 _mouse;
        private bool _press, _pressUsed, _held;
        private float _wheel;
        private bool _wheelUsed;
        private bool _overPopup;
        private int _frame = -1;

        // Widget state
        private int _activeId;
        private int _captureId;
        private int _captureDoneId; private KeyCode _captureKey;

        private PopupKind _popup;
        private int _popupId;
        private string[] _popupItems;
        private int _popupValue;
        private Rect _popupRect;
        private float _popupScroll;
        private int _resultId; private int _resultValue;

        private readonly Dictionary<(string, float, Weight), float> _widths = new Dictionary<(string, float, Weight), float>();
        private static KeyCode[] _allKeys;

        internal bool Interactive { get; set; } = true;

        internal bool IsCapturingKey => _captureId != 0;

        internal bool WantsKeyboard => _captureId != 0 || _hexEditing || _textId != 0;
        internal bool IsDragging => _activeId != 0;
        internal Vector2 Mouse => _mouse;

        internal bool WheelUsed { get => _wheelUsed; set => _wheelUsed = value; }
        internal float Wheel => _wheel;
        internal bool MouseFree => !_overPopup;
        internal bool Pressed => _press && !_pressUsed;
        internal bool Held => _held;
        internal void UsePress() => _pressUsed = true;

        // Frame

        internal void BeginFrame()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;

            _mouse = (Vector2)Input.mousePosition / MenuSystem.Scale;
            _press = Input.GetMouseButtonDown(0);
            _held = Input.GetMouseButton(0);
            _pressUsed = false;
            _wheel = Input.mouseScrollDelta.y;
            _wheelUsed = false;
            if (!_held) { _activeId = 0; _colorPart = 0; }
            _frameTip = null;

            UpdateKeyCapture();

            if (_textId != 0 && _press && !_textRect.Contains(_mouse)) _textId = 0;

            _overPopup = _popup != PopupKind.None && _popupRect.Contains(_mouse);
            if (_popup != PopupKind.None && (_press || Input.GetMouseButtonDown(1)) && !_overPopup)
            {
                ClosePopup();
                _pressUsed = true;
            }
        }

        internal void CloseAll()
        {
            _textId = 0;
            ClosePopup(animate: false);
            _fadeKind = PopupKind.None;
            _captureId = 0;
            _activeId = 0;
        }

        private void ClosePopup(bool animate = true, bool hold = false)
        {
            if (animate && (_popup == PopupKind.Single || _popup == PopupKind.Multi) && _popupItems != null && MenuSystem.AnimDuration > 0f)
            {
                _fadeKind = _popup; _fadeId = _popupId; _fadeItems = _popupItems; _fadeValue = _popupValue;
                _fadeRect = _popupRect; _fadeScroll = _popupScroll;
                _fadeAt = Time.unscaledTime + (hold ? MenuSystem.AnimDuration * 0.45f : 0f);
            }
            _popup = PopupKind.None;
            _popupId = 0;
            _popupItems = null;
            _popupScroll = 0f;
            _colorPart = 0;
            _hexEditing = false;
        }

        private void UpdateKeyCapture()
        {
            if (_captureId == 0) return;
            if (_allKeys == null)
            {
                var list = new List<KeyCode>();
                foreach (KeyCode k in System.Enum.GetValues(typeof(KeyCode)))
                    if (k != KeyCode.None && k != KeyCode.Mouse0 && k != KeyCode.Mouse1 && (int)k < 330 && !Core.Hotkey.Synthetic(k)) list.Add(k);
                _allKeys = list.ToArray();
            }

            if (_press || Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))
            {
                _captureId = 0;
                _pressUsed = true;
                return;
            }
            if (Input.GetKeyDown(KeyCode.Backspace) || Input.GetKeyDown(KeyCode.Delete))
            {
                Finish(KeyCode.None);
                return;
            }
            foreach (var k in _allKeys)
                if (Input.GetKeyDown(k)) { Finish(k); return; }

            void Finish(KeyCode key)
            {
                _captureDoneId = _captureId;
                _captureKey = key;
                _captureId = 0;
            }
        }

        internal void BeginCard(string card, Rect view, float scroll, bool dry, bool mouseOwned = true)
        {
            _card = card;
            _view = view;
            _dry = dry;
            _mouseOwned = mouseOwned;
            _disabled = 0;
            _warnNext = _rowWarn = false;
            _x = view.x + Metrics.Pad;
            _w = view.width - Metrics.Pad * 2f;
            _startY = _y = view.yMax - Metrics.BodyTop + scroll;
        }

        internal float EndCard() => _startY - _y + Metrics.BodyTop + Metrics.BodyBottom;

        // Helpers

        private Color32 TextColor => _disabled > 0 ? (Color32)T.TextDim : (Color32)T.Text;

        private int Id(string label) => unchecked(_card.GetHashCode() * 486187739 + label.GetHashCode());

        private Rect Row(float h, bool divider = true)
        {
            _rowWarn = _warnNext;
            _warnNext = false;
            string tip = _tipNext;
            _tipNext = null;
            var r = new Rect(_x, _y - h, _w, h);
            _y -= h;
            if (divider && Visible(r))
                Overlay2D.FilledRect(new Rect(r.x - 6f, r.y, r.width + 12f, 1f), T.Divider);

            if (tip != null && !_dry && Interactive && _mouseOwned && !_overPopup &&
                _view.Contains(_mouse) && r.Contains(_mouse))
            {
                _frameTip = tip;
                _frameTipKey = Id(tip);
            }
            return r;
        }

        private bool Visible(Rect r) => !_dry && r.yMax > _view.yMin && r.yMin < _view.yMax;

        private bool Hover(Rect r) =>
            !_dry && Interactive && _mouseOwned && _disabled == 0 && !_overPopup && _captureId == 0 && _activeId == 0 &&
            _view.Contains(_mouse) && r.Contains(_mouse);

        private bool Click(Rect r)
        {
            if (!Hover(r) || !_press || _pressUsed) return false;
            _pressUsed = true;
            return true;
        }

        private static void Changed() => MenuSystem.MarkDirty();

        private float Width(string s, float size, Weight weight)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            var key = (s, size, weight);
            if (_widths.TryGetValue(key, out var w)) return w;
            w = Text2D.Measure(s, size, weight).x;
            if (w > 0f) _widths[key] = w;
            if (_widths.Count > 4096) _widths.Clear();
            return w;
        }

        // Animation

        private struct AnimState { public float Value; public int Frame; }
        private readonly Dictionary<int, AnimState> _anims = new Dictionary<int, AnimState>();

        private float Anim(int id, float target, float speed = 1f)
        {
            if (!_anims.TryGetValue(id, out var a)) a = new AnimState { Value = target, Frame = Time.frameCount };
            if (a.Frame != Time.frameCount)
            {
                float dur = MenuSystem.AnimDuration / speed;
                a.Value = dur <= 0f ? target : Mathf.MoveTowards(a.Value, target, Time.unscaledDeltaTime / dur);
                a.Frame = Time.frameCount;
            }
            _anims[id] = a;
            return a.Value;
        }

        private void Kick(int id, float value) => _anims[id] = new AnimState { Value = value, Frame = Time.frameCount };

        private static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        private static Rect PixelRect(Rect r)
        {
            float k = MenuSystem.Scale;
            float x = Mathf.Round(r.x * k), y = Mathf.Round(r.y * k), w = Mathf.Round(r.width * k), h = Mathf.Round(r.height * k);
            return new Rect(x / k, y / k, w / k, h / k);
        }

        private static Rect Inset(Rect r, float d) => new Rect(r.x + d, r.y + d, r.width - 2f * d, r.height - 2f * d);

        private static Rect ScaleAround(Rect r, float s) =>
            new Rect(r.center.x - r.width * s * 0.5f, r.center.y - r.height * s * 0.5f, r.width * s, r.height * s);

        private static Color32 Lighten(Color c, float t) => Color.Lerp(c, Color.white, t);
        private static Color32 Darken(Color c, float t) { var d = Color.Lerp(c, Color.black, t); d.a = c.a; return d; }
        private static Color32 Dim(Color c) { c.a *= 0.4f; return c; }

        private void LabelText(string text, Rect row) => DrawLabel(text, row.x, row.center.y);

        private void DrawLabel(string text, float x, float y)
        {
            if (_rowWarn && Fonts.Get(Weight.Icons) != null)
            {
                Text2D.Icon(Icons.Warning, new Vector2(x + 6f, y), 12f, _disabled > 0 ? Dim(T.Warn) : (Color32)T.Warn);
                x += 18f;
            }
            Text2D.Draw(text, new Vector2(x, y), Metrics.FontSize, TextColor, TextAlignmentOptions.Left);
        }

        private float LabelWidth(string text) =>
            Width(text, Metrics.FontSize, Weight.Regular) + (_rowWarn ? 18f : 0f);

        // Fitting long values

        private readonly Dictionary<(string, int), string> _fitted = new Dictionary<(string, int), string>();

        private string Fit(string s, float maxW, float size)
        {
            if (string.IsNullOrEmpty(s) || maxW <= 0f) return s;
            var key = (s, Mathf.RoundToInt(maxW));
            if (_fitted.TryGetValue(key, out var hit)) return hit;

            string result = s;
            if (Width(s, size, Weight.Regular) > maxW)
            {
                int lo = 0, hi = s.Length;
                while (lo < hi)
                {
                    int mid = (lo + hi + 1) / 2;
                    if (Width(s.Substring(0, mid).TrimEnd(' ', ',') + "...", size, Weight.Regular) <= maxW) lo = mid;
                    else hi = mid - 1;
                }
                result = s.Substring(0, lo).TrimEnd(' ', ',') + "...";
            }
            if (_fitted.Count > 1024) _fitted.Clear();
            _fitted[key] = result;
            return result;
        }

        // Scopes

        public DisabledScope Disabled(bool disabled) => new DisabledScope(this, disabled);

        public readonly struct DisabledScope : IDisposable
        {
            private readonly Ui _ui; private readonly bool _on;
            internal DisabledScope(Ui ui, bool on) { _ui = ui; _on = on; if (on) ui._disabled++; }
            public void Dispose() { if (_on) _ui._disabled--; }
        }

        // Filtering

        internal string Filter;
        internal bool KeysOnly;
        internal int Matches;
        internal HashSet<KeyCode> DuplicateKeys;

        private string _pendingHeader;
        private bool Filtering => Filter != null || KeysOnly;

        internal void BeginFiltered(string card)
        {
            _card = card;
            _pendingHeader = card;
            _disabled = 0;
            _warnNext = false;
            _tipNext = null;
        }

        internal void EndFiltered(string card)
        {
            Filter = null;
            KeysOnly = false;
            _pendingHeader = null;
            _card = card;
            _disabled = 0;
            _warnNext = false;
            _tipNext = null;
        }

        private bool Skip(string label, bool hasKey = false)
        {
            if (!Filtering) return false;
            bool ok = (!KeysOnly || hasKey) &&
                      (string.IsNullOrEmpty(Filter) || (label != null && label.IndexOf(Filter, StringComparison.OrdinalIgnoreCase) >= 0));
            if (!ok) { _tipNext = null; _warnNext = false; return true; }
            Matches++;
            if (_pendingHeader != null)
            {
                string h = _pendingHeader, tip = _tipNext;
                bool warn = _warnNext;
                _pendingHeader = null; _tipNext = null; _warnNext = false;
                int disabled = _disabled; _disabled = 0;
                CardTitle(h);
                _disabled = disabled; _tipNext = tip; _warnNext = warn;
            }
            return false;
        }

        private void CardTitle(string card)
        {
            if (Matches > 1) _y -= 6f;
            var row = Row(24f, divider: false);
            if (!Visible(row)) return;
            Text2D.Draw(card, new Vector2(row.x, row.center.y - 2f), Metrics.SmallSize, T.Accent, TextAlignmentOptions.Left, Weight.SemiBold);
        }

        private bool IsDuplicate(KeyCode key) => key != KeyCode.None && DuplicateKeys != null && DuplicateKeys.Contains(key);

        private static string DupTip(string tip) =>
            (tip != null ? tip + "\n" : "") + "This key is also bound to another setting (see Keybinds)";

        // Controls

        public void Label(string text)
        {
            if (Filtering) return;
            var row = Row(22f, divider: false);
            if (!Visible(row)) return;
            Text2D.Draw(text, new Vector2(row.x, row.center.y), Metrics.SmallSize, T.TextDim, TextAlignmentOptions.Left);
        }

        public void Space(float px = 6f) { if (!Filtering) _y -= px; }

        public void Separator() { if (!Filtering) _y -= 8f; }

        public void Warning() => _warnNext = true;

        public bool Toggle(string label, ref bool value)
        {
            if (Skip(label)) return false;
            var row = Row(Metrics.RowH);
            if (!Visible(row)) return false;

            bool changed = false;
            if (Click(row)) { value = !value; changed = true; Changed(); }

            LabelText(label, row);
            DrawCheckbox(CheckRect(row), value, Hover(row), Id(label));
            return changed;
        }

        public bool Toggle(string label, ref bool value, ref KeyCode key)
        {
            if (Skip(label, hasKey: true)) return false;
            bool dup = IsDuplicate(key);
            if (dup) _tipNext = DupTip(_tipNext);
            var row = Row(Metrics.RowH);
            if (!Visible(row)) return false;

            int id = Id(label + "#key");
            bool changed = TakeCapturedKey(id, ref key);

            string chip = KeyName(key, _captureId == id);
            float cw = Width(chip, Metrics.SmallSize, Weight.Regular);
            var chipRect = new Rect(row.xMax - Metrics.Box - 10f - cw - 4f, row.y, cw + 8f, row.height);

            if (Click(chipRect)) _captureId = id;
            else if (Click(row)) { value = !value; changed = true; Changed(); }

            LabelText(label, row);
            DrawChip(chip, new Vector2(chipRect.xMax - 4f, row.center.y), id, Hover(chipRect), dup);
            DrawCheckbox(CheckRect(row), value, Hover(row) && !Hover(chipRect), Id(label));
            return changed;
        }

        public bool Keybind(string label, ref KeyCode key)
        {
            if (Skip(label, hasKey: true)) return false;
            bool dup = IsDuplicate(key);
            if (dup) _tipNext = DupTip(_tipNext);
            var row = Row(Metrics.RowH);
            if (!Visible(row)) return false;

            int id = Id(label);
            bool changed = TakeCapturedKey(id, ref key);
            if (Click(row)) _captureId = id;

            LabelText(label, row);
            DrawChip(KeyName(key, _captureId == id), new Vector2(row.xMax, row.center.y), id, Hover(row), dup);
            return changed;
        }

        private bool TakeCapturedKey(int id, ref KeyCode key)
        {
            if (_captureDoneId != id) return false;
            _captureDoneId = 0;
            if (key == _captureKey) return false;
            key = _captureKey;
            Changed();
            return true;
        }

        private void DrawChip(string chip, Vector2 rightMid, int id, bool hover, bool dup = false)
        {
            Color32 c = _captureId == id ? (Color32)T.Accent : dup ? (Color32)T.Warn : hover ? (Color32)T.Text : (Color32)T.TextDim;
            Text2D.Draw(chip, rightMid, Metrics.SmallSize, c, TextAlignmentOptions.Right);
        }

        public bool Slider(string label, ref float value, float min, float max, int decimals = 0, string suffix = "")
        {
            if (Skip(label)) return false;
            var row = Row(Metrics.SliderH);
            if (!Visible(row)) return false;

            int id = Id(label);
            float lineY = row.yMax - 12f;
            float trackY = row.yMax - 27f;
            var hit = new Rect(row.x - 4f, trackY - 8f, row.width + 8f, 18f);

            bool changed = false;
            if (Click(hit)) _activeId = id;
            if (_activeId == id && _held && _disabled == 0)
            {
                float t = Mathf.Clamp01((_mouse.x - row.x) / row.width);
                float v = (float)Math.Round(Mathf.Lerp(min, max, t), Mathf.Clamp(decimals, 0, 6));
                if (!Mathf.Approximately(v, value)) { value = v; changed = true; Changed(); }
            }

            float tt = max > min ? Mathf.Clamp01((value - min) / (max - min)) : 0f;
            bool hot = _activeId == id || Hover(hit);

            DrawLabel(label, row.x, lineY);
            Text2D.Draw(value.ToString("F" + decimals) + suffix, new Vector2(row.xMax, lineY), Metrics.SmallSize,
                _disabled > 0 ? Dim(T.TextDim) : hot ? (Color32)T.Text : (Color32)T.TextDim, TextAlignmentOptions.Right);

            float h = Smooth(Anim(id ^ 0x51D3, hot ? 1f : 0f, 1.5f));
            Color32 fill = _disabled > 0 ? (Color32)T.Control : (Color32)Color.Lerp(T.Accent, Lighten(T.Accent, 0.12f), h);
            var track = new Rect(row.x, trackY - 1.5f, row.width, 3f);
            Overlay2D.FilledRoundedRect(track, 1.5f, T.Box, snap: false);
            float kx = row.x + row.width * tt;
            if (tt > 0f) Overlay2D.FilledRoundedRect(Rect.MinMaxRect(track.x, track.y, kx, track.yMax), 1.5f, fill, snap: false);
            float rad = 4.5f + 1.5f * h;
            Overlay2D.FilledCircle(new Vector2(kx, trackY), rad + 1.5f, T.Panel);
            Overlay2D.FilledCircle(new Vector2(kx, trackY), rad, fill);
            return changed;
        }

        public bool SliderInt(string label, ref int value, int min, int max, string suffix = "")
        {
            float v = value;
            if (!Slider(label, ref v, min, max, 0, suffix)) return false;
            value = Mathf.RoundToInt(v);
            return true;
        }

        public bool Dropdown(string label, ref int index, string[] items)
        {
            if (Skip(label)) return false;
            var row = Row(Metrics.RowH);
            if (!Visible(row) || items == null || items.Length == 0) return false;

            int id = Id(label);
            bool changed = false;
            if (_resultId == id)
            {
                _resultId = 0;
                if (_resultValue != index) { index = _resultValue; changed = true; Changed(); Kick(id ^ 0x6A11, 0f); }
            }

            bool hover = Hover(row);
            string shown = index >= 0 && index < items.Length ? items[index] : "-";
            var box = ValueBox(label, shown, row);
            if (Click(row)) { if (_popupId == id) ClosePopup(); else OpenPopup(id, PopupKind.Single, items, index); }
            if (_popupId == id) PlacePopup(box, items);

            DrawValueWithChevron(label, shown, row, box, hover, _popupId == id, id);
            return changed;
        }

        public bool Enum<TEnum>(string label, ref TEnum value) where TEnum : struct, Enum
        {
            var names = EnumCache<TEnum>.Names;
            int index = Array.IndexOf(EnumCache<TEnum>.Values, value);
            if (!Dropdown(label, ref index, names)) return false;
            value = EnumCache<TEnum>.Values[index];
            return true;
        }

        public bool MultiSelect(string label, ref int mask, string[] items)
        {
            if (Skip(label)) return false;
            var row = Row(Metrics.RowH);
            if (!Visible(row) || items == null || items.Length == 0) return false;

            int id = Id(label);
            bool changed = false;
            if (_resultId == id)
            {
                _resultId = 0;
                if (_resultValue != mask) { mask = _resultValue; changed = true; Changed(); Kick(id ^ 0x6A11, 0f); }
            }

            bool hover = Hover(row);
            string shown = Summary(mask, items);
            var box = ValueBox(label, shown, row);
            if (Click(row)) { if (_popupId == id) ClosePopup(); else OpenPopup(id, PopupKind.Multi, items, mask); }
            if (_popupId == id) { PlacePopup(box, items); _popupValue = mask; }

            DrawValueWithChevron(label, shown, row, box, hover, _popupId == id, id);
            return changed;
        }

        private readonly Dictionary<(string[], int), string> _summaries = new Dictionary<(string[], int), string>();

        private string Summary(int mask, string[] items)
        {
            if (_summaries.TryGetValue((items, mask), out var s)) return s;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < items.Length; i++)
                if ((mask & (1 << i)) != 0) { if (sb.Length > 0) sb.Append(", "); sb.Append(items[i]); }
            s = sb.Length == 0 ? "None" : sb.ToString();
            if (_summaries.Count > 256) _summaries.Clear();
            _summaries[(items, mask)] = s;
            return s;
        }

        private const float BoxH = 20f, BoxPadL = 9f, BoxChevW = 22f;

        private Rect ValueBox(string label, string value, Rect row)
        {
            float maxW = Mathf.Min(row.width * 0.58f, row.width - LabelWidth(label) - 12f);
            float w = Mathf.Min(maxW, Width(value, Metrics.SmallSize, Weight.Regular) + BoxPadL + BoxChevW + 4f);
            w = Mathf.Max(w, 56f);
            return new Rect(row.xMax - w, row.center.y - BoxH * 0.5f, w, BoxH);
        }

        private void DrawValueWithChevron(string label, string value, Rect row, Rect box, bool hover, bool open, int id = 0)
        {
            LabelText(label, row);
            float hv = id != 0 ? Smooth(Anim(id ^ 0x5C21, hover || open ? 1f : 0f, 1.5f)) : (hover || open ? 1f : 0f);
            float op = id != 0 ? Smooth(Anim(id ^ 0x2E97, open ? 1f : 0f, 1.6f)) : (open ? 1f : 0f);
            float nv = id != 0 ? Smooth(Anim(id ^ 0x6A11, 1f, 1.2f)) : 1f;
            Color vc = _disabled > 0 ? (Color)Dim(T.TextDim) : Color.Lerp(T.TextDim, Lighten(T.TextDim, 0.45f), hv);
            Overlay2D.FilledRoundedRect(box, 3f, Color.Lerp(T.Box, Lighten(T.Box, 0.03f), op));
            float room = box.width - BoxPadL - BoxChevW + 2f;
            Color tc = vc; tc.a *= Mathf.Lerp(0.15f, 1f, nv);
            Text2D.Draw(Fit(value, room, Metrics.SmallSize), new Vector2(box.xMax - BoxChevW + 2f - 5f * (1f - nv), box.center.y), Metrics.SmallSize, tc,
                TextAlignmentOptions.Right);
            Chevron(new Vector2(box.xMax - 11f, box.center.y), vc, 1f - 2f * op);
        }

        private static readonly List<Vector2> _chev = new List<Vector2>(3);

        private static void Chevron(Vector2 c, Color32 color, bool up = false) => Chevron(c, color, up ? -1f : 1f);

        private static void Chevron(Vector2 c, Color32 color, float d)
        {
            _chev.Clear();
            _chev.Add(c + new Vector2(-3.5f, 1.75f * d));
            _chev.Add(c + new Vector2(0f, -1.75f * d));
            _chev.Add(c + new Vector2(3.5f, 1.75f * d));
            Overlay2D.Stroke(_chev, false, color, 1.4f);
        }

        private float ButtonW(string text, float row) =>
            Mathf.Min(row * 0.48f, Mathf.Max(row * 0.36f, Width(text, Metrics.ButtonSize, Weight.Regular) + 16f));

        public bool Button(string text)
        {
            if (Skip(text)) return false;
            var row = Row(Metrics.ButtonRowH);
            if (!Visible(row)) return false;
            float w = ButtonW(text, row.width);
            var r = new Rect(Mathf.Round(row.center.x - w * 0.5f), row.center.y - Metrics.ButtonH * 0.5f, Mathf.Round(w), Metrics.ButtonH);
            return DrawButton(text, r);
        }

        public int Buttons(string a, string b)
        {
            if (Skip(a + " / " + b)) return -1;
            var row = Row(Metrics.ButtonRowH);
            if (!Visible(row)) return -1;
            float gap = 8f;
            float w = Mathf.Round(Mathf.Max(ButtonW(a, row.width), ButtonW(b, row.width)));
            float x = Mathf.Round(row.center.x - w - gap * 0.5f), y = row.center.y - Metrics.ButtonH * 0.5f;
            int hit = -1;
            if (DrawButton(a, new Rect(x, y, w, Metrics.ButtonH))) hit = 0;
            if (DrawButton(b, new Rect(x + w + gap, y, w, Metrics.ButtonH))) hit = 1;
            return hit;
        }

        private bool DrawButton(string text, Rect r)
        {
            int id = Id("button:" + text);
            bool hover = Hover(r);
            bool clicked = Click(r);
            if (clicked) Kick(id ^ 0x7F1A, 1f);
            float hv = Smooth(Anim(id, hover ? 1f : 0f, 1.5f));
            float dn = Smooth(Anim(id ^ 0x2B3C, hover && _held ? 1f : 0f, 3f));
            float fl = Anim(id ^ 0x7F1A, 0f, 0.5f);

            var br = PixelRect(ScaleAround(r, 1f - 0.035f * dn));
            float rad = Mathf.Min(7f, br.height * 0.5f);
            Color bg = _disabled > 0 ? T.Control
                : Color.Lerp(Color.Lerp(T.Accent, Lighten(T.Accent, 0.12f), hv), Darken(T.Accent, 0.1f), dn);
            if (fl > 0f && _disabled == 0) bg = Color.Lerp(bg, Color.white, 0.35f * fl);
            Overlay2D.FilledRoundedRect(br, rad, bg);
            Text2D.Draw(Fit(text, r.width - 10f, Metrics.ButtonSize), br.center, Metrics.ButtonSize,
                _disabled > 0 ? (Color32)T.TextDim : (Color32)T.AccentText, TextAlignmentOptions.Center, Weight.Medium, shadow: false);
            return clicked;
        }

        private Rect CheckRect(Rect row) =>
            PixelRect(new Rect(row.xMax - Metrics.Box, row.center.y - Metrics.Box * 0.5f, Metrics.Box, Metrics.Box));

        private void DrawCheckbox(Rect box, bool on, bool hover, int id)
        {
            float t = Anim(id ^ 0x0C4E, on ? 1f : 0f);
            float hv = Smooth(Anim(id ^ 0x40E8, hover ? 1f : 0f, 1.5f));
            float px = 1f / MenuSystem.Scale;
            const float rad = 3f;

            Color edge = Color.Lerp(T.Control, Lighten(T.Control, 0.15f), hv);
            if (_disabled > 0) edge.a *= 0.6f;
            if (t < 1f)
            {
                Overlay2D.FilledRoundedRect(box, rad, edge);
                Overlay2D.FilledRoundedRect(Inset(box, px), rad - px, Darken(T.Panel, 0.12f));
            }
            if (t <= 0f) return;

            float e = 1f + 2.2f * Mathf.Pow(t - 1f, 3f) + 1.2f * Mathf.Pow(t - 1f, 2f);
            Color fill = _disabled > 0 ? T.Control : Color.Lerp(T.Accent, Lighten(T.Accent, 0.12f), hv);
            fill.a *= Mathf.Clamp01(t * 2f);
            var fr = ScaleAround(box, Mathf.Lerp(0.6f, 1f, e));
            Overlay2D.FilledRoundedRect(fr, rad * fr.width / box.width, fill, snap: t >= 1f);

            float c = Smooth((t - 0.35f) / 0.65f);
            if (c <= 0f) return;
            Color ck = T.AccentText; ck.a *= c;
            Overlay2D.Check(ScaleAround(Inset(box, px), 0.7f + 0.3f * c), ck, 1.6f);
        }

        // Popup list

        private float _popupOpenedAt;

        private PopupKind _fadeKind;
        private int _fadeId, _fadeValue;
        private string[] _fadeItems;
        private Rect _fadeRect;
        private float _fadeScroll, _fadeAt;

        private void OpenPopup(int id, PopupKind kind, string[] items, int value)
        {
            _fadeKind = PopupKind.None;
            _popupOpenedAt = Time.unscaledTime;
            _popup = kind;
            _popupId = id;
            _popupItems = items;
            _popupValue = value;
            _popupScroll = 0f;
        }

        internal static int ListId(string key) => unchecked(key.GetHashCode() * 397 + 0x5EC7);
        internal void OpenList(int id, string[] items, int selected) => OpenPopup(id, PopupKind.Single, items, selected);
        internal bool IsListOpen(int id) => _popup == PopupKind.Single && _popupId == id;

        internal void PlaceList(Rect anchor, string[] items) => PlacePopup(anchor, items, growRight: true);

        internal bool TakeResult(int id, out int value)
        {
            value = _resultValue;
            if (_resultId != id) return false;
            _resultId = 0;
            return true;
        }

        private void PlacePopup(Rect anchor, string[] items, bool growRight = false)
        {
            _popupItems = items;
            float w = anchor.width;
            foreach (var s in items) w = Mathf.Max(w, Width(s, Metrics.SmallSize, Weight.Regular) + 36f);
            w = Mathf.Min(w, 320f);
            float h = Mathf.Min(items.Length * Metrics.PopupItemH + 6f, Metrics.PopupMaxH);
            float top = anchor.yMin - 1f;
            if (top - h < 8f) top = anchor.yMax + 1f + h;
            float x = growRight ? anchor.x : Mathf.Min(anchor.x, anchor.xMax - w);
            _popupRect = new Rect(x, top - h, w, h);
        }

        internal void DrawPopup(DrawLayer layer)
        {
            if (_popup == PopupKind.Color) { DrawColorPopup(layer); return; }
            if (_popup != PopupKind.None && _popupItems != null)
            {
                float contentH = _popupItems.Length * Metrics.PopupItemH + 6f;
                float maxScroll = Mathf.Max(0f, contentH - _popupRect.height);
                if (_overPopup && !_wheelUsed && Mathf.Abs(_wheel) > 0.01f)
                {
                    _popupScroll = Mathf.Clamp(_popupScroll - _wheel * Metrics.ScrollStep, 0f, maxScroll);
                    _wheelUsed = true;
                }

                float dur = MenuSystem.AnimDuration * 0.7f;
                float e = dur > 0f ? MenuSystem.EaseOut((Time.unscaledTime - _popupOpenedAt) / dur) : 1f;
                layer.Alpha = e;
                layer.Offset = new Vector2(0f, 6f * (1f - e));
                DrawList(layer, _popup, _popupId, _popupItems, _popupValue, _popupRect, _popupScroll, true);
                return;
            }
            if (_fadeKind == PopupKind.None || _fadeItems == null) return;

            float fdur = MenuSystem.AnimDuration * 0.6f;
            float t = fdur > 0f ? (Time.unscaledTime - _fadeAt) / fdur : 1f;
            if (t >= 1f) { _fadeKind = PopupKind.None; _fadeItems = null; return; }
            float f = Smooth(Mathf.Clamp01(t));
            layer.Alpha = 1f - f;
            layer.Offset = new Vector2(0f, 4f * f);
            DrawList(layer, _fadeKind, _fadeId, _fadeItems, _fadeValue, _fadeRect, _fadeScroll, false);
        }

        private void DrawList(DrawLayer layer, PopupKind kind, int id, string[] items, int value, Rect r, float scroll, bool live)
        {
            float contentH = items.Length * Metrics.PopupItemH + 6f;
            float maxScroll = Mathf.Max(0f, contentH - r.height);
            using (layer.Use())
            {
                layer.Clip = new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f);
                Overlay2D.FilledRoundedRect(r, 3f, T.Popup);
                Overlay2D.RoundedRect(r, 3f, T.Control, 1f);

                float y = r.yMax - 3f + scroll;
                for (int i = 0; i < items.Length; i++, y -= Metrics.PopupItemH)
                {
                    var item = new Rect(r.x + 3f, y - Metrics.PopupItemH, r.width - 6f, Metrics.PopupItemH);
                    if (item.yMin > r.yMax || item.yMax < r.yMin) continue;
                    var visible = Rect.MinMaxRect(item.xMin, Mathf.Max(item.yMin, r.yMin + 3f), item.xMax, Mathf.Min(item.yMax, r.yMax - 3f));
                    bool hover = live && visible.height > 0f && visible.Contains(_mouse);
                    bool on = kind == PopupKind.Multi ? (value & (1 << i)) != 0 : value == i;

                    if (hover && _press && !_pressUsed)
                    {
                        _pressUsed = true;
                        if (kind == PopupKind.Single) { _popupValue = i; _resultId = _popupId; _resultValue = i; value = i; on = true; ClosePopup(hold: true); live = false; }
                        else { _popupValue ^= 1 << i; _resultId = _popupId; _resultValue = _popupValue; value = _popupValue; on = !on; }
                    }

                    int key = unchecked(id * 31 + i);
                    float hv = Smooth(Anim(key ^ 0x11F0, hover ? 1f : 0f, 2f));
                    float ct = Anim(key ^ 0x3A7C, on ? 1f : 0f, 1.4f);
                    if (hv > 0f) { Color hc = T.Hover; hc.a *= hv; Overlay2D.FilledRoundedRect(item, 3f, hc); }

                    Color tc = Color.Lerp(Lighten(T.TextDim, 0.3f), T.Text, Mathf.Max(hv, Smooth(ct)));
                    if (ct > 0f)
                    {
                        float pop = on ? 1f + 2.2f * Mathf.Pow(ct - 1f, 3f) + 1.2f * Mathf.Pow(ct - 1f, 2f) : ct;
                        Color ck = T.Accent; ck.a *= Mathf.Clamp01(ct * 1.5f);
                        var box = new Rect(item.x + 5f, item.center.y - 4.5f, 9f, 9f);
                        Overlay2D.Check(ScaleAround(box, Mathf.Lerp(0.4f, 1f, pop)), ck, 1.5f);
                    }
                    float slide = 2f * Smooth(ct);
                    Text2D.Draw(items[i], new Vector2(item.x + 18f + slide, item.center.y), Metrics.SmallSize, tc, TextAlignmentOptions.Left);
                }

                if (maxScroll > 0f) Scrollbar(r, contentH, scroll, false);
            }
        }

        internal void Scrollbar(Rect view, float contentH, float scroll, bool hot)
        {
            float trackH = view.height - 6f;
            float thumbH = Mathf.Max(24f, trackH * view.height / contentH);
            float t = contentH > view.height ? scroll / (contentH - view.height) : 0f;
            float y = view.yMax - 3f - thumbH - t * (trackH - thumbH);
            var thumb = new Rect(view.xMax - 4f, Mathf.Round(y), 2f, Mathf.Round(thumbH));
            Color c = T.Accent; c.a *= hot ? 1f : 0.85f;
            Overlay2D.FilledRect(thumb, c);
        }

        // Text field

        private int _textId;
        private string _textBuffer = "";
        private Rect _textRect;

        internal void FocusText(string label, string value)
        {
            _textId = Id(label);
            _textBuffer = value ?? "";
            _textFocusFrame = Time.frameCount;
        }

        private int _textFocusFrame = -1;

        public bool TextField(string label, ref string value, int maxLength = 32, bool live = false)
        {
            if (Skip(label)) return false;
            var row = Row(Metrics.RowH);
            if (!Visible(row)) return false;

            int id = Id(label);
            var box = new Rect(row.xMax - row.width * 0.55f, row.center.y - BoxH * 0.5f, row.width * 0.55f, BoxH);
            bool focused = _textId == id;
            bool committed = false;

            if (!focused && Click(box))
            {
                _textId = id;
                _textBuffer = value ?? "";
                focused = true;
            }
            if (focused)
            {
                _textRect = box;
                if (Input.GetKeyDown(KeyCode.Escape)) { _textId = 0; focused = false; if (live) value = ""; }
                else if (_textFocusFrame == Time.frameCount) { }
                else
                    foreach (char ch in Input.inputString)
                    {
                        if (ch == '\b') { if (_textBuffer.Length > 0) _textBuffer = _textBuffer.Substring(0, _textBuffer.Length - 1); }
                        else if (live && (ch == '\n' || ch == '\r')) { _textId = 0; focused = false; break; }
                        else if (ch == '\n' || ch == '\r')
                        {
                            string v = _textBuffer.Trim();
                            if (v.Length > 0 && v != value) { value = v; committed = true; Changed(); }
                            _textId = 0; focused = false;
                            break;
                        }
                        else if (!char.IsControl(ch) && _textBuffer.Length < maxLength) _textBuffer += ch;
                    }
                if (live) value = _textBuffer;
            }

            LabelText(label, row);
            bool hover = Hover(box);
            Overlay2D.FilledRoundedRect(box, 3f, T.Box);
            if (focused || hover) Overlay2D.RoundedRect(box, 3f, focused ? (Color32)T.Accent : (Color32)T.Control, 1f);
            string shown = focused ? _textBuffer + ((int)(Time.unscaledTime * 2f) % 2 == 0 ? "|" : " ") : value;
            Text2D.Draw(Fit(shown, box.width - 14f, Metrics.SmallSize), new Vector2(box.x + 7f, box.center.y), Metrics.SmallSize,
                focused ? (Color32)T.Text : TextColor, TextAlignmentOptions.Left);
            return committed;
        }

        // Tooltips

        private string _tipNext, _frameTip;
        private int _frameTipKey, _tipKey;
        private float _tipSince, _tipSizeAt;
        private readonly Dictionary<string, Vector2> _tipSizes = new Dictionary<string, Vector2>();

        public void Tip(string text) => _tipNext = text;

        internal void DrawTooltip(DrawLayer layer, float screenW, float screenH)
        {
            string tip = _frameTip;
            int key = tip == null ? 0 : _frameTipKey;
            if (key != _tipKey) { _tipKey = key; _tipSince = Time.unscaledTime; }
            if (tip == null || _popup != PopupKind.None || _activeId != 0 || _captureId != 0 || !T.Tooltips) return;

            float t = Time.unscaledTime - _tipSince - Mathf.Clamp(T.TooltipDelay, 0f, 2f);
            if (t < 0f) return;
            float dur = MenuSystem.AnimDuration * 0.7f;
            layer.Alpha = dur > 0f ? MenuSystem.EaseOut(t / dur) : 1f;
            layer.Offset = Vector2.zero;

            if (!_tipSizes.TryGetValue(tip, out var size) || _tipSizeAt != Metrics.SmallSize)
            {
                if (_tipSizeAt != Metrics.SmallSize) { _tipSizes.Clear(); _tipSizeAt = Metrics.SmallSize; }
                size = Text2D.Measure(tip, Metrics.SmallSize);
                if (size.x > 0f) _tipSizes[tip] = size;
            }
            float w = size.x + 16f, h = size.y + 10f;
            float x = Mathf.Min(_mouse.x + 14f, screenW - w - 4f);
            float y = _mouse.y - 20f - h;
            if (y < 4f) y = _mouse.y + 20f;
            var box = new Rect(Mathf.Round(x), Mathf.Round(Mathf.Min(y, screenH - h - 4f)), Mathf.Round(w), Mathf.Round(h));

            using (layer.Use())
            {
                Overlay2D.FilledRoundedRect(box, 4f, new Color32(16, 16, 16, 245));
                Overlay2D.RoundedRect(box, 4f, T.Control, 1f);
                Text2D.Draw(tip, new Vector2(box.x + 8f, box.yMax - 5f), Metrics.SmallSize, T.Text, TextAlignmentOptions.TopLeft);
            }
        }

        // Color picker

        private float _ch, _cs, _cv, _ca;
        private int _colorPart;
        private bool _hexEditing;
        private string _hexBuffer = "";
        private int _resultColorId; private Color _resultColor;

        private const float PickerW = 212f, PickerPad = 10f, SvH = 120f, BarH = 10f, BarGap = 8f, HexH = 20f;
        private const float PickerH = PickerPad + SvH + BarGap + BarH + BarGap + BarH + PickerPad + HexH + PickerPad;

        public bool ColorPicker(string label, ref Color value)
        {
            if (Skip(label)) return false;
            var row = Row(Metrics.RowH);
            if (!Visible(row)) return false;

            int id = Id(label);
            bool changed = false;
            if (_resultColorId == id)
            {
                _resultColorId = 0;
                if (_resultColor != value) { value = _resultColor; changed = true; Changed(); }
            }

            bool hover = Hover(row);
            if (Click(row)) OpenColor(id, value);
            if (_popupId == id) PlaceColorPopup(row);

            LabelText(label, row);
            var sw = new Rect(row.xMax - 26f, row.center.y - 7f, 26f, 14f);
            Color shown = value;
            if (_disabled > 0) shown.a *= 0.35f;
            Overlay2D.FilledRoundedRect(sw, 3f, shown);
            Overlay2D.RoundedRect(sw, 3f, hover || _popupId == id ? (Color32)T.TextDim : (Color32)T.Control, 1f);
            return changed;
        }

        private void OpenColor(int id, Color value)
        {
            _popup = PopupKind.Color;
            _popupId = id;
            _popupItems = null;
            _popupOpenedAt = Time.unscaledTime;
            Color.RGBToHSV(value, out _ch, out _cs, out _cv);
            _ca = value.a;
            _colorPart = 0;
            _hexEditing = false;
        }

        private void PlaceColorPopup(Rect row)
        {
            float top = row.yMin - 2f;
            if (top - PickerH < 8f) top = row.yMax + 2f + PickerH;
            _popupRect = new Rect(Mathf.Max(4f, row.xMax - PickerW), top - PickerH, PickerW, PickerH);
        }

        private Color PickerColor { get { var c = Color.HSVToRGB(_ch, _cs, _cv); c.a = _ca; return c; } }

        private void PushColor()
        {
            _resultColorId = _popupId;
            _resultColor = PickerColor;
        }

        private void DrawColorPopup(DrawLayer layer)
        {
            var r = _popupRect;
            float x = r.x + PickerPad, w = r.width - PickerPad * 2f;
            var sv = new Rect(x, r.yMax - PickerPad - SvH, w, SvH);
            var hue = new Rect(x, sv.y - BarGap - BarH, w, BarH);
            var alp = new Rect(x, hue.y - BarGap - BarH, w, BarH);
            var swatch = new Rect(x, alp.y - PickerPad - HexH, 32f, HexH);
            var hexBox = new Rect(swatch.xMax + 8f, swatch.y, r.xMax - PickerPad - swatch.xMax - 8f, HexH);

            if (_press && !_pressUsed && _overPopup)
            {
                _pressUsed = true;
                if (sv.Contains(_mouse)) _colorPart = 1;
                else if (Grow(hue, 4f).Contains(_mouse)) _colorPart = 2;
                else if (Grow(alp, 4f).Contains(_mouse)) _colorPart = 3;
                else if (hexBox.Contains(_mouse)) { _hexEditing = true; _hexBuffer = Hex.From(PickerColor); }
                else _hexEditing = false;
            }
            if (_held && _colorPart != 0)
            {
                _hexEditing = false;
                float tx = Mathf.Clamp01((_mouse.x - x) / w);
                if (_colorPart == 1) { _cs = tx; _cv = Mathf.Clamp01((_mouse.y - sv.y) / sv.height); }
                else if (_colorPart == 2) _ch = Mathf.Min(tx, 0.9999f);
                else _ca = tx;
                PushColor();
            }
            if (_hexEditing) TypeHex();

            float dur = MenuSystem.AnimDuration * 0.7f;
            float e = dur > 0f ? MenuSystem.EaseOut((Time.unscaledTime - _popupOpenedAt) / dur) : 1f;
            layer.Alpha = e;
            layer.Offset = new Vector2(0f, 6f * (1f - e));

            var col = PickerColor;
            Color pure = Color.HSVToRGB(_ch, 1f, 1f);
            Color32 white = Color.white, black = Color.black, clearBlack = new Color32(0, 0, 0, 0);

            using (layer.Use())
            {
                layer.Clip = new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f);
                Overlay2D.FilledRoundedRect(r, 5f, T.Popup);
                Overlay2D.RoundedRect(r, 5f, T.Control, 1f);

                Overlay2D.GradientRect(sv, white, pure, pure, white);
                Overlay2D.GradientRect(sv, black, black, clearBlack, clearBlack);
                var p = new Vector2(sv.x + _cs * sv.width, sv.y + _cv * sv.height);
                Overlay2D.Circle(p, 5f, black, 1f, snap: false);
                Overlay2D.Circle(p, 4f, white, 1.5f, snap: false);

                float segW = hue.width / 6f;
                for (int i = 0; i < 6; i++)
                {
                    Color32 a = Color.HSVToRGB(i / 6f, 1f, 1f), b = Color.HSVToRGB((i + 1) % 6 / 6f, 1f, 1f);
                    Overlay2D.GradientRect(new Rect(hue.x + i * segW, hue.y, segW, hue.height), a, b, b, a, snap: false);
                }
                BarMarker(hue, _ch);

                const float cell = 5f;
                for (int cx = 0; cx * cell < alp.width; cx++)
                    for (int cy = 0; cy * cell < alp.height; cy++)
                    {
                        var cr = Rect.MinMaxRect(alp.x + cx * cell, alp.y + cy * cell,
                            Mathf.Min(alp.x + (cx + 1) * cell, alp.xMax), Mathf.Min(alp.y + (cy + 1) * cell, alp.yMax));
                        Overlay2D.FilledRect(cr, ((cx + cy) & 1) == 0 ? new Color32(58, 58, 58, 255) : new Color32(36, 36, 36, 255));
                    }
                Color c0 = col; c0.a = 0f; Color c1 = col; c1.a = 1f;
                Overlay2D.GradientRect(alp, c0, c1, c1, c0);
                BarMarker(alp, _ca);

                Overlay2D.FilledRoundedRect(swatch, 3f, col);
                Overlay2D.RoundedRect(swatch, 3f, T.Control, 1f);
                bool hexHover = hexBox.Contains(_mouse);
                Overlay2D.FilledRoundedRect(hexBox, 3f, new Color32(18, 18, 18, 255));
                Overlay2D.RoundedRect(hexBox, 3f, _hexEditing ? (Color32)T.Accent : hexHover ? (Color32)T.TextDim : (Color32)T.Control, 1f);
                string hex = _hexEditing ? _hexBuffer + ((int)(Time.unscaledTime * 2f) % 2 == 0 ? "|" : " ") : Hex.From(col);
                Text2D.Draw(hex, new Vector2(hexBox.x + 7f, hexBox.center.y), Metrics.SmallSize,
                    _hexEditing ? (Color32)T.Text : Lighten(T.TextDim, 0.35f), TextAlignmentOptions.Left);
            }
        }

        private static Rect Grow(Rect r, float by) => new Rect(r.x - by, r.y - by, r.width + by * 2f, r.height + by * 2f);

        private static void BarMarker(Rect bar, float t)
        {
            float mx = bar.x + Mathf.Clamp01(t) * bar.width;
            var m = new Rect(mx - 2f, bar.y - 2f, 4f, bar.height + 4f);
            Overlay2D.RoundedRect(m, 1.5f, new Color32(0, 0, 0, 200), 1f, snap: false);
            Overlay2D.RoundedRect(new Rect(m.x + 1f, m.y + 1f, m.width - 2f, m.height - 2f), 1f, Color.white, 1f, snap: false);
        }

        private void TypeHex()
        {
            if (Input.GetKeyDown(KeyCode.Escape)) { _hexEditing = false; return; }
            foreach (char ch in Input.inputString)
            {
                if (ch == '\b') { if (_hexBuffer.Length > 0) _hexBuffer = _hexBuffer.Substring(0, _hexBuffer.Length - 1); }
                else if (ch == '\n' || ch == '\r')
                {
                    if (Hex.TryParse(_hexBuffer, out var c))
                    {
                        Color.RGBToHSV(c, out _ch, out _cs, out _cv);
                        _ca = c.a;
                        PushColor();
                    }
                    _hexEditing = false;
                    return;
                }
                else if (_hexBuffer.Length < 9 && (Uri.IsHexDigit(ch) || (ch == '#' && _hexBuffer.Length == 0)))
                    _hexBuffer += char.ToUpperInvariant(ch);
            }
        }

        // Key names

        public static string KeyName(KeyCode key, bool capturing = false)
        {
            if (capturing) return "[...]";
            return "[" + ShortName(key) + "]";
        }

        private static readonly Dictionary<KeyCode, string> _names = new Dictionary<KeyCode, string>();

        private static string ShortName(KeyCode k)
        {
            if (_names.TryGetValue(k, out var n)) return n;
            string s;
            if (k == KeyCode.None) s = "-";
            else if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) s = ((int)(k - KeyCode.Alpha0)).ToString();
            else if (k >= KeyCode.Keypad0 && k <= KeyCode.Keypad9) s = "num" + (int)(k - KeyCode.Keypad0);
            else if (k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) s = "m" + (int)(k - KeyCode.Mouse0 + 1);
            else
            {
                switch (k)
                {
                    case KeyCode.LeftControl: s = "ctrl"; break;
                    case KeyCode.RightControl: s = "rctrl"; break;
                    case KeyCode.LeftShift: s = "shift"; break;
                    case KeyCode.RightShift: s = "rshift"; break;
                    case KeyCode.LeftAlt: s = "alt"; break;
                    case KeyCode.RightAlt: s = "ralt"; break;
                    case KeyCode.Return: s = "enter"; break;
                    case KeyCode.Escape: s = "esc"; break;
                    case KeyCode.CapsLock: s = "caps"; break;
                    case KeyCode.PageUp: s = "pgup"; break;
                    case KeyCode.PageDown: s = "pgdn"; break;
                    case KeyCode.BackQuote: s = "`"; break;
                    default:
                        s = k.ToString().ToLowerInvariant()
                            .Replace("left", "l").Replace("right", "r").Replace("keypad", "num")
                            .Replace("arrow", "");
                        break;
                }
            }
            _names[k] = s;
            return s;
        }

        private static class EnumCache<TEnum> where TEnum : struct, Enum
        {
            public static readonly TEnum[] Values = (TEnum[])System.Enum.GetValues(typeof(TEnum));
            public static readonly string[] Names = Array.ConvertAll(Values, v => v.ToString());
        }
    }
}
