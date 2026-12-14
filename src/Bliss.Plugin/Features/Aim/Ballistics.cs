using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Comfort.Common;
using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Aim
{
    internal static class Ballistics
    {
        public const float Step = 0.01f;

        public struct Round
        {
            public object Key;
            public float Speed;
            public float MassG, DiamMm, BC;
            public float Damage, Pen;
            public int Pellets;
            public bool Straight;
        }

        private static bool _installed;
        private static Func<float, float> _g1;
        private static int _hitMask = -1;
        private static float _ddc = -1f;
        private static BallisticCollider _defaultBody;
        private static bool _defaultTried;

        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            try
            {
                var g1 = AccessTools.Method(typeof(Shot), "CalculateG1DragCoefficient");
                if (g1 != null) _g1 = AccessTools.MethodDelegate<Func<float, float>>(g1);
                if (_g1 == null) Log.Error("Aim: Shot.CalculateG1DragCoefficient not found; drop is worked out without drag");
            }
            catch (Exception ex) { Log.ErrorOnce("ballistics.g1", ex); }

            Patch("IsTargetPenetrated", nameof(PenetratedPrefix));
            Patch("IsRicocheted", nameof(NoPrefix));
            Patch("IsBulletFragmented", nameof(NoPrefix));
            Patch("GetDeviatedTrajectory", nameof(StraightPrefix));
            try
            {
                var create = AccessTools.Method(typeof(BallisticsCalculator), "CreateShot");
                if (create == null) Log.Error("Aim: BallisticsCalculator.CreateShot not found");
                else Plugin.Harmony.Patch(create, postfix: new HarmonyMethod(typeof(Ballistics), nameof(CreatedPostfix)));
            }
            catch (Exception ex) { Log.ErrorOnce("ballistics.patch.create", ex); }
        }

        private static void Patch(string method, string prefix)
        {
            try
            {
                var m = AccessTools.Method(typeof(Shot), method);
                if (m == null) { Log.Error($"Aim: Shot.{method} not found"); return; }
                Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(Ballistics), prefix));
            }
            catch (Exception ex) { Log.ErrorOnce("ballistics.patch." + method, ex); }
        }

        public static int HitMask
        {
            get
            {
                if (_hitMask == -1)
                {
                    _hitMask = 0;
                    try
                    {
                        var f = AccessTools.Field(typeof(BallisticsCalculatorConstants), "HitMask");
                        if (f != null) _hitMask = ((LayerMask)f.GetValue(null)).value;
                    }
                    catch (Exception ex) { Log.ErrorOnce("ballistics.mask", ex); }
                    if (_hitMask == 0) Log.Error("Aim: BallisticsCalculatorConstants.HitMask not found; auto-wall is off");
                }
                return _hitMask;
            }
        }

        private static float Ddc
        {
            get
            {
                if (_ddc < 0f)
                {
                    _ddc = 0.5f;
                    try
                    {
                        if (Singleton<GlobalConfiguration>.Instantiated)
                            _ddc = Mathf.Clamp01(Singleton<GlobalConfiguration>.Instance.Ballistic.GlobalDamageDegradationCoefficient);
                    }
                    catch (Exception ex) { Log.ErrorOnce("ballistics.ddc", ex); }
                }
                return _ddc;
            }
        }

        private static BallisticCollider DefaultBody
        {
            get
            {
                if (_defaultBody == null && !_defaultTried)
                {
                    _defaultTried = true;
                    try { _defaultBody = AccessTools.Field(typeof(BallisticsCalculator), "_defaultHitBody")?.GetValue(null) as BallisticCollider; }
                    catch (Exception ex) { Log.ErrorOnce("ballistics.default", ex); }
                }
                return _defaultBody;
            }
        }

        public static void Clear()
        {
            _marked.Clear(); _markOrder.Clear(); _wallShots.Clear();
            _defaultBody = null; _defaultTried = false; _ddc = -1f;
            _curFrame = -1;
        }

        public static bool From(Ammo ammo, float speedFactor, out Round r)
        {
            r = default;
            if (ammo == null) return false;
            try
            {
                var t = ammo.AmmoTemplate;
                r.Key = (object)t ?? ammo;
                r.Speed = ammo.InitialSpeed * speedFactor;
                r.MassG = ammo.BulletMassGram;
                r.DiamMm = ammo.BulletDiameterMilimeters;
                r.BC = ammo.BallisticCoeficient;
                r.Damage = ammo.Damage;
                r.Pen = ammo.PenetrationPower;
                r.Pellets = Mathf.Max(1, t != null ? t.ProjectileCount : 1);
                r.Straight = Weapons.WeaponFeature.NoDropOffOn;
                return r.Speed > 1f;
            }
            catch (Exception ex) { Log.ErrorOnce("ballistics.round", ex); return false; }
        }

        private static int _curFrame = -1;
        private static Round _cur;
        private static bool _curOk;

        public static bool Current(out Round r)
        {
            if (_curFrame != Time.frameCount)
            {
                _curFrame = Time.frameCount;
                _curOk = false;
                try
                {
                    if (GameState.Local?.HandsController is Player.FirearmController fc && fc.Item is Weapon w)
                    {
                        var ammo = w.FirstLoadedChamberSlot?.ContainedItem as Ammo ?? w.GetCurrentMagazine()?.FirstRealAmmo() as Ammo;
                        _curOk = From(ammo, w.SpeedFactor, out _cur);
                    }
                }
                catch (Exception ex) { Log.ErrorOnce("ballistics.current", ex); }
            }
            r = _cur;
            return _curOk;
        }

        private struct Flight { public Vector3 G; public float Bc, Slowdown, MassX2; public bool Drag; }

        private static Flight FlightOf(in Round r)
        {
            float massKg = r.MassG / 1000f, dM = r.DiamMm / 1000f;
            var f = new Flight { G = Physics.gravity, MassX2 = massKg * 2f, Slowdown = 1.2f * (dM * dM * Mathf.PI / 4f) };
            f.Drag = !r.Straight && _g1 != null && massKg > 0f && dM > 0f && r.BC > 0f;
            f.Bc = f.Drag ? massKg * 0.0014223f / (dM * dM * r.BC) : 0f;
            if (r.Straight) f.G = Vector3.zero;
            return f;
        }

        private static void Advance(in Flight f, ref Vector3 pos, ref Vector3 v)
        {
            Vector3 a = f.G;
            float speed = v.magnitude;
            if (f.Drag && speed > 0.01f) a += (f.Slowdown * -(_g1(speed) * f.Bc) * speed * speed / f.MassX2) * (v / speed);
            pos += v * Step + 5e-5f * a;
            v += a * Step;
        }

        private static object _tableKey;
        private static float _tableSpeed = -1f;
        private static bool _tableStraight;
        private static int _tableLen;
        private static readonly float[] _tDist = new float[601], _tDrop = new float[601], _tTime = new float[601], _tSpeed = new float[601];

        private static void EnsureTable(in Round r)
        {
            if (_tableLen > 1 && ReferenceEquals(r.Key, _tableKey) && Mathf.Abs(r.Speed - _tableSpeed) < 0.5f && r.Straight == _tableStraight) return;
            _tableKey = r.Key; _tableSpeed = r.Speed; _tableStraight = r.Straight;
            var f = FlightOf(r);
            if (!r.Straight) f.G = new Vector3(0f, -Physics.gravity.magnitude, 0f);
            Vector3 pos = Vector3.zero, v = new Vector3(0f, 0f, r.Speed);
            _tDist[0] = 0f; _tDrop[0] = 0f; _tTime[0] = 0f; _tSpeed[0] = r.Speed;
            int n = 1;
            for (; n < _tDist.Length; n++)
            {
                Advance(f, ref pos, ref v);
                _tDist[n] = pos.z; _tDrop[n] = -pos.y; _tTime[n] = n * Step; _tSpeed[n] = v.magnitude;
                if (pos.z > 2000f || _tSpeed[n] < 30f || v.z <= 1f) { n++; break; }
            }
            _tableLen = n;
        }

        public static void Lookup(in Round r, float dist, out float time, out float drop, out float speed)
        {
            EnsureTable(r);
            int hi = _tableLen - 1;
            if (dist >= _tDist[hi])
            {
                speed = Mathf.Max(_tSpeed[hi], 1f);
                time = _tTime[hi] + (dist - _tDist[hi]) / speed;
                drop = r.Straight ? 0f : _tDrop[hi] + 0.5f * 9.81f * (time * time - _tTime[hi] * _tTime[hi]);
                return;
            }
            int lo = 0;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (_tDist[mid] < dist) lo = mid; else hi = mid;
            }
            float span = _tDist[hi] - _tDist[lo];
            float k = span > 1e-5f ? Mathf.Clamp01((dist - _tDist[lo]) / span) : 0f;
            time = Mathf.Lerp(_tTime[lo], _tTime[hi], k);
            drop = Mathf.Lerp(_tDrop[lo], _tDrop[hi], k);
            speed = Mathf.Lerp(_tSpeed[lo], _tSpeed[hi], k);
        }

        public static float Kept(in Round r, float dist)
        {
            if (r.Speed < 1f || r.Straight) return 1f;
            Lookup(r, dist, out _, out _, out float speed);
            float v = Mathf.Clamp01(speed / r.Speed);
            return v + (1f - v) * Ddc;
        }

        public static bool Solve(in Round r, Vector3 origin, Vector3 target, Vector3 vel, bool drop, out Vector3 aim, out float tof)
        {
            aim = target; tof = 0f;
            Vector3 los = target - origin;
            float dist = los.magnitude;
            if (r.Speed < 1f || dist < 0.05f) return false;
            Vector3 u = los / dist;
            var f = FlightOf(r);
            if (!drop) f.G = Vector3.zero;

            Lookup(r, dist, out float t0, out float d0, out _);
            aim = target + vel * t0 + (drop ? Vector3.up * d0 : Vector3.zero);

            for (int iter = 0; iter < 4; iter++)
            {
                Vector3 pos = origin, v = (aim - origin).normalized * r.Speed;
                float t = 0f, prevGap = -dist;
                bool met = false;
                Vector3 at = default;
                for (int i = 0; i < 600; i++)
                {
                    Vector3 prev = pos;
                    Advance(f, ref pos, ref v);
                    t += Step;
                    float gap = Vector3.Dot(pos - origin, u) - Vector3.Dot(target + vel * t - origin, u);
                    if (gap >= 0f)
                    {
                        float k = gap - prevGap > 1e-6f ? Mathf.Clamp01(-prevGap / (gap - prevGap)) : 1f;
                        at = Vector3.Lerp(prev, pos, k);
                        tof = t - Step + k * Step;
                        met = true;
                        break;
                    }
                    prevGap = gap;
                    if (v.sqrMagnitude < 100f) break;
                }
                if (!met) return false;
                Vector3 miss = target + vel * tof - at;
                aim += miss;
                if (miss.sqrMagnitude < 1e-6f) break;
            }
            return true;
        }

        public struct Wall
        {
            public float Damage, Pen;
            public int Surfaces;
            public BodyPartCollider Hitbox;
        }

        private static readonly RaycastHit[] _hits = new RaycastHit[48];

        public static bool Through(in Round r, Vector3 origin, Vector3 end, Transform me, Transform target, out Wall w)
        {
            w = new Wall { Damage = r.Damage, Pen = r.Pen };
            int mask = HitMask;
            if (mask == 0) return false;
            Vector3 d = end - origin;
            float total = d.magnitude;
            if (total < 0.05f) return true;
            Vector3 u = d / total;
            Vector3 pos = origin;
            for (int i = 0; i < 12; i++)
            {
                if (!TwoWay(pos, end, mask, me, out var hit, out bool forward))
                {
                    Degrade(r, total, ref w);
                    return true;
                }
                var col = hit.collider;
                float at = Vector3.Dot(hit.point - origin, u);
                var body = col.GetComponent<BodyPartCollider>();
                if (target != null && col.transform.IsChildOf(target))
                {
                    if (forward) Degrade(r, at, ref w);
                    w.Hitbox = body;
                    return true;
                }
                if (body != null) return false;

                var bc = BallisticOf(col, hit.point);
                if (forward) Degrade(r, at, ref w);
                if (bc == null || bc.PenetrationChance < 1e-45f || w.Pen <= bc.PenetrationLevel) return false;
                w.Surfaces++;
                pos = hit.point + u * 0.002f;
            }
            return false;
        }

        private static void Degrade(in Round r, float dist, ref Wall w)
        {
            float k = Kept(r, dist);
            w.Damage *= k;
            w.Pen *= k;
        }

        private static BallisticCollider BallisticOf(Collider col, Vector3 point)
        {
            if (!col.TryGetComponent<BaseBallistic>(out var b))
            {
                var parent = col.transform.parent;
                if (parent == null || !parent.TryGetComponent(out b)) return DefaultBody;
            }
            try { return b.Get(point) ?? DefaultBody; }
            catch { return DefaultBody; }
        }

        private static bool TwoWay(Vector3 a, Vector3 b, int mask, Transform me, out RaycastHit best, out bool forward)
        {
            best = default; forward = true;
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return false;
            bool hf = Nearest(a, d / len, len, mask, me, out var fh);
            bool hb = NearestBack(b, a, mask, me, out var bh);
            if (hf && (!hb || fh.distance < (bh.point - a).magnitude)) { best = fh; return true; }
            if (hb) { best = bh; forward = false; return true; }
            return false;
        }

        private static bool Nearest(Vector3 a, Vector3 u, float len, int mask, Transform me, out RaycastHit best)
        {
            best = default;
            float bd = float.MaxValue;
            int n = Physics.RaycastNonAlloc(new Ray(a, u), _hits, len, mask);
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                if (h.collider == null || h.distance >= bd || Mine(h.collider, me)) continue;
                bd = h.distance; best = h;
            }
            return bd < float.MaxValue;
        }

        private static bool NearestBack(Vector3 b, Vector3 a, int mask, Transform me, out RaycastHit best)
        {
            best = default;
            bool any = false;
            Vector3 cur = b, nudge = (a - b).normalized * 0.001f;
            for (int k = 0; k < 8; k++)
            {
                Vector3 d = a - cur;
                float len = d.magnitude;
                if (len < 1e-4f) break;
                int n = Physics.RaycastNonAlloc(new Ray(cur, d / len), _hits, len, mask);
                float far = float.MinValue;
                RaycastHit fh = default;
                for (int i = 0; i < n; i++)
                {
                    var h = _hits[i];
                    if (h.collider == null || h.distance <= far || Mine(h.collider, me)) continue;
                    far = h.distance; fh = h;
                }
                if (far == float.MinValue) break;
                any = true; best = fh;
                if (!(fh.collider is MeshCollider)) break;
                cur = fh.point + nudge;
            }
            return any;
        }

        private static bool Mine(Collider c, Transform me) => me != null && c.transform.IsChildOf(me);

        private static readonly HashSet<int> _marked = new HashSet<int>();
        private static readonly Queue<int> _markOrder = new Queue<int>();
        private static readonly HashSet<int> _wallShots = new HashSet<int>();
        private static string _markedBy;

        public static void Mark(int fireIndex, bool wall, string profileId)
        {
            _markedBy = profileId;
            if (_marked.Add(fireIndex)) _markOrder.Enqueue(fireIndex);
            if (wall) _wallShots.Add(fireIndex);
            else _wallShots.Remove(fireIndex);
            while (_markOrder.Count > 96)
            {
                int old = _markOrder.Dequeue();
                _marked.Remove(old);
                _wallShots.Remove(old);
            }
        }

        private static bool Marked(Shot s, out BallisticCollider surface)
        {
            surface = null;
            if (_marked.Count == 0 || s == null || !_marked.Contains(s.FireIndex) || s.PlayerProfileID != _markedBy) return false;
            surface = s.HittedBallisticCollider;
            return !(surface is BodyPartCollider);
        }

        private static bool PenetratedPrefix(Shot __instance, ref bool __result)
        {
            try
            {
                if (!Marked(__instance, out var c)) return true;
                __result = c != null && c.PenetrationChance >= 1e-45f && __instance.PenetrationPower > c.PenetrationLevel;
                return false;
            }
            catch { return true; }
        }

        private static bool NoPrefix(Shot __instance, ref bool __result)
        {
            try
            {
                if (!Marked(__instance, out _)) return true;
                __result = false;
                return false;
            }
            catch { return true; }
        }

        private static bool StraightPrefix(Shot __instance, ref Vector3 __result)
        {
            try
            {
                if (!Marked(__instance, out _)) return true;
                Vector3 v = __instance.CurrentVelocity;
                if (v.sqrMagnitude < 1e-6f) return true;
                __result = v.normalized;
                return false;
            }
            catch { return true; }
        }

        private static void CreatedPostfix(Shot __result, Ammo ammo, int fireIndex)
        {
            try
            {
                if (__result == null || ammo == null || _wallShots.Count == 0 || !_wallShots.Contains(fireIndex)) return;
                float pen = ammo.PenetrationPower;
                if (__result.PenetrationPower < pen) __result.PenetrationPower = pen;
            }
            catch (Exception ex) { Log.ErrorOnce("ballistics.created", ex); }
        }
    }
}
