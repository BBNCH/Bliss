using System;
using System.Collections.Generic;
using System.Diagnostics;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Airdrop;
using EFT.Interactive;
using EFT.SynchronizableObjects;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;

namespace Bliss.Features.World
{
    [Order(420)]
    public sealed class WorldEspFeature : Feature
    {
        public sealed class Config
        {
            public bool Claymores;
            public KeyCode ClaymoreKey = KeyCode.None;
            public Color ClaymoreColor = Hex.Parse("#FF8F5C");
            public bool Minefields;
            public KeyCode MinefieldKey = KeyCode.None;
            public Color MinefieldColor = Hex.Parse("#FF5C5C");
            public bool Snipers;
            public KeyCode SniperKey = KeyCode.None;
            public Color SniperColor = Hex.Parse("#FFD15C");
            public bool Tripwires;
            public KeyCode TripwireKey = KeyCode.None;
            public Color TripwireColor = Hex.Parse("#FF7AC6");
            public bool Airdrops;
            public KeyCode AirdropKey = KeyCode.None;
            public Color AirdropColor = Hex.Parse("#6FC8FF");
            public float Distance = 100f;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "worldesp";
        public override object Settings => _cfg;
        public override string MenuCard => "World";
        public override int MenuOrder => 5;

        public override void ListActive(List<string> into)
        {
            if (_cfg.Claymores) into.Add("claymores");
            if (_cfg.Minefields) into.Add("minefields");
            if (_cfg.Snipers) into.Add("border snipers");
            if (_cfg.Tripwires) into.Add("tripwires");
            if (_cfg.Airdrops) into.Add("airdrops");
        }

        private static bool Any => _cfg.Claymores || _cfg.Minefields || _cfg.Snipers || _cfg.Tripwires || _cfg.Airdrops;

        private sealed class Tag
        {
            private string _name, _text;
            private int _meters = -1;

            public string Text(string name, float distance)
            {
                int m = Mathf.RoundToInt(distance);
                if (m != _meters || name != _name) { _meters = m; _name = name; _text = name + " (" + m + "m)"; }
                return _text;
            }
        }

        private sealed class Mine
        {
            public MineDirectional M;
            public List<Vector3[]> Zones;
            public readonly Tag Tag = new Tag();
        }

        private sealed class Zone
        {
            public BorderZone Z;
            public ZoneOutline Edge;
            public bool Sniper;
            public float Distance;
            public readonly Tag Tag = new Tag();
        }

        private sealed class Drop
        {
            public AirdropSynchronizableObject A;
            public readonly Tag Tag = new Tag();
        }

        private GameWorld _world;
        private float _next;
        private readonly List<Mine> _mines = new List<Mine>();
        private readonly List<Zone> _zones = new List<Zone>();
        private readonly List<ZoneOutline> _fields = new List<ZoneOutline>(), _sniperZones = new List<ZoneOutline>();
        private readonly List<Drop> _drops = new List<Drop>();
        private readonly Dictionary<TripwireSynchronizableObject, Tag> _wireTags = new Dictionary<TripwireSynchronizableObject, Tag>();
        private readonly Tag _outTag = new Tag(), _sniperOutTag = new Tag();
        private bool _zonesFound;

        // Finding things

        public override void Update()
        {
            Hotkey.Toggle(_cfg.ClaymoreKey, ref _cfg.Claymores, "Claymores");
            Hotkey.Toggle(_cfg.MinefieldKey, ref _cfg.Minefields, "Minefields");
            Hotkey.Toggle(_cfg.SniperKey, ref _cfg.Snipers, "Border snipers");
            Hotkey.Toggle(_cfg.TripwireKey, ref _cfg.Tripwires, "Tripwires");
            Hotkey.Toggle(_cfg.AirdropKey, ref _cfg.Airdrops, "Airdrops");
            if (!GameState.InRaid || !ReferenceEquals(GameState.World, _world)) { Forget(); _world = GameState.InRaid ? GameState.World : null; }
            if (_world == null || !Any) return;
            if (Time.time >= _next)
            {
                _next = Time.time + 1f;
                try { Scan(); } catch (Exception ex) { Log.ErrorOnce("worldesp.scan", ex); }
            }
            try { TraceZones(); }
            catch (Exception ex)
            {
                Log.ErrorOnce("worldesp.trace", ex);
                _zones.Remove(_traced);
                _tracing = null;
            }
        }

