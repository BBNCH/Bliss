using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Features.Esp;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Aim
{
    [Phase(4)]
    public sealed class AimFeature : Feature
    {
        public enum AimBone { Head, Neck, Chest, Stomach, Pelvis, Nearest }
        public enum Priority { Crosshair, Distance }
        public enum Mode { Off, Hold, Toggle, Always }
        public enum BodyPart { Chest, Stomach, Pelvis }

        [Flags]
        public enum Kinds { Pmc = 1, Scav = 2, Boss = 4, Raider = 8, Cultist = 16, Players = 32 }

        public sealed class Config
        {
            public float Fov = 8f;
            public bool ShowFov = true;
            public Color FovColor = Hex.Parse("#A66FFE");
            public float FovWidth = 1.2f;
            public int Targets = (int)(Kinds.Pmc | Kinds.Scav | Kinds.Boss | Kinds.Raider | Kinds.Cultist | Kinds.Players);
            public float MaxDistance = 400f;
            public AimBone Bone = AimBone.Head;
            public bool BodyAim;
            public KeyCode BodyAimKey = KeyCode.None;
            public BodyPart BodyBone = BodyPart.Chest;
            public float BodyIfHelmet;
            public Priority Priority = Priority.Crosshair;
            public bool VisibleOnly = true;
            public bool Fallback = true;
            public bool FallbackLimbs = true;
            public bool LockTarget = true;
            public bool Lead = true;
            public bool Drop = true;
            public bool TargetLine;
            public Color TargetLineColor = Hex.Parse("#FF4A4A");

            public Mode Aimbot = Mode.Off;
            public KeyCode AimbotKey = KeyCode.Mouse1;
            public float Smoothing = 35f;

            public bool SilentAim;
            public KeyCode SilentAimKey = KeyCode.None;
            public bool MissLog;

            public bool NoRecoil;
            public KeyCode NoRecoilKey = KeyCode.None;
            public float RecoilReduction;
        }

        private static Config _cfg = new Config();
        public override string Id => "aim";
        public override object Settings => _cfg;
        public override string MenuCard => "Aim";

        public static Player Target { get; private set; }

        public static Player SilentTarget { get; private set; }
        public static Vector3 SilentPoint { get; private set; }
        public static Bone SilentBone { get; private set; }
        public static Vector3 SilentBonePos { get; private set; }
        public static bool SilentWall { get; private set; }
        private static Vector3 _silentOffset;
        public static bool SilentAimOn => _cfg.SilentAim;
        public static bool VisibleCheckOn => _cfg.VisibleOnly;

        public static Func<float> SilentFov;
        public static Func<PlayerState, Bone?> BoneOverride;
        public static Func<PlayerState, bool> SilentFilter;
        public static bool Multipoint;
        public static bool AutoWall;
        public static Func<PlayerState, Bone, float, float, bool> WallRule;

        public static float FovRadiusPx { get; private set; }

        private bool _toggled;
        private bool _aimbotActive;
        private static float _lastShotSpeed = 800f;
        private static Spot _aim;
        private static bool _haveAimPoint, _raidLeftovers;

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (!GameState.CombatAllowed) return;
            if (_cfg.Aimbot != Mode.Off) into.Add("aimbot");
            if (_cfg.SilentAim) into.Add("silent aim");
            if (_cfg.BodyAim && (_cfg.Aimbot != Mode.Off || _cfg.SilentAim)) into.Add("body aim");
            if (_cfg.NoRecoil) into.Add("no recoil");
            else if (_cfg.RecoilReduction > 0.5f) into.Add("recoil -" + Mathf.RoundToInt(_cfg.RecoilReduction) + "%");
        }

        private bool AnyAim => _cfg.Aimbot != Mode.Off || _cfg.SilentAim;

        public override void Init()
        {
            Ballistics.Install();
            MissLog.Install();
            SpiritHits.Install();
            Patch(typeof(EFT.Ballistics.BallisticsCalculator), "CreateShot", nameof(CreateShotPrefix));
            try
            {
                var ignored = AccessTools.Method(typeof(EFT.Ballistics.Shot), "IsHitIgnored",
                    new[] { typeof(EFT.IObserverToPlayerBridge), typeof(RaycastHit), typeof(bool) });
                if (ignored == null) Log.Error("Aim: Shot.IsHitIgnored not found");
                else Plugin.Harmony.Patch(ignored, postfix: new HarmonyMethod(typeof(AimFeature), nameof(OwnCapsulePostfix)));
            }
            catch (Exception ex) { Log.ErrorOnce("aim.patch.ignored", ex); }
            Patch(typeof(EFT.Animations.NewRecoil.NewRecoilShotEffect), "AddRecoilForce", nameof(NewRecoilPrefix));
            Patch(typeof(EFT.Animations.OldRecoilShotEffect), "AddRecoilForce", nameof(OldRecoilPrefix));
        }

        private static void Patch(Type type, string method, string prefix)
        {
            try
            {
                var target = AccessTools.Method(type, method);
                if (target == null) { Log.Error($"Aim: {type.Name}.{method} not found"); return; }
                Plugin.Harmony.Patch(target, prefix: new HarmonyMethod(typeof(AimFeature), prefix));
            }
            catch (Exception ex) { Log.ErrorOnce("aim.patch." + method + type.Name, ex); }
        }

        private bool Allowed =>
            GameState.InRaid && GameState.CombatAllowed && !MenuSystem.IsOpen && !Cameras.FreeCamFeature.Active;

        public override void Update()
        {
            if (Hotkey.Down(_cfg.NoRecoilKey)) { _cfg.NoRecoil = !_cfg.NoRecoil; MenuSystem.MarkDirty(); MenuSystem.Toast(_cfg.NoRecoil ? "No recoil on" : "No recoil off"); }
            if (Hotkey.Down(_cfg.BodyAimKey)) { _cfg.BodyAim = !_cfg.BodyAim; MenuSystem.MarkDirty(); MenuSystem.Toast(_cfg.BodyAim ? "Body aim on" : "Body aim off"); }
            if (Hotkey.Down(_cfg.SilentAimKey)) { _cfg.SilentAim = !_cfg.SilentAim; MenuSystem.MarkDirty(); MenuSystem.Toast(_cfg.SilentAim ? "Silent aim on" : "Silent aim off"); }

            switch (_cfg.Aimbot)
            {
                case Mode.Hold: _aimbotActive = _cfg.AimbotKey == KeyCode.None || Hotkey.Held(_cfg.AimbotKey); break;
                case Mode.Toggle:
                    if (Hotkey.Down(_cfg.AimbotKey) && !MenuSystem.IsOpen) _toggled = !_toggled;
                    _aimbotActive = _toggled;
                    break;
                case Mode.Always: _aimbotActive = true; break;
                default: _aimbotActive = false; _toggled = false; break;
            }

            if (GameState.InRaid) _raidLeftovers = true;
            else if (_raidLeftovers) { _raidLeftovers = false; Ballistics.Clear(); MissLog.Clear(); }
            MissLog.Show = _cfg.MissLog;
            MissLog.Update();

            if (!Allowed || !AnyAim) { SetTarget(null); ClearSilent(); FovRadiusPx = 0f; if (_evals.Count > 0) _evals.Clear(); return; }

            try
            {
                SelectTarget();
                if (_aimbotActive && Target != null) Steer();
            }
            catch (Exception ex) { Log.ErrorOnce("aim.update", ex); SetTarget(null); ClearSilent(); }
        }

        private static void SetSilent(Player p, in Spot spot)
        {
            SilentTarget = p;
            SilentPoint = spot.Point; SilentBone = spot.Bone; SilentBonePos = spot.Pos;
            _silentOffset = spot.Offset;
            SilentWall = p != null && spot.Wall;
        }

        private static void ClearSilent() => SetSilent(null, default);

        private static void SetTarget(Player p)
        {
            Target = p;
            EspFeature.Target = p;
            if (p == null) _haveAimPoint = false;
        }

        private static readonly Bone[] NearestBones = { Bone.Head, Bone.Neck, Bone.Spine3, Bone.Spine1, Bone.Pelvis };
        private static readonly Bone[] LimbBones =
            { Bone.LUpperarm, Bone.RUpperarm, Bone.LThigh2, Bone.RThigh2, Bone.LForearm, Bone.RForearm, Bone.LCalf, Bone.RCalf };

        private const int WallBudget = 2;
        private static int _wallBudget;

        private void SelectTarget()
        {
            var cam = GameCamera.Current;
            if (cam == null) { SetTarget(null); ClearSilent(); return; }
            CameraOverride.GamePose(cam, out var origin, out var rot);
            Vector3 fwd = rot * Vector3.forward;
            _wallBudget = WallBudget;
            SelectMain(origin, fwd);

            float sfov = SilentFov != null ? SilentFov() : 0f;
            var filter = SilentFilter;
            bool wall = AutoWall && _cfg.VisibleOnly;
            bool mainOk = Target != null && _haveAimPoint && (filter == null || SilentOk(filter, FindState(Target)));
            if (!_cfg.SilentAim) ClearSilent();
            else if (mainOk) SetSilent(Target, _aim);
            else if (sfov > _cfg.Fov || filter != null || wall)
            {
                float fov = Mathf.Max(sfov, _cfg.Fov);
                var best = Pick(origin, fwd, fov, false, out var spot, filter);
                if (best == null && wall) best = Pick(origin, fwd, fov, true, out spot, filter);
                if (best != null) SetSilent(best.Player, spot); else ClearSilent();
            }
            else ClearSilent();
        }

        private void SelectMain(Vector3 origin, Vector3 fwd)
        {
            if (_cfg.LockTarget && _aimbotActive && Target != null)
            {
                var cur = FindState(Target);
                if (cur != null && Eligible(cur) && Evaluate(cur, origin, fwd, false, out var kept) && kept.Angle <= _cfg.Fov * 1.5f)
                {
                    _aim = kept; _haveAimPoint = true;
                    return;
                }
            }

            var best = Pick(origin, fwd, _cfg.Fov, false, out var spot);
            SetTarget(best?.Player);
            _aim = spot;
            _haveAimPoint = best != null;
        }

        private readonly List<KeyValuePair<float, PlayerState>> _cands = new List<KeyValuePair<float, PlayerState>>(64);
        private static readonly Comparison<KeyValuePair<float, PlayerState>> ByKey = (a, b) => a.Key.CompareTo(b.Key);

        private static bool SilentOk(Func<PlayerState, bool> filter, PlayerState s)
        {
            if (s == null) return false;
            try { return filter(s); } catch (Exception ex) { Log.ErrorOnce("aim.silentfilter", ex); return true; }
        }

        private PlayerState Pick(Vector3 origin, Vector3 fwd, float fov, bool wall, out Spot bestSpot, Func<PlayerState, bool> filter = null)
        {
            PlayerState best = null;
            float bestScore = float.MaxValue;
            bestSpot = default;
            bool byDistance = _cfg.Priority == Priority.Distance;

            _cands.Clear();
            foreach (var s in GameState.Players)
            {
                if (!Eligible(s)) continue;
                if (filter != null && !SilentOk(filter, s)) continue;
                float chest = Vector3.Angle(fwd, s.BonePos(Bone.Spine3) - origin);
                if (fov < 170f && chest > fov + 10f) continue;
                float slack = Mathf.Atan2(1.1f, Mathf.Max(0.3f, s.Distance)) * Mathf.Rad2Deg;
                _cands.Add(new KeyValuePair<float, PlayerState>(byDistance ? s.Distance : chest - slack, s));
            }
            _cands.Sort(ByKey);

            foreach (var kv in _cands)
            {
                if (kv.Key >= bestScore) break;
                var s = kv.Value;
                if (!Evaluate(s, origin, fwd, wall, out var spot) || spot.Angle > fov) continue;
                float score = byDistance ? s.Distance : spot.Angle;
                if (score < bestScore) { bestScore = score; best = s; bestSpot = spot; }
            }
            return best;
        }

        private struct Spot
        {
            public Vector3 Pos;
            public Vector3 Point;
            public Vector3 Offset;
            public Bone Bone;
            public float Angle;
            public bool Wall;
        }

        private struct Eval
        {
            public int Frame;
            public bool Ok;
            public Spot Spot;
            public float BlockedUntil;
            public int WallFrame;
            public bool WallOk;
            public Spot WallSpot;
            public float WallUntil;
        }

        private readonly Dictionary<Player, Eval> _evals = new Dictionary<Player, Eval>();

        private static float BlockedFor(PlayerState s) =>
            0.05f + Mathf.Clamp(s.Distance - 30f, 0f, 120f) / 1200f + UnityEngine.Random.value * 0.02f;
        private const float WallRecheck = 0.1f;

        private bool Evaluate(PlayerState s, Vector3 origin, Vector3 fwd, bool wall, out Spot spot)
        {
            int frame = Time.frameCount;
            float now = Time.time;
            bool have = _evals.TryGetValue(s.Player, out var e), store = false;
            if (!have || !(e.Frame == frame || (!e.Ok && now < e.BlockedUntil)))
            {
                e.Ok = !MissLog.Blocked(s.Player) && AimPointFor(s, origin, fwd, out e.Spot);
                e.Frame = frame;
                e.BlockedUntil = e.Ok ? 0f : now + BlockedFor(s);
                store = true;
            }

            if (!e.Ok && wall && e.WallFrame != frame && !MissLog.NoWall(s.Player))
            {
                bool due = now >= e.WallUntil;
                if (due && _wallBudget > 0)
                {
                    _wallBudget--;
                    e.WallOk = WallPointFor(s, origin, fwd, out e.WallSpot);
                    e.WallUntil = now + WallRecheck;
                }
                else if (e.WallOk) e.WallSpot = Follow(s, origin, fwd, e.WallSpot);
                e.WallFrame = frame;
                store = true;
            }

            if (store)
            {
                if (_evals.Count > 256) _evals.Clear();
                _evals[s.Player] = e;
            }
            if (e.Ok) { spot = e.Spot; return true; }
            spot = e.WallSpot;
            return wall && e.WallOk && e.WallFrame == frame;
        }

        private static PlayerState FindState(Player p)
        {
            foreach (var s in GameState.Players) if (s.Player == p) return s;
            return null;
        }

        private bool Eligible(PlayerState s)
        {
            if (s.Player == null || s.Distance > _cfg.MaxDistance || MissLog.Held(s.Player) || !Hitboxes.Hittable(s)) return false;
            Kinds bit;
            switch (s.Kind)
            {
                case PlayerKind.Pmc: bit = Kinds.Pmc; break;
                case PlayerKind.Scav: bit = Kinds.Scav; break;
                case PlayerKind.Boss: case PlayerKind.Follower: bit = Kinds.Boss; break;
                case PlayerKind.Raider: bit = Kinds.Raider; break;
                case PlayerKind.Cultist: bit = Kinds.Cultist; break;
                default: bit = Kinds.Players; break;
            }
            return (_cfg.Targets & (int)bit) != 0;
        }

        private static AimBone WantedBone(PlayerState s)
        {
            if (_cfg.BodyAim && (_cfg.BodyIfHelmet < 0.5f || s.HeadArmorClass >= Mathf.RoundToInt(_cfg.BodyIfHelmet)))
                return AimBone.Chest + (int)_cfg.BodyBone;
            return _cfg.Bone;
        }

        private static Bone? OverrideFor(PlayerState s)
        {
            Bone? over = null;
            try { over = BoneOverride?.Invoke(s); } catch (Exception ex) { Log.ErrorOnce("aim.override", ex); }
            if (MissLog.BodyOnly(s.Player))
            {
                var w = WantedBone(s);
                bool head = over.HasValue ? over == Bone.Head || over == Bone.Neck : w == AimBone.Head || w == AimBone.Neck || w == AimBone.Nearest;
                if (head) over = Bone.Spine3;
            }
            return over;
        }

        private bool AimPointFor(PlayerState s, Vector3 origin, Vector3 fwd, out Spot spot)
        {
            spot = default;
            spot.Angle = float.MaxValue;

            Bone? over = OverrideFor(s);
            if (over.HasValue)
            {
                Vector3 c = Hitboxes.Center(s, over.Value);
                if (!_cfg.VisibleOnly || Visible(origin, c)) return Done(s, origin, fwd, over.Value, c, c, ref spot);
                if (Multipoint && EdgeOf(s, origin, over.Value, out var ep, out var ec)) return Done(s, origin, fwd, over.Value, ep, ec, ref spot);
            }

            AimBone bone = WantedBone(s);
            if (bone == AimBone.Nearest)
            {
                float best = float.MaxValue;
                Bone bb = Bone.Head;
                Vector3 bp = default;
                foreach (var b in NearestBones)
                {
                    Vector3 p = Hitboxes.Center(s, b);
                    float a = Vector3.Angle(fwd, p - origin);
                    if (a >= best) continue;
                    if (_cfg.VisibleOnly && !Visible(origin, p)) continue;
                    best = a; bp = p; bb = b;
                }
                if (best < float.MaxValue) return Done(s, origin, fwd, bb, bp, bp, ref spot);
                if (_cfg.VisibleOnly && Multipoint && MultipointFallback(s, origin, Bone.Head, false, out var mb, out var mp, out var mc))
                    return Done(s, origin, fwd, mb, mp, mc, ref spot);
                return false;
            }

            Bone want = ToBone(bone);
            Vector3 wp = Hitboxes.Center(s, want);
            if (!_cfg.VisibleOnly || Visible(origin, wp)) return Done(s, origin, fwd, want, wp, wp, ref spot);
            if (_cfg.Fallback && FallbackPoint(s, origin, want, out var fb, out var fp)) return Done(s, origin, fwd, fb, fp, fp, ref spot);
            if (Multipoint && MultipointFallback(s, origin, want, _cfg.Fallback && _cfg.FallbackLimbs, out var xb, out var xp, out var xc))
                return Done(s, origin, fwd, xb, xp, xc, ref spot);
            return false;
        }

        private static bool Done(PlayerState s, Vector3 origin, Vector3 fwd, Bone b, Vector3 pos, Vector3 center, ref Spot spot)
        {
            spot.Bone = b;
            spot.Pos = pos;
            spot.Offset = pos - center;
            spot.Angle = Vector3.Angle(fwd, pos - origin);
            spot.Point = Lead(s, origin, pos);
            spot.Wall = false;
            return true;
        }

        private static Spot Follow(PlayerState s, Vector3 origin, Vector3 fwd, Spot spot)
        {
            spot.Pos = Hitboxes.Center(s, spot.Bone) + spot.Offset;
            spot.Angle = Vector3.Angle(fwd, spot.Pos - origin);
            spot.Point = Lead(s, origin, spot.Pos);
            return spot;
        }

        private static bool FallbackPoint(PlayerState s, Vector3 origin, Bone want, out Bone used, out Vector3 pos)
        {
            int at = Array.IndexOf(NearestBones, want);
            if (at < 0) at = 0;
            for (int d = 1; d < NearestBones.Length; d++)
                for (int side = -1; side <= 1; side += 2)
                {
                    int i = at + side * d;
                    if (i < 0 || i >= NearestBones.Length) continue;
                    if (TryBone(s, origin, NearestBones[i], out pos)) { used = NearestBones[i]; return true; }
                }
            if (_cfg.FallbackLimbs)
                foreach (var b in LimbBones)
                    if (TryBone(s, origin, b, out pos)) { used = b; return true; }
            used = want; pos = default;
            return false;
        }

        private static bool TryBone(PlayerState s, Vector3 origin, Bone b, out Vector3 pos)
        {
            pos = Hitboxes.Center(s, b);
            return Visible(origin, pos);
        }

        private static readonly Bone[] EdgeOrder = { Bone.Head, Bone.Spine3, Bone.Spine1, Bone.Pelvis };
        private static readonly Bone[] Ends = { Bone.LPalm, Bone.RPalm, Bone.LFoot, Bone.RFoot };
        private static readonly Bone[] EndLimbs = { Bone.LForearm, Bone.RForearm, Bone.LCalf, Bone.RCalf };

        private static bool MultipointFallback(PlayerState s, Vector3 origin, Bone want, bool limbsTried, out Bone used, out Vector3 pos, out Vector3 center)
        {
            if (EdgeOf(s, origin, want, out pos, out center)) { used = want; return true; }
            foreach (var b in EdgeOrder)
            {
                if (b == want) continue;
                if (EdgeOf(s, origin, b, out pos, out center)) { used = b; return true; }
            }
            if (!limbsTried)
                foreach (var b in LimbBones)
                    if (TryBone(s, origin, b, out pos)) { used = b; center = pos; return true; }
            for (int i = 0; i < Ends.Length; i++)
            {
                pos = Hitboxes.EndOf(s, EndLimbs[i], Ends[i], out center);
                if (Visible(origin, pos)) { used = EndLimbs[i]; return true; }
            }
            used = want; pos = center = default;
            return false;
        }

        private static bool EdgeOf(PlayerState s, Vector3 origin, Bone b, out Vector3 point, out Vector3 center)
        {
            point = center = default;
            var col = Hitboxes.Of(s, b);
            float side, top;
            Vector3 c;
            Bounds bounds = col != null ? col.bounds : default;
            if (col != null && bounds.extents.sqrMagnitude > 1e-6f)
            {
                c = bounds.center;
                Vector3 e = bounds.extents;
                side = Mathf.Max(0.03f, Mathf.Min(e.x, Mathf.Min(e.y, e.z)) * 0.8f);
                top = b == Bone.Head || b == Bone.Spine3 ? e.y * 0.7f : 0f;
            }
            else
            {
                col = null;
                switch (b)
                {
                    case Bone.Head: side = 0.06f; top = 0.07f; break;
                    case Bone.Neck: side = 0.035f; top = 0f; break;
                    case Bone.Spine3: side = 0.15f; top = 0.08f; break;
                    case Bone.Spine2: case Bone.Spine1: side = 0.13f; top = 0f; break;
                    case Bone.Pelvis: side = 0.13f; top = 0f; break;
                    default: return false;
                }
                c = s.BonePos(b);
            }
            center = c;
            Vector3 d = c - origin;
            if (d.sqrMagnitude < 1e-4f) return false;
            Vector3 right = Vector3.Cross(Vector3.up, d).normalized;
            if (right.sqrMagnitude < 0.5f) right = Vector3.right;
            Vector3 up = Vector3.Cross(d, right).normalized;
            if (Edge(col, origin, c, c + right * side, out point)) return true;
            if (Edge(col, origin, c, c - right * side, out point)) return true;
            if (top > 0f && Edge(col, origin, c, c + up * top, out point)) return true;
            return false;
        }

        private static bool Edge(Collider col, Vector3 origin, Vector3 center, Vector3 p, out Vector3 point)
        {
            if (col != null) p = Vector3.Lerp(col.ClosestPoint(p), center, 0.15f);
            point = p;
            return Visible(origin, p);
        }

        private static readonly Bone[] WallBones = { Bone.Head, Bone.Spine3, Bone.Spine1, Bone.Neck, Bone.Pelvis };
        private static readonly List<Bone> _wallOrder = new List<Bone>(8);

        private bool WallPointFor(PlayerState s, Vector3 origin, Vector3 fwd, out Spot spot)
        {
            spot = default;
            var them = s.Player?.Transform?.Original;
            if (them == null || !Ballistics.Current(out var round)) return false;
            var me = GameState.Local?.Transform?.Original;

            _wallOrder.Clear();
            Bone? over = OverrideFor(s);
            if (over.HasValue) _wallOrder.Add(over.Value);
            var wanted = WantedBone(s);
            bool body = MissLog.BodyOnly(s.Player);
            if (wanted != AimBone.Nearest && !_wallOrder.Contains(ToBone(wanted)) && !(body && ToBone(wanted) <= Bone.Neck)) _wallOrder.Add(ToBone(wanted));
            foreach (var b in WallBones) if (!_wallOrder.Contains(b) && !(body && b <= Bone.Neck)) _wallOrder.Add(b);

            var rule = WallRule;
            foreach (var b in _wallOrder)
            {
                Vector3 p = Hitboxes.Center(s, b);
                if (!Ballistics.Through(round, origin, p, me, them, out var w)) continue;
                Bone lands = Hitboxes.BoneOf(w.Hitbox) ?? b;
                bool ok;
                try { ok = rule == null || rule(s, lands, w.Damage, w.Pen); }
                catch (Exception ex) { Log.ErrorOnce("aim.wallrule", ex); ok = false; }
                if (!ok) continue;
                spot.Bone = b; spot.Pos = p; spot.Offset = Vector3.zero; spot.Wall = true;
                spot.Angle = Vector3.Angle(fwd, p - origin);
                spot.Point = Lead(s, origin, p);
                return true;
            }
            return false;
        }

        private static Bone ToBone(AimBone b)
        {
            switch (b)
            {
                case AimBone.Neck: return Bone.Neck;
                case AimBone.Chest: return Bone.Spine3;
                case AimBone.Stomach: return Bone.Spine1;
                case AimBone.Pelvis: return Bone.Pelvis;
                default: return Bone.Head;
            }
        }

        public static bool Visible(Vector3 from, Vector3 to) => !Physics.Linecast(from, to, GameState.LineOfSightMask, QueryTriggerInteraction.Ignore);

        private static Vector3 VelocityOf(Player p)
        {
            try
            {
                var v = p.Velocity;
                return v.sqrMagnitude < 400f ? v : Vector3.zero;
            }
            catch { return Vector3.zero; }
        }

        private static Vector3 Lead(PlayerState s, Vector3 origin, Vector3 pos)
        {
            if (!_cfg.Lead && !_cfg.Drop) return pos;
            float dist = Vector3.Distance(origin, pos), t, drop;
            if (Ballistics.Current(out var r)) Ballistics.Lookup(r, dist, out t, out drop, out _);
            else
            {
                t = _lastShotSpeed > 1f ? dist / _lastShotSpeed : 0f;
                drop = Weapons.WeaponFeature.NoDropOffOn ? 0f : 0.5f * 9.81f * t * t;
            }
            Vector3 p = pos;
            if (_cfg.Lead && !Weapons.WeaponFeature.InstantHitOn) p += VelocityOf(s.Player) * t;
            if (_cfg.Drop) p.y += drop;
            return p;
        }

        private void Steer()
        {
            var me = GameState.Local;
            var mc = me?.MovementContext;
            var cam = GameCamera.Current;
            if (mc == null || cam == null || !_haveAimPoint) return;

            Vector3 want = (_aim.Point - cam.transform.position).normalized;
            Vector3 have = cam.transform.forward;
            float dYaw = Mathf.DeltaAngle(Yaw(have), Yaw(want));
            float dPitch = Mathf.DeltaAngle(Pitch(have), Pitch(want));

            float k = _cfg.Smoothing <= 0.5f ? 1f : 1f - Mathf.Exp(-Mathf.Lerp(40f, 2f, _cfg.Smoothing / 100f) * Time.deltaTime);
            var rot = mc.Rotation;
            rot.x += dYaw * k;
            rot.y += dPitch * k;
            mc.Rotation = rot;
        }

        private static float Yaw(Vector3 d) => Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        private static float Pitch(Vector3 d) => -Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg;

        public static float LastSilentShot { get; private set; } = -10f;

        private static void OwnCapsulePostfix(EFT.IObserverToPlayerBridge player, RaycastHit hit, ref bool __result)
        {
            if (__result || player == null) return;
            try
            {
                var me = GameState.Local;
                if (me == null || !ReferenceEquals(player.iPlayer, me) || !GameState.CombatAllowed) return;
                var col = hit.collider;
                if (col == null) return;
                var cc = player.CharacterController;
                if (cc != null && col == cc.GetCollider()) { __result = true; return; }
                var root = me.Transform?.Original;
                if (root != null && col.transform.IsChildOf(root)) __result = true;
            }
            catch { }
        }

        private static int _solvedFire = int.MinValue;
        private static Vector3 _solvedFrom, _solvedOrigin, _solvedAim;
        private static bool _loggedPose;

        private static void CreateShotPrefix(EFT.InventoryLogic.Ammo ammo, ref Vector3 origin, ref Vector3 direction, int fireIndex, string player,
            EFT.InventoryLogic.Item weapon, float speedFactor)
        {
            try
            {
                var me = GameState.Local;
                if (me == null || player != me.ProfileId) return;
                if (!(weapon is EFT.InventoryLogic.Weapon)) return;

                try { float sp = ammo.InitialSpeed * speedFactor; if (sp > 1f) _lastShotSpeed = sp; } catch { }

                if (!_cfg.SilentAim || SilentTarget == null || !GameState.CombatAllowed) return;

                var cam = GameCamera.Current;
                if (cam == null) return;
                CameraOverride.GamePose(cam, out var eye, out _);
                if ((origin - eye).sqrMagnitude > 9f) return;

                Vector3 aimAt;
                if (fireIndex == _solvedFire && origin == _solvedFrom) { origin = _solvedOrigin; aimAt = _solvedAim; }
                else
                {
                    Vector3 from = origin;

                    var s = FindState(SilentTarget);
                    Vector3 target = s != null ? Hitboxes.Center(s, SilentBone) + _silentOffset : SilentBonePos;

                    if (SilentWall || MuzzleTurned(me) ||
                        ((!Visible(origin, target) || !Visible(eye, origin)) && Visible(eye, target))) origin = eye;

                    Vector3 vel = _cfg.Lead && !Weapons.WeaponFeature.InstantHitOn ? VelocityOf(SilentTarget) : Vector3.zero;
                    if (!Ballistics.From(ammo, speedFactor, out var round) || !Ballistics.Solve(round, origin, target, vel, _cfg.Drop, out aimAt, out _))
                        aimAt = SilentPoint + (target - SilentBonePos);
                    _solvedFire = fireIndex; _solvedFrom = from; _solvedOrigin = origin; _solvedAim = aimAt;
                    MissLog.Track(fireIndex, s, SilentBone, SilentWall, origin, aimAt, me.ProfileId);
                }

                Vector3 aim = (aimAt - origin).normalized;
                int pellets = 1;
                try { pellets = Mathf.Max(1, ammo.AmmoTemplate != null ? ammo.AmmoTemplate.ProjectileCount : 1); } catch { }
                if (pellets <= 1)
                {
                    direction = aim;
                }
                else
                {
                    Vector3 axis = direction;
                    if (me.HandsController is Player.FirearmController fc)
                    {
                        Vector3 w = fc.WeaponDirection;
                        if (w.sqrMagnitude > 0.5f && Vector3.Angle(w, direction) < 15f) axis = w;
                    }
                    direction = (Quaternion.FromToRotation(axis.normalized, aim) * direction).normalized;
                }
                Ballistics.Mark(fireIndex, SilentWall, me.ProfileId);
                LastSilentShot = Time.time;
            }
            catch (Exception ex) { Log.ErrorOnce("aim.silent", ex); }
        }

        private static bool MuzzleTurned(Player me)
        {
            if (!RageFeature.PoseOn) return false;
            Transform muzzle = null;
            try { muzzle = (me.HandsController as Player.FirearmController)?.CurrentFireport?.Original; } catch { }
            bool turned = RageFeature.MovedByPose(muzzle);
            if (!_loggedPose)
            {
                _loggedPose = true;
                Log.Info("Silent aim with anti-aim: the muzzle " + (turned ? "turns with your body, so shots leave from your eyes" : "stays where the game put it"));
            }
            return turned;
        }

        private static readonly AccessTools.FieldRef<EFT.Animations.NewRecoil.NewRecoilShotEffect, Player.FirearmController> NewFc =
            Field<EFT.Animations.NewRecoil.NewRecoilShotEffect>();
        private static readonly AccessTools.FieldRef<EFT.Animations.OldRecoilShotEffect, Player.FirearmController> OldFc =
            Field<EFT.Animations.OldRecoilShotEffect>();

        private static AccessTools.FieldRef<T, Player.FirearmController> Field<T>()
        {
            try { return AccessTools.FieldRefAccess<T, Player.FirearmController>("_firearmController"); }
            catch (Exception ex) { Log.ErrorOnce("aim.recoilfield." + typeof(T).Name, ex); return null; }
        }

        private static bool NewRecoilPrefix(EFT.Animations.NewRecoil.NewRecoilShotEffect __instance, ref float incomingForce) =>
            Recoil(NewFc != null ? NewFc(__instance) : null, ref incomingForce);

        private static bool OldRecoilPrefix(EFT.Animations.OldRecoilShotEffect __instance, ref float incomingForce) =>
            Recoil(OldFc != null ? OldFc(__instance) : null, ref incomingForce);

        private static bool Recoil(Player.FirearmController fc, ref float force)
        {
            try
            {
                if ((!_cfg.NoRecoil && _cfg.RecoilReduction <= 0.5f) || fc == null || !GameState.CombatAllowed) return true;
                var me = GameState.Local;
                if (me == null || !ReferenceEquals(me.HandsController, fc)) return true;
                if (_cfg.NoRecoil || _cfg.RecoilReduction >= 99.5f) return false;
                force *= 1f - _cfg.RecoilReduction / 100f;
            }
            catch (Exception ex) { Log.ErrorOnce("aim.recoil", ex); }
            return true;
        }

        public override void Draw2D()
        {
            FovRadiusPx = 0f;
            if (!GameState.InRaid || !GameState.CombatAllowed || Cameras.FreeCamFeature.Active || !AnyAim) return;
            MissLog.Draw();
            var cam = GameCamera.Current;
            if (cam == null) return;

            float r = Mathf.Tan(Mathf.Min(_cfg.Fov, 89f) * Mathf.Deg2Rad) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * (Screen.height * 0.5f);
            if (_cfg.ShowFov)
            {
                FovRadiusPx = r;
                Overlay2D.Circle(Overlay2D.Center, r, _cfg.FovColor, _cfg.FovWidth, 0, false);
            }

            if (_cfg.TargetLine && Target != null && _haveAimPoint && GameCamera.WorldToScreen(_aim.Point, out var sp))
                Overlay2D.Line(Overlay2D.Center, sp, _cfg.TargetLineColor, 1.2f, false);
        }

        private static readonly string[] KindNames = { "PMCs", "Scavs", "Bosses", "Raiders", "Cultists", "Players" };
        private static readonly string[] ModeNames = { "Off", "Hold", "Toggle", "Always" };

        public static void DrawSilentAim(Ui ui)
        {
            ui.Tip("Shots turn onto the target wherever the gun points");
            ui.Toggle("Silent aim", ref _cfg.SilentAim, ref _cfg.SilentAimKey);
            using (ui.Disabled(!_cfg.SilentAim))
            {
                ui.Tip("Top left: why a silent aim shot missed");
                ui.Toggle("Miss log", ref _cfg.MissLog);
            }
        }

        public override void DrawMenu(Ui ui)
        {
            if (GameState.HumansPresent && !GameState.CombatAllowed)
            {
                ui.Warning();
                ui.Tip("Other people are in this raid so aim stays off");
                ui.Label("Paused: other players present");
            }

            int mode = (int)_cfg.Aimbot;
            if (ui.Dropdown("Aimbot", ref mode, ModeNames)) _cfg.Aimbot = (Mode)mode;
            using (ui.Disabled(_cfg.Aimbot == Mode.Off || _cfg.Aimbot == Mode.Always))
                ui.Keybind("Aimbot key", ref _cfg.AimbotKey);
            using (ui.Disabled(_cfg.Aimbot == Mode.Off))
            {
                ui.Tip("0 snaps onto the target, higher eases in");
                ui.Slider("Smoothing", ref _cfg.Smoothing, 0f, 100f, 0, "%");
            }
            ui.Tip("No kick and no climb");
            ui.Toggle("No recoil", ref _cfg.NoRecoil, ref _cfg.NoRecoilKey);
            using (ui.Disabled(_cfg.NoRecoil))
            {
                ui.Tip("How much recoil to remove");
                ui.Slider("Recoil reduction", ref _cfg.RecoilReduction, 0f, 100f, 0, "%");
            }

            ui.Separator();
            ui.Slider("FOV", ref _cfg.Fov, 1f, 60f, 1, "°");
            ui.Toggle("Show FOV circle", ref _cfg.ShowFov);
            using (ui.Disabled(!_cfg.ShowFov)) ui.ColorPicker("FOV color", ref _cfg.FovColor);
            ui.Enum("Bone", ref _cfg.Bone);
            ui.Tip("Aim at the body instead of the bone above");
            ui.Toggle("Body aim", ref _cfg.BodyAim, ref _cfg.BodyAimKey);
            using (ui.Disabled(!_cfg.BodyAim))
            {
                ui.Enum("Body part", ref _cfg.BodyBone);
                ui.Tip("Only against helmets of this class or higher (0 = always)");
                ui.Slider("Only vs. helmet class", ref _cfg.BodyIfHelmet, 0f, 6f, 0, "");
            }
            ui.Enum("Priority", ref _cfg.Priority);
            ui.MultiSelect("Targets", ref _cfg.Targets, KindNames);
            ui.Slider("Max distance", ref _cfg.MaxDistance, 25f, 1000f, 0, "m");
            ui.Tip("Only targets you can see");
            ui.Toggle("Visible check", ref _cfg.VisibleOnly);
            using (ui.Disabled(!_cfg.VisibleOnly))
            {
                ui.Tip("Aim at another visible bone when yours is covered");
                ui.Toggle("Aim point fallback", ref _cfg.Fallback);
                using (ui.Disabled(!_cfg.Fallback))
                {
                    ui.Tip("After the torso, try arms and legs too");
                    ui.Toggle("Fall back to limbs", ref _cfg.FallbackLimbs);
                }
            }
            ui.Tip("Keep the same target while the aimbot is engaged");
            ui.Toggle("Lock target", ref _cfg.LockTarget);
            ui.Tip("Aim ahead of moving targets and above for drop");
            ui.Toggle("Lead moving targets", ref _cfg.Lead);
            ui.Toggle("Bullet drop", ref _cfg.Drop);
            ui.Toggle("Target line", ref _cfg.TargetLine);
        }
    }
}
