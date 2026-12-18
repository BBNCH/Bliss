using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Interactive;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Bliss.Features.World
{
    [Phase(7)]
    public sealed class ExfilFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public bool Secret = true;
            public bool Transits = true;
            public bool ShowClosed = false;
            public Color Color = Hex.Parse("#C8E070");
            public Color RequirementColor = Hex.Parse("#E6B85C");
            public Color ClosedColor = Hex.Parse("#8C8C8C");
        }

        private static Config _cfg = new Config();
        public override string Id => "exfils";
        public override object Settings => _cfg;
        public override string MenuCard => "World";
        public override int MenuOrder => 0;

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (_cfg.Enabled) into.Add("exfils");
        }

        private enum State { Open, Requirement, Closed }

        private struct Entry
        {
            public Transform T;
            public string Name, Kind;
            public string Label;
            public int LabelMeters;
            public State State;
            public ExfiltrationPoint Point;
            public TransitPoint Transit;
        }

        private readonly List<Entry> _entries = new List<Entry>(32);
        private GameWorld _world;
        private float _next;

        private static AccessTools.FieldRef<TransitController, Dictionary<int, TransitPoint>> _transitPoints;
        private static AccessTools.FieldRef<TransitPoint, JsonType.LocationSettings.Location.TransitParameters> _transitParams;

        public override void Init()
        {
            try
            {
                _transitPoints = AccessTools.FieldRefAccess<TransitController, Dictionary<int, TransitPoint>>("pointsById");
                _transitParams = AccessTools.FieldRefAccess<TransitPoint, JsonType.LocationSettings.Location.TransitParameters>("parameters");
            }
            catch (Exception ex) { Log.ErrorOnce("exfils.fields", ex); }
        }

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Exfils");
            if (!_cfg.Enabled || !GameState.InRaid) { _entries.Clear(); _world = null; return; }
            if (!ReferenceEquals(GameState.World, _world)) { _world = GameState.World; _next = 0f; }
            if (Time.time < _next) return;
            _next = Time.time + 1f;
            try { Rebuild(); } catch (Exception ex) { Log.ErrorOnce("exfils.scan", ex); }
        }

        private void Rebuild()
        {
            _entries.Clear();
            var me = GameState.Local;
            var ctl = _world?.ExfiltrationController;
            if (me == null || ctl == null) return;

            if (me.Side == EPlayerSide.Savage)
            {
                var all = ctl.ScavExfiltrationPoints;
                bool anyAssigned = false;
                if (all != null) foreach (var p in all) if (p != null && p.EligibleIds != null && p.EligibleIds.Contains(me.ProfileId)) { anyAssigned = true; break; }
                if (all != null)
                    foreach (var p in all)
                        if (p != null && (!anyAssigned || (p.EligibleIds != null && p.EligibleIds.Contains(me.ProfileId))))
                            AddPoint(p, "exfil");
            }
            else
            {
                var mine = ctl.EligiblePoints(me.Profile);
                if (mine != null) foreach (var p in mine) if (p != null) AddPoint(p, "exfil");
            }

            if (_cfg.Secret)
            {
                var secret = ctl.SecretExfiltrationPoints;
                if (secret != null) foreach (var p in secret) if (p != null) AddPoint(p, "secret");
            }

            if (_cfg.Transits && _transitPoints != null)
            {
                var tc = _world.TransitController;
                var points = tc != null ? _transitPoints(tc) : null;
                if (points != null)
                    foreach (var tp in points.Values)
                    {
                        if (tp == null) continue;
                        var prm = _transitParams != null ? _transitParams(tp) : null;
                        string name = prm != null ? Localize(prm.name) : tp.name;
                        _entries.Add(new Entry
                        {
                            T = tp.transform, Name = name, Kind = "transit", Transit = tp,
                            State = tp.Enabled && tp.IsActive ? State.Open : State.Closed,
                        });
                    }
            }
        }

        private void AddPoint(ExfiltrationPoint p, string kind)
        {
            string key = p.Settings != null ? p.Settings.Name : null;
            _entries.Add(new Entry { T = p.transform, Name = Localize(key) ?? p.name, Kind = kind, Point = p, State = StateOf(p.Status) });
        }

        private static State StateOf(EExfiltrationStatus s)
        {
            switch (s)
            {
                case EExfiltrationStatus.RegularMode:
                case EExfiltrationStatus.Countdown:
                case EExfiltrationStatus.Pending:
                    return State.Open;
                case EExfiltrationStatus.UncompleteRequirements:
                case EExfiltrationStatus.AwaitsManualActivation:
                    return State.Requirement;
                default:
                    return State.Closed;
            }
        }

        private static readonly Dictionary<string, string> _localized = new Dictionary<string, string>();

        private static string Localize(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_localized.TryGetValue(key, out var s)) return s;
            try { s = LocalizationExtensions.Localized(key, (string)null); } catch { s = null; }
            if (string.IsNullOrEmpty(s)) s = key;
            _localized[key] = s;
            return s;
        }

        public override void Draw2D()
        {
            if (!_cfg.Enabled || !GameState.InRaid || _entries.Count == 0) return;
            var cam = GameCamera.Current;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            var font = Fonts.For(TextScope.Exfils, Weight.SemiBold);
            float size = font == Weight.Pixel ? Fonts.PixelSize : 11f;

            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                if (e.T == null) continue;
                State state = e.State;
                if (e.Point != null) { try { state = StateOf(e.Point.Status); } catch { } }
                if (state == State.Closed && !_cfg.ShowClosed) continue;

                Vector3 pos = e.T.position;
                if (!GameCamera.WorldToScreen(pos, out var s) || GameCamera.InScopeLens(s)) continue;
                float d = Vector3.Distance(eye, pos);
                Color32 c = state == State.Open ? _cfg.Color : state == State.Requirement ? _cfg.RequirementColor : _cfg.ClosedColor;
                int m = Mathf.RoundToInt(d);
                if (e.Label == null || m != e.LabelMeters)
                {
                    e.Label = e.Name + " - " + e.Kind + " (" + m + "m)";
                    e.LabelMeters = m;
                    _entries[i] = e;
                }
                Text2D.Draw(e.Label, s, size, c, TextAlignmentOptions.Center, font);
            }
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Your exits with distance\nGreen open, amber needs something, grey closed");
            ui.Toggle("Exfils", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.ColorPicker("Open", ref _cfg.Color);
                ui.ColorPicker("Needs something", ref _cfg.RequirementColor);
                ui.Toggle("Secret exits", ref _cfg.Secret);
                ui.Tip("Transits to other maps");
                ui.Toggle("Transits", ref _cfg.Transits);
                ui.Tip("Also exits closed this raid");
                ui.Toggle("Show closed", ref _cfg.ShowClosed);
                using (ui.Disabled(!_cfg.ShowClosed)) ui.ColorPicker("Closed", ref _cfg.ClosedColor);
            }
        }
    }
}
