using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Trajectories
{
    [Phase(5)]
    public sealed class GrenadeFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public bool ThrowLine = true;
            public Color ThrowLineColor = Hex.Parse("#B9F27A");
            public bool BounceDots = true;
            public bool Others = true;
            public bool Aoe = true;
            public Color AoeColor = Hex.Parse("#E9B864");
            public bool Labels = true;
            public bool Fragments = true;
            public Color FragmentColor = Hex.Parse("#C9B9F0");
            public float FragmentTime = 4f;
            public float FragmentWidth = 2f;
            public float FragmentBounces = 4f;
            public float FragmentScatter = 35f;
            public float BehindWalls = 0.4f;

            public float[] HighDir, HighPos, LowDir, LowPos;
        }

        private static Config _cfg = new Config();
        public override string Id => "grenades";
        public override object Settings => _cfg;
        public override string MenuCard => "Grenade";
        public override int MenuOrder => 0;

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (_cfg.Enabled) into.Add("grenade prediction");
        }

        private static readonly Vector3 DefHighDir = new Vector3(0f, 0.002f, 1f).normalized;
        private static readonly Vector3 DefHighPos = new Vector3(0.06f, 0f, 0.24f);
        private static readonly Vector3 DefLowDir = new Vector3(0.001f, 0f, 1f).normalized;
        private static readonly Vector3 DefLowPos = new Vector3(0.062f, -0.125f, 0.298f);

        // Setup

        private static AccessTools.FieldRef<Player.BaseGrenadeHandsController, GrenadePrefab> _prefabOf;
        private static AccessTools.FieldRef<Throwable, Rigidbody> _bodyOf;
        private static AccessTools.FieldRef<EFT.Grenade, float> _timeSpentOf;
        private static AccessTools.FieldRef<EFT.Grenade, bool> _plantedOf;

        public override void Init()
        {
            ShotTrails.Install();
            try
            {
                _prefabOf = AccessTools.FieldRefAccess<Player.BaseGrenadeHandsController, GrenadePrefab>("GrenadePrefab");
                _bodyOf = AccessTools.FieldRefAccess<Throwable, Rigidbody>("Rigidbody");
                _timeSpentOf = AccessTools.FieldRefAccess<EFT.Grenade, float>("_timeSpent");
                _plantedOf = AccessTools.FieldRefAccess<EFT.Grenade, bool>("_isPlantedItem");
            }
            catch (Exception ex) { Log.ErrorOnce("grenades.fields", ex); }

            try
            {
                var m = AccessTools.Method(typeof(Player.BaseGrenadeHandsController), "ThrowGrenade",
                    new[] { typeof(float), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(bool) });
                if (m == null) Log.Error("Grenades: BaseGrenadeHandsController.ThrowGrenade not found");
                else Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(GrenadeFeature), nameof(ThrowPrefix)));
            }
            catch (Exception ex) { Log.ErrorOnce("grenades.patch", ex); }
        }

        // Learning the release pose

        private static void ThrowPrefix(Player.BaseGrenadeHandsController __instance, Vector3 position, Vector3 force, bool lowThrow)
        {
            try
            {
                var me = GameState.Local;
                var cam = GameCamera.Current;
                if (me == null || cam == null || !ReferenceEquals(me.HandsController, __instance)) return;

                Vector3 throwPart = force - me.Velocity;
                if (throwPart.sqrMagnitude < 1e-4f) return;
                var t = cam.transform;
                Vector3 dir = t.InverseTransformDirection(throwPart.normalized);
                Vector3 pos = t.InverseTransformPoint(position);

                Strength(me, lowThrow, out float mult, out bool clean);
                if (lowThrow) { if (clean) _cfg.LowDir = Arr(dir); _cfg.LowPos = Arr(pos); }
                else { if (clean) _cfg.HighDir = Arr(dir); _cfg.HighPos = Arr(pos); }
                MenuSystem.MarkDirty();

                float predicted = Hard() * mult;
                Log.Info($"Grenade throw ({(lowThrow ? "low" : "high")}): force {throwPart.magnitude:F2}, predicted {predicted:F2}, " +
                         $"dir {dir.x:F3} {dir.y:F3} {dir.z:F3}, pos {pos.x:F3} {pos.y:F3} {pos.z:F3}");
            }
            catch (Exception ex) { Log.ErrorOnce("grenades.throw", ex); }
        }

        internal static void ReleasePose(Camera cam, bool low, out Vector3 pos, out Vector3 dir)
        {
            var t = cam.transform;
            dir = t.TransformDirection(Vec(low ? _cfg.LowDir : _cfg.HighDir, low ? DefLowDir : DefHighDir)).normalized;
            pos = t.TransformPoint(Vec(low ? _cfg.LowPos : _cfg.HighPos, low ? DefLowPos : DefHighPos));
        }

        internal static GrenadeBody HeldBody(Player.BaseGrenadeHandsController hc, Item item)
        {
            GameObject prefab = null;
            try { prefab = _prefabOf != null ? _prefabOf(hc)?.GrenadeItself?.gameObject : null; } catch { }
            return BodyFor(item, prefab, false);
        }

        internal static float BehindWalls => _cfg.BehindWalls;

        internal static Rigidbody BodyOf(Throwable t) => t != null && _bodyOf != null ? _bodyOf(t) : null;

        private static float[] Arr(Vector3 v) => new[] { v.x, v.y, v.z };
        private static Vector3 Vec(float[] a, Vector3 fallback) => a != null && a.Length == 3 ? new Vector3(a[0], a[1], a[2]) : fallback;

        internal static float Hard()
        {
            try { var h = EFTHardSettings.Instance; return h != null ? h.GrenadeForce : 0f; } catch { return 0f; }
        }

        internal static void Strength(Player me, bool low, out float mult, out bool clean)
        {
            mult = low ? 0.66f : 1f;
            clean = true;
            try
            {
                var skills = me.Skills;
                if (!low) mult = 1f + (float)skills.StrengthBuffThrowDistanceInc;
                if (!(bool)skills.ThrowingEliteBuff)
                {
                    float stamina = me.Physical.HandsStamina.NormalValue;
                    mult *= Mathf.Lerp(0.4f, 1f, stamina + 0.5f);
                    clean = stamina >= 0.5f;
                }
            }
            catch { }
        }

        // Grenade bodies

        private static readonly Dictionary<string, GrenadeBody> _bodies = new Dictionary<string, GrenadeBody>();

        internal static GrenadeBody BodyFor(Item item, GameObject source, bool live)
        {
            string key = item != null ? item.TemplateId.ToString() : "?";
            _bodies.TryGetValue(key, out var b);
            if (b != null && (b.Live || !live)) return b;
            var read = GrenadeBody.From(source);
            read.Live = live;
            if (b == null || read.FromGame) _bodies[key] = b = read;
            else b.Live = live;
            return b;
        }

        // Live grenades

        private sealed class Live
        {
            public Throwable Throwable;
            public EFT.Grenade Grenade;
            public float Seen, Fuse, ContactArm;
            public string Name;
            public float Radius;
            public bool Smoke, Mine;
            public Transform Thrower;
            public GrenadeBody Body;
            public readonly List<Vector3> Flown = new List<Vector3>(128);
            public readonly GrenadeSim.Result Ahead = new GrenadeSim.Result();
            public bool Updated;
        }

        private readonly Dictionary<Throwable, Live> _live = new Dictionary<Throwable, Live>();
        private readonly List<Throwable> _gone = new List<Throwable>();
        private GameWorld _world;

        public override void Update()
        {
            if (Hotkey.Down(_cfg.Key)) { _cfg.Enabled = !_cfg.Enabled; MenuSystem.MarkDirty(); MenuSystem.Toast(_cfg.Enabled ? "Grenades on" : "Grenades off"); }
            ShotTrails.WantFragments = _cfg.Enabled && _cfg.Fragments;
            ShotTrails.FragmentBounces = Mathf.Clamp(Mathf.RoundToInt(_cfg.FragmentBounces), 0, 8);
            ShotTrails.FragmentScatter = Mathf.Clamp01(_cfg.FragmentScatter / 100f);

            if (!ReferenceEquals(GameState.World, _world)) { _world = GameState.World; _live.Clear(); }
            if (!_cfg.Enabled || !GameState.InRaid) { _live.Clear(); return; }
            try { Scan(); } catch (Exception ex) { Log.ErrorOnce("grenades.scan", ex); }
        }

        private void Scan()
        {
            var list = _world?.Grenades;
            foreach (var l in _live.Values) l.Updated = false;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var th = list.GetByIndex(i);
                    if (th == null) continue;
                    if (_live.TryGetValue(th, out var l)) { l.Updated = true; continue; }
                    l = Make(th);
                    if (l != null) { l.Updated = true; _live[th] = l; }
                }
            }
            _gone.Clear();
            foreach (var kv in _live) if (!kv.Value.Updated || kv.Key == null) _gone.Add(kv.Key);
            foreach (var k in _gone) _live.Remove(k);
        }

        private Live Make(Throwable th)
        {
            var g = th as EFT.Grenade;
            if (g == null) return null;
            if (_plantedOf != null && _plantedOf(g)) return null;
            var item = g.WeaponSource;
            var l = new Live { Throwable = th, Grenade = g, Seen = Time.time, Fuse = 3.5f, ContactArm = -1f, Name = "GRENADE", Radius = 5f };
            if (item != null)
            {
                float spent = _timeSpentOf != null ? _timeSpentOf(g) : 0f;
                l.Fuse = Mathf.Max(0f, item.GetExplDelay - spent);
                l.ContactArm = item.MinTimeToContactExplode;
                l.Radius = item.MaxExplosionDistance;
                l.Name = NameOf(item.ThrowType);
                l.Smoke = item.ThrowType == ThrowWeapType.smoke_grenade;
            }
            try
            {
                var thrower = g.Player?.iPlayer as Player;
                l.Thrower = thrower != null ? thrower.Transform.Original : null;
                l.Mine = thrower != null && ReferenceEquals(thrower, GameState.Local);
            }
            catch { }
            l.Body = BodyFor(item, g.gameObject, true);
            return l;
        }

        private static string NameOf(ThrowWeapType t)
        {
            switch (t)
            {
                case ThrowWeapType.flash_grenade: return "FLASH";
                case ThrowWeapType.stun_grenade: return "STUN";
                case ThrowWeapType.smoke_grenade: return "SMOKE";
                case ThrowWeapType.gas_grenade: return "GAS";
                case ThrowWeapType.incendiary_grenade: return "INCENDIARY";
                case ThrowWeapType.sonar: return "SONAR";
                default: return "GRENADE";
            }
        }

        // Drawing

        private struct Dot { public Vector3 P; public float R; public Color32 C; }
        private struct Label { public Vector3 P; public string Top, Bottom; public Color32 BottomColor; }
        private readonly List<Dot> _dots = new List<Dot>();
        private readonly List<Label> _labels = new List<Label>();
        private readonly GrenadeSim.Result _preview = new GrenadeSim.Result();
        private readonly List<Vector3> _scratch = new List<Vector3>(256);

        public override void LateUpdate()
        {
            _dots.Clear();
            _labels.Clear();
            ShotTrails.Sync();
            ShotTrails.Prune(TrailKind.Fragment, Mathf.Max(0.5f, _cfg.FragmentTime));
            if (!_cfg.Enabled || !GameState.InRaid) return;

            try { DrawLive(); } catch (Exception ex) { Log.ErrorOnce("grenades.live", ex); }
            try { if (_cfg.Fragments) DrawFragments(); } catch (Exception ex) { Log.ErrorOnce("grenades.fragments", ex); }
        }

        private readonly List<Dot> _previewDots = new List<Dot>();
        private int _previewFrame = -1;
        private bool _previewShown;

        private void Preview()
        {
            if (_previewFrame != Time.frameCount)
            {
                _previewFrame = Time.frameCount;
                _previewShown = SimulatePreview();
            }
            if (!_previewShown) return;
            DrawPath(_preview.Path, _cfg.ThrowLineColor, 2f);
        }

        private bool SimulatePreview()
        {
            _previewDots.Clear();
            var me = GameState.Local;
            var hc = me?.HandsController as Player.GrenadeHandsController;
            var cam = GameCamera.Current;
            if (hc == null || cam == null || Cameras.FreeCamFeature.Active) return false;
            var item = hc.Item;
            if (item == null) return false;

            bool low = hc.WaitingForLowThrow;
            ReleasePose(cam, low, out Vector3 pos, out Vector3 dir);
            var body = HeldBody(hc, item);

            Strength(me, low, out float mult, out _);
            float force = Hard();
            if (force <= 0f) return false;
            Vector3 v0 = (dir * force * mult + me.Velocity) / body.Mass;

            float fuse = Mathf.Max(0.1f, item.GetExplDelay);
            GrenadeSim.Run(pos, v0, Vector3.zero, body, fuse, item.MinTimeToContactExplode, me.Transform.Original, _preview);

            Color32 line = _cfg.ThrowLineColor;
            if (_cfg.BounceDots) foreach (var b in _preview.Bounces) _previewDots.Add(new Dot { P = b, R = 2.5f, C = line });
            _previewDots.Add(new Dot { P = _preview.End, R = 3.5f, C = line });
            return true;
        }

        private void DrawLive()
        {
            var cam = GameCamera.Current;
            if (cam == null) return;
            float now = Time.time;
            foreach (var l in _live.Values)
            {
                if (!l.Mine && !_cfg.Others) continue;
                if (l.Throwable == null) continue;
                Vector3 pos = l.Throwable.transform.position;
                if (l.Flown.Count == 0 || (l.Flown[l.Flown.Count - 1] - pos).sqrMagnitude > 0.0025f) l.Flown.Add(pos);

                float left = l.Fuse - (now - l.Seen);
                if (left <= 0f) continue;
                Color32 line = _cfg.ThrowLineColor;
                DrawPath(l.Flown, line, 2f);

                var rb = _bodyOf != null ? _bodyOf(l.Throwable) : null;
                Vector3 end = pos;
                if (rb != null && !rb.isKinematic && rb.velocity.sqrMagnitude > 0.04f && left > 0.02f)
                {
                    float arm = l.ContactArm >= 0f ? Mathf.Max(0f, l.ContactArm - (now - l.Seen)) : -1f;
                    GrenadeSim.Run(pos, rb.velocity, rb.angularVelocity, l.Body, left, arm, l.Thrower, l.Ahead);
                    DrawPath(l.Ahead.Path, Fade(line, 0.8f), 1.8f);
                    if (_cfg.BounceDots) foreach (var b in l.Ahead.Bounces) _dots.Add(new Dot { P = b, R = 2.5f, C = line });
                    end = l.Ahead.End;
                    _dots.Add(new Dot { P = end, R = 3.5f, C = line });
                }

                if (_cfg.Aoe && !l.Smoke && l.Radius > 0.1f)
                    Overlay3D.WireSphere(pos, l.Radius, _cfg.AoeColor, 12, 16, 1f, 1f);
                if (_cfg.Labels)
                {
                    float d = Vector3.Distance(cam.transform.position, pos);
                    _labels.Add(new Label
                    {
                        P = pos,
                        Top = l.Name + " | " + Mathf.RoundToInt(d) + "m",
                        Bottom = left.ToString("0.00") + "s",
                        BottomColor = left < 1f ? Urgent : TextColor,
                    });
                }
            }
        }

        private void DrawFragments()
        {
            Color32 c = _cfg.FragmentColor;
            foreach (var t in ShotTrails.Trails)
            {
                if (t.Kind != TrailKind.Fragment || !t.Ready) continue;
                if (!t.Mine && !ShotTrails.WantOthersFragments) continue;
                var path = t.Path;
                if (path.Count >= 2) DrawPath(path, c, _cfg.FragmentWidth, smooth: !t.Fake);
            }
        }

        private void DrawPath(List<Vector3> pts, Color32 color, float width, bool smooth = true)
        {
            if (pts.Count < 2) return;
            _scratch.Clear();
            _scratch.Add(pts[0]);
            for (int i = 1; i < pts.Count; i++)
                if (i == pts.Count - 1 || (pts[i] - _scratch[_scratch.Count - 1]).sqrMagnitude > 0.01f) _scratch.Add(pts[i]);
            Overlay3D.Polyline(_scratch, color, width, _cfg.BehindWalls, smooth: smooth);
        }

        private static readonly Color32 TextColor = Hex.Parse("#EAEAEA");
        private static readonly Color32 Urgent = Hex.Parse("#FF4A4A");

        private static Color32 Fade(Color32 c, float a) => new Color32(c.r, c.g, c.b, (byte)Mathf.Clamp(c.a * a, 0f, 255f));

        public override void Draw2D()
        {
            if (!_cfg.Enabled || !GameState.InRaid) return;
            if (_cfg.ThrowLine && !MagicGrenadeFeature.Overriding)
            {
                try { Preview(); } catch (Exception ex) { Log.ErrorOnce("grenades.preview", ex); _previewShown = false; }
            }
            else _previewShown = false;

            var outline = new Color32(0, 0, 0, 170);
            if (_previewShown) DrawDots(_previewDots, outline);
            DrawDots(_dots, outline);

            var font = Fonts.For(TextScope.PlayerInfo, Weight.SemiBold);
            float size = font == Weight.Pixel ? Fonts.PixelSize : 11f;
            Color32 text = TextColor;
            foreach (var l in _labels)
            {
                if (!GameCamera.WorldToScreen(l.P, out var s)) continue;
                Text2D.Draw(l.Top, new Vector2(s.x, s.y + 1f), size, text, TextAlignmentOptions.Bottom, font);
                Text2D.Draw(l.Bottom, new Vector2(s.x, s.y - 1f), size + 1f, l.BottomColor, TextAlignmentOptions.Top,
                    font == Weight.Pixel ? font : Weight.Bold);
            }
        }

        private static void DrawDots(List<Dot> dots, Color32 outline)
        {
            foreach (var d in dots)
            {
                if (!GameCamera.WorldToScreen(d.P, out var s)) continue;
                Overlay2D.FilledCircle(s, d.R + 1f, outline);
                Overlay2D.FilledCircle(s, d.R, d.C);
            }
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Toggle("Grenades", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Tip("Predicted path while you hold a grenade, using the game's throw force and physics.\n" +
                       "It learns the release point from your first high and first low throw");
                ui.Toggle("Throw line", ref _cfg.ThrowLine);
                using (ui.Disabled(!_cfg.ThrowLine)) ui.ColorPicker("Line color", ref _cfg.ThrowLineColor);
                ui.Toggle("Bounce dots", ref _cfg.BounceDots);
                ui.Tip("Show grenades thrown by others too, with where they'll land");
                ui.Toggle("Others' grenades", ref _cfg.Others);
                ui.Tip("Damage radius (the grenade's max explosion distance), while a grenade is live");
                ui.Toggle("AOE sphere", ref _cfg.Aoe);
                using (ui.Disabled(!_cfg.Aoe)) ui.ColorPicker("AOE color", ref _cfg.AoeColor);
                ui.Toggle("Label and fuse", ref _cfg.Labels);
                ui.Tip("The paths of the fragments after a grenade goes off.\nWhose: the Tracers' Shots setting (Mine: only your own grenades)");
                ui.Toggle("Fragment paths", ref _cfg.Fragments);
                using (ui.Disabled(!_cfg.Fragments))
                {
                    ui.ColorPicker("Fragment color", ref _cfg.FragmentColor);
                    ui.Slider("Fragment time", ref _cfg.FragmentTime, 1f, 15f, 0, "s");
                    ui.Slider("Fragment width", ref _cfg.FragmentWidth, 1f, 4f, 1, "px");
                    ui.Tip("Each fragment bounces off walls this many times, for a web of ricochets.\nVisual only: the real fragments don't change. 0 shows the game's real fragment paths");
                    ui.Slider("Ricochets", ref _cfg.FragmentBounces, 0f, 8f, 0, "");
                    using (ui.Disabled(_cfg.FragmentBounces < 0.5f))
                    {
                        ui.Tip("How far each bounce strays from a clean mirror bounce");
                        ui.Slider("Ricochet scatter", ref _cfg.FragmentScatter, 0f, 100f, 0, "%");
                    }
                }
                float pct = _cfg.BehindWalls * 100f;
                ui.Tip("How visible lines are behind walls");
                if (ui.Slider("Behind walls", ref pct, 0f, 100f, 0, "%")) _cfg.BehindWalls = pct / 100f;
                bool learned = _cfg.HighDir != null || _cfg.LowDir != null;
                using (ui.Disabled(!learned))
                    if (ui.Button("Forget learned throws")) { _cfg.HighDir = _cfg.HighPos = _cfg.LowDir = _cfg.LowPos = null; MenuSystem.Toast("Throw line reset"); }
            }
        }
    }
}
