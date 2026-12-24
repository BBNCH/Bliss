using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Features.Hud;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Interactive;
using EFT.Quests;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Quests
{
    [Order(290)]
    public sealed class QuestHelperFeature : Feature
    {
        public sealed class Config
        {
            public bool Zones;
            public KeyCode ZonesKey = KeyCode.None;
            public float ZoneDistance = 1000f;
            public bool Items;
            public float ItemDistance = 200f;
            public bool Panel;
            public KeyCode PanelKey = KeyCode.None;
            public bool OnlyThisMap = true;
            public bool AnyMap = true;
            public float PanelTop = 30f;
            public float PanelSize = 11f;
            public float MaxQuests = 6f;
            public Color ZoneColor = Hex.Parse("#F2C14E");
            public Color ItemColor = Hex.Parse("#F29BE0");
            public Color TitleColor = Hex.Parse("#F2C14E");
            public Color TextColor = Hex.Parse("#E6E6E6");
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "quests";
        public override object Settings => _cfg;
        public override string MenuCard => "Quests";

        public override void ListActive(List<string> into)
        {
            if (_cfg.Zones) into.Add("quest zones");
            if (_cfg.Items) into.Add("quest items");
            if (_cfg.Panel) into.Add("objectives");
        }

        // Model

        private sealed class Objective
        {
            public string Text;
            public double Current;
            public float Needed;
            public bool Here, Elsewhere;
            public readonly List<Vector3> Zones = new List<Vector3>(2);

            public string[] ZoneText;
            public int[] ZoneMeters;
            public double[] ZoneCurrent;
            public string PanelText;
            public int PanelMeters = -2;
            public double PanelCurrent = double.NaN;
        }

        private sealed class QuestInfo
        {
            public string Name;
            public bool Here, Anywhere;
            public int Rank => Here ? 0 : Anywhere ? 1 : 2;
            public readonly List<Objective> Objectives = new List<Objective>(4);
            public string MoreText;
        }

        private readonly List<QuestInfo> _quests = new List<QuestInfo>(16);
        private readonly Dictionary<string, string> _itemQuest = new Dictionary<string, string>();
        private readonly Dictionary<string, List<Vector3>> _zones = new Dictionary<string, List<Vector3>>();
        private GameWorld _world;
        private float _nextQuests, _nextZones, _nextItems;
        private int _zoneTries;
        private string _locationObjectId;

        public override void Update()
        {
            Hotkey.Toggle(_cfg.ZonesKey, ref _cfg.Zones, "Quest zones");
            Hotkey.Toggle(_cfg.PanelKey, ref _cfg.Panel, "Objectives panel");

            if (GameState.World != _world) Reset();
            if (!GameState.InRaid || (!_cfg.Zones && !_cfg.Items && !_cfg.Panel)) return;

            float now = Time.unscaledTime;
            if (_zoneTries < 3 && now >= _nextZones && _quests.Count > 0) { _nextZones = now + 5f; RefreshZones(); }
            if (now >= _nextQuests) { _nextQuests = now + 2f; RefreshQuests(); }
            if (_cfg.Items && now >= _nextItems) { _nextItems = now + 1f; RefreshItems(); }
        }

        private void Reset()
        {
            _world = GameState.World;
            _quests.Clear();
            _itemQuest.Clear();
            _zones.Clear();
            _items.Clear();
            _zoneTries = 0;
            _nextQuests = _nextZones = _nextItems = 0f;
            _locationObjectId = null;
            _chapters = null;
        }

        // Zones

        private readonly List<TriggerWithId> _triggers = new List<TriggerWithId>(64);

        private void RefreshZones()
        {
            _zoneTries++;
            int found = 0;

            try
            {
                _zones.Clear();
                var scenes = LocationScene.LoadedScenes;
                if (scenes != null)
                    foreach (var scene in scenes)
                    {
                        if (scene == null || scene.TriggerEntities == null) continue;
                        foreach (var go in scene.TriggerEntities)
                        {
                            if (go == null) continue;
                            Bridge.Find(go, true, _triggers);
                            foreach (var t in _triggers) found += AddZone(t);
                        }
                    }
                foreach (var t in UnityEngine.Object.FindObjectsByType<TriggerWithId>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) found += AddZone(t);
            }
            catch (Exception ex) { Log.ErrorOnce("quests.zones", ex); }
            if (found > 0) _zoneTries = 3;
            _nextQuests = 0f;
        }

        private int AddZone(TriggerWithId t)
        {
            if (t == null || string.IsNullOrEmpty(t.Id)) return 0;
            if (!_zones.TryGetValue(t.Id, out var list)) _zones[t.Id] = list = new List<Vector3>(1);
            Vector3 c = CenterOf(t);
            foreach (var p in list) if ((p - c).sqrMagnitude < 0.25f) return 0;
            list.Add(c);
            return 1;
        }

        private static Vector3 CenterOf(TriggerWithId t)
        {
            var tr = t.transform;
            var col = t.GetComponent<Collider>();
            switch (col)
            {
                case BoxCollider b: return tr.TransformPoint(b.center);
                case SphereCollider s: return tr.TransformPoint(s.center);
                case CapsuleCollider c: return tr.TransformPoint(c.center);
            }
            if (col != null && col.enabled && col.bounds.size != Vector3.zero) return col.bounds.center;
            return tr.position;
        }

        // Quests

        private void RefreshQuests()
        {
            var me = GameState.Local;
            _quests.Clear();
            _itemQuest.Clear();
            if (me == null) return;
            if (_locationObjectId == null) _locationObjectId = LocationObjectId() ?? "";
            string map = GameState.World?.LocationId ?? "";
            try
            {
                var book = me.QuestController?.Quests;
                if (book == null) return;
                foreach (var q in book)
                {
                    if (q == null || q.QuestStatus != EQuestStatus.Started || q.Template?.IsInvisible == true) continue;
                    var info = new QuestInfo { Name = NameOf(q, me) };
                    string loc = q.Template?.LocationId;
                    info.Here = !string.IsNullOrEmpty(loc) && (loc == _locationObjectId || loc == Twin(_locationObjectId));
                    bool any = string.Equals(loc, "any", StringComparison.OrdinalIgnoreCase);
                    if (any) FindTargets(q);

                    foreach (var c in q.GetConditions<Condition>(EQuestStatus.AvailableForFinish))
                    {
                        if (c == null) continue;
                        bool done, visible;
                        try { done = q.IsConditionDone(c) || q.CompletedConditions.Contains(c); } catch { done = false; }
                        if (done) continue;
                        try { visible = q.CheckVisibilityStatus(c); } catch { visible = true; }
                        if (!visible) continue;

                        string text = Describe(c);
                        if (c is ConditionQuest && text == c.id.ToString()) continue;

                        var o = new Objective { Text = text, Needed = c.value };
                        try { if (q.ProgressCheckers != null && q.ProgressCheckers.TryGetValue(c, out var pc) && pc != null) o.Current = pc.CurrentValue; } catch { }
                        Places(c, o, map);
                        Items(c, info.Name);
                        if (o.Zones.Count > 0) o.Here = true;
                        if (o.Here) info.Here = true;
                        else if (any && !o.Elsewhere && RaidTask(c)) info.Anywhere = true;
                        info.Objectives.Add(o);
                    }
                    if (info.Objectives.Count > 0) _quests.Add(info);
                }
                _quests.Sort((a, b) => a.Rank.CompareTo(b.Rank));
            }
            catch (Exception ex) { Log.ErrorOnce("quests.read", ex); }
        }

        private static string Twin(string id) =>
            id == "59fc81d786f774390775787e" ? "55f2d3fd4bdc2d5f408b4567" : id == "65b8d6f5cdde2479cb2a3125" ? "653e6760052c01c1c805532f" : null;

        private static readonly HashSet<string> Money = new HashSet<string>
            { "5449016a4bdc2d6f028b456f", "5696686a4bdc2da3298b456a", "569668774bdc2da2298b4568", "5d235b4d86f7742e017bc88a" };

        private readonly HashSet<string> _finds = new HashSet<string>();

        private void FindTargets(Quest q)
        {
            _finds.Clear();
            foreach (var c in q.GetConditions<ConditionFindItem>(EQuestStatus.AvailableForFinish))
                if (c?.target != null) _finds.UnionWith(c.target);
        }

        private bool RaidTask(Condition c)
        {
            switch (c)
            {
                case ConditionCounterCreator cc:
                    if (cc.Conditions != null)
                        foreach (var child in cc.Conditions)
                            if (child != null && child.GetType().Name.StartsWith("ConditionArena", StringComparison.Ordinal)) return false;
                    return true;
                case ConditionFindItem _: return true;
                case ConditionHandoverItem h:
                    if (h.target != null)
                        foreach (var t in h.target) if (!Money.Contains(t) && !_finds.Contains(t)) return true;
                    return false;
                default: return c is ConditionZone || c is ConditionVisitPlace || c is ConditionLaunchFlare;
            }
        }

        private Dictionary<string, string> _chapters;

        private string NameOf(Quest q, Player me)
        {
            try
            {
                string n = q.Template?.Name;
                if (!string.IsNullOrEmpty(n)) return n;
                _chapters ??= Chapters(me);
                if (_chapters.TryGetValue(q.Id, out n)) return n;
            }
            catch (Exception ex) { Log.ErrorOnce("quests.name", ex); }
            return q.Id ?? "Quest";
        }

        private static Dictionary<string, string> Chapters(Player me)
        {
            var map = new Dictionary<string, string>();
            foreach (var q in me.QuestController.Quests)
            {
                string n = q?.Template?.IsMainQuest == true ? q.Template.Name : null;
                if (string.IsNullOrEmpty(n)) continue;
                foreach (var c in q.GetConditions<ConditionQuest>(EQuestStatus.AvailableForFinish))
                    if (!string.IsNullOrEmpty(c?.target)) map[c.target] = n;
            }
            return map;
        }

        private static string Describe(Condition c)
        {
            string s = null;
            try { s = c.FormattedDescription; } catch { }
            if (string.IsNullOrEmpty(s)) s = c.GetType().Name.Replace("Condition", "");
            return s.Replace("\n", " ").Trim();
        }

        private void Places(Condition c, Objective o, string map)
        {
            switch (c)
            {
                case ConditionZone z: AddZoneTo(o, z.zoneIds); break;
                case ConditionVisitPlace v: AddZoneTo(o, v.target); break;
                case ConditionLaunchFlare f: AddZoneTo(o, f.zoneID); break;
                case ConditionInZone iz: AddZoneTo(o, iz.zoneIds); break;
                case ConditionLocation l:
                    if (l.target == null || l.target.Length == 0) break;
                    bool here = false;
                    foreach (var t in l.target) here |= string.Equals(t, map, StringComparison.OrdinalIgnoreCase);
                    if (here) o.Here = true;
                    else o.Elsewhere = true;
                    break;
                case ConditionCounterCreator cc:
                    if (cc.Conditions != null) foreach (var child in cc.Conditions) if (child != null) Places(child, o, map);
                    break;
            }
        }

        private void AddZoneTo(Objective o, params string[] ids)
        {
            bool named = false, here = false;
            if (ids != null)
                foreach (var id in ids)
                {
                    if (string.IsNullOrEmpty(id)) continue;
                    named = true;
                    if (!_zones.TryGetValue(id, out var list)) continue;
                    here = true;
                    foreach (var p in list) if (!o.Zones.Contains(p)) o.Zones.Add(p);
                }
            if (named && !here && _zones.Count > 0) o.Elsewhere = true;
        }

        private void Items(Condition c, string quest)
        {
            string[] targets = null;
            if (c is ConditionItem ci) targets = ci.target;
            else if (c is ConditionZone cz) targets = cz.target;
            if (targets == null) return;
            foreach (var t in targets)
                if (!string.IsNullOrEmpty(t) && !_itemQuest.ContainsKey(t)) _itemQuest[t] = quest;
        }

        private static string LocationObjectId()
        {
            try
            {
                return Comfort.Common.Singleton<AbstractGame>.Instantiated ? Comfort.Common.Singleton<AbstractGame>.Instance.LocationObjectId : null;
            }
            catch { return null; }
        }

        // Items

        private struct ItemMark { public LootItem Item; public string Text, Label; public int Meters; }
        private readonly List<ItemMark> _items = new List<ItemMark>(32);

        private void RefreshItems()
        {
            _items.Clear();
            if (_itemQuest.Count == 0) return;
            try
            {
                var list = GameState.World?.LootItems;
                if (list == null) return;
                bool lootLabels = Loot.LootFeature.LabelsLooseQuestItems;
                for (int i = 0; i < list.Count; i++)
                {
                    var li = list.GetByIndex(i);
                    if (li == null || li is Corpse) continue;
                    var item = li.Item;
                    if (item == null || !_itemQuest.TryGetValue(item.TemplateId, out var quest)) continue;
                    if (lootLabels && item.Template != null && item.Template.QuestItem) continue;
                    _items.Add(new ItemMark { Item = li, Text = GameState.ShortName(item) + " · " + quest });
                }
            }
            catch (Exception ex) { Log.ErrorOnce("quests.items", ex); }
        }

        // Drawing

        public override void Draw2D()
        {
            if (!GameState.InRaid) return;
            var cam = GameCamera.Current;
            if (cam == null) return;
            try
            {
                Vector3 eye = cam.transform.position;
                var font = Fonts.For(TextScope.Quests, Weight.SemiBold);
                bool pixel = font == Weight.Pixel;
                if (_cfg.Zones) DrawZones(eye, font, pixel);
                if (_cfg.Items) DrawItems(eye, font, pixel);
                if (_cfg.Panel) using (HudLayer.Get().Use()) DrawPanel(eye, font, pixel);
            }
            catch (Exception ex) { Log.ErrorOnce("quests.draw", ex); }
        }

        private void DrawZones(Vector3 eye, Weight font, bool pixel)
        {
            float size = pixel ? Fonts.PixelSize : 11f, small = pixel ? Fonts.PixelSize : 10f;
            float line = Text2D.LineHeight(size);
            Color dim = Color.Lerp(_cfg.ZoneColor, Color.white, 0.55f);
            foreach (var q in _quests)
                foreach (var o in q.Objectives)
                    for (int i = 0; i < o.Zones.Count; i++)
                    {
                        Vector3 p = o.Zones[i];
                        float d = Vector3.Distance(eye, p);
                        if (d > _cfg.ZoneDistance) continue;
                        if (!GameCamera.WorldToScreen(p, out var s) || GameCamera.InScopeLens(s)) continue;
                        Text2D.Draw(q.Name, s, size, _cfg.ZoneColor, TextAlignmentOptions.Center, font);
                        Text2D.Draw(ZoneLabel(o, i, Mathf.RoundToInt(d)), new Vector2(s.x, s.y - line), small, dim,
                            TextAlignmentOptions.Center, font);
                    }
        }

        private void DrawItems(Vector3 eye, Weight font, bool pixel)
        {
            float size = pixel ? Fonts.PixelSize : 10f;
            for (int i = 0; i < _items.Count; i++)
            {
                var m = _items[i];
                if (m.Item == null) continue;
                Vector3 p = m.Item.transform.position;
                float d = Vector3.Distance(eye, p);
                if (d > _cfg.ItemDistance) continue;
                if (!GameCamera.WorldToScreen(p, out var s) || GameCamera.InScopeLens(s)) continue;
                int meters = Mathf.RoundToInt(d);
                if (m.Label == null || meters != m.Meters)
                {
                    m.Label = m.Text + " (" + meters + "m)";
                    m.Meters = meters;
                    _items[i] = m;
                }
                Text2D.Draw(m.Label, s, size, _cfg.ItemColor, TextAlignmentOptions.Center, font);
            }
        }

        private void DrawPanel(Vector3 eye, Weight font, bool pixel)
        {
            if (_quests.Count == 0) return;
            float size = pixel ? Fonts.PixelSize : _cfg.PanelSize;
            float line = Text2D.LineHeight(size);
            float x = 10f, y = Overlay2D.Height * (1f - _cfg.PanelTop / 100f);
            y = Mathf.Min(y, Overlay2D.Height - WatermarkFeature.BottomFromTop - 8f);
            var radar = RadarFeature.Shown;
            if (radar.HasValue && radar.Value.xMin < 200f) y = Mathf.Min(y, radar.Value.yMin - 10f);
            int shown = 0, max = Mathf.Max(1, Mathf.RoundToInt(_cfg.MaxQuests));
            foreach (var q in _quests)
            {
                if (_cfg.OnlyThisMap && !q.Here && !(_cfg.AnyMap && q.Anywhere)) continue;
                if (shown++ >= max) break;
                Text2D.Draw(q.Name, new Vector2(x, y), size, _cfg.TitleColor, TextAlignmentOptions.TopLeft, font);
                y -= line;
                int rows = 0;
                foreach (var o in q.Objectives)
                {
                    if (rows++ >= MaxRows)
                    {
                        if (q.MoreText == null) q.MoreText = "+" + (q.Objectives.Count - MaxRows) + " more";
                        Text2D.Draw(q.MoreText, new Vector2(x + 8f, y), size, _cfg.TextColor, TextAlignmentOptions.TopLeft, font);
                        y -= line;
                        break;
                    }
                    int meters = -1;
                    if (o.Zones.Count > 0)
                    {
                        float best = float.MaxValue;
                        foreach (var p in o.Zones) best = Mathf.Min(best, Vector3.Distance(eye, p));
                        meters = Mathf.RoundToInt(best);
                    }
                    if (o.PanelText == null || meters != o.PanelMeters || o.Current != o.PanelCurrent)
                    {
                        o.PanelMeters = meters;
                        o.PanelCurrent = o.Current;
                        o.PanelText = "- " + Short(o.Text, 60) + Progress(o) + (meters >= 0 ? "  " + meters + "m" : "");
                    }
                    Text2D.Draw(o.PanelText, new Vector2(x + 8f, y), size, _cfg.TextColor, TextAlignmentOptions.TopLeft, font);
                    y -= line;
                }
                y -= line * 0.4f;
            }
        }

        private const int MaxRows = 5;

        private static string ZoneLabel(Objective o, int i, int meters)
        {
            if (o.ZoneText == null || o.ZoneText.Length != o.Zones.Count)
            {
                o.ZoneText = new string[o.Zones.Count];
                o.ZoneMeters = new int[o.Zones.Count];
                o.ZoneCurrent = new double[o.Zones.Count];
            }
            if (o.ZoneText[i] == null || o.ZoneMeters[i] != meters || o.ZoneCurrent[i] != o.Current)
            {
                o.ZoneMeters[i] = meters;
                o.ZoneCurrent[i] = o.Current;
                o.ZoneText[i] = Short(o.Text, 46) + Progress(o) + " (" + meters + "m)";
            }
            return o.ZoneText[i];
        }

        private static string Progress(Objective o) =>
            o.Needed > 1f ? " (" + Mathf.FloorToInt((float)o.Current) + "/" + Mathf.RoundToInt(o.Needed) + ")" : "";

        private static string Short(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max - 3).TrimEnd() + "...";

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Quest objective places on this map");
            ui.Toggle("Quest zones", ref _cfg.Zones, ref _cfg.ZonesKey);
            using (ui.Disabled(!_cfg.Zones)) ui.Slider("Zone distance", ref _cfg.ZoneDistance, 50f, 2000f, 0, "m");

            ui.Tip("Loose items your quests still need");
            ui.Toggle("Quest items", ref _cfg.Items);
            using (ui.Disabled(!_cfg.Items)) ui.Slider("Item distance", ref _cfg.ItemDistance, 25f, 500f, 0, "m");

            ui.Separator();
            ui.Tip("Your quests and objectives on the left");
            ui.Toggle("Objectives panel", ref _cfg.Panel, ref _cfg.PanelKey);
            using (ui.Disabled(!_cfg.Panel))
            {
                ui.Tip("Only quests with something to do on this map");
                ui.Toggle("Only this map", ref _cfg.OnlyThisMap);
                ui.Tip("Also quests you can do on any map");
                using (ui.Disabled(!_cfg.OnlyThisMap)) ui.Toggle("Any-map quests", ref _cfg.AnyMap);
                ui.Slider("Panel position", ref _cfg.PanelTop, 0f, 80f, 0, "%");
                ui.Slider("Panel text size", ref _cfg.PanelSize, 9f, 16f, 0, "px");
                ui.Slider("Max quests", ref _cfg.MaxQuests, 1f, 12f, 0, "");
            }

            ui.Separator();
            ui.ColorPicker("Zone color", ref _cfg.ZoneColor);
            ui.ColorPicker("Item color", ref _cfg.ItemColor);
            ui.ColorPicker("Quest title color", ref _cfg.TitleColor);
            ui.ColorPicker("Objective color", ref _cfg.TextColor);
        }
    }
}
