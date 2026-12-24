using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Menu;
using EFT.Interactive;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using Items = Il2CppSystem.Collections.Generic.Dictionary<string, int>;
using Location = JsonType.LocationSettings.Location;

namespace Bliss.Features.Unlocks
{
    [Order(460)]
    public sealed class MapsFeature : Feature
    {
        public sealed class Config
        {
            public bool AllMaps;
            public bool NoItems;
        }

        private sealed class Map
        {
            public Location At;
            public bool Locked, Hidden;
            public Location.AccessRequirementsByUsage Access;
        }

        private static readonly Config _cfg = new Config();
        private static readonly List<Map> _maps = new List<Map>();
        private static JsonType.LocationSettings _list;
        private static bool _open, _free;
        private static float _next;

        public override string Id => "maps";
        public override object Settings => _cfg;
        public override string MenuCard => "Unlocks";
        public override int MenuOrder => 0;

        public override void Init() => Hooks.Enable(new RoutePatch());

        // Transits to Icebreaker
        private sealed class RoutePatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(TransitCompletedQuestRequirement), nameof(TransitCompletedQuestRequirement.Met));

            [PatchPostfix]
            private static void Postfix(ref bool __result)
            {
                if (_cfg.AllMaps) __result = true;
            }
        }

        public override void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            var list = SptShop.Session?.LocationSettings;
            if (list?.locations == null) return;
            if (!Bridge.Same(list, _list)) Read(list);
            if (_open == _cfg.AllMaps && _free == _cfg.NoItems) return;
            _open = _cfg.AllMaps;
            _free = _cfg.NoItems;
            foreach (var m in _maps) Apply(m);
        }

        private static void Read(JsonType.LocationSettings list)
        {
            _list = list;
            _open = _free = false;
            _maps.Clear();
            foreach (var kv in list.locations)
            {
                var at = kv.Value;
                if (at == null) continue;

                // Except the Labyrinth
                bool item = at.Enabled && Needs(at.access);
                if (at.LockedByQuest || item)
                    _maps.Add(new Map { At = at, Locked = at.LockedByQuest, Hidden = at.HiddenWhenLockedByQuest, Access = item ? at.access : null });
            }
        }

        private static bool Needs(Location.AccessRequirementsByUsage a) =>
            a != null && (Any(a.menu_PVP) || Any(a.menu_PVE) || Any(a.transit_PVP) || Any(a.transit_PVE));

        private static bool Any(Items items) => items != null && items.Count > 0;

        private static void Apply(Map m)
        {
            m.At.LockedByQuest = m.Locked && !_open;
            m.At.HiddenWhenLockedByQuest = m.Hidden && !_open;
            if (m.Access == null) return;
            m.At.access = !_free ? m.Access : new Location.AccessRequirementsByUsage
            {
                menu_PVP = new Items(),
                menu_PVE = new Items(),
                transit_PVP = new Items(),
                transit_PVE = new Items(),
            };
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Every map and transit open without the story quests");
            ui.Toggle("Unlock all maps", ref _cfg.AllMaps);
            ui.Tip("Labs without a keycard, Icebreaker without the repair kit");
            ui.Toggle("No entry items", ref _cfg.NoItems);
        }
    }
}
