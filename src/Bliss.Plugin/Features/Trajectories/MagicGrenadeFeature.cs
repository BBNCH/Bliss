using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Trajectories
{
    [Phase(8)]
    public sealed class MagicGrenadeFeature : Feature
    {
        [Flags] public enum Kinds { Pmc = 1, Scav = 2, Boss = 4, Raider = 8, Cultist = 16, Players = 32 }

        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public int Targets = (int)(Kinds.Pmc | Kinds.Scav | Kinds.Boss | Kinds.Raider | Kinds.Cultist | Kinds.Players);
            public float Fov = 25f;
            public float MaxDistance = 60f;
            public bool VisibleOnly;
            public bool Lead = true;
            public bool Track = true;
            public bool Fragments = true;
            public float TrackStrength = 60f;
            public float MinAngle = 5f;
            public float MaxAngle = 70f;
            public bool ShowArc = true;
            public Color ArcColor = Hex.Parse("#A66FFE");
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "magicgrenade";
        public override object Settings => _cfg;
        public override string MenuCard => "Grenade";
        public override int MenuOrder => 10;

        public static bool Overriding { get; private set; }
        public static Player Target { get; private set; }

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed && !Cameras.FreeCamFeature.Active;

        private const float MaxSpeed = 60f;
        private const float AngleStep = 3f;

        // Setup

        public override void Init()
        {
            try
            {
                var hc = typeof(Player.BaseGrenadeHandsController);
                var m = AccessTools.Method(hc, "ThrowGrenade",
                    new[] { typeof(float), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(bool) });
                if (m == null) Log.Error("Magic grenade: BaseGrenadeHandsController.ThrowGrenade not found");
                else Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(MagicGrenadeFeature), nameof(ThrowPrefix)) { priority = Priority.Low });

                var shot = AccessTools.Method(typeof(EFT.Ballistics.BallisticsCalculator), "CreateShot");
                if (shot == null) Log.Error("Magic grenade: BallisticsCalculator.CreateShot not found");
                else Plugin.Harmony.Patch(shot, prefix: new HarmonyMethod(typeof(MagicGrenadeFeature), nameof(FragmentPrefix)));

                var create = AccessTools.Method(hc, "CreateAndRegisterGrenade");
                if (create == null) Log.Error("Magic grenade: BaseGrenadeHandsController.CreateAndRegisterGrenade not found");
                else Plugin.Harmony.Patch(create, postfix: new HarmonyMethod(typeof(MagicGrenadeFeature), nameof(CreatedPostfix)));
            }
            catch (Exception ex) { Log.ErrorOnce("magicgrenade.patch", ex); }
        }

        // Target

        private PlayerState _target;

        public override void Update()
        {
            if (Hotkey.Down(_cfg.Key))
            {
                _cfg.Enabled = !_cfg.Enabled;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.Enabled ? "Magic grenade on" : "Magic grenade off");
            }

            var held = GameState.Local?.HandsController as Player.BaseGrenadeHandsController;
            try
            {
                if (_cfg.Enabled && Allowed && held != null)
                {
                    var fresh = Pick(_cfg.Fov);
                    bool keep = _target != null && ReferenceEquals(held, _heldBy) && Alive(_target.Player) &&
                                _target.Distance <= _cfg.MaxDistance && Contains(_target) && InFov(_target, Mathf.Min(90f, _cfg.Fov * 3f));
                    _target = fresh ?? (keep ? _target : null);
                }
                else _target = null;
            }
            catch (Exception ex) { Log.ErrorOnce("magicgrenade.pick", ex); }
            _heldBy = held;
            Target = _target?.Player;
            if (_target == null) { Overriding = false; _solved = false; }

            try { Steer(); } catch (Exception ex) { Log.ErrorOnce("magicgrenade.steer", ex); _guided.Clear(); }
        }

        private Player.BaseGrenadeHandsController _heldBy;

        private static PlayerState Pick(float fov)
        {
            var cam = GameCamera.Current;
            if (cam == null) return null;
            Vector3 origin = cam.transform.position, fwd = cam.transform.forward;
            PlayerState best = null;
            float bestAngle = float.MaxValue;
            foreach (var s in GameState.Players)
            {
                if (s.Player == null || s.Distance > _cfg.MaxDistance || !Wanted(s.Kind)) continue;
                if (_cfg.VisibleOnly && !s.Visible) continue;
                float a = Vector3.Angle(fwd, s.BonePos(Bone.Spine3) - origin);
                if (a > fov || a >= bestAngle) continue;
                bestAngle = a;
                best = s;
            }
            return best;
        }

        private static bool Contains(PlayerState s)
        {
            foreach (var p in GameState.Players) if (ReferenceEquals(p, s)) return true;
            return false;
        }

        private static bool InFov(PlayerState s, float fov)
        {
            var cam = GameCamera.Current;
            return cam != null && Vector3.Angle(cam.transform.forward, s.BonePos(Bone.Spine3) - cam.transform.position) <= fov;
        }

        private static bool Wanted(PlayerKind k)
        {
            Kinds bit;
            switch (k)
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

        private static bool Alive(Player p)
        {
            try { return p != null && p.HealthController != null && p.HealthController.IsAlive; }
            catch { return false; }
        }

        private static Vector3 AimPoint(Player p, float flightTime)
        {
            Vector3 at = p.Transform.position + Vector3.up * 0.15f;
            if (!_cfg.Lead || flightTime <= 0f) return at;
            Vector3 v = Vector3.zero;
            try { v = p.Velocity; } catch { }
            v.y = 0f;
            if (v.sqrMagnitude > 100f) v = v.normalized * 10f;
            return at + v * Mathf.Min(flightTime, 4f);
        }

        // Arcs

        private struct Arc
        {
            public Vector3 Velocity, Aim;
            public float Angle, Time;
            public bool Clear;
        }

        private static bool ArcFor(Vector3 from, Player target, float drag, Transform ignore, float prefer, out Arc arc)
        {
            arc = default;
            Transform tgt = target.Transform.Original;
            Vector3 aim = AimPoint(target, 0f);
            float t0 = 0f;
            if (_cfg.Lead)
            {
                if (TryAngles(from, aim, drag, ignore, tgt, prefer, false, out var first)) t0 = first.Time;
                aim = AimPoint(target, t0);
            }
            return TryAngles(from, aim, drag, ignore, tgt, prefer, true, out arc);
        }

        private static bool TryAngles(Vector3 from, Vector3 aim, float drag, Transform ignore, Transform target, float prefer,
            bool checkWalls, out Arc arc)
        {
            arc = default;
            Vector3 d = aim - from;
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            float x = flat.magnitude;
            if (x < 0.3f) return false;
            Vector3 h = flat / x;
            float elev = Mathf.Atan2(d.y, x) * Mathf.Rad2Deg;
            float lo = Mathf.Clamp(Mathf.Max(_cfg.MinAngle, elev + 3f), -30f, 85f);
            float hi = Mathf.Clamp(Mathf.Max(_cfg.MaxAngle, lo), lo, 85f);

            if (prefer >= lo && prefer <= hi && Try(prefer, out arc)) return true;
            bool any = false;
            Arc lob = default;
            for (float a = lo; a <= hi + 0.01f; a += AngleStep)
            {
                if (!SpeedFor(x, d.y, a, drag, out float speed, out float time)) continue;
                var cand = Make(a, speed, time);
                if (!checkWalls) { arc = cand; return true; }
                cand.Clear = Clear(from, h, a, speed, x, drag, ignore, target);
                if (cand.Clear) { arc = cand; return true; }
                lob = cand;
                any = true;
            }
            arc = lob;
            return any;

            bool Try(float a, out Arc result)
            {
                result = default;
                if (!SpeedFor(x, d.y, a, drag, out float speed, out float time)) return false;
                result = Make(a, speed, time);
                result.Clear = !checkWalls || Clear(from, h, a, speed, x, drag, ignore, target);
                return result.Clear;
            }

            Arc Make(float a, float speed, float time)
            {
                float r = a * Mathf.Deg2Rad;
                return new Arc { Velocity = (h * Mathf.Cos(r) + Vector3.up * Mathf.Sin(r)) * speed, Aim = aim, Angle = a, Time = time };
            }
        }

        private static bool SpeedFor(float x, float y, float angleDeg, float drag, out float speed, out float time)
        {
            speed = 0f; time = 0f;
            float r = angleDeg * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(r), Mathf.Sin(r));
            if (!HeightAt(dir * MaxSpeed, x, drag, out float yMax, out _) || yMax < y) return false;
            float lo = 0.3f, hi = MaxSpeed;
            for (int i = 0; i < 20; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (HeightAt(dir * mid, x, drag, out float ym, out _) && ym >= y) hi = mid; else lo = mid;
            }
            speed = hi;
            HeightAt(dir * speed, x, drag, out _, out time);
            return true;
        }

        private static float Dt => Mathf.Clamp(Time.fixedDeltaTime, 0.005f, 0.05f);

        private static bool HeightAt(Vector2 v, float x, float drag, out float y, out float time)
        {
            float dt = Dt;
            float g = Physics.gravity.y;
            Vector2 p = Vector2.zero;
            time = 0f;
            for (int i = 0; i < 1500; i++)
            {
                v.y += g * dt;
                v *= Mathf.Max(0f, 1f - drag * dt);
                Vector2 np = p + v * dt;
                time += dt;
                if (np.x >= x)
                {
                    float f = (x - p.x) / Mathf.Max(1e-6f, np.x - p.x);
                    y = Mathf.Lerp(p.y, np.y, f);
                    time -= dt * (1f - f);
                    return true;
                }
                if (v.x < 0.05f || np.y < -300f) break;
                p = np;
            }
            y = float.NegativeInfinity;
            return false;
        }

        private static readonly RaycastHit[] _hits = new RaycastHit[16];

        private static bool Clear(Vector3 from, Vector3 h, float angleDeg, float speed, float x, float drag, Transform ignore, Transform target)
        {
            float dt = Dt, g = Physics.gravity.y;
            float r = angleDeg * Mathf.Deg2Rad;
            Vector2 v = new Vector2(Mathf.Cos(r), Mathf.Sin(r)) * speed;
            Vector2 p = Vector2.zero, last = Vector2.zero;
            float stop = Mathf.Max(0f, x - 1f);
            int mask = GrenadeSim.Mask;
            for (int i = 1; i < 1500; i++)
            {
                v.y += g * dt;
                v *= Mathf.Max(0f, 1f - drag * dt);
                p += v * dt;
                bool end = p.x >= stop;
                if (end || i % 4 == 0)
                {
                    if (end && p.x > stop) p = Vector2.Lerp(last, p, (stop - last.x) / Mathf.Max(1e-6f, p.x - last.x));
                    Vector3 a = from + h * last.x + Vector3.up * last.y;
                    Vector3 b = from + h * p.x + Vector3.up * p.y;
                    if (Blocked(a, b, mask, ignore, target)) return false;
                    last = p;
                }
                if (end) return true;
                if (p.y < -300f) return false;
            }
            return false;
        }

        private static bool Blocked(Vector3 a, Vector3 b, int mask, Transform ignore, Transform target)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            if (len < 1e-4f) return false;
            int n = Physics.SphereCastNonAlloc(a, 0.04f, d / len, _hits, len, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = _hits[i].collider;
                if (c == null || _hits[i].distance <= 0f) continue;
                var t = c.transform;
                if ((ignore != null && t.IsChildOf(ignore)) || (target != null && t.IsChildOf(target))) continue;
                return true;
            }
            return false;
        }

        // The throw

        private static Player _pendingTarget;
        private static float _pendingTime = -10f, _pendingFlight;

        private static void ThrowPrefix(Player.BaseGrenadeHandsController __instance, Vector3 position, ref Vector3 force)
        {
            try
            {
                var me = GameState.Local;
                if (!_cfg.Enabled || !Allowed || me == null || !ReferenceEquals(me.HandsController, __instance)) return;
                var target = Target;
                var item = __instance.Item;
                if (item == null) return;
                if (target == null) { Log.Info($"Magic grenade: no target (no enemy within {_cfg.Fov:F0}° of your crosshair)"); return; }
                var body = GrenadeFeature.HeldBody(__instance, item);
                if (!ArcFor(position, target, body.Drag, me.Transform.Original, -999f, out var arc)) return;
                force = arc.Velocity * body.Mass;
                _pendingTarget = target;
                _pendingTime = Time.time;
                _pendingFlight = arc.Time;
                Log.Info($"Magic grenade: {target.Profile?.Nickname} at {Vector3.Distance(position, arc.Aim):F1} m, " +
                         $"angle {arc.Angle:F0}°, speed {arc.Velocity.magnitude:F1} m/s, flight {arc.Time:F2} s, " +
                         (arc.Clear ? "clear" : "no clear arc (lobbed)"));
            }
            catch (Exception ex) { Log.ErrorOnce("magicgrenade.throw", ex); }
        }

        // Tracking in flight

        private sealed class Guided
        {
            public Throwable Grenade;
            public ThrowWeap Item;
            public Player Target;
            public float Spawn, Fuse;
            public float Arrive;
            public bool HaveLast;
            public Vector3 LastSet;
            public float LastTime;
            public bool Landed;
            public int Replans;
        }

        private static readonly List<Guided> _guided = new List<Guided>();

        private static void CreatedPostfix(Player.BaseGrenadeHandsController __instance, EFT.Grenade __result)
        {
            try
            {
                if (__result == null || _pendingTarget == null || Time.time - _pendingTime > 1f) return;
                if (!ReferenceEquals(GameState.Local?.HandsController, __instance)) return;
                ThrowWeap item = null;
                try { item = __result.WeaponSource; } catch { }
                if (item == null) item = __instance.Item;
                float fuse = 3.5f;
                try { if (item != null) fuse = Mathf.Max(0.1f, item.GetExplDelay); } catch { }
                _guided.Add(new Guided
                {
                    Grenade = __result, Item = item, Target = _pendingTarget, Spawn = Time.time, Fuse = fuse,
                    Arrive = Time.time + Mathf.Max(0.2f, _pendingFlight),
                });
                _pendingTarget = null;
            }
            catch (Exception ex) { Log.ErrorOnce("magicgrenade.created", ex); }
        }

        private static void Steer()
        {
            if (_guided.Count == 0) return;
            var me = GameState.Local;
            float now = Time.time;
            Vector3 g = Physics.gravity;
            for (int i = _guided.Count - 1; i >= 0; i--)
            {
                var gd = _guided[i];
                if (me == null || !Alive(gd.Target) || now - gd.Spawn > gd.Fuse + 3f) { _guided.RemoveAt(i); continue; }
                if (gd.Grenade == null || !_cfg.Enabled || !_cfg.Track || !Allowed) continue;
                if (now - gd.Spawn < 0.1f) continue;
                var rb = GrenadeFeature.BodyOf(gd.Grenade);
                if (rb == null || rb.isKinematic) continue;

                Vector3 pos = rb.position, vel = rb.velocity;
                float rem = gd.Arrive - now;
                Vector3 aim = AimPoint(gd.Target, Mathf.Max(0f, rem));
                Vector3 off = aim - pos;
                float flat = new Vector2(off.x, off.z).magnitude;
                bool there = flat < 1.2f && off.y > -2.5f && off.y < 1f;

                bool bounced = gd.HaveLast && (vel - (gd.LastSet + g * (now - gd.LastTime))).sqrMagnitude > 16f;
                gd.HaveLast = false;

                if (gd.Landed)
                {
                    if (flat < 2.5f) continue;
                    gd.Landed = false;
                    Replan(gd, pos, rb.drag, me);
                }
                else if (rem <= 0.12f)
                {
                    if (there) { gd.Landed = true; continue; }
                    Replan(gd, pos, rb.drag, me);
                }
                else if (bounced)
                {
                    if (there) { gd.Landed = true; continue; }
                    Replan(gd, pos, rb.drag, me);
                }

                rem = Mathf.Max(0.15f, gd.Arrive - now);
                aim = AimPoint(gd.Target, rem);
                Vector3 want = (aim - pos) / rem - 0.5f * g * rem;
                want *= 1f + 0.5f * rb.drag * rem;
                if (want.sqrMagnitude > MaxSpeed * MaxSpeed) want = want.normalized * MaxSpeed;

                float k = 1f - Mathf.Exp(-Mathf.Lerp(2f, 30f, Mathf.Clamp01(_cfg.TrackStrength / 100f)) * Time.deltaTime);
                rb.velocity = Vector3.Lerp(vel, want, k);
                gd.LastSet = rb.velocity;
                gd.LastTime = now;
                gd.HaveLast = true;
            }
        }

        private static void Replan(Guided gd, Vector3 pos, float drag, Player me)
        {
            gd.Replans++;
            float now = Time.time;
            if (ArcFor(pos, gd.Target, drag, me.Transform.Original, -999f, out var arc))
            {
                gd.Arrive = now + Mathf.Max(0.25f, arc.Time);
                return;
            }
            float dy = AimPoint(gd.Target, 0f).y - pos.y;
            gd.Arrive = now + (dy < 0f ? Mathf.Max(0.25f, Mathf.Sqrt(2f * -dy / -Physics.gravity.y)) : 0.6f);
        }

        // Fragments

        private static readonly Bone[] FragmentBones =
            { Bone.Head, Bone.Neck, Bone.Spine3, Bone.Spine2, Bone.Spine1, Bone.Pelvis, Bone.LThigh1, Bone.RThigh1 };
        private static int _fragment;

        private static void FragmentPrefix(Vector3 origin, ref Vector3 direction, string player, Item weapon)
        {
            try
            {
                if (!_cfg.Enabled || !_cfg.Fragments || !Allowed || _guided.Count == 0) return;
                if (!(weapon is ThrowWeap tw)) return;
                Guided gd = null;
                foreach (var x in _guided) if (ReferenceEquals(x.Item, tw)) { gd = x; break; }
                if (gd == null || !Alive(gd.Target)) return;

                PlayerState st = null;
                foreach (var s in GameState.Players) if (ReferenceEquals(s.Player, gd.Target)) { st = s; break; }
                Vector3 to = st != null
                    ? st.BonePos(FragmentBones[_fragment++ % FragmentBones.Length])
                    : gd.Target.Transform.position + Vector3.up * 1.2f;
                Vector3 d = to - origin;
                if (d.sqrMagnitude > 1e-4f) direction = d.normalized;
            }
            catch (Exception ex) { Log.ErrorOnce("magicgrenade.fragments", ex); }
        }

        // Drawing

        private Arc _preview;
        private readonly GrenadeSim.Result _previewPath = new GrenadeSim.Result();
        private float _nextSolve, _previewAngle = -999f;
        private bool _solved;
        private readonly List<Vector3> _scratch = new List<Vector3>(256);

        public override void Draw2D()
        {
            if (_target == null || !_cfg.Enabled || !Allowed) { Overriding = false; return; }
            try
            {
                var me = GameState.Local;
                var hc = me?.HandsController as Player.BaseGrenadeHandsController;
                var cam = GameCamera.Current;
                var item = hc?.Item;
                if (hc == null || cam == null || item == null) { Overriding = false; return; }

                if (Time.unscaledTime >= _nextSolve)
                {
                    _nextSolve = Time.unscaledTime + 0.06f;
                    bool low = hc is Player.GrenadeHandsController g && g.WaitingForLowThrow;
                    GrenadeFeature.ReleasePose(cam, low, out Vector3 pos, out _);
                    var body = GrenadeFeature.HeldBody(hc, item);
                    _solved = ArcFor(pos, _target.Player, body.Drag, me.Transform.Original, _previewAngle, out _preview);
                    if (_solved)
                    {
                        _previewAngle = _preview.Angle;
                        GrenadeSim.Run(pos, _preview.Velocity, Vector3.zero, body, Mathf.Max(0.1f, item.GetExplDelay),
                            item.MinTimeToContactExplode, me.Transform.Original, _previewPath, _target.Player.Transform.Original);
                    }
                }
                Overriding = _solved && _cfg.ShowArc;
                if (!_solved) return;

                Color32 c = _cfg.ArcColor;
                if (_cfg.ShowArc && _previewPath.Path.Count > 1)
                {
                    _scratch.Clear();
                    var pts = _previewPath.Path;
                    _scratch.Add(pts[0]);
                    for (int i = 1; i < pts.Count; i++)
                        if (i == pts.Count - 1 || (pts[i] - _scratch[_scratch.Count - 1]).sqrMagnitude > 0.01f) _scratch.Add(pts[i]);
                    Overlay3D.Polyline(_scratch, c, 2f, GrenadeFeature.BehindWalls, smooth: true);
                    Dot(_previewPath.End, 3.5f, c);
                }
                Overlay3D.Circle(_preview.Aim - Vector3.up * 0.1f, Vector3.up, 0.6f, _preview.Clear ? c : Fade(c, 0.45f), 1.6f, 1f);
            }
            catch (Exception ex) { Log.ErrorOnce("magicgrenade.draw", ex); Overriding = false; }
        }

        private static void Dot(Vector3 p, float r, Color32 c)
        {
            if (!GameCamera.WorldToScreen(p, out var s)) return;
            Overlay2D.FilledCircle(s, r + 1f, new Color32(0, 0, 0, 170));
            Overlay2D.FilledCircle(s, r, c);
        }

        private static Color32 Fade(Color32 c, float a) => new Color32(c.r, c.g, c.b, (byte)Mathf.Clamp(c.a * a, 0f, 255f));

        public override void ListActive(List<string> into)
        {
            if (_cfg.Enabled) into.Add("magic grenade");
        }

        // Menu

        private static readonly string[] KindNames = { "PMCs", "Scavs", "Bosses", "Raiders", "Cultists", "Players" };

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Warning();
            ui.Tip("Your throws land on the enemy nearest your crosshair.\nLobs over cover when a straight throw is blocked");
            ui.Toggle("Magic grenade", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.MultiSelect("Targets", ref _cfg.Targets, KindNames);
                ui.Slider("FOV", ref _cfg.Fov, 5f, 90f, 0, "°");
                ui.Slider("Max distance", ref _cfg.MaxDistance, 10f, 150f, 0, "m");
                ui.Tip("Only pick enemies you can see");
                ui.Toggle("Visible only", ref _cfg.VisibleOnly);
                ui.Tip("Aim where a moving target will be when the grenade lands");
                ui.Toggle("Lead moving targets", ref _cfg.Lead);
                ui.Tip("Keeps steering the grenade to the target in flight,\neven after it bounces off something or the target moves");
                ui.Toggle("Track in flight", ref _cfg.Track);
                using (ui.Disabled(!_cfg.Track)) ui.Slider("Tracking strength", ref _cfg.TrackStrength, 0f, 100f, 0, "%");
                ui.Tip("When your magic grenade goes off, every fragment flies at the target");
                ui.Toggle("Fragments hit target", ref _cfg.Fragments);
                ui.Tip("The flattest and steepest throws it may use.\nIt starts flat and goes steeper when cover is in the way");
                ui.Slider("Lowest angle", ref _cfg.MinAngle, 0f, 60f, 0, "°");
                ui.Slider("Highest angle", ref _cfg.MaxAngle, 20f, 85f, 0, "°");
                ui.Tip("Draw the magic arc and a ring where it lands\n(instead of the normal throw line)");
                ui.Toggle("Show arc", ref _cfg.ShowArc);
                using (ui.Disabled(!_cfg.ShowArc)) ui.ColorPicker("Arc color", ref _cfg.ArcColor);
            }
        }
    }
}
