using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Ballistics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.Fun
{
    [Order(370)]
    public sealed class KillEffectsFeature : Feature
    {
        [Flags] public enum Looks { Burst = 1, Ring = 2, Spirit = 4, Ghost = 8, Hollow = 16 }

        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public bool EveryDeath;
            public int Looks = (int)(KillEffectsFeature.Looks.Burst | KillEffectsFeature.Looks.Ring);
            public bool MenuColor = true;
            public Color Color = new Color(0.72f, 0.45f, 1f, 1f);
            public float Amount = 100f;
            public float Size = 100f;
            public float GhostTime = 4f;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "killfx";
        public override object Settings => _cfg;
        public override string MenuCard => "Fun";
        public override int MenuOrder => 40;

        private static readonly string[] LookNames = { "Burst", "Ring", "Spirit", "Ghost", "Hollow ghost" };
        private static bool Ghosts => ((Looks)_cfg.Looks & (Looks.Ghost | Looks.Hollow)) != 0;

        private static ParticleSystem _burst, _ring, _spirit;
        private static Material _mat;
        private static bool _failed;
        private static readonly List<Vector3> _queue = new List<Vector3>();

        public override void Init()
        {
            Player.OnPlayerDeadStatic += OnDeath;
        }

        private static void OnDeath(Player victim, IPlayer killer, DamageInfo info, EBodyPart part)
        {
            try
            {
                if (!_cfg.Enabled || !GameState.InRaid || GameState.Panic || victim == null) return;
                var me = GameState.Local;
                if (victim == me) return;
                bool mine = me != null && killer != null && killer.ProfileId == me.ProfileId;
                if (!mine && !_cfg.EveryDeath) return;
                Vector3 at;
                try { at = victim.PlayerBones.Spine3.position; }
                catch { at = victim.Position + Vector3.up * 1.1f; }
                _queue.Add(at);
                if (Ghosts) AddGhost(victim);
            }
            catch (Exception ex) { Log.ErrorOnce("killfx.death", ex); }
        }

        private static void AddGhost(Player victim)
        {
            var looks = (Looks)_cfg.Looks;
            Color c = Tint; c.a = 1f;
            KillGhost.Add(victim, (looks & Looks.Ghost) != 0, (looks & Looks.Hollow) != 0, c, Mathf.Clamp(_cfg.Amount, 10f, 300f) / 100f,
                Mathf.Clamp(_cfg.Size, 25f, 300f) / 100f, Mathf.Clamp(_cfg.GhostTime, 1f, 10f));
        }

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Kill effects");
            if (_cfg.Enabled && Ghosts && GameState.InRaid) KillGhost.Prepare(GameState.Local);
            if (KillGhost.Count > 0)
            {
                if (GameState.InRaid && !GameState.Panic) KillGhost.Tick();
                else KillGhost.Clear();
            }
            if (_queue.Count == 0) return;
            try
            {
                if (Ensure())
                    foreach (var at in _queue) Play(at);
            }
            catch (Exception ex) { Log.ErrorOnce("killfx.play", ex); }
            _queue.Clear();
        }

        private static Color Tint => _cfg.MenuColor ? MenuSystem.Theme.Accent : _cfg.Color;

        private static void Play(Vector3 at)
        {
            float amount = Mathf.Clamp(_cfg.Amount, 10f, 300f) / 100f;
            float size = Mathf.Clamp(_cfg.Size, 25f, 300f) / 100f;
            Color c = Tint; c.a = 1f;
            Color hot = Color.Lerp(c, Color.white, 0.55f);
            var e = new ParticleSystem.EmitParams();
            var looks = (Looks)_cfg.Looks;

            if ((looks & Looks.Burst) != 0)
            {
                int n = Mathf.RoundToInt(70 * amount);
                for (int i = 0; i < n; i++)
                {
                    Vector3 d = UnityEngine.Random.onUnitSphere;
                    d.y = Mathf.Abs(d.y) * 0.8f + 0.2f;
                    e.position = at + d * 0.1f;
                    e.velocity = d * UnityEngine.Random.Range(2.5f, 7.5f) * Mathf.Sqrt(size);
                    e.startSize = UnityEngine.Random.Range(0.03f, 0.08f) * size;
                    e.startLifetime = UnityEngine.Random.Range(0.6f, 1.4f);
                    e.startColor = UnityEngine.Random.value < 0.3f ? hot : c;
                    _burst.Emit(e, 1);
                }
                e.position = at; e.velocity = Vector3.zero;
                e.startSize = 0.9f * size; e.startLifetime = 0.18f; e.startColor = hot;
                _burst.Emit(e, 1);
            }

            if ((looks & Looks.Ring) != 0)
            {
                int n = Mathf.RoundToInt(90 * amount);
                Vector3 waist = at - Vector3.up * 0.45f;
                for (int i = 0; i < n; i++)
                {
                    float a = i * Mathf.PI * 2f / n;
                    var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    e.position = waist + d * 0.15f;
                    e.velocity = d * 6f * size + Vector3.up * UnityEngine.Random.Range(-0.1f, 0.25f);
                    e.startSize = 0.07f * size;
                    e.startLifetime = UnityEngine.Random.Range(0.55f, 0.7f);
                    e.startColor = c;
                    _ring.Emit(e, 1);
                }
            }

            if ((looks & Looks.Spirit) != 0)
            {
                int n = Mathf.RoundToInt(40 * amount);
                for (int i = 0; i < n; i++)
                {
                    Vector2 r = UnityEngine.Random.insideUnitCircle * 0.35f;
                    e.position = at + new Vector3(r.x, UnityEngine.Random.Range(-0.7f, 0.3f), r.y);
                    e.velocity = new Vector3(r.x, UnityEngine.Random.Range(0.6f, 1.6f), r.y) * Mathf.Sqrt(size);
                    e.startSize = UnityEngine.Random.Range(0.06f, 0.16f) * size;
                    e.startLifetime = UnityEngine.Random.Range(1.4f, 2.6f);
                    e.startColor = UnityEngine.Random.value < 0.25f ? hot : c;
                    _spirit.Emit(e, 1);
                }
            }
        }

        // Particle systems

        private static bool Ensure()
        {
            if (_burst != null && _ring != null && _spirit != null) return true;
            if (_failed || !Engine.Particles) return false;
            var shader = BlissAssets.Get<Shader>("blissparticle");
            if (shader == null) { _failed = true; Log.Warn("Kill effects: particle shader missing"); return false; }
            if (_mat == null)
            {
                _mat = new Material(shader) { name = "Bliss.KillFx", hideFlags = HideFlags.DontSave };
                _mat.SetFloat("_DstBlend", (float)BlendMode.One);
                _mat.SetFloat("_Boost", 2.2f);
                _mat.SetFloat("_Soft", 2.2f);
                LifeTint.Use(_mat, LifeTint.Bake(LifeTint.Alpha(1f, 0.85f, 0f)));
            }
            _failed = true;
            if (_burst == null) _burst = Make("Burst", gravity: 1.2f, drag: 0.6f, collide: true, noise: 0f);
            if (_ring == null) _ring = Make("Ring", gravity: 0f, drag: 3.5f, collide: false, noise: 0f);
            if (_spirit == null) _spirit = Make("Spirit", gravity: -0.05f, drag: 0.3f, collide: false, noise: 0.6f);
            _failed = false;
            return true;
        }

        private static ParticleSystem Make(string name, float gravity, float drag, bool collide, float noise)
        {
            var go = new GameObject("Bliss.KillFx." + name);
            UnityEngine.Object.DontDestroyOnLoad(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = gravity;
            main.maxParticles = 4000;
            main.startSpeed = 0f;

            var emission = ps.emission;
            emission.enabled = false;

            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = drag > 0f;
            limit.drag = drag;
            limit.multiplyDragByParticleSize = false;
            limit.multiplyDragByParticleVelocity = false;

            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.35f));

            if (noise > 0f)
            {
                var n = ps.noise;
                n.enabled = true;
                n.strength = noise;
                n.frequency = 0.8f;
                n.quality = ParticleSystemNoiseQuality.Low;
            }

            if (collide)
            {
                var c = ps.collision;
                c.enabled = true;
                c.type = ParticleSystemCollisionType.World;
                c.mode = ParticleSystemCollisionMode.Collision3D;
                c.quality = ParticleSystemCollisionQuality.Low;
                c.collidesWith = GameState.LineOfSightMask;
                c.enableDynamicColliders = false;
                c.bounce = 0.35f;
                c.dampen = 0.3f;
                c.lifetimeLoss = 0.1f;
                c.maxCollisionShapes = 64;
            }

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.material = _mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sortMode = ParticleSystemSortMode.None;
            r.maxParticleSize = 0.5f;
            LifeTint.Streams(r);
            ps.Play();
            return ps;
        }

        public override void ListActive(List<string> into) { if (_cfg.Enabled) into.Add("kill effects"); }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Light and ghosts where someone dies");
            ui.Toggle("Kill effects", ref _cfg.Enabled, ref _cfg.Key);
            ui.Tip("Off: only your kills");
            ui.Toggle("Effects on every death", ref _cfg.EveryDeath);
            ui.Tip("Burst: sparks\nRing: a spreading ring\nSpirit: lights drifting up\nGhost: their last pose as loose dust\nHollow ghost: only the outline of their last pose");
            ui.MultiSelect("Looks", ref _cfg.Looks, LookNames);
            if (!Engine.Particles) ui.Label("Only the ghosts work on this SPT install");
            ui.Tip("Use the menu's accent color");
            ui.Toggle("Menu color", ref _cfg.MenuColor);
            if (!_cfg.MenuColor) ui.ColorPicker("Effect color", ref _cfg.Color);
            ui.Slider("Amount", ref _cfg.Amount, 25f, 300f, 0, "%");
            ui.Slider("Size", ref _cfg.Size, 25f, 300f, 0, "%");
            if (Ghosts) ui.Slider("Ghost time", ref _cfg.GhostTime, 1f, 10f, 1, " s");
        }
    }
}
