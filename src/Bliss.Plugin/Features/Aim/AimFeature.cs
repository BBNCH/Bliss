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
        public static bool SilentAimOn => _cfg.SilentAim;
        public static bool VisibleCheckOn => _cfg.VisibleOnly;

        public static Func<float> SilentFov;
        public static Func<PlayerState, Bone?> BoneOverride;
        public static Func<PlayerState, bool> SilentFilter;
        public static bool Multipoint;

        public static float FovRadiusPx { get; private set; }

        private bool _toggled;
        private bool _aimbotActive;
        private static float _lastShotSpeed = 800f;
        private static Vector3 _aimPoint, _aimBonePos;
        private static Bone _aimBone;
        private static bool _haveAimPoint;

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

        // Setup

        public override void Init()
        {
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

        // Frame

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

            if (!Allowed || !AnyAim) { SetTarget(null); SetSilent(null, default, default, default); FovRadiusPx = 0f; if (_evals.Count > 0) _evals.Clear(); return; }

            try
            {
                SelectTarget();
                if (_aimbotActive && Target != null) Steer();
            }
            catch (Exception ex) { Log.ErrorOnce("aim.update", ex); SetTarget(null); SetSilent(null, default, default, default); }
        }

        private static void SetSilent(Player p, Vector3 point, Bone bone, Vector3 bonePos)
        {
            SilentTarget = p; SilentPoint = point; SilentBone = bone; SilentBonePos = bonePos;
        }

        private static void SetTarget(Player p)
        {
            Target = p;
            EspFeature.Target = p;
            if (p == null) _haveAimPoint = false;
        }

        // Target selection

        private static readonly Bone[] NearestBones = { Bone.Head, Bone.Neck, Bone.Spine3, Bone.Spine1, Bone.Pelvis };
        private static readonly Bone[] LimbBones =
            { Bone.LUpperarm, Bone.RUpperarm, Bone.LThigh2, Bone.RThigh2, Bone.LForearm, Bone.RForearm, Bone.LCalf, Bone.RCalf };

        private void SelectTarget()
        {
            var cam = GameCamera.Current;
            if (cam == null) { SetTarget(null); SetSilent(null, default, default, default); return; }
            Vector3 origin = cam.transform.position, fwd = cam.transform.forward;
            SelectMain(origin, fwd);

            float sfov = SilentFov != null ? SilentFov() : 0f;
            var filter = SilentFilter;
            bool mainOk = Target != null && _haveAimPoint && (filter == null || SilentOk(filter, FindState(Target)));
            if (!_cfg.SilentAim) SetSilent(null, default, default, default);
            else if (mainOk) SetSilent(Target, _aimPoint, _aimBone, _aimBonePos);
            else if (sfov > _cfg.Fov || filter != null)
            {
                var best = Pick(origin, fwd, Mathf.Max(sfov, _cfg.Fov), out var point, out var bone, out var bonePos, filter);
                SetSilent(best?.Player, point, bone, bonePos);
            }
            else SetSilent(null, default, default, default);
        }

        private void SelectMain(Vector3 origin, Vector3 fwd)
        {
            if (_cfg.LockTarget && _aimbotActive && Target != null)
            {
                var cur = FindState(Target);
                if (cur != null && Eligible(cur) && Evaluate(cur, origin, fwd, out var p, out float ang, out var b, out var bp) && ang <= _cfg.Fov * 1.5f)
                {
                    _aimPoint = p; _aimBone = b; _aimBonePos = bp; _haveAimPoint = true;
                    return;
                }
            }

            var best = Pick(origin, fwd, _cfg.Fov, out var point, out var bone, out var bonePos);
            SetTarget(best?.Player);
            _aimPoint = point; _aimBone = bone; _aimBonePos = bonePos;
            _haveAimPoint = best != null;
        }

        private readonly List<KeyValuePair<float, PlayerState>> _cands = new List<KeyValuePair<float, PlayerState>>(64);
        private static readonly Comparison<KeyValuePair<float, PlayerState>> ByKey = (a, b) => a.Key.CompareTo(b.Key);

        private static bool SilentOk(Func<PlayerState, bool> filter, PlayerState s)
        {
            if (s == null) return false;
            try { return filter(s); } catch (Exception ex) { Log.ErrorOnce("aim.silentfilter", ex); return true; }
        }

        private PlayerState Pick(Vector3 origin, Vector3 fwd, float fov, out Vector3 bestPoint, out Bone bestBone, out Vector3 bestBonePos,
            Func<PlayerState, bool> filter = null)
        {
            PlayerState best = null;
            float bestScore = float.MaxValue;
            bestPoint = default; bestBone = default; bestBonePos = default;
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
                if (!Evaluate(s, origin, fwd, out var point, out float angle, out var bone, out var bonePos) || angle > fov) continue;
                float score = byDistance ? s.Distance : angle;
                if (score < bestScore) { bestScore = score; best = s; bestPoint = point; bestBone = bone; bestBonePos = bonePos; }
            }
            return best;
        }

        private struct Eval
        {
            public int Frame;
            public bool Ok;
            public Vector3 Point, BonePos;
            public float Angle, BlockedUntil;
            public Bone Bone;
        }

        private readonly Dictionary<Player, Eval> _evals = new Dictionary<Player, Eval>();

        private const float BlockedRecheck = 0.05f;

        private bool Evaluate(PlayerState s, Vector3 origin, Vector3 fwd, out Vector3 point, out float angle, out Bone used, out Vector3 bonePos)
        {
            int frame = Time.frameCount;
            if (_evals.TryGetValue(s.Player, out var e))
            {
                if (e.Frame == frame || (!e.Ok && Time.time < e.BlockedUntil))
                {
                    point = e.Point; angle = e.Ok ? e.Angle : float.MaxValue; used = e.Bone; bonePos = e.BonePos;
                    return e.Ok;
                }
            }
            bool ok = AimPointFor(s, origin, fwd, out point, out angle, out used, out bonePos);
            if (_evals.Count > 256) _evals.Clear();
            _evals[s.Player] = new Eval
            {
                Frame = frame, Ok = ok, Point = point, Angle = angle, Bone = used, BonePos = bonePos,
                BlockedUntil = ok ? 0f : Time.time + BlockedRecheck,
            };
            return ok;
        }

        private static PlayerState FindState(Player p)
        {
            foreach (var s in GameState.Players) if (s.Player == p) return s;
            return null;
        }

        private bool Eligible(PlayerState s)
        {
            if (s.Player == null || s.Distance > _cfg.MaxDistance) return false;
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

        private bool AimPointFor(PlayerState s, Vector3 origin, Vector3 fwd, out Vector3 point, out float angle, out Bone used, out Vector3 bonePos)
        {
            point = default; angle = float.MaxValue; used = Bone.Head;
            bonePos = default;
            bool found = false;

            Bone? over = null;
            try { over = BoneOverride?.Invoke(s); } catch (Exception ex) { Log.ErrorOnce("aim.override", ex); }
            if (over.HasValue)
            {
                Vector3 op = s.BonePos(over.Value);
                bool seen = !_cfg.VisibleOnly || Visible(origin, op);
                if (!seen && Multipoint && EdgeOf(s, origin, over.Value, ref op)) seen = true;
                if (seen)
                {
                    used = over.Value; bonePos = op; angle = Vector3.Angle(fwd, op - origin);
                    point = Lead(s, origin, op, _lastShotSpeed);
                    return true;
                }
            }

            AimBone bone = _cfg.Bone;
            if (_cfg.BodyAim && (_cfg.BodyIfHelmet < 0.5f || s.HeadArmorClass >= Mathf.RoundToInt(_cfg.BodyIfHelmet)))
                bone = AimBone.Chest + (int)_cfg.BodyBone;

            if (bone == AimBone.Nearest)
            {
                foreach (var b in NearestBones)
                {
                    Vector3 bp = s.BonePos(b);
                    float a = Vector3.Angle(fwd, bp - origin);
                    if (a >= angle) continue;
                    if (_cfg.VisibleOnly && !Visible(origin, bp)) continue;
                    angle = a; bonePos = bp; used = b; found = true;
                }
                if (!found && _cfg.VisibleOnly && Multipoint) found = MultipointFallback(s, origin, fwd, Bone.Head, ref bonePos, ref angle, ref used);
            }
            else
            {
                Bone want = ToBone(bone);
                used = want;
                bonePos = s.BonePos(want);
                angle = Vector3.Angle(fwd, bonePos - origin);
                found = !_cfg.VisibleOnly || Visible(origin, bonePos);
                if (!found && _cfg.VisibleOnly && _cfg.Fallback) found = FallbackPoint(s, origin, fwd, want, ref bonePos, ref angle, ref used);
                if (!found && _cfg.VisibleOnly && Multipoint) found = MultipointFallback(s, origin, fwd, want, ref bonePos, ref angle, ref used);
            }
            if (!found) return false;

            point = Lead(s, origin, bonePos, _lastShotSpeed);
            return true;
        }

        private static bool FallbackPoint(PlayerState s, Vector3 origin, Vector3 fwd, Bone want, ref Vector3 pos, ref float angle, ref Bone used)
        {
            int at = Array.IndexOf(NearestBones, want);
            if (at < 0) at = 0;
            for (int d = 1; d < NearestBones.Length; d++)
                for (int side = -1; side <= 1; side += 2)
                {
                    int i = at + side * d;
                    if (i < 0 || i >= NearestBones.Length) continue;
                    if (TryBone(s, origin, fwd, NearestBones[i], ref pos, ref angle)) { used = NearestBones[i]; return true; }
                }
            if (!_cfg.FallbackLimbs) return false;
            foreach (var b in LimbBones)
                if (TryBone(s, origin, fwd, b, ref pos, ref angle)) { used = b; return true; }
            return false;
        }

        // Multipoint

        private static readonly Bone[] EdgeOrder = { Bone.Head, Bone.Spine3, Bone.Spine1, Bone.Pelvis };
        private static readonly Bone[,] LimbMids =
        {
            { Bone.LUpperarm, Bone.LForearm }, { Bone.RUpperarm, Bone.RForearm },
            { Bone.LThigh2, Bone.LCalf }, { Bone.RThigh2, Bone.RCalf },
        };
        private static readonly Bone[] Ends = { Bone.LForearm, Bone.RForearm, Bone.LCalf, Bone.RCalf, Bone.LPalm, Bone.RPalm, Bone.LFoot, Bone.RFoot };

        private static bool MultipointFallback(PlayerState s, Vector3 origin, Vector3 fwd, Bone want, ref Vector3 pos, ref float angle, ref Bone used)
        {
            Vector3 p = default;
            if (EdgeOf(s, origin, want, ref p)) { pos = p; used = want; angle = Vector3.Angle(fwd, p - origin); return true; }
            foreach (var b in EdgeOrder)
            {
                if (b == want) continue;
                if (EdgeOf(s, origin, b, ref p)) { pos = p; used = b; angle = Vector3.Angle(fwd, p - origin); return true; }
            }
            for (int i = 0; i < LimbMids.GetLength(0); i++)
            {
                p = (s.BonePos(LimbMids[i, 0]) + s.BonePos(LimbMids[i, 1])) * 0.5f;
                if (Visible(origin, p)) { pos = p; used = LimbMids[i, 0]; angle = Vector3.Angle(fwd, p - origin); return true; }
            }
            foreach (var b in Ends)
            {
                p = s.BonePos(b);
                if (Visible(origin, p)) { pos = p; used = b; angle = Vector3.Angle(fwd, p - origin); return true; }
            }
            return false;
        }

        private static bool EdgeOf(PlayerState s, Vector3 origin, Bone b, ref Vector3 point)
        {
            float side, top;
            switch (b)
            {
                case Bone.Head: side = 0.06f; top = 0.07f; break;
                case Bone.Neck: side = 0.035f; top = 0f; break;
                case Bone.Spine3: side = 0.15f; top = 0.08f; break;
                case Bone.Spine2: case Bone.Spine1: side = 0.13f; top = 0f; break;
                case Bone.Pelvis: side = 0.13f; top = 0f; break;
                default: return false;
            }
            Vector3 c = s.BonePos(b);
            Vector3 d = c - origin;
            if (d.sqrMagnitude < 1e-4f) return false;
            Vector3 right = Vector3.Cross(Vector3.up, d).normalized;
            if (right.sqrMagnitude < 0.5f) right = Vector3.right;
            Vector3 up = Vector3.Cross(d, right).normalized;
            if (Visible(origin, c + right * side)) { point = c + right * side; return true; }
            if (Visible(origin, c - right * side)) { point = c - right * side; return true; }
            if (top > 0f && Visible(origin, c + up * top)) { point = c + up * top; return true; }
            return false;
        }

        private static bool TryBone(PlayerState s, Vector3 origin, Vector3 fwd, Bone b, ref Vector3 pos, ref float angle)
        {
            Vector3 bp = s.BonePos(b);
            if (!Visible(origin, bp)) return false;
            pos = bp; angle = Vector3.Angle(fwd, bp - origin);
            return true;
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

        public static bool Visible(Vector3 from, Vector3 to) => !Physics.Linecast(from, to, GameState.LineOfSightMask);

        private static Vector3 Lead(PlayerState s, Vector3 origin, Vector3 bonePos, float speed)
        {
            if (speed < 1f) return bonePos;
            float t = Vector3.Distance(origin, bonePos) / speed;
            Vector3 p = bonePos;
            if (_cfg.Lead && !Weapons.WeaponFeature.InstantHitOn)
            {
                Vector3 v = Vector3.zero;
                try { v = s.Player.Velocity; } catch { }
                if (v.sqrMagnitude < 400f) p += v * t;
            }
            if (_cfg.Drop) p.y += 0.5f * 9.81f * t * t;
            return p;
        }

        // Aimbot

        private void Steer()
        {
            var me = GameState.Local;
            var mc = me?.MovementContext;
            var cam = GameCamera.Current;
            if (mc == null || cam == null || !_haveAimPoint) return;

            Vector3 want = (_aimPoint - cam.transform.position).normalized;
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

        // Silent aim

        public static float LastSilentShot { get; private set; } = -10f;

        private static void OwnCapsulePostfix(EFT.IObserverToPlayerBridge player, RaycastHit hit, ref bool __result)
        {
            if (__result || player == null || hit.collider == null) return;
            try
            {
                var me = GameState.Local;
                if (me == null || !ReferenceEquals(player.iPlayer, me) || !GameState.CombatAllowed) return;
                var cc = player.CharacterController;
                if (cc != null && hit.collider == cc.GetCollider()) { __result = true; return; }
                var root = me.Transform?.Original;
                if (root != null && hit.collider.transform.IsChildOf(root)) __result = true;
            }
            catch { }
        }

        private static void CreateShotPrefix(EFT.InventoryLogic.Ammo ammo, ref Vector3 origin, ref Vector3 direction, string player,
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
                if (cam == null || (origin - cam.transform.position).sqrMagnitude > 9f) return;

                Vector3 eye = cam.transform.position;
                if (!Visible(origin, SilentBonePos) && Visible(eye, SilentBonePos)) origin = eye;

                Vector3 aim = (SilentPoint - origin).normalized;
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
                LastSilentShot = Time.time;
            }
            catch (Exception ex) { Log.ErrorOnce("aim.silent", ex); }
        }

        // Recoil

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

        // Drawing

        public override void Draw2D()
        {
            FovRadiusPx = 0f;
            if (!GameState.InRaid || !GameState.CombatAllowed || Cameras.FreeCamFeature.Active || !AnyAim) return;
            var cam = GameCamera.Current;
            if (cam == null) return;

            float r = Mathf.Tan(Mathf.Min(_cfg.Fov, 89f) * Mathf.Deg2Rad) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * (Screen.height * 0.5f);
            if (_cfg.ShowFov)
            {
                FovRadiusPx = r;
                Overlay2D.Circle(Overlay2D.Center, r, _cfg.FovColor, _cfg.FovWidth, 0, false);
            }

            if (_cfg.TargetLine && Target != null && _haveAimPoint && GameCamera.WorldToScreen(_aimPoint, out var sp))
                Overlay2D.Line(Overlay2D.Center, sp, _cfg.TargetLineColor, 1.2f, false);
        }

        // Menu

        private static readonly string[] KindNames = { "PMCs", "Scavs", "Bosses", "Raiders", "Cultists", "Players" };
        private static readonly string[] ModeNames = { "Off", "Hold", "Toggle", "Always" };

        public static void DrawSilentAim(Ui ui)
        {
            ui.Tip("Your shots turn onto the target wherever the gun points.\nTargets, bone, visible check and lead: Aim section");
            ui.Toggle("Silent aim", ref _cfg.SilentAim, ref _cfg.SilentAimKey);
        }

        public override void DrawMenu(Ui ui)
        {
            if (GameState.HumansPresent && !GameState.CombatAllowed)
            {
                ui.Warning();
                ui.Tip("Other people are in this raid. Bliss is single-player only, so aim stays off.");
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
            ui.Tip("Removes your gun's recoil completely: no kick, no climb");
            ui.Toggle("No recoil", ref _cfg.NoRecoil, ref _cfg.NoRecoilKey);
            using (ui.Disabled(_cfg.NoRecoil))
            {
                ui.Tip("Partial recoil, for when you want some kick left");
                ui.Slider("Recoil reduction", ref _cfg.RecoilReduction, 0f, 100f, 0, "%");
            }

            ui.Separator();
            ui.Slider("FOV", ref _cfg.Fov, 1f, 60f, 1, "°");
            ui.Toggle("Show FOV circle", ref _cfg.ShowFov);
            using (ui.Disabled(!_cfg.ShowFov)) ui.ColorPicker("FOV color", ref _cfg.FovColor);
            ui.Enum("Bone", ref _cfg.Bone);
            ui.Tip("Aims at the body instead of the bone above");
            ui.Toggle("Body aim", ref _cfg.BodyAim, ref _cfg.BodyAimKey);
            using (ui.Disabled(!_cfg.BodyAim))
            {
                ui.Enum("Body part", ref _cfg.BodyBone);
                ui.Tip("Only against helmets of this class or higher.\n0: always");
                ui.Slider("Only vs. helmet class", ref _cfg.BodyIfHelmet, 0f, 6f, 0, "");
            }
            ui.Enum("Priority", ref _cfg.Priority);
            ui.MultiSelect("Targets", ref _cfg.Targets, KindNames);
            ui.Slider("Max distance", ref _cfg.MaxDistance, 25f, 1000f, 0, "m");
            ui.Tip("Only pick targets you can see (a ray from your eyes to the bone).\nOff: targets behind walls count too");
            ui.Toggle("Visible check", ref _cfg.VisibleOnly);
            using (ui.Disabled(!_cfg.VisibleOnly))
            {
                ui.Tip("If the bone you picked is behind cover, aim at another\nvisible one instead: the nearest torso bone first");
                ui.Toggle("Aim point fallback", ref _cfg.Fallback);
                using (ui.Disabled(!_cfg.Fallback))
                {
                    ui.Tip("After the torso, try arms and legs too");
                    ui.Toggle("Fall back to limbs", ref _cfg.FallbackLimbs);
                }
            }
            ui.Tip("Keep the same target while the aimbot is engaged");
            ui.Toggle("Lock target", ref _cfg.LockTarget);
            ui.Tip("Aim ahead of moving targets and above for bullet drop,\nusing your last shot's muzzle speed");
            ui.Toggle("Lead moving targets", ref _cfg.Lead);
            ui.Toggle("Bullet drop", ref _cfg.Drop);
            ui.Toggle("Target line", ref _cfg.TargetLine);
        }
    }
}