        private void Forget()
        {
            if (ReferenceEquals(_world, null)) return;
            _mines.Clear(); _zones.Clear(); _fields.Clear(); _sniperZones.Clear(); _drops.Clear(); _wireTags.Clear();
            _zonesFound = false;
            _tracing = null;
            _next = 0f;
        }

        private void Scan()
        {
            if (_cfg.Claymores) ScanMines(); else _mines.Clear();
            if (_cfg.Minefields || _cfg.Snipers) ScanZones();
            _drops.RemoveAll(d => d.A == null || !d.A.gameObject.activeInHierarchy);
            if (!_cfg.Airdrops) return;
            foreach (var a in GameState.Airdrops())
                if (!_drops.Exists(d => d.A == a)) _drops.Add(new Drop { A = a });
        }

        private void ScanMines()
        {
            _mines.RemoveAll(m => !Armed(m.M));
            bool asked = false;
            foreach (var mine in MineDirectional.Mines)
            {
                if (!Armed(mine)) continue;
                // Lightkeeper friends are safe
                if (!asked)
                {
                    asked = true;
                    try { if (mine.ShouldIgnorePlayer(GameState.Local)) { _mines.Clear(); return; } } catch { }
                }
                if (!_mines.Exists(m => m.M == mine)) _mines.Add(new Mine { M = mine });
            }
        }

        private static bool Armed(MineDirectional m) => m != null && m.gameObject.activeInHierarchy && !m._cleared && !m._exploded;

        private void ScanZones()
        {
            if (_zonesFound) return;
            _zonesFound = true;
            foreach (var z in UnityEngine.Object.FindObjectsByType<BorderZone>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (z == null) continue;
                bool sniper = z is SniperFiringZone;
                if (!sniper && !(z is Minefield)) continue;
                var box = z.Collider != null ? z.Collider : z.GetComponent<BoxCollider>();
                if (box == null) continue;
                var edge = new ZoneOutline(box, p => z.IsInTriggerZone(p));
                (sniper ? _sniperZones : _fields).Add(edge);
                _zones.Add(new Zone { Z = z, Edge = edge, Sniper = sniper });
            }
        }

        private IEnumerator<int> _tracing;
        private Zone _traced;

        private void TraceZones()
        {
            Vector3 me = Here();
            for (int i = _zones.Count - 1; i >= 0; i--)
            {
                if (_zones[i].Z == null) { _zones.RemoveAt(i); continue; }
                _zones[i].Distance = Wanted(_zones[i]) ? _zones[i].Edge.Distance(me) : float.MaxValue;
            }
            long end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 2000;
            do
            {
                if (_tracing == null)
                {
                    Zone next = null;
                    foreach (var z in _zones)
                        if (!z.Edge.Traced && z.Distance < _cfg.Distance + 30f && (next == null || z.Distance < next.Distance)) next = z;
                    if (next == null) return;
                    _traced = next;
                    _tracing = next.Edge.Trace(next.Sniper ? _sniperZones : _fields);
                }
                if (!_tracing.MoveNext()) _tracing = null;
            }
            while (Stopwatch.GetTimestamp() < end);
        }

        private static bool Wanted(Zone z) => (z.Sniper ? _cfg.Snipers : _cfg.Minefields) && z.Z.gameObject.activeInHierarchy;

        private static Vector3 Here()
        {
            Vector3 me = GameState.Local.Transform.position;
            var cam = GameCamera.Current;
            return cam != null && (cam.transform.position - me).sqrMagnitude > 100f ? cam.transform.position : me;
        }

        // Ground

