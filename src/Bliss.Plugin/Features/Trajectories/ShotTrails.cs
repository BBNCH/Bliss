using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using EFT.Ballistics;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Trajectories
{
    internal enum TrailKind { Bullet, Fragment }

    internal sealed class Trail
    {
        public TrailKind Kind;
        public bool Mine;
        public int Depth;
        public Trail Root;
        public readonly List<Vector3> Points = new List<Vector3>();
        public float Born;
        public float Ended = -1f;
        public Shot Shot;
        public int Repredicted;
        public bool HasMuzzle;
        public Vector3 Muzzle;
        public Transform MuzzleFrom;
        public Vector3 MuzzleDir;
        public Transform Weapon;

        public void ResolveMuzzle()
        {
            if (MuzzleFrom == null) { MuzzleFrom = null; return; }
            try
            {
                Muzzle = MuzzleFrom.position;
                Muzzle += MuzzleDir * BarrelTip.Beyond(Weapon, Muzzle, MuzzleDir);
            }
            catch { }
            MuzzleFrom = null;
            Weapon = null;
        }

        public readonly List<Vector3> Predicted = new List<Vector3>(16);

        public int HeadSegment;
        private readonly List<Vector3> _grown = new List<Vector3>();

        public bool Fake;
        public float Speed, Length;

        public List<Vector3> Path
        {
            get
            {
                if (Fake) return Grow();
                if (Ended >= 0f || Predicted.Count < 2) return Points;
                Vector3 head;
                try { head = Shot != null ? Shot.CurrentPosition : Predicted[Predicted.Count - 1]; }
                catch { head = Predicted[Predicted.Count - 1]; }
                HeadSegment = ShotTrails.SegmentOf(Predicted, head, HeadSegment);

                _grown.Clear();
                int seg = HeadSegment;
                for (int i = 0; i <= seg; i++) _grown.Add(Predicted[i]);
                Vector3 a = Predicted[seg], ab = Predicted[seg + 1] - a;
                float len2 = ab.sqrMagnitude;
                float k = len2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(head - a, ab) / len2) : 1f;
                _grown.Add(a + ab * k);
                return _grown;
            }
        }

        public bool Ready => Fake || Ended >= 0f || Predicted.Count >= 2 || Time.time - Born > 0.3f;

        private List<Vector3> Grow()
        {
            float reach = (Time.time - Born) * Speed;
            if (reach >= Length || Predicted.Count < 2) return Predicted;
            _grown.Clear();
            _grown.Add(Predicted[0]);
            for (int i = 1; i < Predicted.Count; i++)
            {
                float seg = (Predicted[i] - Predicted[i - 1]).magnitude;
                if (reach <= seg)
                {
                    _grown.Add(Vector3.Lerp(Predicted[i - 1], Predicted[i], seg > 1e-4f ? reach / seg : 1f));
                    break;
                }
                reach -= seg;
                _grown.Add(Predicted[i]);
            }
            return _grown;
        }
    }

    internal static class ShotTrails
    {
        public static bool WantMyBullets, WantAllBullets, WantFragments, WantOthersFragments;
        public static bool WantRicochets = true;
        public static int FragmentBounces;
        public static float FragmentScatter = 0.35f;

        public static readonly List<Trail> Trails = new List<Trail>(256);
        private static readonly Dictionary<Shot, Trail> _live = new Dictionary<Shot, Trail>();
        private const int MaxTrails = 2500;
        private const int MaxPoints = 1500;
        private static bool _installed;
        private static int _lastSync = -1;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            try
            {
                var create = AccessTools.Method(typeof(BallisticsCalculator), "CreateShot");
                if (create == null) Log.Error("Trajectories: BallisticsCalculator.CreateShot not found");
                else Plugin.Harmony.Patch(create, postfix: new HarmonyMethod(typeof(ShotTrails), nameof(CreateShotPostfix)));

                var child = AccessTools.Method(typeof(Shot), "Create");
                if (child == null) Log.Error("Trajectories: Shot.Create not found");
                else Plugin.Harmony.Patch(child, postfix: new HarmonyMethod(typeof(ShotTrails), nameof(CreateChildPostfix)));

                var init = AccessTools.Method(typeof(EFT.Player.FirearmController), "InitiateShot");
                if (init == null) Log.Error("Trajectories: FirearmController.InitiateShot not found");
                else Plugin.Harmony.Patch(init,
                    prefix: new HarmonyMethod(typeof(ShotTrails), nameof(InitiateShotPrefix)),
                    finalizer: new HarmonyMethod(typeof(ShotTrails), nameof(InitiateShotFinalizer)));

                _g1 = AccessTools.MethodDelegate<Func<float, float>>(AccessTools.Method(typeof(Shot), "CalculateG1DragCoefficient"));
                if (_g1 == null) Log.Error("Trajectories: Shot.CalculateG1DragCoefficient not found");

                var pool = AccessTools.Method(typeof(Shot), "PrepareToPool");
                if (pool == null) Log.Error("Trajectories: Shot.PrepareToPool not found");
                else Plugin.Harmony.Patch(pool, prefix: new HarmonyMethod(typeof(ShotTrails), nameof(PrepareToPoolPrefix)));
            }
            catch (Exception ex) { Log.ErrorOnce("trajectories.shots.patch", ex); }
        }

        private static bool _firing;
        private static Vector3 _muzzle;
        private static Transform _muzzleFrom, _weapon;
        private static Vector3 _muzzleDir;

        private static void InitiateShotPrefix(EFT.Player.FirearmController __instance, Vector3 fireportPosition, Vector3 shotDirection)
        {
            _firing = true;
            _muzzle = fireportPosition;
            _muzzleDir = shotDirection.sqrMagnitude > 1e-6f ? shotDirection.normalized : Vector3.zero;
            _muzzleFrom = _weapon = null;
            try { _muzzleFrom = __instance?.CurrentFireport?.Original; } catch { }
            try { _weapon = __instance?.WeaponRoot; } catch { }
        }
        private static Exception InitiateShotFinalizer(Exception __exception) { _firing = false; return __exception; }

        private static void CreateShotPostfix(Shot __result, string player, EFT.InventoryLogic.Item weapon)
        {
            try
            {
                if (__result == null || !GameState.InRaid) return;
                var me = GameState.Local;
                bool mine = me != null && player == me.ProfileId;
                if (weapon is EFT.InventoryLogic.ThrowWeap)
                {
                    if (WantFragments && (mine || WantOthersFragments))
                    {
                        if (FragmentBounces > 0) TrackFake(__result, mine);
                        else Track(__result, TrailKind.Fragment, mine, 0);
                    }
                    return;
                }
                if (!WantMyBullets && !WantAllBullets) return;
                if (!(mine ? (WantMyBullets || WantAllBullets) : WantAllBullets)) return;
                var t = Track(__result, TrailKind.Bullet, mine, 0);
                if (t != null && _firing)
                {
                    t.HasMuzzle = true; t.Muzzle = _muzzle; t.MuzzleFrom = _muzzleFrom;
                    t.MuzzleDir = _muzzleDir; t.Weapon = _weapon;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("trajectories.shots.create", ex); }
        }

        private static void CreateChildPostfix(Shot __result, Shot parent)
        {
            try
            {
                if (__result == null || parent == null || !_live.TryGetValue(parent, out var p)) return;
                if (p.Kind == TrailKind.Bullet && !WantRicochets) return;
                Collider from = null;
                try { from = parent.HitCollider; } catch { }
                var t = Track(__result, p.Kind, p.Mine, p.Depth + 1, from);
                if (t != null) t.Root = p.Root ?? p;
            }
            catch (Exception ex) { Log.ErrorOnce("trajectories.shots.child", ex); }
        }

        private static void PrepareToPoolPrefix(Shot __instance)
        {
            try
            {
                if (__instance != null && _live.TryGetValue(__instance, out var t)) Finish(t);
            }
            catch (Exception ex) { Log.ErrorOnce("trajectories.shots.pool", ex); }
        }

        private static Trail Track(Shot shot, TrailKind kind, bool mine, int depth, Collider from = null)
        {
            if (_live.ContainsKey(shot)) return null;
            if (Trails.Count >= MaxTrails) DropOldest();
            var t = new Trail { Kind = kind, Mine = mine, Depth = depth, Shot = shot, Born = Time.time };
            Trails.Add(t);
            _live[shot] = t;
            Copy(t);
            try { Predict(t, shot, from); } catch (Exception ex) { t.Predicted.Clear(); Log.ErrorOnce("trajectories.shots.predict", ex); }
            return t;
        }

        // Made up fragment ricochets

        private const float FakeRange = 40f;
        private const float BounceKeep = 0.7f;
        private const float FakeSpeedMax = 150f;

        private static void TrackFake(Shot shot, bool mine)
        {
            if (!EnsureMask()) return;
            Vector3 pos = shot.StartPosition, v = shot.StartVelocity;
            float speed = v.magnitude;
            if (speed < 1f) return;
            if (Trails.Count >= MaxTrails) DropOldest();

            var t = new Trail { Kind = TrailKind.Fragment, Mine = mine, Born = Time.time, Fake = true };
            t.Predicted.Add(pos);
            Vector3 dir = v / speed;
            float left = Mathf.Min(FakeRange, speed * Mathf.Clamp(shot.AmmoLifeTime, 0.05f, 2f)), length = 0f;
            float scatter = Mathf.Clamp01(FragmentScatter);
            for (int b = 0; b <= FragmentBounces && left > 0.2f; b++)
            {
                if (!Physics.Raycast(pos, dir, out var hit, left, _hitMask, QueryTriggerInteraction.Ignore))
                {
                    t.Predicted.Add(pos + dir * left);
                    length += left;
                    break;
                }
                t.Predicted.Add(hit.point);
                length += hit.distance;
                if (hit.collider != null && hit.collider.GetComponent<BodyPartCollider>() != null) break;
                Vector3 n = hit.normal;
                dir = Vector3.Reflect(dir, n) + UnityEngine.Random.insideUnitSphere * scatter;
                if (Vector3.Dot(dir, n) < 0.1f) dir += n * 0.3f;
                dir.Normalize();
                pos = hit.point + n * 0.01f;
                left = (left - hit.distance) * BounceKeep;
            }
            if (t.Predicted.Count < 2) return;
            t.Length = length;
            t.Speed = Mathf.Min(speed, FakeSpeedMax);
            t.Ended = t.Born + length / t.Speed;
            Trails.Add(t);
        }

        private static bool EnsureMask()
        {
            if (!_haveMask)
            {
                _haveMask = true;
                var f = AccessTools.Field(typeof(BallisticsCalculatorConstants), "HitMask");
                _hitMask = f != null ? ((LayerMask)f.GetValue(null)).value : 0;
                if (_hitMask == 0) Log.Error("Trajectories: BallisticsCalculatorConstants.HitMask not found");
            }
            return _hitMask != 0;
        }

        private const float Step = 0.01f;
        private static Func<float, float> _g1;
        private static int _hitMask;
        private static bool _haveMask;
        private static readonly RaycastHit[] _hits = new RaycastHit[32];

        private static void Predict(Trail t, Shot s, Collider from)
        {
            t.Predicted.Clear();
            Simulate(t, s, s.StartPosition, s.StartVelocity, from, s.AmmoLifeTime);
        }

        private static void CheckPrediction(Trail t)
        {
            var s = t.Shot;
            if (t.Predicted.Count < 2 || t.Repredicted >= 4 || s == null) return;
            Vector3 start = t.Predicted[0];
            float predicted = (t.Predicted[t.Predicted.Count - 1] - start).magnitude + 0.3f;
            Vector3 cur = s.CurrentPosition;
            if ((cur - start).sqrMagnitude <= predicted * predicted) return;

            t.Repredicted++;
            t.HeadSegment = Mathf.Max(0, t.Points.Count - 2);
            Collider from = null;
            try { from = s.HitCollider; } catch { }
            t.Predicted.Clear();
            t.Predicted.AddRange(t.Points);
            if (t.Predicted.Count == 0 || t.Predicted[t.Predicted.Count - 1] != cur) t.Predicted.Add(cur);
            try { Simulate(t, s, cur, s.CurrentVelocity, from, s.AmmoLifeTime - s.TimeSinceShot); }
            catch (Exception ex) { Log.ErrorOnce("trajectories.shots.repredict", ex); }
        }

        private static void Simulate(Trail t, Shot s, Vector3 pos, Vector3 v, Collider from, float life)
        {
            if (!EnsureMask() || v.sqrMagnitude < 1f) return;

            float massKg = s.BulletMassGram / 1000f;
            float dM = s.BulletDiameterMilimeters / 1000f;
            float bcIn = s.BallisticCoefficient;
            bool straight = Weapons.WeaponFeature.IsStraight(s);
            bool drag = !straight && _g1 != null && massKg > 0f && dM > 0f && bcIn > 0f;
            float bc = drag ? massKg * 0.0014223f / (dM * dM * bcIn) : 0f;
            float slowdown = 1.2f * (dM * dM * Mathf.PI / 4f);
            float massX2 = massKg * 2f;
            Vector3 g = straight ? Vector3.zero : Physics.gravity;

            var shooter = s.Player;
            int steps = Mathf.CeilToInt(Mathf.Clamp(life, 0.1f, 4f) / Step);
            if (t.Predicted.Count == 0) t.Predicted.Add(pos);
            Vector3 castFrom = pos;
            for (int i = 0; i < steps; i++)
            {
                float speed = v.magnitude;
                if (speed < 1f) break;
                Vector3 a = g;
                if (drag) a += (slowdown * -(_g1(speed) * bc) * speed * speed / massX2) * (v / speed);
                Vector3 next = pos + v * Step + 5e-5f * a;
                v += a * Step;

                pos = next;
                if ((i & 3) == 3 || i == steps - 1)
                {
                    if (Cast(castFrom, pos, shooter, from, out var hit)) { t.Predicted.Add(hit); return; }
                    castFrom = pos;
                    t.Predicted.Add(pos);
                }
            }
            if (pos != castFrom && Cast(castFrom, pos, shooter, from, out var last)) { t.Predicted.Add(last); return; }
            if (t.Predicted[t.Predicted.Count - 1] != pos) t.Predicted.Add(pos);
        }

        private static bool Cast(Vector3 a, Vector3 b, EFT.IObserverToPlayerBridge shooter, Collider from, out Vector3 point)
        {
            point = b;
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return false;
            int n = Physics.RaycastNonAlloc(a, d / len, _hits, len, _hitMask);
            float best = float.MaxValue;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                if (h.distance >= best || h.collider == null || h.distance <= 0f) continue;
                if (from != null && h.collider == from) continue;
                if (shooter != null)
                {
                    try { if (shooter.HasBodyPartCollider(h.collider)) continue; } catch { }
                }
                best = h.distance;
                point = h.point;
                found = true;
            }
            return found;
        }

        internal static int SegmentOf(List<Vector3> pts, Vector3 p, int from)
        {
            int last = pts.Count - 2;
            int seg = Mathf.Clamp(from, 0, last);
            float best = DistSq(p, pts[seg], pts[seg + 1]);
            for (int i = seg + 1; i <= last; i++)
            {
                float d = DistSq(p, pts[i], pts[i + 1]);
                if (d > best) break;
                best = d; seg = i;
            }
            return seg;
        }

        private static float DistSq(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float len2 = ab.sqrMagnitude;
            float k = len2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2) : 0f;
            return (a + ab * k - p).sqrMagnitude;
        }

        public static void Sync()
        {
            if (_lastSync == Time.frameCount) return;
            _lastSync = Time.frameCount;
            if (!GameState.InRaid) { if (Trails.Count > 0 || _live.Count > 0) Clear(); return; }
            if (_live.Count == 0) return;
            _finishing.Clear();
            foreach (var kv in _live)
            {
                var t = kv.Value;
                try
                {
                    Copy(t);
                    if (t.Shot.IsShotFinished) _finishing.Add(t);
                    else CheckPrediction(t);
                }
                catch { _finishing.Add(t); }
            }
            foreach (var t in _finishing) Finish(t);
        }

        private static readonly List<Trail> _finishing = new List<Trail>();

        private static void Copy(Trail t)
        {
            var h = t.Shot?.PositionHistory;
            if (h == null) return;
            int n = Mathf.Min(h.Count, MaxPoints);
            if (n < t.Points.Count) return;
            for (int i = Mathf.Max(0, t.Points.Count - 1); i < n; i++)
            {
                if (i < t.Points.Count) t.Points[i] = h[i];
                else t.Points.Add(h[i]);
            }
        }

        private static void Finish(Trail t)
        {
            if (t.Shot != null)
            {
                try { Copy(t); } catch { }
                _live.Remove(t.Shot);
                t.Shot = null;
            }
            if (t.Ended < 0f) t.Ended = Time.time;
        }

        private static void DropOldest()
        {
            for (int i = 0; i < Trails.Count; i++)
                if (Trails[i].Shot == null) { Trails.RemoveAt(i); return; }
            var t = Trails[0];
            if (t.Shot != null) _live.Remove(t.Shot);
            Trails.RemoveAt(0);
        }

        public static void Prune(TrailKind kind, float maxAge)
        {
            float now = Time.time;
            int w = 0;
            for (int i = 0; i < Trails.Count; i++)
            {
                var t = Trails[i];
                if (t.Kind == kind && t.Shot == null && now - t.Ended > maxAge) continue;
                Trails[w++] = t;
            }
            if (w < Trails.Count) Trails.RemoveRange(w, Trails.Count - w);
        }

        private static readonly HashSet<Trail> _dropped = new HashSet<Trail>();

        public static void TrimBullets(int keep)
        {
            int fired = 0;
            foreach (var t in Trails) if (t.Kind == TrailKind.Bullet && t.Root == null) fired++;
            int drop = fired - Mathf.Max(0, keep);
            if (drop <= 0) return;
            int w = 0;
            for (int i = 0; i < Trails.Count; i++)
            {
                var t = Trails[i];
                bool gone = false;
                if (t.Kind == TrailKind.Bullet)
                {
                    if (t.Root == null) { if (drop > 0) { drop--; _dropped.Add(t); gone = true; } }
                    else gone = _dropped.Contains(t.Root);
                }
                if (!gone) { Trails[w++] = t; continue; }
                if (t.Shot != null) { _live.Remove(t.Shot); t.Shot = null; }
            }
            Trails.RemoveRange(w, Trails.Count - w);
            _dropped.Clear();
        }

        public static void Clear()
        {
            Trails.Clear();
            _live.Clear();
        }
    }
}
