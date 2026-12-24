using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Loot
{
    [Order(110)]
    public sealed class LootFeature : Feature
    {
        public enum PriceSource { Flea, Trader }

        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public bool Loose = true;
            public bool Corpses = true;
            public bool Containers = true;
            public bool QuestItems = true;
            public PriceSource Price = PriceSource.Flea;
            public bool PerSlot = false;
            public float MinValue = 50000f;
            public float MaxDistance = 150f;
            public int MaxLabels = 40;
            public int ItemsPerSource = 4;
            public bool ShowMore = true;
            public Color Color = Hex.Parse("#E6D27A");
            public Color QuestColor = Hex.Parse("#F29BE0");
        }

        private static Config _cfg = new Config();

        internal static bool LabelsLooseQuestItems => _cfg.Enabled && _cfg.Loose && _cfg.QuestItems;
        public override string Id => "loot";
        public override object Settings => _cfg;
        public override string MenuCard => "Loot";
        public override int MenuOrder => 0;

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (_cfg.Enabled) into.Add("loot");
        }

        private const int ScansPerFrame = 30;

        private enum Kind { Loose, Corpse, Container }

        private struct Line { public string Text; public float Value; public bool Quest; public Item Item; }

        private sealed class Source
        {
            public Component Obj;
            public Kind Kind;
            public bool Alive = true;
            public bool Moves;
            public float Next;
            public readonly List<Line> Lines = new List<Line>(8);
            public int More;
            public float Distance;
            public Vector3 Pos;
            public int Meters = -1;
            public string First;
            public int MoreShown = -1;
            public string MoreText;
        }

        private readonly Dictionary<LootItem, Source> _loose = new Dictionary<LootItem, Source>(1024);
        private readonly List<Source> _containers = new List<Source>(512);
        private readonly List<Source> _all = new List<Source>(1536);
        private readonly List<Source> _shown = new List<Source>(128);
        private GameWorld _world;
        private float _nextLoose, _nextContainers;
        private int _cursor;

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Loot");
            if (!_cfg.Enabled || !GameState.InRaid) { Reset(null); return; }
            if (!ReferenceEquals(GameState.World, _world)) Reset(GameState.World);

            Prices.UseFlea = _cfg.Price == PriceSource.Flea;
            if (Prices.UseFlea) Prices.Ensure();
            if (_cfg.QuestItems) QuestItems.Refresh(GameState.Local);
            try
            {
                float now = Time.time;
                if (now >= _nextLoose) { _nextLoose = now + 1f; RefreshLoose(); RefreshAirdrops(); }
                if (now >= _nextContainers) { _nextContainers = now + 60f; RefreshContainers(); }
                ScanSome(now);
            }
            catch (Exception ex) { Log.ErrorOnce("loot.scan", ex); }
        }

        private void Reset(GameWorld world)
        {
            _world = world;
            _loose.Clear();
            _containers.Clear();
            _all.Clear();
            _shown.Clear();
            if (_labels.Count > 0) _labels.Clear();
            _cursor = 0;
            _nextLoose = 0f;
            _nextContainers = Time.time + 2f;
            _sceneSearches = 0;
        }

        // Finding loot

        private readonly HashSet<LootItem> _seen = new HashSet<LootItem>();
        private readonly List<LootItem> _gone = new List<LootItem>();

        private void RefreshLoose()
        {
            var list = _world?.LootItems;
            _seen.Clear();
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var li = list.GetByIndex(i);
                    if (li == null) continue;
                    _seen.Add(li);
                    if (!_loose.ContainsKey(li))
                    {
                        bool corpse = li is Corpse;
                        var s = new Source { Obj = li, Kind = corpse ? Kind.Corpse : Kind.Loose, Moves = corpse };
                        _loose[li] = s;
                        _all.Add(s);
                    }
                }
            }
            _gone.Clear();
            foreach (var kv in _loose) if (kv.Key == null || !_seen.Contains(kv.Key)) _gone.Add(kv.Key);
            foreach (var k in _gone) { _loose[k].Alive = false; _loose.Remove(k); }
            if (_gone.Count > 0) _all.RemoveAll(s => !s.Alive);
        }

        private int _sceneSearches;
        private readonly HashSet<Component> _knownContainers = new HashSet<Component>();

        private void RefreshContainers()
        {
            _knownContainers.Clear();
            foreach (var c in _containers) if (c.Obj != null) _knownContainers.Add(c.Obj);
            int listed = 0;
            try
            {
                var scenes = LocationScene.LoadedScenes;
                if (scenes != null)
                    foreach (var scene in scenes)
                    {
                        var arr = scene != null ? scene.LootableContainers : null;
                        if (arr == null) continue;
                        listed += arr.Length;
                        foreach (var c in arr) Add(c);
                    }
            }
            catch (Exception ex) { Log.ErrorOnce("loot.scenes", ex); }

            if (listed == 0 && _sceneSearches < 2)
            {
                _sceneSearches++;
                foreach (var c in UnityEngine.Object.FindObjectsOfType<LootableContainer>()) Add(c);
            }
        }

        private void RefreshAirdrops()
        {
            foreach (var a in GameState.Airdrops()) Add(a.GetComponentInChildren<LootableContainer>(), true);
        }

        private void Add(LootableContainer c, bool moves = false)
        {
            if (c == null || !_knownContainers.Add(c)) return;
            var s = new Source { Obj = c, Kind = Kind.Container, Moves = moves };
            _containers.Add(s);
            _all.Add(s);
        }

        // Valuing it

        private readonly List<Line> _found = new List<Line>(16);
        private readonly HashSet<Item> _skip = new HashSet<Item>();

        private const int LooksPerFrame = 200;
        private (bool, bool, bool, bool, bool, float, int, bool, int) _scanned;

        private void ScanSome(float now)
        {
            var with = (_cfg.Loose, _cfg.Corpses, _cfg.Containers, _cfg.QuestItems, _cfg.PerSlot, _cfg.MinValue, _cfg.ItemsPerSource,
                Prices.UseFlea && Prices.HaveFlea, QuestItems.Version);
            if (!with.Equals(_scanned))
            {
                _scanned = with;
                foreach (var s in _all) s.Next = 0f;
            }
            var cam = GameCamera.Current;
            Vector3 eye = cam != null ? cam.transform.position : GameState.Local.Transform.position;
            float max = _cfg.MaxDistance > 0f ? _cfg.MaxDistance + 30f : float.MaxValue;
            int looks = Mathf.Min(LooksPerFrame, _all.Count), scans = ScansPerFrame;
            for (int k = 0; k < looks && scans > 0; k++)
            {
                if (_cursor >= _all.Count) _cursor = 0;
                var s = _all[_cursor++];
                if (now < s.Next) continue;
                try
                {
                    float d = 0f;
                    if (s.Obj != null) { s.Pos = Anchor(s); d = Vector3.Distance(s.Pos, eye); }
                    s.Next = now + (d < 15f ? 0.4f : d < 60f ? 1f : d < max ? 3f : 1f);
                    if (d >= max) continue;
                    scans--;
                    Scan(s);
                }
                catch (Exception ex) { s.Lines.Clear(); Log.ErrorOnce("loot.item", ex); }
            }
        }

        private void Scan(Source s)
        {
            s.Lines.Clear();
            s.More = 0;
            s.Meters = -1;
            if (s.Obj == null) return;
            if (s.Kind == Kind.Loose && !_cfg.Loose) return;
            if (s.Kind == Kind.Corpse && !_cfg.Corpses) return;
            if (s.Kind == Kind.Container && !_cfg.Containers) return;

            _found.Clear();
            Item root;
            switch (s.Kind)
            {
                case Kind.Container:
                    root = ((LootableContainer)s.Obj).ItemOwner?.RootItem;
                    if (root == null) return;
                    foreach (var it in root.GetAllItems()) if (it != root) Consider(it);
                    break;
                case Kind.Corpse:
                    root = ((LootItem)s.Obj).Item;
                    if (root == null) return;
                    _skip.Clear();
                    Item secure = (root as InventoryEquipment)?.GetSlot(EquipmentSlot.SecuredContainer)?.ContainedItem;
                    if (secure != null) foreach (var it in secure.GetAllItems()) _skip.Add(it);
                    foreach (var it in root.GetAllItems())
                        if (it != root && !_skip.Contains(it)) Consider(it);
                    break;
                default:
                    root = ((LootItem)s.Obj).Item;
                    if (root == null) return;
                    foreach (var it in root.GetAllItems()) Consider(it);
                    break;
            }
            if (_found.Count == 0) return;
            _found.Sort(ByValue);
            int keep = Mathf.Clamp(_cfg.ItemsPerSource, 1, 8);
            for (int i = 0; i < _found.Count && i < keep; i++)
            {
                var l = _found[i];
                l.Text = LabelOf(l);
                s.Lines.Add(l);
            }
            s.More = Mathf.Max(0, _found.Count - keep);
        }

        private static readonly Comparison<Line> ByValue = (a, b) => b.Value.CompareTo(a.Value);

        private struct Label { public float Value; public bool PerSlot; public string Text; }
        private readonly Dictionary<Item, Label> _labels = new Dictionary<Item, Label>();

        private string LabelOf(in Line l)
        {
            bool per = _cfg.PerSlot && !l.Quest;
            if (_labels.TryGetValue(l.Item, out var lb) && lb.Value == l.Value && lb.PerSlot == per) return lb.Text;
            string text = l.Quest
                ? Prices.ShortName(l.Item) + " : quest"
                : Prices.ShortName(l.Item) + " : " + Prices.Format(l.Value) + (per ? "/slot" : "");
            if (_labels.Count > 20000) _labels.Clear();
            _labels[l.Item] = new Label { Value = l.Value, PerSlot = per, Text = text };
            return text;
        }

        private void Consider(Item it)
        {
            if (it == null) return;
            var t = it.Template;
            if (t != null && t.QuestItem)
            {
                if (!_cfg.QuestItems || !QuestItems.Wanted(it.StringTemplateId)) return;
                _found.Add(new Line { Item = it, Value = float.MaxValue, Quest = true });
                return;
            }
            float v = Prices.Of(it);
            if (_cfg.PerSlot) v /= Prices.Cells(it);
            if (v < _cfg.MinValue) return;
            _found.Add(new Line { Item = it, Value = v });
        }

        // Drawing

        public override void Draw2D()
        {
            if (!_cfg.Enabled || !GameState.InRaid || _all.Count == 0) return;
            var cam = GameCamera.Current;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            float max = _cfg.MaxDistance, max2 = max > 0f ? max * max : float.MaxValue;

            _shown.Clear();
            foreach (var s in _all)
            {
                if (s.Lines.Count == 0) continue;
                if (s.Moves)
                {
                    if (s.Obj == null) { s.Lines.Clear(); continue; }
                    s.Pos = Anchor(s);
                }
                float d2 = (s.Pos - eye).sqrMagnitude;
                if (d2 > max2) continue;
                s.Distance = Mathf.Sqrt(d2);
                _shown.Add(s);
            }
            if (_shown.Count == 0) return;
            _shown.Sort((a, b) => a.Distance.CompareTo(b.Distance));

            int labels = 0;
            foreach (var s in _shown)
            {
                if (labels >= _cfg.MaxLabels) break;
                if (!GameCamera.WorldToScreen(s.Pos, out var pos)) continue;
                if (pos.x < -50f || pos.y < -50f || pos.x > Screen.width + 50f || pos.y > Screen.height + 50f) continue;
                if (GameCamera.InScopeLens(pos)) continue;
                labels++;

                var f = Fonts.For(ScopeOf(s.Kind), Weight.SemiBold);
                float size = f == Weight.Pixel ? Fonts.PixelSize : 11f;
                int meters = Mathf.RoundToInt(s.Distance);
                if (meters != s.Meters || s.First == null) { s.Meters = meters; s.First = s.Lines[0].Text + " (" + meters + "m)"; }
                float y = pos.y;
                for (int i = 0; i < s.Lines.Count; i++)
                {
                    var l = s.Lines[i];
                    string text = i == 0 ? s.First : l.Text;
                    y -= Text2D.Draw(text, new Vector2(pos.x, y), size, l.Quest ? _cfg.QuestColor : _cfg.Color, TextAlignmentOptions.Top, f);
                }
                if (s.More > 0 && _cfg.ShowMore)
                {
                    if (s.More != s.MoreShown) { s.MoreShown = s.More; s.MoreText = "+" + s.More + " more"; }
                    Text2D.Draw(s.MoreText, new Vector2(pos.x, y), size, Dim(_cfg.Color), TextAlignmentOptions.Top, f);
                }
            }
        }

        private static TextScope ScopeOf(Kind k) => k == Kind.Container || k == Kind.Corpse ? TextScope.Containers : TextScope.Loot;

        private static Color32 Dim(Color c) => new Color(c.r, c.g, c.b, c.a * 0.7f);

        private static Vector3 Anchor(Source s)
        {
            if (s.Kind == Kind.Corpse)
            {
                var t = ((Corpse)s.Obj).TrackableTransform;
                if (t != null) return t.position + Vector3.up * 0.3f;
            }
            return s.Obj.transform.position + Vector3.up * 0.15f;
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Valuable items around you with value and distance");
            ui.Toggle("Loot", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Toggle("Loose items", ref _cfg.Loose);
                ui.Toggle("Bodies", ref _cfg.Corpses);
                ui.Toggle("Containers", ref _cfg.Containers);
                ui.Tip("Items your quests still need, whatever their value");
                ui.Toggle("Quest items", ref _cfg.QuestItems);

                ui.Separator();
                ui.Tip("Flea market price or the trader base price");
                ui.Enum("Price", ref _cfg.Price);
                ui.Tip("Value per inventory slot");
                ui.Toggle("Value per slot", ref _cfg.PerSlot);
                float k = _cfg.MinValue / 1000f;
                ui.Tip(_cfg.PerSlot ? "Only items worth at least this much per slot" : "Only items worth at least this much");
                if (ui.Slider("Min value", ref k, 0f, 500f, 0, "k")) _cfg.MinValue = k * 1000f;

                ui.Separator();
                ui.Slider("Max distance", ref _cfg.MaxDistance, 10f, 500f, 0, "m");
                ui.Tip("Nearest first");
                ui.SliderInt("Max labels", ref _cfg.MaxLabels, 5, 150);
                ui.Tip("Items listed per container or body");
                ui.SliderInt("Items per container", ref _cfg.ItemsPerSource, 1, 8);
                ui.Tip("How many more valuables a container holds");
                ui.Toggle("Show \"+N more\"", ref _cfg.ShowMore);
                ui.ColorPicker("Color", ref _cfg.Color);
                using (ui.Disabled(!_cfg.QuestItems)) ui.ColorPicker("Quest color", ref _cfg.QuestColor);
            }
        }
    }
}