        private static readonly Il2CppStructArray<RaycastHit> _hits = new Il2CppStructArray<RaycastHit>(24);
        private static int _groundMask, _terrain;
        private int _rays;

        private static int Below(Vector3 p, float from, float length)
        {
            if (_groundMask == 0) { _groundMask = LayerMask.GetMask("Terrain", "LowPolyCollider"); _terrain = LayerMask.NameToLayer("Terrain"); }
            return Physics.RaycastNonAlloc(new Vector3(p.x, from, p.z), Vector3.down, _hits, length, _groundMask, QueryTriggerInteraction.Ignore);
        }

        private static float Floor(Vector3 p, float near)
        {
            int n = Below(p, near + 1.5f, 3f);
            float best = near, off = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                float d = Mathf.Abs(_hits[i].point.y - near);
                if (_hits[i].normal.y > 0.6f && d < off) { off = d; best = _hits[i].point.y; }
            }
            return best;
        }

        private static float Ground(Vector3 p, float near)
        {
            int n = Below(p, near + 120f, 300f);
            float ground = float.MinValue;
            for (int i = 0; i < n; i++)
                if (_hits[i].collider.gameObject.layer == _terrain) ground = Mathf.Max(ground, _hits[i].point.y);
            float best = ground, off = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                float y = _hits[i].point.y;
                if (_hits[i].normal.y < 0.6f || _hits[i].collider.gameObject.layer == _terrain) continue;
                if (ground > float.MinValue) { if (y > best && y < ground + 2f) best = y; }
                else if (Mathf.Abs(y - near) < off) { off = Mathf.Abs(y - near); best = y; }
            }
            return best > float.MinValue ? best : near;
        }

        // Lines

        private readonly List<Vector3> _line = new List<Vector3>(256);

        public override void LateUpdate()
        {
            if (_world == null || !Any || !GameState.InRaid) return;
            Vector3 me = Here();
            _rays = 32;
            if (_cfg.Claymores)
                foreach (var m in _mines) if (Close(m, me)) DrawMine(m);
            foreach (var z in _zones)
                if (z.Edge.Traced && z.Distance < _cfg.Distance && z.Z != null && Wanted(z)) DrawEdge(z, me);
            if (_cfg.Tripwires && Wires != null)
                foreach (var w in Wires)
                    if (Set(w) && Close(w.FromPosition, me)) Overlay3D.Line(w.FromPosition + Vector3.up * WireUp, w.ToPosition + Vector3.up * WireUp, _cfg.TripwireColor, 1.8f);
        }

        private const float WireUp = 0.12f;

        private Il2CppSystem.Collections.Generic.List<TripwireSynchronizableObject> Wires => _world.SynchronizableObjectLogicProcessor?.TripwireManager?._tripwires;

        private static bool Set(TripwireSynchronizableObject w) => w != null && w.TripwireState == ETripwireState.Wait;

        private static bool Close(Vector3 p, Vector3 me) => (p - me).sqrMagnitude < _cfg.Distance * _cfg.Distance;

        private static bool Close(Mine m, Vector3 me) => m.M != null && Close(m.M.transform.position, me);

        private void DrawEdge(Zone z, Vector3 me)
        {
            Color32 color = z.Sniper ? _cfg.SniperColor : _cfg.MinefieldColor;
            float range = _cfg.Distance * _cfg.Distance;
            foreach (var loop in z.Edge.Loops)
            {
                _line.Clear();
                for (int i = 0; i <= loop.Length; i++)
                {
                    ref var p = ref loop[i % loop.Length];
                    float dx = p.P.x - me.x, dz = p.P.z - me.z;
                    bool show = !p.Hidden && dx * dx + dz * dz < range;
                    if (show && !p.OnGround && _rays > 0)
                    {
                        _rays--;
                        p.P.y = Ground(p.P, me.y) + 0.08f;
                        p.OnGround = true;
                    }
                    if (show && p.OnGround) { _line.Add(p.P); continue; }
                    Overlay3D.Polyline(_line, color, 1.8f);
                    _line.Clear();
                }
                Overlay3D.Polyline(_line, color, 1.8f);
            }
        }

