using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bliss.Core;
using Bliss.Features.Cameras;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Aim
{
    [Phase(9)]
    public sealed class RageFeature : Feature
    {
        public enum ShootMode { Always, Hold }
        public enum YawMode { Off, Static, Jitter, Spin }
        public enum PitchMode { Off, Down, Up, Jitter }

        public sealed class Config
        {
            public bool SilentFovOn = true;
            public float SilentFov = 60f;
            public bool ShowSilentFov = true;
            public Color SilentFovColor = Hex.Parse("#FF6B6B");

            public bool AutoShoot;
            public ShootMode AutoShootMode = ShootMode.Always;
            public KeyCode AutoShootKey = KeyCode.None;
            public bool LethalShot;
            public bool LethalOnly;
            public bool MinDamageOverride;
            public float MinDamage = 50f;
            public bool BodyAimLethal;
            public bool Multipoint = true;

            public bool AntiAim;
            public KeyCode AntiAimKey = KeyCode.None;
            public YawMode Yaw = YawMode.Spin;
            public float YawOffset = 180f;
            public float JitterRange = 90f;
            public float SpinSpeed = 720f;
            public float JitterSpeed = 16f;
            public PitchMode Pitch = PitchMode.Down;
            public bool FaceOnShot = true;

            public bool SuperNoInertia;
            public KeyCode SuperNoInertiaKey = KeyCode.None;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "rage";
        public override object Settings => _cfg;
        public override string MenuCard => "Rage";

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;

        private static float FovDegrees => Mathf.Clamp(_cfg.SilentFov, 1f, 120f) * 1.5f;

        public override void Init()
        {
            AimFeature.SilentFov = () => _cfg.SilentFovOn && Allowed ? FovDegrees : 0f;
            AimFeature.BoneOverride = PickBone;
            AimFeature.SilentFilter = null;

            Patch(AccessTools.Method(typeof(Player), "VisualPass"), nameof(PosePrefix), nameof(PosePostfix));
            CameraOverride.FrameEnded += OnFrameEnded;
            Patch(AccessTools.Method(typeof(JumpPlayerState), "ProcessJumpMovement"), nameof(AirPrefix));
            Patch(AccessTools.Method(typeof(JumpPlayerState), "Enter"), postfix: nameof(JumpEnterPostfix));
            try
            {
                _stateContext = AccessTools.FieldRefAccess<MovementState, MovementContext>("MovementContext");
                _moveDir = AccessTools.FieldRefAccess<JumpPlayerState, Vector2>("_moveDirection");
                _airDir = AccessTools.FieldRefAccess<JumpPlayerState, Vector3>("_initialNormalizedDirection");
                _curMag = AccessTools.FieldRefAccess<JumpPlayerState, float>("_currentMagnitude");
                _initMag = AccessTools.FieldRefAccess<JumpPlayerState, float>("_initialMagnitude");
                _sameDir = AccessTools.Field(typeof(EFTHardSettings), "AIR_CONTROL_SAME_DIR");
                _minSpeed = AccessTools.Field(typeof(EFTHardSettings), "AIR_MIN_SPEED");
            }
            catch (Exception ex) { Log.ErrorOnce("rage.fields", ex); }
        }

        private static void Patch(MethodBase m, string prefix = null, string postfix = null)
        {
            try
            {
                if (m == null) { Log.Error($"Rage: a patch target for {prefix ?? postfix} was not found"); return; }
                Plugin.Harmony.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(RageFeature), prefix) { priority = Priority.First } : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(RageFeature), postfix) { priority = Priority.Last } : null);
            }
            catch (Exception ex) { Log.ErrorOnce("rage.patch." + m?.Name, ex); }
        }

        // Lethal shot

        private struct Lethality
        {
            public float Time;
            public bool Head, Neck, Thorax;
            public float HeadDmg, NeckDmg, ThoraxDmg;

            public Bone Best(out float dmg)
            {
                dmg = HeadDmg; Bone b = Bone.Head;
                if (ThoraxDmg > dmg) { dmg = ThoraxDmg; b = Bone.Spine3; }
                if (NeckDmg > dmg) { dmg = NeckDmg; b = Bone.Neck; }
                return b;
            }
        }

        private static bool MinDamageOn => _cfg.MinDamageOverride;
        private static bool LethalOnlyOn => _cfg.LethalOnly && !_cfg.MinDamageOverride;
        private static readonly Dictionary<Player, Lethality> _lethal = new Dictionary<Player, Lethality>();

        private static Bone? PickBone(PlayerState s)
        {
            bool lethal = _cfg.LethalShot || LethalOnlyOn || MinDamageOn;
            if ((!lethal && !_cfg.BodyAimLethal) || !Allowed || s?.Player == null) return null;
            var l = LethalityOf(s.Player);
            if (_cfg.BodyAimLethal && l.Thorax) return Bone.Spine3;
            if (!lethal) return null;
            if (l.Head) return Bone.Head;
            if (l.Neck) return Bone.Neck;
            if (l.Thorax) return Bone.Spine3;
            if (MinDamageOn)
            {
                var b = l.Best(out float dmg);
                if (dmg >= _cfg.MinDamage) return b;
            }
            return null;
        }

        private static bool Killable(PlayerState s)
        {
            if (s?.Player == null) return false;
            var l = LethalityOf(s.Player);
            if (l.Head || l.Neck || l.Thorax) return true;
            if (!MinDamageOn) return false;
            l.Best(out float dmg);
            return dmg >= _cfg.MinDamage;
        }

        private static bool LethalAt(Player p, Bone b)
        {
            var l = LethalityOf(p);
            float min = MinDamageOn ? _cfg.MinDamage : float.MaxValue;
            switch (b)
            {
                case Bone.Head: return l.Head || l.HeadDmg >= min;
                case Bone.Neck: return l.Neck || l.NeckDmg >= min;
                case Bone.Spine3: case Bone.Spine2: return l.Thorax || l.ThoraxDmg >= min;
                default: return false;
            }
        }

        private static Lethality LethalityOf(Player p)
        {
            float now = Time.time;
            if (_lethal.TryGetValue(p, out var l) && now - l.Time < 0.05f) return l;
            l = new Lethality { Time = now };
            try
            {
                var ammo = CurrentAmmo();
                var hc = p.HealthController;
                if (ammo != null && hc != null && hc.IsAlive)
                {
                    float head = hc.GetBodyPartHealth(EBodyPart.Head, false).Current;
                    float chest = hc.GetBodyPartHealth(EBodyPart.Chest, false).Current;
                    if (!_armor.TryGetValue(p, out var arm) || now - arm.Time > 0.5f)
                    {
                        arm = new ArmorCache { Time = now };
                        Armor(p, out arm.Head, out arm.Neck, out arm.Chest);
                        if (_armor.Count > 64) _armor.Clear();
                        _armor[p] = arm;
                    }
                    ZoneArmor headArmor = arm.Head, neckArmor = arm.Neck, chestArmor = arm.Chest;
                    l.HeadDmg = Damage(ammo, headArmor);
                    l.NeckDmg = Damage(ammo, neckArmor);
                    l.ThoraxDmg = Damage(ammo, chestArmor);
                    l.Head = l.HeadDmg >= head;
                    l.Neck = l.NeckDmg >= head;
                    l.Thorax = l.ThoraxDmg >= chest;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("rage.lethal", ex); }
            if (_lethal.Count > 64) _lethal.Clear();
            _lethal[p] = l;
            return l;
        }

        private static Ammo CurrentAmmo()
        {
            var me = GameState.Local;
            if (!(me?.HandsController is Player.FirearmController fc) || fc.Item == null) return null;
            var w = fc.Item;
            if (w.FirstLoadedChamberSlot?.ContainedItem is Ammo chambered) return chambered;
            return w.GetCurrentMagazine()?.FirstRealAmmo() as Ammo;
        }

        private struct ZoneArmor { public float Resist, Blunt; }
        private struct ArmorCache { public float Time; public ZoneArmor Head, Neck, Chest; }
        private static readonly Dictionary<Player, ArmorCache> _armor = new Dictionary<Player, ArmorCache>();

        private static readonly EBodyPartColliderType[] HeadZones =
            { EBodyPartColliderType.HeadCommon, EBodyPartColliderType.ParietalHead, EBodyPartColliderType.BackHead,
              EBodyPartColliderType.Ears, EBodyPartColliderType.Eyes, EBodyPartColliderType.Jaw };
        private static readonly EBodyPartColliderType[] NeckZones = { EBodyPartColliderType.NeckFront, EBodyPartColliderType.NeckBack };
        private static readonly EBodyPartColliderType[] ChestZones =
            { EBodyPartColliderType.RibcageUp, EBodyPartColliderType.RibcageLow, EBodyPartColliderType.SpineTop, EBodyPartColliderType.SpineDown };
        private const EArmorPlateCollider ChestPlates = EArmorPlateCollider.Plate_Granit_SAPI_chest | EArmorPlateCollider.Plate_Granit_SAPI_back |
            EArmorPlateCollider.Plate_Korund_chest | EArmorPlateCollider.Plate_6B13_back;
        private static readonly EquipmentSlot[] ArmorSlots =
            { EquipmentSlot.Headwear, EquipmentSlot.FaceCover, EquipmentSlot.ArmorVest, EquipmentSlot.TacticalVest };

        private static void Armor(Player p, out ZoneArmor head, out ZoneArmor neck, out ZoneArmor chest)
        {
            head = neck = chest = default;
            var eq = p.Equipment;
            if (eq == null) return;
            foreach (var slot in ArmorSlots)
            {
                var item = eq.GetSlot(slot)?.ContainedItem;
                if (item == null) continue;
                foreach (var it in item.GetAllItems())
                {
                    if (!it.TryGetItemComponent(out ArmorComponent a) || a.ArmorClass <= 0) continue;
                    float resist = Resistance(a);
                    if (resist <= 0f) continue;
                    var zones = a.ArmorColliders;
                    bool h = false, n = false, c = (a.ArmorPlateCollidersMask & ChestPlates) != 0;
                    if (zones != null)
                        foreach (var z in zones)
                        {
                            if (Array.IndexOf(HeadZones, z) >= 0) h = true;
                            else if (Array.IndexOf(NeckZones, z) >= 0) n = true;
                            else if (Array.IndexOf(ChestZones, z) >= 0) c = true;
                        }
                    if (h) Stronger(ref head, resist, a.BluntThroughput);
                    if (n) Stronger(ref neck, resist, a.BluntThroughput);
                    if (c) Stronger(ref chest, resist, a.BluntThroughput);
                }
            }
        }

        private static void Stronger(ref ZoneArmor z, float resist, float blunt)
        {
            if (resist > z.Resist) { z.Resist = resist; z.Blunt = blunt; }
        }

        private static float Resistance(ArmorComponent a)
        {
            float pct = 100f;
            var r = a.Repairable;
            if (r != null && r.MaxDurability > 0.01f) pct = Mathf.Clamp(r.Durability / r.MaxDurability * 100f, 0f, 100f);
            if (r != null && r.Durability <= 0f) return 0f;
            float f = (121f - 5000f / (45f + 2f * pct)) / 100f;
            return a.ArmorClass * 10f * Mathf.Max(0f, f);
        }

        private static float Damage(Ammo ammo, ZoneArmor armor)
        {
            int pellets = Mathf.Max(1, ammo.AmmoTemplate != null ? ammo.AmmoTemplate.ProjectileCount : 1);
            float dmg = ammo.Damage * (pellets > 1 ? pellets * 0.6f : 1f);
            if (armor.Resist <= 0f) return dmg;
            if (ammo.PenetrationPower >= armor.Resist) return dmg * 0.9f;
            return dmg * Mathf.Clamp01(armor.Blunt);
        }

        // Auto shoot

        private static bool _pulled;
        private static bool _pullFrame;

        private static void AutoShoot()
        {
            var me = GameState.Local;
            var fc = me?.HandsController as Player.FirearmController;
            bool want = false;
            if (_cfg.AutoShoot && Allowed && fc != null && !MenuSystem.IsOpen && !Cameras.FreeCamFeature.Active && AimFeature.SilentAimOn &&
                (_cfg.AutoShootMode == ShootMode.Always || (_cfg.AutoShootKey != KeyCode.None && Hotkey.Held(_cfg.AutoShootKey))))
            {
                var target = AimFeature.SilentTarget;
                var cam = GameCamera.Current;
                if (target != null && cam != null && target.HealthController != null && target.HealthController.IsAlive)
                {
                    want = AimFeature.VisibleCheckOn || AimFeature.Visible(cam.transform.position, AimFeature.SilentBonePos);
                    if (want && (LethalOnlyOn || MinDamageOn)) want = LethalAt(target, AimFeature.SilentBone);
                }
            }

            if (!want)
            {
                Release(fc);
                return;
            }

            try
            {
                var mode = fc.Item.SelectedFireMode;
                bool hold = mode == Weapon.EFireMode.fullauto || mode == Weapon.EFireMode.burst;
                if (hold)
                {
                    if (!fc.IsTriggerPressed) fc.SetTriggerPressed(true);
                    _pulled = true;
                }
                else if (_pullFrame)
                {
                    fc.SetTriggerPressed(false);
                    _pullFrame = false;
                }
                else
                {
                    fc.SetTriggerPressed(true);
                    _pulled = _pullFrame = true;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("rage.autoshoot", ex); Release(fc); }
        }

        private static void Release(Player.FirearmController fc)
        {
            if (!_pulled) return;
            _pulled = _pullFrame = false;
            try
            {
                if (fc != null && !Input.GetKey(KeyCode.Mouse0)) fc.SetTriggerPressed(false);
            }
            catch { }
        }

        // Anti aim

        private struct Saved { public Transform T; public Vector3 Pos; public Quaternion Rot; public Vector3 WrittenPos; public Quaternion WrittenRot; }
        private struct Pose { public Transform T; public Vector3 Pos; public Quaternion Rot; }
        private static readonly List<Saved> _saved = new List<Saved>(128);
        private static readonly HashSet<Transform> _savedSet = new HashSet<Transform>();
        private static readonly List<Pose> _pins = new List<Pose>(8);
        private static readonly List<Transform> _skel = new List<Transform>(96);
        private static readonly List<Pose> _still = new List<Pose>(96);
        private static Vector3 _gunRelPos;
        private static Quaternion _gunRelRot = Quaternion.identity;
        private static bool _haveGunRel;
        private static readonly Transform[] _spines = new Transform[3];
        private static Transform _pelvis, _ribcage;
        private static Player _bonesOf;
        private static bool _antiAimOn, _shownThisFrame, _loggedPins;
        private static float _spin, _nextFlip, _yaw, _pitch;
        private static bool _flip;
        private static int _anglesFrame = -1;

        private static void PosePrefix(Player __instance)
        {
            if (_saved.Count == 0 || !ReferenceEquals(__instance, GameState.Local)) return;
            PutBack(false);
        }

        private static void PutBack(bool always)
        {
            for (int i = _saved.Count - 1; i >= 0; i--)
            {
                var s = _saved[i];
                try
                {
                    if (s.T == null) continue;
                    if (always || (s.T.localPosition == s.WrittenPos && s.T.localRotation == s.WrittenRot))
                        s.T.SetLocalPositionAndRotation(s.Pos, s.Rot);
                }
                catch { }
            }
            _saved.Clear();
            _savedSet.Clear();
        }

        private static void PosePostfix(Player __instance)
        {
            if (!ReferenceEquals(__instance, GameState.Local)) return;
            _shownThisFrame = false;
            if (!_antiAimOn || !OwnBody.Showing || !Alive(__instance)) return;
            long t0 = FeatureRegistry.Stamp();
            try { _shownThisFrame = Apply(__instance, true); }
            catch (Exception ex) { Log.ErrorOnce("rage.antiaim", ex); }
            FeatureRegistry.AddCost("rage", t0);
        }

        private static void OnFrameEnded()
        {
            long t0 = FeatureRegistry.Stamp();
            if (_shownThisFrame) { _shownThisFrame = false; PutBack(true); }
            var me = GameState.Local;
            if (_antiAimOn && me != null && _saved.Count == 0 && Alive(me))
            {
                try { Apply(me, false); }
                catch (Exception ex) { Log.ErrorOnce("rage.antiaim.hitbox", ex); }
            }
            FeatureRegistry.AddCost("rage", t0);
        }

        private static float _interactUntil;

        private static bool Interacting(Player me)
        {
            if (me == null) return false;
            try
            {
                var st = me.MovementContext?.CurrentState;
                if (st != null)
                    switch (st.Name)
                    {
                        case EPlayerState.Pickup: case EPlayerState.Loot: case EPlayerState.BreachDoor:
                        case EPlayerState.Open: case EPlayerState.Close: case EPlayerState.Unlock:
                        case EPlayerState.DoorInteraction: case EPlayerState.Approach: case EPlayerState.Plant:
                        case EPlayerState.ClimbOver: case EPlayerState.ClimbUp:
                        case EPlayerState.VaultingFallDown: case EPlayerState.VaultingLanding:
                            _interactUntil = Time.time + 0.4f;
                            break;
                    }
            }
            catch { }
            return Time.time < _interactUntil;
        }

        private static bool Alive(Player p)
        {
            try { return p.HealthController != null && p.HealthController.IsAlive; }
            catch { return false; }
        }

        private static bool Apply(Player me, bool shown)
        {
            Angles(me);
            if (!Bones(me)) return false;
            var bones = me.PlayerBones;

            _pins.Clear();
            Pin(me.CameraPosition);
            Pin(bones.LootRaycastOrigin);
            if (!shown && bones.Upperarms != null) foreach (var t in bones.Upperarms) Pin(t);
            Transform gun = shown ? me.ProceduralWeaponAnimation?.HandsContainer?.WeaponRootAnim : null;
            if (gun != null && gun.IsChildOf(_pelvis)) gun = null;

            foreach (var t in _skel) Save(t);
            foreach (var p in _pins) Save(p.T);
            if (gun != null) Save(gun);

            if (Still(me) || _still.Count != _skel.Count)
            {
                _still.Clear();
                foreach (var t in _skel) _still.Add(new Pose { T = t, Pos = t.localPosition, Rot = t.localRotation });
                var liveGun = me.ProceduralWeaponAnimation?.HandsContainer?.WeaponRootAnim;
                _haveGunRel = liveGun != null && _ribcage != null && !liveGun.IsChildOf(_pelvis);
                if (_haveGunRel)
                {
                    _gunRelPos = _ribcage.InverseTransformPoint(liveGun.position);
                    _gunRelRot = Quaternion.Inverse(_ribcage.rotation) * liveGun.rotation;
                }
            }
            else
                foreach (var p in _still)
                    if (p.T != null && !Kept(p.T)) p.T.SetLocalPositionAndRotation(p.Pos, p.Rot);

            Quaternion turn = Quaternion.AngleAxis(_yaw, Vector3.up);
            if (Mathf.Abs(_yaw) > 0.01f) _pelvis.rotation = turn * _pelvis.rotation;
            if (Mathf.Abs(_pitch) > 0.01f)
            {
                Vector3 right = turn * me.Transform.right;
                right.y = 0f;
                if (right.sqrMagnitude > 1e-4f)
                {
                    var bend = Quaternion.AngleAxis(_pitch / 3f, right.normalized);
                    foreach (var t in _spines) if (t != null) t.rotation = bend * t.rotation;
                }
            }

            foreach (var p in _pins) p.T.SetPositionAndRotation(p.Pos, p.Rot);

            if (gun != null && _ribcage != null && _haveGunRel)
                gun.SetPositionAndRotation(_ribcage.TransformPoint(_gunRelPos), _ribcage.rotation * _gunRelRot);

            for (int i = 0; i < _saved.Count; i++)
            {
                var s = _saved[i];
                if (s.T == null) continue;
                s.WrittenPos = s.T.localPosition; s.WrittenRot = s.T.localRotation;
                _saved[i] = s;
            }
            if (!_loggedPins) { _loggedPins = true; LogPins(me); }
            return true;
        }

        private static bool Still(Player me)
        {
            try
            {
                var mc = me.MovementContext;
                Vector3 v = me.Velocity; v.y = 0f;
                return mc != null && mc.IsGrounded && v.sqrMagnitude < 0.04f && Mathf.Abs(mc.Pitch) < 12f && Mathf.Abs(mc.SmoothedTilt) < 0.5f;
            }
            catch { return false; }
        }

        private static bool Kept(Transform t)
        {
            foreach (var p in _pins) if (t.IsChildOf(p.T)) return true;
            return false;
        }

        private static bool Bones(Player me)
        {
            if (_bonesOf == me && _pelvis != null) return true;
            _bonesOf = me; _skel.Clear(); _still.Clear(); _haveGunRel = false;
            var bones = me.PlayerBones;
            _pelvis = bones?.Pelvis?.Original;
            if (_pelvis == null) return false;
            _ribcage = bones.Ribcage?.Original;
            _spines[0] = _pelvis.Find("Base HumanSpine1");
            _spines[1] = _spines[0] != null ? _spines[0].Find("Base HumanSpine2") : null;
            _spines[2] = _spines[1] != null ? _spines[1].Find("Base HumanSpine3") : null;
            foreach (var t in _pelvis.GetComponentsInChildren<Transform>(true))
                if (t == _pelvis || t.name.StartsWith("Base Human", StringComparison.Ordinal)) _skel.Add(t);
            return true;
        }

        private static void LogPins(Player me)
        {
            string Path(Transform t)
            {
                string p = "";
                for (int i = 0; t != null && i < 24; i++, t = t.parent) p = "/" + t.name + p;
                return p;
            }
            var sb = new System.Text.StringBuilder("Anti-aim: pelvis ").Append(Path(_pelvis))
                .Append(", spine bones ").Append(_spines.Count(t => t != null)).Append(", frozen bones ").Append(_skel.Count).Append("; kept:");
            foreach (var p in _pins) sb.Append(' ').Append(p.T.name).Append(';');
            sb.Append(" camera anchor ").Append(me.CameraPosition != null ? Path(me.CameraPosition) : "none");
            Log.Info(sb.ToString());
        }

        private static void Pin(Transform t)
        {
            if (t == null || _pelvis == null || !t.IsChildOf(_pelvis)) return;
            foreach (var p in _pins) if (p.T == t || t.IsChildOf(p.T)) return;
            _pins.Add(new Pose { T = t, Pos = t.position, Rot = t.rotation });
        }

        private static void Save(Transform t)
        {
            if (t == null || !_savedSet.Add(t)) return;
            _saved.Add(new Saved { T = t, Pos = t.localPosition, Rot = t.localRotation });
        }

        private static void Angles(Player me)
        {
            if (_anglesFrame == Time.frameCount) return;
            _anglesFrame = Time.frameCount;

            var target = AimFeature.SilentTarget;
            if (target != null && (_pulled || Time.time - AimFeature.LastSilentShot < 0.3f))
            {
                try
                {
                    Vector3 fwd = me.Transform.forward, to = target.Transform.position - me.Transform.position;
                    fwd.y = 0f; to.y = 0f;
                    if (fwd.sqrMagnitude > 1e-4f && to.sqrMagnitude > 1e-4f)
                    {
                        _yaw = Vector3.SignedAngle(fwd, to, Vector3.up);
                        _pitch = 0f;
                        return;
                    }
                }
                catch { }
            }

            float now = Time.time;
            if (now >= _nextFlip) { _flip = !_flip; _nextFlip = now + 1f / Mathf.Clamp(_cfg.JitterSpeed, 1f, 60f); }
            switch (_cfg.Yaw)
            {
                case YawMode.Static: _yaw = _cfg.YawOffset; break;
                case YawMode.Jitter: _yaw = _cfg.YawOffset + (_flip ? 0.5f : -0.5f) * _cfg.JitterRange; break;
                case YawMode.Spin:
                    _spin = Mathf.Repeat(_spin + _cfg.SpinSpeed * Time.deltaTime, 360f);
                    _yaw = _spin;
                    break;
                default: _yaw = 0f; break;
            }
            switch (_cfg.Pitch)
            {
                case PitchMode.Down: _pitch = 80f; break;
                case PitchMode.Up: _pitch = -60f; break;
                case PitchMode.Jitter: _pitch = _flip ? 80f : -60f; break;
                default: _pitch = 0f; break;
            }
        }

        // Super no inertia

        private static AccessTools.FieldRef<MovementState, MovementContext> _stateContext;
        private static AccessTools.FieldRef<JumpPlayerState, Vector2> _moveDir;
        private static AccessTools.FieldRef<JumpPlayerState, Vector3> _airDir;
        private static AccessTools.FieldRef<JumpPlayerState, float> _curMag, _initMag;
        private static FieldInfo _sameDir, _minSpeed;
        private static bool _airOn;
        private static float _airSpeed;

        private static bool MyJump(JumpPlayerState st) =>
            _stateContext != null && ReferenceEquals(GameState.Local?.MovementContext, _stateContext(st));

        private static float Hard(FieldInfo f, float fallback)
        {
            try { return f != null && EFTHardSettings.Instance != null ? (float)f.GetValue(EFTHardSettings.Instance) : fallback; }
            catch { return fallback; }
        }

        private static void JumpEnterPostfix(JumpPlayerState __instance)
        {
            if (!_airOn || _initMag == null) return;
            try { if (MyJump(__instance)) _airSpeed = Mathf.Max(_initMag(__instance), Hard(_minSpeed, 0.5f)); }
            catch (Exception ex) { Log.ErrorOnce("rage.air.enter", ex); }
        }

        private static void AirPrefix(JumpPlayerState __instance)
        {
            if (!_airOn || _moveDir == null || _airSpeed <= 0f) return;
            try
            {
                if (!MyJump(__instance)) return;
                var mc = _stateContext(__instance);
                float same = Mathf.Max(0.01f, Hard(_sameDir, 1f));
                _initMag(__instance) = _airSpeed;
                Vector2 keys = _moveDir(__instance);
                if (keys.sqrMagnitude < 0.01f) return;
                Vector3 dir = mc.TransformRotation * new Vector3(keys.x, 0f, keys.y);
                dir.y = 0f;
                if (dir.sqrMagnitude < 1e-4f) return;
                _airDir(__instance) = dir.normalized;
                _curMag(__instance) = _airSpeed;
                _initMag(__instance) = _airSpeed / same;
            }
            catch (Exception ex) { Log.ErrorOnce("rage.air", ex); }
        }

        // Frame

        public override void Update()
        {
            if (Hotkey.Down(_cfg.AntiAimKey))
            {
                _cfg.AntiAim = !_cfg.AntiAim; MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.AntiAim ? "Anti-aim on" : "Anti-aim off");
            }
            if (Hotkey.Down(_cfg.SuperNoInertiaKey))
            {
                _cfg.SuperNoInertia = !_cfg.SuperNoInertia; MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.SuperNoInertia ? "Super no inertia on" : "Super no inertia off");
            }
            _antiAimOn = _cfg.AntiAim && Allowed && (_cfg.Yaw != YawMode.Off || _cfg.Pitch != PitchMode.Off) && !Interacting(GameState.Local);
            _airOn = _cfg.SuperNoInertia && Allowed;
            AimFeature.SilentFilter = (LethalOnlyOn || MinDamageOn) && Allowed ? Killable : (Func<PlayerState, bool>)null;
            AimFeature.Multipoint = _cfg.Multipoint && Allowed;
            if (!GameState.InRaid) { _lethal.Clear(); _armor.Clear(); _loggedPins = false; _pelvis = _ribcage = null; _bonesOf = null; _saved.Clear(); _savedSet.Clear(); _skel.Clear(); _still.Clear(); _haveGunRel = false; }
            else if (!_antiAimOn && _saved.Count > 0) PutBack(false);

            try { AutoShoot(); }
            catch (Exception ex) { Log.ErrorOnce("rage.update", ex); }
        }

        public override void Draw2D()
        {
            if (!_cfg.SilentFovOn || !_cfg.ShowSilentFov || !Allowed || !AimFeature.SilentAimOn || Cameras.FreeCamFeature.Active) return;
            var cam = GameCamera.Current;
            float deg = FovDegrees;
            if (cam == null || deg >= 85f) return;
            float r = Mathf.Tan(deg * Mathf.Deg2Rad) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * (Screen.height * 0.5f);
            if (r > Screen.height * 1.5f) return;
            Overlay2D.Circle(Overlay2D.Center, r, _cfg.SilentFovColor, 1.2f, 0, false);
        }

        public override void ListActive(List<string> into)
        {
            if (!Allowed) return;
            if (_cfg.SilentFovOn && AimFeature.SilentAimOn) into.Add(_cfg.SilentFov >= 119.5f ? "silent fov 360" : "silent fov " + Mathf.RoundToInt(FovDegrees * 2f));
            if (_cfg.AutoShoot) into.Add("auto shoot");
            if (_cfg.LethalShot) into.Add("lethal shot");
            if (LethalOnlyOn) into.Add("lethal only");
            if (MinDamageOn) into.Add("min damage " + Mathf.RoundToInt(_cfg.MinDamage));
            if (_cfg.Multipoint && AimFeature.SilentAimOn) into.Add("multipoint");
            if (_cfg.BodyAimLethal) into.Add("lethal body aim");
            if (_antiAimOn) into.Add("anti-aim");
            if (_cfg.SuperNoInertia) into.Add("super no inertia");
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            if (GameState.HumansPresent && !GameState.CombatAllowed)
            {
                ui.Warning();
                ui.Tip("Other people are in this raid. Bliss is single-player only, so rage stays off.");
                ui.Label("Paused: other players present");
            }
            AimFeature.DrawSilentAim(ui);
            ui.Tip("Silent aim picks targets inside a wider FOV of its own\n(the aimbot keeps the Aim section's). 120 = all around you");
            ui.Toggle("Silent aim FOV", ref _cfg.SilentFovOn);
            using (ui.Disabled(!_cfg.SilentFovOn))
            {
                ui.Slider("Silent FOV", ref _cfg.SilentFov, 1f, 120f, 0, "");
                ui.Toggle("Show silent FOV circle", ref _cfg.ShowSilentFov);
                using (ui.Disabled(!_cfg.ShowSilentFov)) ui.ColorPicker("Silent FOV color", ref _cfg.SilentFovColor);
            }

            ui.Separator();
            ui.Tip("Fires whenever silent aim has a target in sight.\nSingle/semi are pulled again as fast as the gun allows");
            ui.Toggle("Auto shoot", ref _cfg.AutoShoot);
            using (ui.Disabled(!_cfg.AutoShoot))
            {
                ui.Enum("Auto shoot mode", ref _cfg.AutoShootMode);
                using (ui.Disabled(_cfg.AutoShootMode != ShootMode.Hold)) ui.Keybind("Auto shoot key", ref _cfg.AutoShootKey);
            }
            ui.Tip("Aims at the head, neck or thorax where this round kills\n(damage vs. armor and health left), when there is one");
            ui.Toggle("Lethal shot", ref _cfg.LethalShot);
            using (ui.Disabled(_cfg.MinDamageOverride))
            {
                ui.Tip(_cfg.MinDamageOverride ? "Off while Min damage override is on"
                    : "Silent aim only takes players this round can kill,\nand auto shoot only fires when the shot kills.\nArmored bosses and guards are left alone until hurt");
                ui.Toggle("Lethal only", ref _cfg.LethalOnly);
            }
            ui.Tip("Silent aim only takes players this round kills or hurts by\nat least the amount below (after armor), aimed at a kill if there\nis one, else where it hurts most; auto shoot only fires on those.\nFor armored bosses and guards. Lethal only is off while this is on");
            ui.Toggle("Min damage override", ref _cfg.MinDamageOverride);
            using (ui.Disabled(!_cfg.MinDamageOverride)) ui.Slider("Min damage", ref _cfg.MinDamage, 1f, 150f, 0, " HP");
            ui.Tip("When a thorax hit kills, aim at the thorax\n(a bigger target than the head)");
            ui.Toggle("Body aim when lethal", ref _cfg.BodyAimLethal);
            ui.Tip("When every bone is blocked, tries points around them:\nhead and shoulder edges, arms, legs, hands, feet.\nHits targets with only a sliver showing (needs the visible check)");
            ui.Toggle("Multipoint", ref _cfg.Multipoint);

            ui.Separator();
            ui.Tip("Turns your body and its hitboxes away from where you look;\nyour body holds a still pose. Your view and aim stay. Shown in\nthird person; in first person only the hitboxes turn");
            ui.Toggle("Anti-aim", ref _cfg.AntiAim, ref _cfg.AntiAimKey);
            using (ui.Disabled(!_cfg.AntiAim))
            {
                ui.Enum("Yaw", ref _cfg.Yaw);
                using (ui.Disabled(_cfg.Yaw == YawMode.Off || _cfg.Yaw == YawMode.Spin)) ui.Slider("Yaw offset", ref _cfg.YawOffset, -180f, 180f, 0, "°");
                using (ui.Disabled(_cfg.Yaw != YawMode.Jitter)) ui.Slider("Jitter range", ref _cfg.JitterRange, 0f, 180f, 0, "°");
                using (ui.Disabled(_cfg.Yaw != YawMode.Spin)) ui.Slider("Spin speed", ref _cfg.SpinSpeed, 60f, 3600f, 0, "°/s");
                ui.Enum("Pitch", ref _cfg.Pitch);
                ui.Tip("How often jitter (yaw or pitch) switches sides");
                using (ui.Disabled(_cfg.Yaw != YawMode.Jitter && _cfg.Pitch != PitchMode.Jitter)) ui.Slider("Jitter speed", ref _cfg.JitterSpeed, 1f, 60f, 0, "/s");
            }

            ui.Separator();
            ui.Tip("In a jump, the way you press is the way you go at once,\nat the jump's speed (bhop control)");
            ui.Toggle("Super no inertia", ref _cfg.SuperNoInertia, ref _cfg.SuperNoInertiaKey);
        }
    }
}
