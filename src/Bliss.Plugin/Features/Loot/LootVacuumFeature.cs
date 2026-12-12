using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT.Interactive;
using EFT.InventoryLogic;
using UnityEngine;

namespace Bliss.Features.Loot
{
    [Phase(8)]
    public sealed class LootVacuumFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public float Radius = 30f;
            public float MinValue;
            public bool QuestItems = true;
            public bool ThroughWalls = true;
            public float MaxItems = 20f;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "lootvacuum";
        public override object Settings => _cfg;
        public override string MenuCard => "Loot";
        public override int MenuOrder => 20;

        private sealed class Pulled
        {
            public LootItem Item;
            public int Slot;
            public Rigidbody Body;
            public bool WasKinematic;
        }

        private const int Columns = 5;
        private const float Spacing = 0.4f;

        private readonly Dictionary<LootItem, Pulled> _pulled = new Dictionary<LootItem, Pulled>();
        private readonly List<LootItem> _drop = new List<LootItem>();
        private readonly List<KeyValuePair<float, LootItem>> _candidates = new List<KeyValuePair<float, LootItem>>();
        private float _nextScan;
        private bool _active;

        public override void Update()
        {
            if (Hotkey.Down(_cfg.Key))
            {
                _cfg.Enabled = !_cfg.Enabled;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.Enabled ? "Loot vacuum on" : "Loot vacuum off");
            }

            _active = _cfg.Enabled && GameState.InRaid && GameState.CombatAllowed;
            if (!_active) { Release(); return; }

            try
            {
                float now = Time.unscaledTime;
                if (now >= _nextScan) { _nextScan = now + 0.5f; Scan(); }
                Place();
            }
            catch (Exception ex) { Log.ErrorOnce("lootvacuum", ex); }
        }

        public override void ListActive(List<string> into)
        {
            if (_active) into.Add("loot vacuum");
        }

        private void Scan()
        {
            var world = GameState.World;
            var me = GameState.Local;
            var list = world?.LootItems;
            if (list == null || me == null) return;

            _drop.Clear();
            foreach (var kv in _pulled)
                if (kv.Key == null || kv.Key.Item == null || !kv.Key.gameObject.activeInHierarchy) _drop.Add(kv.Key);
            foreach (var k in _drop) _pulled.Remove(k);

            int room = Mathf.RoundToInt(_cfg.MaxItems) - _pulled.Count;
            if (room <= 0) return;

            Vector3 origin = me.Position;
            float r2 = _cfg.Radius * _cfg.Radius;
            Vector3 eye = Camera.main != null ? Camera.main.transform.position : origin + Vector3.up * 1.6f;
            Prices.Ensure();

            _candidates.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var li = list.GetByIndex(i);
                if (li == null || li is Corpse || li.Item == null || _pulled.ContainsKey(li)) continue;
                Vector3 pos = li.transform.position;
                if ((pos - origin).sqrMagnitude > r2) continue;

                bool quest = li.Item.QuestItem;
                if (quest && !_cfg.QuestItems) continue;
                float value = 0f;
                foreach (var it in li.Item.GetAllItems()) value += Prices.Of(it);
                if (!quest && value < _cfg.MinValue) continue;
                if (!_cfg.ThroughWalls && Physics.Linecast(eye, pos + Vector3.up * 0.1f, GameState.LineOfSightMask, QueryTriggerInteraction.Ignore))
                    continue;

                _candidates.Add(new KeyValuePair<float, LootItem>(quest ? float.MaxValue : value, li));
            }
            if (_candidates.Count == 0) return;
            _candidates.Sort((a, b) => b.Key.CompareTo(a.Key));

            for (int i = 0; i < _candidates.Count && room > 0; i++, room--)
            {
                var li = _candidates[i].Value;
                var p = new Pulled { Item = li, Slot = FreeSlot(), Body = li.RigidBody };
                if (p.Body != null)
                {
                    p.WasKinematic = p.Body.isKinematic;
                    p.Body.isKinematic = true;
                }
                _pulled[li] = p;
            }
        }

        private int FreeSlot()
        {
            for (int s = 0; ; s++)
            {
                bool used = false;
                foreach (var p in _pulled.Values) if (p.Slot == s) { used = true; break; }
                if (!used) return s;
            }
        }

        private void Place()
        {
            if (_pulled.Count == 0) return;
            var me = GameState.Local;
            if (me == null) return;
            Vector3 fwd = me.LookDirection; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = me.Transform.forward;
            fwd.y = 0f; fwd.Normalize();
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            Vector3 start = me.Position + fwd * 1.2f + Vector3.up * 0.12f;

            foreach (var p in _pulled.Values)
            {
                if (p.Item == null) continue;
                int col = p.Slot % Columns - Columns / 2, row = p.Slot / Columns;
                Vector3 pos = start + right * (col * Spacing) + fwd * (row * Spacing);
                var t = p.Item.transform;
                if ((t.position - pos).sqrMagnitude > 1e-4f) t.position = pos;
                if (p.Body != null && !p.Body.isKinematic) p.Body.isKinematic = true;
            }
        }

        private void Release()
        {
            if (_pulled.Count == 0) return;
            foreach (var p in _pulled.Values)
            {
                try { if (p.Item != null && p.Body != null) p.Body.isKinematic = p.WasKinematic; }
                catch {  }
            }
            _pulled.Clear();
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Pulls loose items around you to the ground in front of you;\nthey follow you until you pick them up or turn it off");
            ui.Toggle("Loot vacuum", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Slider("Vacuum radius", ref _cfg.Radius, 5f, 150f, 0, "m");
                float k = _cfg.MinValue / 1000f;
                ui.Tip("Items worth less than this are left alone.\nQuest items always count");
                if (ui.Slider("Vacuum min value", ref k, 0f, 500f, 0, "k")) _cfg.MinValue = k * 1000f;
                ui.Slider("Max items", ref _cfg.MaxItems, 1f, 50f, 0, "");
                ui.Toggle("Quest items", ref _cfg.QuestItems);
                ui.Tip("Off: only items you can see");
                ui.Toggle("Through walls", ref _cfg.ThroughWalls);
            }
        }
    }
}