        private void DrawMine(Mine m)
        {
            if (m.Zones == null) m.Zones = Footprints(m.M);
            foreach (var zone in m.Zones)
            {
                _line.Clear();
                _line.AddRange(zone);
                Overlay3D.Polyline(_line, _cfg.ClaymoreColor, 1.4f, 1f, true);
            }
            Transform t = m.M.transform;
            Vector3 a = t.position, f = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized, b = a + f * 1.5f, side = Vector3.Cross(Vector3.up, f);
            Overlay3D.Line(a, b, _cfg.ClaymoreColor, 1.8f);
            Overlay3D.Line(b, b - f * 0.35f + side * 0.2f, _cfg.ClaymoreColor, 1.8f);
            Overlay3D.Line(b, b - f * 0.35f - side * 0.2f, _cfg.ClaymoreColor, 1.8f);
        }

        private static List<Vector3[]> Footprints(MineDirectional mine)
        {
            var list = new List<Vector3[]>();
            foreach (var c in mine.GetComponentsInChildren<Collider>(false))
            {
                if (!c.isTrigger || !c.enabled) continue;
                Vector3 center, half;
                if (c is BoxCollider box) { center = box.center; half = box.size * 0.5f; }
                else if (c is SphereCollider ball) { center = ball.center; half = Vector3.one * ball.radius; }
                else if (c is CapsuleCollider cap)
                {
                    center = cap.center;
                    half = Vector3.one * cap.radius;
                    half[cap.direction] = Mathf.Max(cap.radius, cap.height * 0.5f);
                }
                else if (c is MeshCollider mesh && mesh.sharedMesh != null) { center = mesh.sharedMesh.bounds.center; half = mesh.sharedMesh.bounds.extents; }
                else continue;
                var corners = new List<Vector3>(8);
                for (int i = 0; i < 8; i++)
                    corners.Add(c.transform.TransformPoint(center + Vector3.Scale(half, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i >> 2) * 2 - 1))));
                var shape = Around(corners);
                for (int i = 0; i < shape.Length; i++) shape[i].y = Floor(shape[i], mine.transform.position.y) + 0.05f;
                if (shape.Length > 2) list.Add(shape);
            }
            return list;
        }

        private static Vector3[] Around(List<Vector3> pts)
        {
            pts.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z));
            var hull = new List<Vector3>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                foreach (var p in pts)
                {
                    while (hull.Count >= start + 2)
                    {
                        Vector3 a = hull[hull.Count - 2], b = hull[hull.Count - 1];
                        if ((b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x) > 1e-4f) break;
                        hull.RemoveAt(hull.Count - 1);
                    }
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
                pts.Reverse();
            }
            return hull.ToArray();
        }

        // Labels

        private readonly List<Vector3> _labelled = new List<Vector3>();

        public override void Draw2D()
        {
            if (_world == null || !Any || !GameState.InRaid || GameCamera.Current == null) return;
            Vector3 me = Here();
            if (_cfg.Claymores)
                foreach (var m in _mines)
                    if (Close(m, me)) Label(m.Tag, "Claymore", m.M.transform.position + Vector3.up * 0.3f, me, _cfg.ClaymoreColor);
            if (_cfg.Tripwires && Wires != null)
                foreach (var w in Wires)
                {
                    if (!Set(w) || !Close(w.FromPosition, me)) continue;
                    if (!_wireTags.TryGetValue(w, out var tag)) _wireTags[w] = tag = new Tag();
                    Label(tag, "Tripwire", (w.FromPosition + w.ToPosition) * 0.5f + Vector3.up * 0.3f, me, _cfg.TripwireColor);
                }
            if (_cfg.Minefields) ZoneLabels(false, me, "Minefield", "Way out of the minefield", _outTag, _cfg.MinefieldColor);
            if (_cfg.Snipers) ZoneLabels(true, me, "Border sniper", "Way out of sniper fire", _sniperOutTag, _cfg.SniperColor);
            if (_cfg.Airdrops)
                foreach (var d in _drops)
                    if (d.A != null) Label(d.Tag, DropName(d.A.AirdropType), d.A.transform.position + Vector3.up, me, _cfg.AirdropColor);
        }

        private static string DropName(EAirdropType type)
        {
            switch (type)
            {
                case EAirdropType.Supply: return "Supply airdrop";
                case EAirdropType.Medical: return "Medical airdrop";
                case EAirdropType.Weapon: return "Weapon airdrop";
                default: return "Airdrop";
            }
        }

        private void ZoneLabels(bool sniper, Vector3 me, string name, string outName, Tag outTag, Color color)
        {
            bool inside = false;
            foreach (var z in _zones) if (z.Sniper == sniper && z.Distance < 0.1f && z.Edge.Holds(me)) { inside = true; break; }
            float best = float.MaxValue;
            Vector3 at = me;
            _labelled.Clear();
            foreach (var z in _zones)
            {
                if (z.Sniper != sniper || !z.Edge.Traced || z.Distance >= _cfg.Distance) continue;
                if (inside) { z.Edge.Nearest(me, ref best, ref at); continue; }
                best = _cfg.Distance;
                if (!z.Edge.Nearest(me, ref best, ref at)) continue;
                bool near = false;
                foreach (var l in _labelled) if ((l - at).sqrMagnitude < 20f * 20f) { near = true; break; }
                if (near) continue;
                _labelled.Add(at);
                Label(z.Tag, name, at + Vector3.up, me, color, best);
            }
            if (inside && best < float.MaxValue) Label(outTag, outName, at + Vector3.up, me, color, best);
        }

        private static void Label(Tag tag, string name, Vector3 at, Vector3 me, Color color, float distance = -1f)
        {
            if (!GameCamera.WorldToScreen(at, out var s) || GameCamera.InScopeLens(s)) return;
            var font = Fonts.For(TextScope.Exfils, Weight.SemiBold);
            Text2D.Draw(tag.Text(name, distance >= 0f ? distance : Vector3.Distance(at, me)), s, font == Weight.Pixel ? Fonts.PixelSize : 11f, color, TextAlignmentOptions.Center, font);
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Where each one trips and the way it faces");
            ui.Toggle("Claymores", ref _cfg.Claymores, ref _cfg.ClaymoreKey);
            using (ui.Disabled(!_cfg.Claymores)) ui.ColorPicker("Claymore color", ref _cfg.ClaymoreColor);
            ui.Tip("The real edge, or the way out when you're inside");
            ui.Toggle("Minefields", ref _cfg.Minefields, ref _cfg.MinefieldKey);
            using (ui.Disabled(!_cfg.Minefields)) ui.ColorPicker("Minefield color", ref _cfg.MinefieldColor);
            ui.Tip("Where border snipers start shooting");
            ui.Toggle("Border snipers", ref _cfg.Snipers, ref _cfg.SniperKey);
            using (ui.Disabled(!_cfg.Snipers)) ui.ColorPicker("Sniper zone color", ref _cfg.SniperColor);
            ui.Tip("Armed tripwires, yours too");
            ui.Toggle("Tripwires", ref _cfg.Tripwires, ref _cfg.TripwireKey);
            using (ui.Disabled(!_cfg.Tripwires)) ui.ColorPicker("Tripwire color", ref _cfg.TripwireColor);
            ui.Tip("The crate at any distance");
            ui.Toggle("Airdrops", ref _cfg.Airdrops, ref _cfg.AirdropKey);
            using (ui.Disabled(!_cfg.Airdrops)) ui.ColorPicker("Airdrop color", ref _cfg.AirdropColor);
            ui.Tip("How far mines, tripwires and border zones show");
            using (ui.Disabled(!(_cfg.Claymores || _cfg.Minefields || _cfg.Snipers || _cfg.Tripwires)))
                ui.Slider("Hazard distance", ref _cfg.Distance, 20f, 300f, 0, "m");
        }
    }
}
