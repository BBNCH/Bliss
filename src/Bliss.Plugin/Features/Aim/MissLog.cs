using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Features.Hud;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Aim
{
    internal static class MissLog
    {
        private enum Kind { None, Surface, Body, Deflect, Other }

        private sealed class Entry
        {
            public int Fire, Live;
            public Player Target;
            public string TargetId, Name;
            public Bone Bone;
            public bool Wall, Moving, Hit;
            public Vector3 Origin, Dir;
            public float Dist, Born, Reach, MinMiss = float.MaxValue;
            public Kind Kind;
            public string Reason;
        }

        private sealed class Memory
        {
            public float NoWallUntil, BlockedUntil, BodyUntil, HoldUntil;
            public int Streak;
        }

        private struct Line { public string Text; public float Time; }

        private const int MaxLines = 6;
        private const float LineTime = 5f;

        public static bool Show;

        private static readonly Dictionary<int, Entry> _live = new Dictionary<int, Entry>();
        private static readonly Dictionary<Player, Memory> _memory = new Dictionary<Player, Memory>();
        private static readonly List<Line> _lines = new List<Line>(MaxLines);
        private static readonly List<Entry> _stale = new List<Entry>();
        private static string _me;
        private static int _logged;
        private static bool _installed;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            Patch("Create", postfix: nameof(CreatedPostfix));
            Patch("CreateFragments", postfix: nameof(HitPostfix));
            Patch("PrepareToPool", prefix: nameof(EndPrefix));
        }

        private static void Patch(string method, string prefix = null, string postfix = null)
        {
            try
            {
                var m = AccessTools.Method(typeof(Shot), method);
                if (m == null) { Log.Error($"Aim: Shot.{method} not found; the miss log is off"); return; }
                Plugin.Harmony.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(MissLog), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(MissLog), postfix) : null);
            }
            catch (Exception ex) { Log.ErrorOnce("misslog.patch." + method, ex); }
        }

        public static void Clear()
        {
            _live.Clear(); _memory.Clear(); _lines.Clear();
            _logged = 0;
        }

        public static void Track(int fire, PlayerState target, Bone bone, bool wall, Vector3 origin, Vector3 aimAt, string me)
        {
            if (target?.Player == null || _live.ContainsKey(fire)) return;
            _me = me;
            Vector3 center = Hitboxes.Center(target, bone);
            var e = new Entry
            {
                Fire = fire, Target = target.Player, TargetId = target.Player.ProfileId, Name = target.Name,
                Bone = bone, Wall = wall, Origin = origin, Born = Time.time,
                Dist = Vector3.Distance(origin, center), Dir = (aimAt - origin).normalized,
            };
            try { e.Moving = !Weapons.WeaponFeature.InstantHitOn && target.Player.Velocity.sqrMagnitude > 1f; } catch { }
            if (_live.Count > 64) _live.Clear();
            _live[fire] = e;
        }

        private static bool Find(Shot s, out Entry e)
        {
            e = null;
            return s != null && _live.Count > 0 && s.PlayerProfileID == _me && _live.TryGetValue(s.FireIndex, out e);
        }

        private static void CreatedPostfix(Shot __result)
        {
            try { if (Find(__result, out var e)) e.Live++; }
            catch (Exception ex) { Log.ErrorOnce("misslog.create", ex); }
        }

        private static void HitPostfix(Shot __instance)
        {
            try
            {
                if (!Find(__instance, out var e) || e.Hit) return;
                var c = __instance.HittedBallisticCollider;
                var state = __instance.BulletState;
                if (c is BodyPartCollider bp)
                {
                    string id = bp.PlayerProfileID;
                    if (id == _me) return;
                    if (id == e.TargetId)
                    {
                        if (state == Shot.EBulletState.RicochetHit)
                        {
                            if (bp.BodyPartType == EBodyPart.Head) Decide(e, Kind.Deflect, "deflected by helmet");
                            else Decide(e, Kind.Other, "deflected by armor");
                        }
                        else e.Hit = true;
                        return;
                    }
                    var other = StateOf(id);
                    bool alive = false;
                    try { alive = other?.Player?.HealthController != null && other.Player.HealthController.IsAlive; } catch { }
                    if (alive) Decide(e, Kind.Other, "hit " + other.Name + " instead");
                    else if (state == Shot.EBulletState.StopHit) Decide(e, Kind.Body, "stopped by a body");
                    return;
                }

                if (Vector3.Dot(__instance.HitPoint - e.Origin, e.Dir) > e.Dist + 0.3f) return;

                switch (state)
                {
                    case Shot.EBulletState.StopHit:
                        bool muzzle = (__instance.HitPoint - e.Origin).sqrMagnitude < 1.5f * 1.5f;
                        string pen = c != null ? $" (pen {__instance.PenetrationPower:0} vs {c.PenetrationLevel:0})" : "";
                        Decide(e, Kind.Surface, "stopped by " + Material(c) + (muzzle ? " at the muzzle" : "") + pen);
                        break;
                    case Shot.EBulletState.RicochetHit:
                        Decide(e, Kind.Surface, "ricochet off " + Material(c));
                        break;
                    case Shot.EBulletState.FragmentationHit:
                        Decide(e, Kind.Surface, "fragmented on " + Material(c));
                        break;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("misslog.hit", ex); }
        }

        private static void Decide(Entry e, Kind kind, string reason)
        {
            if (e.Reason != null) return;
            e.Kind = kind;
            e.Reason = reason;
        }

        private static void EndPrefix(Shot __instance)
        {
            try
            {
                if (!Find(__instance, out var e)) return;
                if (!e.Hit && e.Reason == null) Measure(__instance, e);
                if (--e.Live <= 0) Resolve(e);
            }
            catch (Exception ex) { Log.ErrorOnce("misslog.end", ex); }
        }

        private static void Measure(Shot s, Entry e)
        {
            var path = s.PositionHistory;
            if (path == null || path.Count == 0) return;
            e.Reach = Mathf.Max(e.Reach, Vector3.Dot(path[path.Count - 1] - e.Origin, e.Dir));

            var state = StateOf(e.TargetId);
            if (state == null) return;
            Vector3 center = Hitboxes.Center(state, e.Bone);
            float best = float.MaxValue;
            Vector3 at = default;
            for (int i = 1; i < path.Count; i++)
            {
                Vector3 a = path[i - 1], ab = path[i] - a;
                float len2 = ab.sqrMagnitude;
                float t = len2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(center - a, ab) / len2) : 0f;
                Vector3 p = a + ab * t;
                float d = (p - center).sqrMagnitude;
                if (d < best) { best = d; at = p; }
            }
            if (best == float.MaxValue) return;
            var col = Hitboxes.Of(state, e.Bone);
            float miss = col != null ? (at - col.ClosestPoint(at)).magnitude : Mathf.Sqrt(best);
            e.MinMiss = Mathf.Min(e.MinMiss, miss);
        }

        public static void Update()
        {
            float now = Time.time;
            if (_live.Count > 0)
            {
                _stale.Clear();
                foreach (var e in _live.Values) if (now - e.Born > 8f) _stale.Add(e);
                foreach (var e in _stale) Resolve(e);
            }
            for (int i = _lines.Count - 1; i >= 0; i--)
                if (now - _lines[i].Time > LineTime) _lines.RemoveAt(i);
        }

        private static void Resolve(Entry e)
        {
            _live.Remove(e.Fire);
            var mem = MemoryOf(e.Target);
            if (e.Hit) { mem.Streak = 0; return; }
            try { if (e.Target.HealthController == null || !e.Target.HealthController.IsAlive) return; }
            catch { return; }

            string reason = e.Reason;
            if (reason == null)
            {
                var state = StateOf(e.TargetId);
                if (state != null && !Hitboxes.Hittable(state)) reason = "target asleep, no hitboxes";
                else if (e.Reach > 0f && e.Reach < e.Dist - 1f) reason = "out of range";
                else if (e.MinMiss < float.MaxValue)
                    reason = (e.Moving ? "target moved, missed by " : "missed by ") + Mathf.Max(1, Mathf.RoundToInt(e.MinMiss * 100f)) + " cm";
                else reason = "no hit";
            }

            float now = Time.time;
            switch (e.Kind)
            {
                case Kind.Surface:
                case Kind.Body:
                    if (e.Wall) mem.NoWallUntil = now + 3f;
                    else mem.BlockedUntil = now + 1f;
                    break;
                case Kind.Deflect:
                    mem.BodyUntil = now + 5f;
                    break;
            }
            if (++mem.Streak >= 3) { mem.HoldUntil = now + 2f; mem.Streak = 0; }

            if (!Show) return;
            string text = $"{e.Name} · {BoneName(e.Bone)} · {e.Dist:0} m · {reason}";
            if (_lines.Count >= MaxLines) _lines.RemoveAt(0);
            _lines.Add(new Line { Text = text, Time = now });
            if (_logged < 200) { _logged++; Log.Info("Miss: " + text + (e.Wall ? " (auto-wall)" : "")); }
        }

        private static Memory MemoryOf(Player p)
        {
            if (!_memory.TryGetValue(p, out var m))
            {
                if (_memory.Count > 64) _memory.Clear();
                m = new Memory();
                _memory[p] = m;
            }
            return m;
        }

        private static bool Until(Player p, Func<Memory, float> pick) =>
            p != null && _memory.Count > 0 && _memory.TryGetValue(p, out var m) && Time.time < pick(m);

        public static bool NoWall(Player p) => Until(p, m => m.NoWallUntil);
        public static bool Blocked(Player p) => Until(p, m => m.BlockedUntil);
        public static bool BodyOnly(Player p) => Until(p, m => m.BodyUntil);
        public static bool Held(Player p) => Until(p, m => m.HoldUntil);

        public static void Draw()
        {
            if (!Show || _lines.Count == 0) return;
            using (HudLayer.Get().Use())
            {
                float size = WatermarkFeature.TextSize;
                var weight = Fonts.For(TextScope.Hud, Weight.SemiBold);
                float line = Text2D.LineHeight(size);
                float y = Overlay2D.Height - Mathf.Max(8f, WatermarkFeature.BottomFromTop + 6f);
                var radar = RadarFeature.Shown;
                if (radar.HasValue && radar.Value.x < 40f && radar.Value.yMax > y - line * MaxLines)
                    y = Mathf.Min(y, radar.Value.y - 8f);

                const string tag = "Missed ";
                float tagW = Text2D.Measure(tag, size, weight).x;
                Color warn = MenuSystem.Theme.Warn, text = WatermarkFeature.TextColor;
                float now = Time.time;
                for (int i = _lines.Count - 1; i >= 0; i--)
                {
                    var l = _lines[i];
                    float a = Mathf.Clamp01((LineTime - (now - l.Time)) / 0.6f);
                    Text2D.Draw(tag, new Vector2(8f, y), size, Fade(warn, a), TextAlignmentOptions.TopLeft, weight);
                    Text2D.Draw(l.Text, new Vector2(8f + tagW, y), size, Fade(text, a), TextAlignmentOptions.TopLeft, weight);
                    y -= line;
                }
            }
        }

        private static Color Fade(Color c, float a) { c.a *= a; return c; }

        private static PlayerState StateOf(string profileId)
        {
            if (profileId == null) return null;
            foreach (var s in GameState.Players) if (s.Player != null && s.Player.ProfileId == profileId) return s;
            return null;
        }

        private static string Material(BallisticCollider c)
        {
            if (c == null) return "something";
            MaterialType m;
            try { m = c.TypeOfMaterial; } catch { return "something"; }
            switch (m)
            {
                case MaterialType.MetalThin: return "thin metal";
                case MaterialType.MetalThick: return "thick metal";
                case MaterialType.GlassShattered: return "glass";
                case MaterialType.GlassVisor: return "a visor";
                case MaterialType.WoodThin: return "thin wood";
                case MaterialType.WoodThick: return "thick wood";
                case MaterialType.MetalNoDecal: return "metal";
                case MaterialType.GarbageMetal: return "scrap metal";
                case MaterialType.GenericHard: return "a hard surface";
                case MaterialType.Helmet: case MaterialType.HelmetRicochet: return "a helmet";
                case MaterialType.WaterPuddle: return "water";
                case MaterialType.Chainfence: return "a chain fence";
            }
            string n = m.ToString();
            var sb = new System.Text.StringBuilder(n.Length + 4);
            for (int i = 0; i < n.Length; i++)
            {
                if (i > 0 && char.IsUpper(n[i])) sb.Append(' ');
                sb.Append(char.ToLowerInvariant(n[i]));
            }
            return sb.ToString();
        }

        private static string BoneName(Bone b)
        {
            switch (b)
            {
                case Bone.Head: return "head";
                case Bone.Neck: return "neck";
                case Bone.Spine3: case Bone.Spine2: return "chest";
                case Bone.Spine1: return "stomach";
                case Bone.Pelvis: return "pelvis";
                case Bone.LUpperarm: case Bone.LForearm: case Bone.LPalm: case Bone.LCollar: return "left arm";
                case Bone.RUpperarm: case Bone.RForearm: case Bone.RPalm: case Bone.RCollar: return "right arm";
                case Bone.LThigh1: case Bone.LThigh2: case Bone.LCalf: case Bone.LFoot: return "left leg";
                case Bone.RThigh1: case Bone.RThigh2: case Bone.RCalf: case Bone.RFoot: return "right leg";
                default: return b.ToString().ToLowerInvariant();
            }
        }
    }
}
