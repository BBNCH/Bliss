using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.World
{
    [Phase(10)]
    public sealed class WorldFxFeature : Feature
    {
        public sealed class Particles
        {
            public bool On;
            public float Amount = 100f;
            public float Size = 100f;
            public Color Color;
        }

        public sealed class Config
        {
            public Particles Dust = new Particles { Color = Hex.Parse("#F2E6D0B0") };
            public Particles Fireflies = new Particles { Color = Hex.Parse("#C6FF5E") };
            public Particles Ash = new Particles { Color = Hex.Parse("#8E8A86") };
            public Particles Snow = new Particles { Color = Hex.Parse("#FFFFFFE6") };

            public bool Filter;
            public KeyCode FilterKey = KeyCode.None;
            public float Brightness = 100f, Saturation = 100f, Contrast = 100f;
            public Color Tint = Hex.Parse("#FFB070");
            public float TintStrength = 0f;
        }

        private static readonly Config _cfg = new Config();
        internal static Config Settings_ => _cfg;
        public override string Id => "worldfx";
        public override object Settings => _cfg;
        public override string MenuCard => "World";
        public override int MenuOrder => 30;

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;

        public override void ListActive(List<string> into)
        {
            if (_cfg.Dust.On || _cfg.Fireflies.On || _cfg.Ash.On || _cfg.Snow.On) into.Add("particles");
            if (_cfg.Filter) into.Add("screen filter");
        }

        // Particles

        private enum Look { Normal, Glow }

        private sealed class Spec
        {
            public string Name;
            public Look Look;
            public float Boost = 1f;
            public float Rate;
            public int Max;
            public Vector2 Life, Size;
            public Vector3 Box;
            public float Lift;
            public Vector3 VelMin, VelMax;
            public float Noise, NoiseFreq;
            public bool Falling, OutdoorOnly;
            public float[] Pulse;
            public Func<Particles> Settings;
            public Func<Color> ColorOf;
        }

        private static readonly Spec[] Specs =
        {
            new Spec
            {
                Name = "Dust", Look = Look.Normal, Rate = 50f, Max = 700, Life = new Vector2(8f, 14f), Size = new Vector2(0.012f, 0.035f),
                Box = new Vector3(22f, 9f, 22f), Lift = 0f, VelMin = new Vector3(-0.06f, -0.03f, -0.06f), VelMax = new Vector3(0.06f, 0.04f, 0.06f),
                Noise = 0.12f, NoiseFreq = 0.25f, Pulse = new[] { 0f, 1f, 1f, 1f, 0f },
                Settings = () => _cfg.Dust, ColorOf = () => _cfg.Dust.Color,
            },
            new Spec
            {
                Name = "Fireflies", Look = Look.Glow, Boost = 5f, Rate = 5f, Max = 60, Life = new Vector2(6f, 10f), Size = new Vector2(0.05f, 0.08f),
                Box = new Vector3(30f, 3f, 30f), Lift = -0.6f, VelMin = new Vector3(-0.2f, -0.05f, -0.2f), VelMax = new Vector3(0.2f, 0.1f, 0.2f),
                Noise = 0.6f, NoiseFreq = 0.35f, OutdoorOnly = true, Pulse = new[] { 0f, 1f, 0.15f, 1f, 0.25f, 1f, 0.1f, 0f },
                Settings = () => _cfg.Fireflies, ColorOf = () => _cfg.Fireflies.Color,
            },
            new Spec
            {
                Name = "Ash", Look = Look.Normal, Rate = 35f, Max = 700, Life = new Vector2(12f, 18f), Size = new Vector2(0.025f, 0.06f),
                Box = new Vector3(40f, 2f, 40f), Lift = 10f, VelMin = new Vector3(-0.3f, -0.9f, -0.3f), VelMax = new Vector3(0.3f, -0.5f, 0.3f),
                Noise = 0.35f, NoiseFreq = 0.3f, Falling = true, OutdoorOnly = true, Pulse = new[] { 0f, 1f, 1f, 1f, 0.6f },
                Settings = () => _cfg.Ash, ColorOf = () => _cfg.Ash.Color,
            },
            new Spec
            {
                Name = "Embers", Look = Look.Glow, Boost = 6f, Rate = 7f, Max = 80, Life = new Vector2(4f, 7f), Size = new Vector2(0.02f, 0.04f),
                Box = new Vector3(26f, 1f, 26f), Lift = -1.2f, VelMin = new Vector3(-0.25f, 0.25f, -0.25f), VelMax = new Vector3(0.25f, 0.8f, 0.25f),
                Noise = 0.5f, NoiseFreq = 0.6f, OutdoorOnly = true, Pulse = new[] { 0f, 1f, 0.5f, 1f, 0.4f, 0.8f, 0f },
                Settings = () => _cfg.Ash, ColorOf = () => new Color(1f, 0.45f, 0.12f, 1f),
            },
            new Spec
            {
                Name = "Snow", Look = Look.Normal, Rate = 240f, Max = 3500, Life = new Vector2(12f, 16f), Size = new Vector2(0.03f, 0.07f),
                Box = new Vector3(40f, 2f, 40f), Lift = 12f, VelMin = new Vector3(-0.35f, -1.25f, -0.35f), VelMax = new Vector3(0.35f, -0.8f, 0.35f),
                Noise = 0.4f, NoiseFreq = 0.2f, Falling = true, OutdoorOnly = true, Pulse = new[] { 0f, 1f, 1f, 1f, 1f },
                Settings = () => _cfg.Snow, ColorOf = () => _cfg.Snow.Color,
            },
        };

        private sealed class Live
        {
            public GameObject Go;
            public ParticleSystem Ps;
            public Material Mat;
            public int Sig;
        }

        private readonly Live[] _live = new Live[Specs.Length];
        private Shader _particleShader, _filterShader;
        private bool _shadersMissing;
        private float _nextRoof;
        private bool _covered;

        public override void Update()
        {
            if (Hotkey.Down(_cfg.FilterKey))
            {
                _cfg.Filter = !_cfg.Filter;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.Filter ? "Screen filter on" : "Screen filter off");
            }
        }

        public override void LateUpdate()
        {
            var cam = GameCamera.Current;
            bool allowed = Allowed && cam != null;
            UpdateParticles(cam, allowed);
            UpdateFilter(cam, allowed && _cfg.Filter);
        }

        private bool Shaders()
        {
            if (_particleShader != null && _filterShader != null) return true;
            if (_shadersMissing) return false;
            _particleShader = BlissAssets.Get<Shader>("blissparticle");
            _filterShader = BlissAssets.Get<Shader>("colorfilter");
            if (_particleShader == null || _filterShader == null)
            {
                _shadersMissing = true;
                Log.Error("World effects: shaders missing from bliss.bundle (particles " + (_particleShader != null) + ", filter " + (_filterShader != null) + ")");
                return false;
            }
            return true;
        }

        private void UpdateParticles(Camera cam, bool allowed)
        {
            try
            {
                bool any = false;
                for (int i = 0; i < Specs.Length; i++)
                {
                    bool want = allowed && Specs[i].Settings().On;
                    if (!want) { Kill(i); continue; }
                    any = true;
                }
                if (!any || !Shaders()) return;

                Vector3 eye = cam.transform.position;
                if (Time.time >= _nextRoof)
                {
                    _nextRoof = Time.time + 0.5f;
                    _covered = Physics.Raycast(eye + Vector3.up * 0.3f, Vector3.up, 40f, GameState.LineOfSightMask);
                }

                for (int i = 0; i < Specs.Length; i++)
                {
                    var spec = Specs[i];
                    var set = spec.Settings();
                    if (!allowed || !set.On) continue;
                    var live = _live[i] ?? (_live[i] = Create(spec));
                    if (live == null) continue;
                    live.Go.transform.SetPositionAndRotation(eye + Vector3.up * spec.Lift, Quaternion.identity);

                    int sig = Signature(spec, set) ^ (_covered && spec.OutdoorOnly ? 0x5f3759df : 0);
                    if (sig != live.Sig) { live.Sig = sig; Configure(live, spec, set, _covered && spec.OutdoorOnly, eye); }
                }
            }
            catch (Exception ex) { Log.ErrorOnce("worldfx.particles", ex); }
        }

        private static int Signature(Spec spec, Particles p)
        {
            unchecked
            {
                return spec.ColorOf().GetHashCode() * 31 + Mathf.RoundToInt(p.Amount) * 7919 + Mathf.RoundToInt(p.Size) * 104729 + 1;
            }
        }

        private Live Create(Spec spec)
        {
            var go = new GameObject("Bliss.Particles." + spec.Name);
            UnityEngine.Object.DontDestroyOnLoad(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(spec.Life.x, spec.Life.y);
            main.gravityModifier = 0f;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = spec.Box;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(spec.VelMin.x, spec.VelMax.x);
            vel.y = new ParticleSystem.MinMaxCurve(spec.VelMin.y, spec.VelMax.y);
            vel.z = new ParticleSystem.MinMaxCurve(spec.VelMin.z, spec.VelMax.z);

            var noise = ps.noise;
            noise.enabled = spec.Noise > 0f;
            noise.strength = spec.Noise;
            noise.frequency = spec.NoiseFreq;
            noise.scrollSpeed = 0.2f;
            noise.quality = ParticleSystemNoiseQuality.Low;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(PulseGradient(spec.Pulse));

            if (spec.Falling)
            {
                var c = ps.collision;
                c.enabled = true;
                c.type = ParticleSystemCollisionType.World;
                c.mode = ParticleSystemCollisionMode.Collision3D;
                c.quality = ParticleSystemCollisionQuality.Low;
                c.collidesWith = GameState.LineOfSightMask;
                c.enableDynamicColliders = false;
                c.lifetimeLoss = 1f;
                c.maxCollisionShapes = 64;
            }

            var mat = new Material(_particleShader) { name = "Bliss.Particles." + spec.Name, hideFlags = HideFlags.DontSave };
            mat.SetFloat("_DstBlend", spec.Look == Look.Glow ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_Boost", spec.Boost);
            mat.SetFloat("_Soft", spec.Look == Look.Glow ? 2.2f : 1.4f);

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.material = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sortMode = ParticleSystemSortMode.None;
            r.maxParticleSize = 0.2f;

            Log.Info("World effects: " + spec.Name + " particles on");
            return new Live { Go = go, Ps = ps, Mat = mat };
        }

        private static void Configure(Live live, Spec spec, Particles set, bool paused, Vector3 eye)
        {
            float amount = Mathf.Clamp(set.Amount, 0f, 300f) / 100f, size = Mathf.Clamp(set.Size, 25f, 400f) / 100f;
            var main = live.Ps.main;
            main.maxParticles = Mathf.Max(1, Mathf.RoundToInt(spec.Max * amount));
            main.startSize = new ParticleSystem.MinMaxCurve(spec.Size.x * size, spec.Size.y * size);
            main.startColor = spec.ColorOf();
            var em = live.Ps.emission;
            em.enabled = true;
            em.rateOverTime = paused ? 0f : spec.Rate * amount;
            if (!live.Ps.isPlaying)
            {
                live.Ps.Play(true);
                if (!paused) Prefill(live.Ps, spec, eye, amount);
            }
        }

        private static void Prefill(ParticleSystem ps, Spec spec, Vector3 eye, float amount)
        {
            int n = Mathf.Min(Mathf.RoundToInt(spec.Max * amount), Mathf.RoundToInt(spec.Rate * amount * (spec.Life.x + spec.Life.y) * 0.4f));
            if (n <= 0) return;
            float top = spec.Lift + spec.Box.y * 0.5f, bottom = spec.Falling ? -3f : spec.Lift - spec.Box.y * 0.5f;
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < n; i++)
            {
                p.position = eye + new Vector3((UnityEngine.Random.value - 0.5f) * spec.Box.x, Mathf.Lerp(bottom, top, UnityEngine.Random.value),
                                               (UnityEngine.Random.value - 0.5f) * spec.Box.z);
                p.startLifetime = Mathf.Lerp(spec.Life.x, spec.Life.y, UnityEngine.Random.value) * Mathf.Lerp(0.3f, 1f, UnityEngine.Random.value);
                ps.Emit(p, 1);
            }
        }

        private static Gradient PulseGradient(float[] alpha)
        {
            int n = Mathf.Clamp(alpha.Length, 2, 8);
            var a = new GradientAlphaKey[n];
            for (int i = 0; i < n; i++) a[i] = new GradientAlphaKey(alpha[i], i / (float)(n - 1));
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, a);
            return g;
        }

        private void Kill(int i)
        {
            var live = _live[i];
            if (live == null) return;
            _live[i] = null;
            if (live.Go != null) UnityEngine.Object.Destroy(live.Go);
            if (live.Mat != null) UnityEngine.Object.Destroy(live.Mat);
        }

        // Screen filter

        private CommandBuffer _cmd;
        private Camera _filterCam;
        private Material _filterMat;
        private static readonly int ID_Copy = Shader.PropertyToID("_BlissFilterCopy");

        private void UpdateFilter(Camera cam, bool want)
        {
            try
            {
                if (!want || cam != _filterCam) Detach();
                if (!want || !Shaders()) return;

                if (_filterMat == null) _filterMat = new Material(_filterShader) { name = "Bliss.ColorFilter", hideFlags = HideFlags.DontSave };
                if (_cmd == null) _cmd = new CommandBuffer { name = "Bliss color filter" };
                if (_filterCam == null)
                {
                    _filterCam = cam;
                    cam.AddCommandBuffer(CameraEvent.BeforeImageEffects, _cmd);
                    Log.Info("World effects: screen filter on camera '" + cam.name + "'");
                }

                _filterMat.SetFloat("_Brightness", Mathf.Clamp(_cfg.Brightness, 25f, 200f) / 100f);
                _filterMat.SetFloat("_Saturation", Mathf.Clamp(_cfg.Saturation, 0f, 250f) / 100f);
                _filterMat.SetFloat("_Contrast", Mathf.Clamp(_cfg.Contrast, 25f, 200f) / 100f);
                Color t = _cfg.Tint;
                float m = Mathf.Max(0.001f, Mathf.Max(t.r, Mathf.Max(t.g, t.b)));
                _filterMat.SetColor("_Tint", new Color(t.r / m, t.g / m, t.b / m, 1f));
                _filterMat.SetFloat("_TintStrength", Mathf.Clamp01(_cfg.TintStrength / 100f));

                Rect rect = cam.rect;
                bool scaled = (rect.width < 0.999f || rect.height < 0.999f) && rect.width > 0.01f && rect.height > 0.01f;
                int tw = scaled ? Mathf.RoundToInt(cam.pixelWidth / rect.width) : cam.pixelWidth;
                int th = scaled ? Mathf.RoundToInt(cam.pixelHeight / rect.height) : cam.pixelHeight;
                _filterMat.SetVector("_UvRect", scaled ? new Vector4(rect.width, rect.height, 0f, 0f) : new Vector4(1f, 1f, 0f, 0f));

                _cmd.Clear();
                _cmd.GetTemporaryRT(ID_Copy, tw, th, 0, FilterMode.Bilinear, RenderTextureFormat.DefaultHDR);
                _cmd.Blit(BuiltinRenderTextureType.CameraTarget, ID_Copy);
                _cmd.Blit(ID_Copy, BuiltinRenderTextureType.CameraTarget, _filterMat);
                _cmd.ReleaseTemporaryRT(ID_Copy);
            }
            catch (Exception ex) { Log.ErrorOnce("worldfx.filter", ex); Detach(); }
        }

        private void Detach()
        {
            if (_filterCam != null && _cmd != null)
            {
                try { _filterCam.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, _cmd); } catch { }
            }
            _filterCam = null;
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Label("Particles");
            ParticleRows(ui, "Dust", _cfg.Dust, "Soft specks drifting in the air, indoors too");
            ParticleRows(ui, "Fireflies", _cfg.Fireflies, "Glowing dots that wander and blink (outdoors)");
            ParticleRows(ui, "Ash and embers", _cfg.Ash, "Grey ash falling, a few orange embers rising (outdoors).\nThe color is the ash's");
            ParticleRows(ui, "Snow", _cfg.Snow, "Snow falling around you in any weather (outdoors)");

            ui.Separator();
            ui.Tip("Changes the game's picture (not the HUD or menus)");
            ui.Toggle("Screen filter", ref _cfg.Filter, ref _cfg.FilterKey);
            using (ui.Disabled(!_cfg.Filter))
            {
                ui.Slider("Filter brightness", ref _cfg.Brightness, 50f, 150f, 0, "%");
                ui.Tip("0% is black and white");
                ui.Slider("Saturation", ref _cfg.Saturation, 0f, 200f, 0, "%");
                ui.Slider("Contrast", ref _cfg.Contrast, 50f, 150f, 0, "%");
                ui.ColorPicker("Filter tint", ref _cfg.Tint);
                ui.Slider("Tint strength", ref _cfg.TintStrength, 0f, 100f, 0, "%");
                if (ui.Button("Reset filter"))
                {
                    _cfg.Brightness = _cfg.Saturation = _cfg.Contrast = 100f;
                    _cfg.TintStrength = 0f;
                    MenuSystem.MarkDirty();
                }
            }
        }

        private static void ParticleRows(Ui ui, string label, Particles p, string tip)
        {
            ui.Tip(tip);
            ui.Toggle(label, ref p.On);
            using (ui.Disabled(!p.On))
            {
                ui.Slider(label + " amount", ref p.Amount, 10f, 300f, 0, "%");
                ui.Slider(label + " size", ref p.Size, 25f, 400f, 0, "%");
                ui.ColorPicker(label + " color", ref p.Color);
            }
        }
    }
}
