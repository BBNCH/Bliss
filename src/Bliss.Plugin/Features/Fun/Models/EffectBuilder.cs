using System;
using System.Collections.Generic;
using System.IO;
using Bliss.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Curve = UnityEngine.ParticleSystem.MinMaxCurve;
using Grad = UnityEngine.ParticleSystem.MinMaxGradient;

namespace Bliss.Features.Fun.Models
{
    internal sealed class EffectInstance : IDisposable
    {
        public readonly string Id;
        public readonly GameObject Root;
        public readonly List<ParticleSystem> Systems = new List<ParticleSystem>();
        public readonly List<Material> Materials = new List<Material>();
        private bool _emitting = true;

        public EffectInstance(string id)
        {
            Id = id;
            Root = new GameObject("Bliss.Effect." + id);
            Root.SetActive(false);
        }

        public bool Emitting
        {
            get => _emitting;
            set
            {
                if (value == _emitting) return;
                _emitting = value;
                foreach (var ps in Systems)
                {
                    if (ps == null) continue;
                    if (value) ps.Play(false);
                    else ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                }
            }
        }

        public void Start()
        {
            Root.SetActive(true);
            foreach (var ps in Systems) if (ps != null) ps.Play(false);
        }

        public void Dispose()
        {
            if (Root != null) UnityEngine.Object.Destroy(Root);
            foreach (var m in Materials) if (m != null) UnityEngine.Object.Destroy(m);
            Materials.Clear();
            Systems.Clear();
        }
    }

    internal static class EffectBuilder
    {
        private const float Inch = 0.0254f;
        private const float MaxRate = 160f;
        private const int MaxAlive = 500;
        private const float MaxBoost = 4f;
        private const float Forever = 100000f;

        private static readonly string[] Sections = { "m_PreEmissionOperators", "m_Emitters", "m_Initializers", "m_Operators", "m_ForceGenerators", "m_Constraints", "m_Renderers" };
        private static readonly HashSet<string> Drawn = new HashSet<string> { "C_OP_RenderSprites", "C_OP_RenderRopes", "C_OP_RenderTrails" };
        private static readonly HashSet<string> Kills = new HashSet<string>
        {
            "C_OP_Decay", "C_OP_FadeAndKill", "C_OP_FadeAndKillForTracers", "C_OP_DecayMaintainCount", "C_OP_DecayClampCount",
            "C_OP_EndCapTimedDecay", "C_OP_LifespanDecay",
        };
        private static readonly HashSet<string> Known = new HashSet<string>
        {
            "C_OP_ContinuousEmitter", "C_OP_InstantaneousEmitter", "C_OP_MaintainEmitter",
            "C_INIT_InitFloat", "C_INIT_RandomColor", "C_INIT_RandomSequence", "C_INIT_CreateWithinSphereTransform",
            "C_INIT_CreateWithinSphere", "C_INIT_PositionOffset", "C_INIT_CreateFromParentParticles", "C_INIT_RingWave",
            "C_INIT_VelocityRandom", "C_INIT_MoveBetweenPoints", "C_INIT_RandomLifeTime", "C_INIT_RandomRadius", "C_INIT_RandomAlpha",
            "C_INIT_RandomRotation", "C_INIT_RandomRotationSpeed", "C_INIT_RandomYawFlip", "C_INIT_PositionPlaceOnGround",
            "C_INIT_RandomTrailLength", "C_INIT_InitVec",
            "C_OP_BasicMovement", "C_OP_FadeAndKill", "C_OP_FadeIn", "C_OP_FadeOut", "C_OP_FadeInSimple", "C_OP_FadeOutSimple",
            "C_OP_Decay", "C_OP_PositionLock", "C_OP_InterpolateRadius", "C_OP_ColorInterpolate", "C_OP_Spin", "C_OP_SpinUpdate",
            "C_OP_MovementRotateParticleAroundAxis", "C_OP_AttractToControlPoint", "C_OP_SetToCP",
            "C_OP_RenderSprites", "C_OP_RenderRopes", "C_OP_RenderTrails",
        };
        private static readonly HashSet<string> _logged = new HashSet<string>();

        public static EffectInstance Build(ModelPack pack, ModelPack.Effect fx, EffectTextures textures)
        {
            var shader = BlissAssets.Get<Shader>("effectparticle");
            if (shader == null) { Log.Warn("Model effect: particle shader missing from bliss.bundle"); return null; }
            var b = new Builder(pack, fx, textures, shader);
            try { b.Add(fx.Root, null, 0f, 0); }
            catch (Exception ex)
            {
                Log.ErrorOnce("model.effect." + fx.Id, ex);
                b.Inst.Dispose();
                return null;
            }
            if (b.Skipped.Count > 0 && _logged.Add(pack.Dir + "|" + fx.Id))
                Log.Detail($"Model effect {fx.Label}: parts not drawn: {string.Join(", ", b.Skipped)}");
            b.Inst.Start();
            return b.Inst;
        }

        // Values

        private struct Span
        {
            public float Min, Max;
            public Span(float v) { Min = Max = v; }
            public Span(float a, float b) { Min = Mathf.Min(a, b); Max = Mathf.Max(a, b); }
            public float Mid => (Min + Max) * 0.5f;
            public Span Times(float k) => new Span(Min * k, Max * k);
            public Span Times(Span o) => new Span(Min * o.Min, Max * o.Max);
            public Span Plus(Span o) => new Span(Min + o.Min, Max + o.Max);
        }

        private sealed class Spawn
        {
            public float Radius, Inner;
            public Vector3 Bias = Vector3.one;
            public Vector3 Centre, Box;
            public bool Ring;
            public float RingRadius, RingPer, RingSpeed;
            public Spawn Copy() => (Spawn)MemberwiseClone();
        }

        private sealed class Sys
        {
            public Spawn Spawn;
            public float Rate, RatePeak, Duration = 5f, EmitDelay, Burst, BurstAt, Maintain;
            public AnimationCurve RateCurve;
            public bool Loop = true;
            public Span Life = new Span(1f), Radius = new Span(5f), Alpha = new Span(1f), Roll, SpinRandom, Trail = new Span(0.1f);
            public Color ColorMin = Color.white, ColorMax = Color.white;
            public bool Moves, Local, Dies, SpinUpdate;
            public Span Speed, Converge;
            public Vector3 VelMin, VelMax, Gravity, OrbitAxis = Vector3.up;
            public float Drag, Orbit, Spin, Flip, Radial;
            public int SeqMin, SeqMax, MaxParticles = 1000;
            public readonly List<JObject> Ops = new List<JObject>();
            public readonly List<JObject> Renderers = new List<JObject>();
        }

        private sealed class Part
        {
            public string Key;
            public bool Rope, Trail, Animate;
            public EffectTextures.Entry Tex;
            public ParticleSystemRenderMode Mode = ParticleSystemRenderMode.Billboard;
            public float Boost = 1f, Additive, AlphaFromRgb, RgbFromAlpha, Stretch = 1f;
            public Span SizeScale = new Span(1f), AlphaScale = new Span(1f);
            public Color Tint = Color.white;
        }

        private sealed class Builder
        {
            public readonly EffectInstance Inst;
            public readonly SortedSet<string> Skipped = new SortedSet<string>();
            private readonly ModelPack _pack;
            private readonly EffectTextures _tex;
            private readonly Shader _shader;
            private readonly float _k;
            private readonly Dictionary<string, JObject> _defs = new Dictionary<string, JObject>(StringComparer.OrdinalIgnoreCase);
            private readonly HashSet<string> _visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private uint _seed;

            public Builder(ModelPack pack, ModelPack.Effect fx, EffectTextures tex, Shader shader)
            {
                _pack = pack;
                _tex = tex;
                _shader = shader;
                _k = Inch * fx.Scale;
                _seed = (uint)UnityEngine.Random.Range(1, int.MaxValue);
                Inst = new EffectInstance(fx.Id);
            }

            private JObject Def(string name)
            {
                if (_defs.TryGetValue(name, out var d)) return d;
                string path = Path.Combine(_pack.EffectsDir, name + ".json");
                d = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
                if (d == null) Skipped.Add("missing " + name);
                _defs[name] = d;
                return d;
            }

            public void Add(string name, Spawn from, float delay, int depth)
            {
                if (depth > 8 || !_visiting.Add(name)) return;
                try
                {
                    var def = Def(name);
                    if (def == null) return;
                    foreach (string sec in Sections)
                        foreach (var o in Arr(def, sec))
                        {
                            string c = Cls(o);
                            if (c.Length > 0 && !Known.Contains(c)) Skipped.Add(c.Replace("C_OP_", "").Replace("C_INIT_", ""));
                        }
                    var s = Parse(def, from);
                    foreach (var child in Arr(def, "m_Children"))
                    {
                        if (Bool(child, "m_bEndCap", false) || Bool(child, "m_bDisableChild", false)) continue;
                        string cn = EffectTextures.Stem((string)child["m_ChildRef"]);
                        if (cn.Length > 0) Add(cn, s.Spawn, delay + Num(child, "m_flDelay", 0f), depth + 1);
                    }
                    if (s.Renderers.Count > 0) Make(name, s, delay);
                }
                finally { _visiting.Remove(name); }
            }

            // Reading a system

            private Sys Parse(JObject def, Spawn from)
            {
                var s = new Sys();
                var inits = Arr(def, "m_Initializers");
                bool fromParent = false;
                foreach (var o in inits) if (Cls(o) == "C_INIT_CreateFromParentParticles") fromParent = true;
                s.Spawn = fromParent && from != null ? from.Copy() : new Spawn();
                bool ownRing = false;

                var cc = Rgba(def["m_ConstantColor"], Color.white);
                s.ColorMin = s.ColorMax = new Color(cc.r, cc.g, cc.b, 1f);
                s.Alpha = new Span(cc.a);
                s.Life = new Span(Num(def, "m_flConstantLifespan", 1f));
                s.Radius = new Span(Num(def, "m_flConstantRadius", 5f));
                s.MaxParticles = Int(def, "m_nMaxParticles", 1000);

                foreach (var o in inits)
                {
                    switch (Cls(o))
                    {
                        case "C_INIT_InitFloat":
                        {
                            var v = Range(o["m_InputValue"], 0f, out bool known);
                            if (!known) break;
                            string how = Str(o, "m_nSetMethod", "");
                            switch (Int(o, "m_nOutputField", 3))
                            {
                                case 1: s.Life = Set(s.Life, v, how); break;
                                case 3: s.Radius = Set(s.Radius, v, how); break;
                                case 4: s.Roll = Set(s.Roll, v, how); break;
                                case 5: s.SpinRandom = Set(s.SpinRandom, v, how); break;
                                case 7: s.Alpha = Set(s.Alpha, v, how); break;
                                case 10: s.Trail = Set(s.Trail, v, how); break;
                            }
                            break;
                        }
                        case "C_INIT_RandomLifeTime": s.Life = new Span(Num(o, "m_fLifetimeMin", 0f), Num(o, "m_fLifetimeMax", 0f)); break;
                        case "C_INIT_RandomRadius": s.Radius = new Span(Num(o, "m_flRadiusMin", 1f), Num(o, "m_flRadiusMax", 1f)); break;
                        case "C_INIT_RandomAlpha": s.Alpha = new Span(Num(o, "m_nAlphaMin", 255f) / 255f, Num(o, "m_nAlphaMax", 255f) / 255f); break;
                        case "C_INIT_RandomRotation":
                        {
                            float d = Num(o, "m_flDegrees", 0f);
                            if (Int(o, "m_nFieldOutput", 4) == 4) s.Roll = new Span(d + Num(o, "m_flDegreesMin", 0f), d + Num(o, "m_flDegreesMax", 360f));
                            break;
                        }
                        case "C_INIT_RandomRotationSpeed":
                        {
                            float d = Num(o, "m_flDegrees", 0f), a = d + Num(o, "m_flDegreesMin", 0f), b = d + Num(o, "m_flDegreesMax", 360f);
                            float m = Mathf.Max(Mathf.Abs(a), Mathf.Abs(b));
                            s.SpinRandom = Bool(o, "m_bRandomlyFlipDirection", true) ? new Span(-m, m) : new Span(a, b);
                            break;
                        }
                        case "C_INIT_RandomColor":
                            s.ColorMin = Rgba(o["m_ColorMin"], Color.white);
                            s.ColorMax = Rgba(o["m_ColorMax"], Color.white);
                            break;
                        case "C_INIT_RandomSequence":
                            s.SeqMin = Int(o, "m_nSequenceMin", 0);
                            s.SeqMax = Int(o, "m_nSequenceMax", 0);
                            break;
                        case "C_INIT_RandomYawFlip": s.Flip = Mathf.Clamp01(Num(o, "m_flPercent", 0.5f)); break;
                        case "C_INIT_RandomTrailLength": s.Trail = new Span(Num(o, "m_flMinLength", 0.1f), Num(o, "m_flMaxLength", 0.1f)); break;
                        case "C_INIT_CreateWithinSphere":
                        case "C_INIT_CreateWithinSphereTransform":
                        {
                            var sp = s.Spawn;
                            sp.Radius = Mathf.Max(0f, Num(o, "m_fRadiusMax", 0f)) * _k;
                            sp.Inner = Mathf.Clamp(Num(o, "m_fRadiusMin", 0f) * _k, 0f, sp.Radius);
                            var bias = Abs(U(Vec(o["m_vecDistanceBias"], Vector3.one)));
                            sp.Bias = new Vector3(Mathf.Max(bias.x, 0.001f), Mathf.Max(bias.y, 0.001f), Mathf.Max(bias.z, 0.001f));
                            s.Speed = new Span(Num(o, "m_fSpeedMin", 0f) * _k, Num(o, "m_fSpeedMax", 0f) * _k);
                            AddVelocity(s, o["m_LocalCoordinateSystemSpeedMin"], o["m_LocalCoordinateSystemSpeedMax"]);
                            break;
                        }
                        case "C_INIT_PositionOffset":
                        {
                            Vector3 a = U(Vec(o["m_OffsetMin"], Vector3.zero)) * _k, b = U(Vec(o["m_OffsetMax"], Vector3.zero)) * _k;
                            s.Spawn.Centre += (a + b) * 0.5f;
                            s.Spawn.Box += Abs(b - a);
                            break;
                        }
                        case "C_INIT_RingWave":
                        {
                            var sp = s.Spawn;
                            sp.Ring = true;
                            ownRing = true;
                            sp.RingRadius = Mathf.Max(0f, Num(o, "m_flInitialRadius", 0f)) * _k;
                            float per = Num(o, "m_flParticlesPerOrbit", -1f);
                            sp.RingPer = Bool(o, "m_bEvenDistribution", false) && per > 0f ? per : 0f;
                            s.Speed = new Span(Num(o, "m_flInitialSpeedMin", 0f) * _k, Num(o, "m_flInitialSpeedMax", 0f) * _k);
                            break;
                        }
                        case "C_INIT_PositionPlaceOnGround": s.Spawn.Centre.y += Num(o, "m_flOffset", 0f) * _k; break;
                        case "C_INIT_VelocityRandom":
                            s.Speed = s.Speed.Plus(new Span(Num(o, "m_fSpeedMin", 0f) * _k, Num(o, "m_fSpeedMax", 0f) * _k));
                            AddVelocity(s, o["m_LocalCoordinateSystemSpeedMin"], o["m_LocalCoordinateSystemSpeedMax"]);
                            break;
                        case "C_INIT_MoveBetweenPoints":
                            s.Converge = new Span(Num(o, "m_flSpeedMin", 1f), Num(o, "m_flSpeedMax", 1f)).Times(_k);
                            break;
                    }
                }

                float raw = 0f;
                foreach (var o in Arr(def, "m_Emitters"))
                {
                    switch (Cls(o))
                    {
                        case "C_OP_ContinuousEmitter":
                        {
                            var rate = o["m_flEmitRate"];
                            if (AgeCurve(rate, out var curve, out float period, out float peak, out float avg))
                            {
                                if (curve != null) { s.RateCurve = curve; s.RatePeak = peak; s.Duration = period; }
                                raw += avg;
                            }
                            else raw += Mathf.Max(0f, Range(rate, 100f, out _).Mid);
                            s.EmitDelay = Mathf.Max(s.EmitDelay, Num(o, "m_flStartTime", 0f));
                            float window = Num(o, "m_flEmissionDuration", 0f);
                            if (window > 0f && s.RateCurve == null) { s.Loop = false; s.Duration = window; }
                            break;
                        }
                        case "C_OP_InstantaneousEmitter":
                            s.Burst += Mathf.Max(0f, Range(o["m_nParticlesToEmit"], 100f, out _).Mid);
                            s.BurstAt = Num(o, "m_flStartTime", 0f);
                            break;
                        case "C_OP_MaintainEmitter":
                            s.Maintain += Mathf.Max(0f, Range(o["m_nParticlesToMaintain"], 100f, out _).Mid);
                            break;
                    }
                }
                if (ownRing && s.Spawn.RingPer > 0f) s.Spawn.RingSpeed = raw / s.Spawn.RingPer;
                else if (ownRing) s.Spawn.RingSpeed = 0f;

                foreach (var o in Arr(def, "m_Operators"))
                {
                    if (o is JObject jo) s.Ops.Add(jo);
                    string c = Cls(o);
                    if (Kills.Contains(c)) s.Dies = true;
                    switch (c)
                    {
                        case "C_OP_BasicMovement":
                        {
                            s.Moves = true;
                            s.Gravity += U(Vec(o["m_Gravity"], Vector3.zero)) * _k;
                            float drag = Mathf.Clamp(Num(o, "m_fDrag", 0f), 0f, 0.99f);
                            s.Drag = Mathf.Max(s.Drag, -30f * Mathf.Log(1f - drag));
                            break;
                        }
                        case "C_OP_PositionLock": s.Local = true; break;
                        case "C_OP_Spin": s.Spin += Num(o, "m_nSpinRateDegrees", 0f); break;
                        case "C_OP_SpinUpdate": s.SpinUpdate = true; break;
                        case "C_OP_MovementRotateParticleAroundAxis":
                        {
                            var axis = U(Vec(o["m_vecRotAxis"], new Vector3(0f, 0f, 1f)));
                            s.OrbitAxis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.up;
                            s.Orbit = Num(o, "m_flRotRate", 180f) * Mathf.Deg2Rad;
                            break;
                        }
                    }
                }
                foreach (var r in Arr(def, "m_Renderers"))
                    if (Drawn.Contains(Cls(r)) && !Bool(r, "m_bOnlyRenderInEffectsBloomPass", false) && !Bool(r, "m_bRefract", false))
                        s.Renderers.Add((JObject)r);

                if (s.Converge.Max > 0f && s.Moves)
                {
                    var sp = s.Spawn;
                    float dist = Mathf.Max(0.005f, sp.Radius * 0.75f + (sp.Box.x + sp.Box.y + sp.Box.z) / 6f);
                    s.Radial = -s.Converge.Mid;
                    s.Life = new Span(Mathf.Clamp(dist / Mathf.Max(s.Converge.Max, 1e-4f), 0.05f, 10f), Mathf.Clamp(dist / Mathf.Max(s.Converge.Min, 1e-4f), 0.05f, 10f));
                }
                s.Life = new Span(Mathf.Max(0.02f, s.Life.Min), Mathf.Max(0.02f, s.Life.Max));
                if (!s.Dies) s.Life = new Span(Forever);
                if (s.Maintain > 0f && s.Dies) raw += s.Maintain / Mathf.Max(0.05f, s.Life.Mid);

                if (raw <= 0f && s.RateCurve == null && (s.Burst > 0f || s.Maintain > 0f))
                {
                    if (!s.Dies) { s.Loop = false; s.Duration = s.BurstAt + 0.1f; }
                    else s.Duration = Mathf.Max(0.5f, s.BurstAt + s.Life.Max + 0.25f);
                }
                s.Rate = raw;
                return s;
            }

            private void AddVelocity(Sys s, JToken min, JToken max)
            {
                Vector3 a = U(Vec(min, Vector3.zero)) * _k, b = U(Vec(max, Vector3.zero)) * _k;
                s.VelMin += Vector3.Min(a, b);
                s.VelMax += Vector3.Max(a, b);
            }

            // Unity systems

            private void Make(string name, Sys s, float delay)
            {
                var parts = new List<Part>();
                Part ribbon = null;
                foreach (var r in s.Renderers)
                {
                    var p = Describe(r);
                    if (p.Rope)
                    {
                        if (ribbon == null) ribbon = p;
                        else ribbon.Boost = Mathf.Min(MaxBoost, ribbon.Boost * 1.5f);
                        continue;
                    }
                    var same = parts.Find(q => q.Key == p.Key);
                    if (same != null) { same.Boost = Mathf.Min(MaxBoost, same.Boost * 1.5f); continue; }
                    parts.Add(p);
                }
                uint seed = _seed++;
                if (parts.Count == 0) { MakeSystem(name, s, null, ribbon, delay, seed); return; }
                for (int i = 0; i < parts.Count; i++) MakeSystem(i == 0 ? name : name + "." + i, s, parts[i], i == 0 ? ribbon : null, delay, seed);
            }

            private Part Describe(JObject r)
            {
                string cls = Cls(r);
                var p = new Part { Rope = cls == "C_OP_RenderRopes", Trail = cls == "C_OP_RenderTrails", Key = r.ToString(Formatting.None) };
                string texture = null, channels = "";
                if (r["m_vecTexturesInput"] is JArray inputs)
                    foreach (var t in inputs)
                    {
                        if (!(t is JObject to) || to["m_hTexture"] == null) continue;
                        if (Str(to, "m_nTextureType", "").Contains("MOTIONVEC") || Str(to, "m_nTextureType", "").Contains("NORMAL")) continue;
                        texture = (string)to["m_hTexture"];
                        channels = Str(to, "m_nTextureChannels", "");
                        break;
                    }
                if (texture == null && r["m_hTexture"] != null) texture = (string)r["m_hTexture"];
                p.Tex = _tex.Get(texture);
                p.RgbFromAlpha = channels == "SPRITECARD_TEXTURE_CHANNEL_MIX_A" || channels.StartsWith("SPRITECARD_TEXTURE_CHANNEL_MIX_A_") ? 1f : 0f;
                p.AlphaFromRgb = channels.EndsWith("RGBALPHA") ? 1f : 0f;
                string ori = Str(r, "m_nOrientationType", "");
                p.Mode = p.Trail ? ParticleSystemRenderMode.Stretch
                    : ori.Contains("SCREEN_Z") ? ParticleSystemRenderMode.VerticalBillboard
                    : ori.Contains("WORLD_Z") ? ParticleSystemRenderMode.HorizontalBillboard
                    : ParticleSystemRenderMode.Billboard;
                p.SizeScale = Range(r["m_flRadiusScale"], 1f, out _);
                p.AlphaScale = Range(r["m_flAlphaScale"], 1f, out _);
                p.Tint = Tint(r["m_vecColorScale"]);
                float self = Num(r, "m_flSelfIllumAmount", 0f), diffuse = Num(r, "m_flDiffuseAmount", 1f);
                float over = Num(r, "m_flOverbrightFactor", 1f), addSelf = Num(r, "m_flAddSelfAmount", 0f);
                p.Boost = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0f, (self + 0.6f * diffuse) * over * (1f + 0.5f * addSelf))), 0.3f, MaxBoost);
                string blend = Str(r, "m_nOutputBlendMode", "");
                p.Additive = Bool(r, "m_bAdditive", false) || blend == "PARTICLE_OUTPUT_BLEND_MODE_ADD" || blend == "PARTICLE_OUTPUT_BLEND_MODE_BLEND_ADD" ? 1f
                    : blend == "PARTICLE_OUTPUT_BLEND_MODE_HALF_BLEND_ADD" ? 0.5f : 0f;
                p.Stretch = Num(r, "m_flLengthScale", 1f);
                p.Animate = Str(r, "m_nAnimationType", "") == "ANIMATION_TYPE_FIT_LIFETIME";
                return p;
            }

            private void MakeSystem(string name, Sys s, Part part, Part ribbon, float delay, uint seed)
            {
                var look = part ?? ribbon;
                var go = new GameObject(name);
                go.transform.SetParent(Inst.Root.transform, false);
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.useAutoRandomSeed = false;
                ps.randomSeed = seed;

                float rate = s.Rate, thin = rate > MaxRate ? rate / MaxRate : 1f;
                var alpha = s.Alpha.Times(look.AlphaScale.Mid * thin);
                float boost = look.Boost;
                alpha = new Span(Mathf.Clamp01(alpha.Min), Mathf.Clamp01(alpha.Max));

                var main = ps.main;
                main.playOnAwake = false;
                main.loop = s.Loop;
                main.duration = Mathf.Max(0.05f, s.Duration);
                main.startDelay = delay + s.EmitDelay;
                main.startLifetime = new Curve(s.Life.Min, s.Life.Max);
                var size = s.Radius.Times(look.SizeScale).Times(2f * _k);
                main.startSize = new Curve(Mathf.Max(1e-4f, size.Min), Mathf.Max(1e-4f, size.Max));
                main.startSpeed = s.Moves ? new Curve(s.Speed.Min, s.Speed.Max) : new Curve(0f, 0f);
                var roll = s.Roll.Max - s.Roll.Min >= 359f ? new Span(0f, 360f) : s.Roll;
                main.startRotation = new Curve(roll.Min * Mathf.Deg2Rad, roll.Max * Mathf.Deg2Rad);
                main.simulationSpace = s.Local ? ParticleSystemSimulationSpace.Local : ParticleSystemSimulationSpace.World;
                main.scalingMode = ParticleSystemScalingMode.Local;
                main.gravityModifier = 0f;
                main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
                float shown = (s.RateCurve != null ? s.RatePeak / thin : rate / thin) * Mathf.Min(s.Life.Max, 30f) + s.Burst + s.Maintain + 4f;
                main.maxParticles = Mathf.Clamp(Mathf.CeilToInt(shown * 1.25f), 4, Mathf.Min(MaxAlive, Mathf.Max(4, s.MaxParticles)));

                Color tint = look.Tint;
                Color c0 = Mul(s.ColorMin, tint), c1 = Mul(s.ColorMax, tint);
                AlphaKeys(s.Ops, Mathf.Min(s.Life.Mid, 30f), out var at, out var av);
                var lerp = Last(s.Ops, "C_OP_ColorInterpolate");
                var col = ps.colorOverLifetime;
                col.enabled = true;
                if (lerp != null)
                {
                    Color fade = Mul(Rgba(lerp["m_ColorFade"], Color.white), tint);
                    float t0 = Num(lerp, "m_flFadeStartTime", 0f), t1 = Num(lerp, "m_flFadeEndTime", 1f);
                    main.startColor = new Grad(new Color(1f, 1f, 1f, alpha.Min), new Color(1f, 1f, 1f, alpha.Max));
                    col.color = new Grad(GradientOf(c0, fade, t0, t1, at, av), GradientOf(c1, fade, t0, t1, at, av));
                }
                else
                {
                    main.startColor = new Grad(new Color(c0.r, c0.g, c0.b, alpha.Min), new Color(c1.r, c1.g, c1.b, alpha.Max));
                    col.color = new Grad(GradientOf(Color.white, Color.white, 0f, 1f, at, av));
                }

                var em = ps.emission;
                em.enabled = true;
                em.rateOverTime = s.RateCurve != null ? new Curve(s.RatePeak / thin, s.RateCurve) : new Curve(rate / thin);
                var bursts = new List<ParticleSystem.Burst>();
                if (s.Burst >= 1f) bursts.Add(new ParticleSystem.Burst(s.BurstAt, (short)Mathf.Min(s.Burst, MaxAlive)));
                if (s.Maintain >= 1f) bursts.Add(new ParticleSystem.Burst(0f, (short)Mathf.Min(s.Maintain, MaxAlive)));
                em.SetBursts(bursts.ToArray());

                Shape(ps, s.Spawn);

                var vol = ps.velocityOverLifetime;
                Vector3 orbit = s.OrbitAxis * s.Orbit;
                if (s.Moves && s.Dies && s.Drag > 0.05f)
                {
                    float k = s.Drag, life = Mathf.Clamp(s.Life.Mid, 0.05f, 30f);
                    Vector3 lo = s.VelMin, hi = s.VelMax, g = s.Gravity;
                    main.startSpeed = new Curve(0f, 0f);
                    vol.enabled = true;
                    vol.space = ParticleSystemSimulationSpace.Local;
                    vol.x = new Curve(1f, Damped(lo.x, g.x, 0f, k, life), Damped(hi.x, g.x, 0f, k, life));
                    vol.y = new Curve(1f, Damped(lo.y, g.y, 0f, k, life), Damped(hi.y, g.y, 0f, k, life));
                    vol.z = new Curve(1f, Damped(lo.z, g.z, 0f, k, life), Damped(hi.z, g.z, 0f, k, life));
                    vol.radial = new Curve(1f, Damped(s.Speed.Min, 0f, s.Radial, k, life), Damped(s.Speed.Max, 0f, s.Radial, k, life));
                    vol.orbitalX = new Curve(1f, Flat(orbit.x), Flat(orbit.x));
                    vol.orbitalY = new Curve(1f, Flat(orbit.y), Flat(orbit.y));
                    vol.orbitalZ = new Curve(1f, Flat(orbit.z), Flat(orbit.z));
                }
                else
                {
                    bool linear = s.Moves && (s.VelMin != Vector3.zero || s.VelMax != Vector3.zero);
                    bool radial = s.Moves && s.Radial != 0f;
                    if (linear || radial || s.Orbit != 0f)
                    {
                        vol.enabled = true;
                        vol.space = ParticleSystemSimulationSpace.Local;
                        Vector3 lo = linear ? s.VelMin : Vector3.zero, hi = linear ? s.VelMax : Vector3.zero;
                        vol.x = new Curve(lo.x, hi.x);
                        vol.y = new Curve(lo.y, hi.y);
                        vol.z = new Curve(lo.z, hi.z);
                        vol.orbitalX = new Curve(orbit.x, orbit.x);
                        vol.orbitalY = new Curve(orbit.y, orbit.y);
                        vol.orbitalZ = new Curve(orbit.z, orbit.z);
                        vol.radial = new Curve(radial ? s.Radial : 0f, radial ? s.Radial : 0f);
                    }
                    if (s.Moves && s.Gravity.sqrMagnitude > 1e-10f)
                    {
                        var force = ps.forceOverLifetime;
                        force.enabled = true;
                        force.space = ParticleSystemSimulationSpace.World;
                        force.x = new Curve(s.Gravity.x);
                        force.y = new Curve(s.Gravity.y);
                        force.z = new Curve(s.Gravity.z);
                    }
                }
                var grow = SizeCurve(s.Ops);
                if (grow != null)
                {
                    var sz = ps.sizeOverLifetime;
                    sz.enabled = true;
                    sz.size = new Curve(1f, grow);
                }
                var spin = new Span(s.Spin).Plus(s.SpinUpdate ? s.SpinRandom : new Span(0f));
                if (spin.Min != 0f || spin.Max != 0f)
                {
                    var rot = ps.rotationOverLifetime;
                    rot.enabled = true;
                    rot.z = new Curve(spin.Min * Mathf.Deg2Rad, spin.Max * Mathf.Deg2Rad);
                }

                var rend = go.GetComponent<ParticleSystemRenderer>();
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
                rend.sortMode = ParticleSystemSortMode.Distance;
                rend.maxParticleSize = 2f;
                if (part != null)
                {
                    Sheet(ps, part, s);
                    rend.renderMode = part.Mode;
                    rend.material = MaterialFor(name, part, boost);
                    if (part.Trail) { rend.velocityScale = Mathf.Max(0f, s.Trail.Mid * part.Stretch); rend.lengthScale = 1f; }
                    if (s.Flip > 0f) rend.flip = new Vector3(s.Flip, 0f, 0f);
                }
                else rend.renderMode = ParticleSystemRenderMode.None;
                if (ribbon != null)
                {
                    var tr = ps.trails;
                    tr.enabled = true;
                    tr.mode = ParticleSystemTrailMode.Ribbon;
                    tr.ribbonCount = 1;
                    tr.textureMode = ParticleSystemTrailTextureMode.Stretch;
                    tr.sizeAffectsWidth = true;
                    tr.inheritParticleColor = true;
                    tr.dieWithParticles = true;
                    tr.widthOverTrail = new Curve(Mathf.Max(0.01f, ribbon.SizeScale.Mid));
                    rend.trailMaterial = MaterialFor(name + ".rope", ribbon, part == null ? boost : ribbon.Boost);
                }
                Inst.Systems.Add(ps);
            }

            private static void Shape(ParticleSystem ps, Spawn sp)
            {
                var sh = ps.shape;
                sh.enabled = true;
                sh.position = sp.Centre;
                if (sp.Ring)
                {
                    sh.shapeType = ParticleSystemShapeType.Circle;
                    sh.radius = Mathf.Max(sp.RingRadius, 0.0005f);
                    sh.radiusThickness = 0f;
                    sh.arc = 360f;
                    sh.rotation = new Vector3(90f, 0f, 0f);
                    if (sp.RingSpeed > 0f)
                    {
                        sh.arcMode = ParticleSystemShapeMultiModeValue.Loop;
                        sh.arcSpeed = new Curve(sp.RingSpeed);
                    }
                    else sh.arcMode = ParticleSystemShapeMultiModeValue.Random;
                }
                else if (sp.Radius <= 0.0005f && sp.Box.sqrMagnitude > 1e-8f)
                {
                    sh.shapeType = ParticleSystemShapeType.Box;
                    sh.scale = Vector3.Max(sp.Box, new Vector3(0.0005f, 0.0005f, 0.0005f));
                    sh.randomDirectionAmount = 1f;
                }
                else
                {
                    float half = (sp.Box.x + sp.Box.y + sp.Box.z) / 6f;
                    sh.shapeType = ParticleSystemShapeType.Sphere;
                    sh.radius = Mathf.Max(sp.Radius + half, 0.0005f);
                    sh.radiusThickness = sp.Radius > 0f && half <= 0f ? Mathf.Clamp01((sp.Radius - sp.Inner) / sp.Radius) : 1f;
                    sh.scale = sp.Bias;
                }
            }

            private static void Sheet(ParticleSystem ps, Part part, Sys s)
            {
                var tex = part.Tex;
                if (tex.Cols <= 1 && tex.Rows <= 1) return;
                var ts = ps.textureSheetAnimation;
                ts.enabled = true;
                ts.mode = ParticleSystemAnimationMode.Grid;
                ts.numTilesX = tex.Cols;
                ts.numTilesY = tex.Rows;
                ts.animation = ParticleSystemAnimationType.SingleRow;
                if (s.SeqMax > s.SeqMin && tex.Rows > 1) ts.rowMode = ParticleSystemAnimationRowMode.Random;
                else
                {
                    ts.rowMode = ParticleSystemAnimationRowMode.Custom;
                    ts.rowIndex = Mathf.Clamp(s.SeqMin, 0, tex.Rows - 1);
                }
                ts.frameOverTime = part.Animate && tex.Cols > 1 ? new Curve(1f, AnimationCurve.Linear(0f, 0f, 1f, 0.999f)) : new Curve(0f);
                ts.cycleCount = 1;
            }

            private Material MaterialFor(string name, Part p, float boost)
            {
                var m = new Material(_shader) { name = "Bliss.Fx." + name, hideFlags = HideFlags.DontSave };
                m.mainTexture = p.Tex.Texture;
                m.SetFloat("_Boost", boost);
                m.SetFloat("_AddSelf", p.Additive);
                m.SetFloat("_AlphaFromRgb", p.AlphaFromRgb);
                m.SetFloat("_RgbFromAlpha", p.RgbFromAlpha);
                Inst.Materials.Add(m);
                return m;
            }
        }

        private static void AlphaKeys(List<JObject> ops, float life, out float[] at, out float[] av)
        {
            var t = new List<float> { 0f, 1f };
            bool any = false;
            foreach (var o in ops)
            {
                switch (Cls(o))
                {
                    case "C_OP_FadeAndKill":
                        t.Add(Num(o, "m_flStartFadeInTime", 0f)); t.Add(Num(o, "m_flEndFadeInTime", 0.5f));
                        t.Add(Num(o, "m_flStartFadeOutTime", 0.5f)); t.Add(Num(o, "m_flEndFadeOutTime", 1f));
                        any = true; break;
                    case "C_OP_FadeIn": case "C_OP_FadeInSimple": t.Add(FadeSpan(o, life, true)); any = true; break;
                    case "C_OP_FadeOut": case "C_OP_FadeOutSimple": t.Add(1f - FadeSpan(o, life, false)); any = true; break;
                }
            }
            if (!any) { at = new[] { 0f, 1f }; av = new[] { 1f, 1f }; return; }
            t.Sort();
            var keys = new List<float>();
            foreach (float x in t)
            {
                float c = Mathf.Clamp01(x);
                if (keys.Count == 0 || c - keys[keys.Count - 1] > 0.01f) keys.Add(c);
            }
            if (keys.Count > 8)
            {
                keys.Clear();
                for (int i = 0; i < 8; i++) keys.Add(i / 7f);
            }
            at = keys.ToArray();
            av = new float[at.Length];
            for (int i = 0; i < at.Length; i++) av[i] = FadeAt(ops, at[i], life);
        }

        private static float FadeSpan(JObject o, float life, bool fadeIn)
        {
            string c = Cls(o);
            float d = c.EndsWith("Simple") ? Num(o, fadeIn ? "m_flFadeInTime" : "m_flFadeOutTime", 0.25f)
                : (Num(o, fadeIn ? "m_flFadeInTimeMin" : "m_flFadeOutTimeMin", 0.25f) + Num(o, fadeIn ? "m_flFadeInTimeMax" : "m_flFadeOutTimeMax", 0.25f)) * 0.5f;
            if (!c.EndsWith("Simple") && !Bool(o, "m_bProportional", true)) d /= Mathf.Max(life, 0.01f);
            return Mathf.Clamp(d, 0.001f, 1f);
        }

        private static float FadeAt(List<JObject> ops, float t, float life)
        {
            float a = 1f;
            foreach (var o in ops)
            {
                string c = Cls(o);
                if (c == "C_OP_FadeAndKill")
                {
                    float s0 = Num(o, "m_flStartFadeInTime", 0f), e0 = Num(o, "m_flEndFadeInTime", 0.5f);
                    float s1 = Num(o, "m_flStartFadeOutTime", 0.5f), e1 = Num(o, "m_flEndFadeOutTime", 1f);
                    float a0 = Num(o, "m_flStartAlpha", 1f), a1 = Num(o, "m_flEndAlpha", 0f);
                    float v = t < s0 ? a0 : t < e0 ? Mathf.Lerp(a0, 1f, (t - s0) / Mathf.Max(e0 - s0, 1e-4f)) : 1f;
                    if (t >= s1) v = Mathf.Min(v, t >= e1 ? a1 : Mathf.Lerp(1f, a1, (t - s1) / Mathf.Max(e1 - s1, 1e-4f)));
                    a *= v;
                }
                else if (c == "C_OP_FadeIn" || c == "C_OP_FadeInSimple") a *= Mathf.Clamp01(t / FadeSpan(o, life, true));
                else if (c == "C_OP_FadeOut" || c == "C_OP_FadeOutSimple") a *= Mathf.Clamp01((1f - t) / FadeSpan(o, life, false));
            }
            return Mathf.Clamp01(a);
        }

        private static AnimationCurve SizeCurve(List<JObject> ops)
        {
            bool any = false;
            foreach (var o in ops) if (Cls(o) == "C_OP_InterpolateRadius") any = true;
            if (!any) return null;
            var keys = new Keyframe[13];
            for (int i = 0; i < keys.Length; i++)
            {
                float t = i / (keys.Length - 1f), s = 1f;
                foreach (var o in ops)
                {
                    if (Cls(o) != "C_OP_InterpolateRadius") continue;
                    float t0 = Num(o, "m_flStartTime", 0f), t1 = Num(o, "m_flEndTime", 1f);
                    if (t < t0) continue;
                    float f = t >= t1 ? 1f : (t - t0) / Mathf.Max(t1 - t0, 1e-4f);
                    s = Mathf.Lerp(Num(o, "m_flStartScale", 1f), Num(o, "m_flEndScale", 1f), Bias(f, Num(o, "m_flBias", 0.5f)));
                }
                keys[i] = new Keyframe(t, Mathf.Max(0f, s));
            }
            var curve = new AnimationCurve(keys);
            for (int i = 0; i < keys.Length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }

        private static AnimationCurve Damped(float a, float g, float c, float k, float life)
        {
            var keys = new Keyframe[9];
            for (int i = 0; i < keys.Length; i++)
            {
                float t = i / (keys.Length - 1f), e = Mathf.Exp(-k * life * t);
                keys[i] = new Keyframe(t, a * e + g / k * (1f - e) + c);
            }
            var curve = new AnimationCurve(keys);
            for (int i = 0; i < keys.Length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }

        private static AnimationCurve Flat(float v) => new AnimationCurve(new Keyframe(0f, v), new Keyframe(1f, v));

        private static float Bias(float x, float b)
        {
            b = Mathf.Clamp(b, 0.001f, 0.999f);
            return Mathf.Pow(Mathf.Clamp01(x), Mathf.Log(b) / Mathf.Log(0.5f));
        }

        private static UnityEngine.Gradient GradientOf(Color from, Color to, float t0, float t1, float[] at, float[] av)
        {
            var g = new UnityEngine.Gradient();
            var ck = t1 > t0 + 0.001f
                ? new[] { new GradientColorKey(from, Mathf.Clamp01(t0)), new GradientColorKey(to, Mathf.Clamp01(t1)) }
                : new[] { new GradientColorKey(to, 0f), new GradientColorKey(to, 1f) };
            var ak = new GradientAlphaKey[at.Length];
            for (int i = 0; i < at.Length; i++) ak[i] = new GradientAlphaKey(av[i], at[i]);
            g.SetKeys(ck, ak);
            return g;
        }

        private static bool AgeCurve(JToken t, out AnimationCurve curve, out float period, out float peak, out float avg)
        {
            curve = null; period = 0f; peak = 0f; avg = 0f;
            if (!(t is JObject o) || Str(o, "m_nType", "") != "PF_TYPE_COLLECTION_AGE") return false;
            var spline = o["m_Curve"]?["m_spline"] as JArray;
            if (spline == null || spline.Count == 0) return false;
            var pts = new List<Vector4>();
            foreach (var p in spline)
                if (p is JObject k) pts.Add(new Vector4(Num(k, "x", 0f), Num(k, "y", 0f), Num(k, "m_flSlopeIncoming", 0f), Num(k, "m_flSlopeOutgoing", 0f)));
            pts.Sort((a, b) => a.x.CompareTo(b.x));
            float lastX = pts[pts.Count - 1].x, lastY = pts[pts.Count - 1].y;
            foreach (var p in pts) peak = Mathf.Max(peak, p.y);
            if (lastX <= 0.01f || peak <= 0f) return false;
            bool looped = Str(o, "m_nInputMode", "") == "PF_INPUT_MODE_LOOPED";
            if (!looped && lastY > 0.01f * peak) { avg = lastY; return true; }
            float domain = o["m_Curve"]?["m_vDomainMaxs"] is JArray d && d.Count > 0 ? (float)d[0] : lastX;
            period = looped ? lastX : Mathf.Max(domain, lastX + 0.25f);
            var keys = new Keyframe[pts.Count];
            for (int i = 0; i < pts.Count; i++)
                keys[i] = new Keyframe(pts[i].x / period, pts[i].y / peak, pts[i].z * period / peak, pts[i].w * period / peak);
            curve = new AnimationCurve(keys);
            float sum = 0f;
            for (int i = 0; i < 64; i++) sum += Mathf.Max(0f, curve.Evaluate((i + 0.5f) / 64f));
            avg = sum / 64f * peak;
            return true;
        }

        // Json helpers

        private static readonly JArray Empty = new JArray();

        private static JArray Arr(JObject o, string key) => o[key] as JArray ?? Empty;
        private static string Cls(JToken o) => (o as JObject)?["_class"]?.ToString() ?? "";
        private static string Str(JToken o, string key, string def) => (o as JObject)?[key]?.ToString() ?? def;
        private static JObject Last(List<JObject> ops, string cls) { JObject hit = null; foreach (var o in ops) if (Cls(o) == cls) hit = o; return hit; }

        private static bool Bool(JToken o, string key, bool def)
        {
            var t = (o as JObject)?[key];
            if (t == null) return def;
            if (t.Type == JTokenType.Boolean) return (bool)t;
            if (t.Type == JTokenType.String) { string s = (string)t; return s.EndsWith("_TRUE") || s == "true"; }
            if (t.Type == JTokenType.Integer) return (int)t != 0;
            return def;
        }

        private static float Num(JToken o, string key, float def)
        {
            var t = (o as JObject)?[key];
            if (t == null || t.Type == JTokenType.Null) return def;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (float)t;
            if (t.Type == JTokenType.Boolean) return (bool)t ? 1f : 0f;
            if (t is JObject) { var r = Range(t, def, out bool known); return known ? r.Mid : def; }
            return def;
        }

        private static int Int(JToken o, string key, int def) => Mathf.RoundToInt(Num(o, key, def));

        private static Span Set(Span cur, Span v, string how)
        {
            if (how.Contains("SCALE")) return cur.Times(v);
            if (how.Contains("ADD")) return cur.Plus(v);
            return v;
        }

        private static Span Range(JToken t, float def, out bool known)
        {
            known = true;
            if (t == null || t.Type == JTokenType.Null) return new Span(def);
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return new Span((float)t);
            if (!(t is JObject o)) { known = false; return new Span(def); }
            string type = Str(o, "m_nType", "PF_TYPE_LITERAL");
            float lit = Num(o, "m_flLiteralValue", 0f);
            Span s;
            switch (type)
            {
                case "PF_TYPE_LITERAL": s = new Span(lit); break;
                case "PF_TYPE_RANDOM_UNIFORM":
                case "PF_TYPE_RANDOM_BIASED":
                {
                    float a = Num(o, "m_flRandomMin", 0f), b = Num(o, "m_flRandomMax", 1f);
                    s = new Span(a, b);
                    if (Bool(o, "m_bHasRandomSignFlip", false)) { float m = Mathf.Max(Mathf.Abs(a), Mathf.Abs(b)); s = new Span(-m, m); }
                    break;
                }
                case "PF_TYPE_PARTICLE_DETAIL_LEVEL":
                    s = new Span(Mathf.Max(Mathf.Max(Num(o, "m_flLOD0", 0f), Num(o, "m_flLOD1", 0f)), Mathf.Max(Num(o, "m_flLOD2", 0f), Num(o, "m_flLOD3", 0f))));
                    break;
                case "PF_TYPE_PARTICLE_NOISE": s = new Span(Num(o, "m_flNoiseOutputMin", 0f), Num(o, "m_flNoiseOutputMax", 1f)); break;
                default: known = false; return new Span(def);
            }
            string map = Str(o, "m_nMapType", "PF_MAP_TYPE_DIRECT");
            if (map == "PF_MAP_TYPE_MULT") s = s.Times(Num(o, "m_flMultFactor", 1f));
            else if (map.StartsWith("PF_MAP_TYPE_REMAP"))
            {
                float i0 = Num(o, "m_flInput0", 0f), i1 = Num(o, "m_flInput1", 1f), o0 = Num(o, "m_flOutput0", 0f), o1 = Num(o, "m_flOutput1", 1f);
                float R(float x) => Mathf.Lerp(o0, o1, Mathf.Abs(i1 - i0) < 1e-6f ? 0f : Mathf.Clamp01((x - i0) / (i1 - i0)));
                s = new Span(R(s.Min), R(s.Max));
            }
            return s;
        }

        private static Vector3 Vec(JToken t, Vector3 def)
        {
            if (t is JArray a && a.Count >= 3) return new Vector3((float)a[0], (float)a[1], (float)a[2]);
            if (t is JObject o)
            {
                string type = Str(o, "m_nType", "");
                if (type == "PVEC_TYPE_LITERAL" && o["m_vLiteralValue"] is JArray v && v.Count >= 3) return new Vector3((float)v[0], (float)v[1], (float)v[2]);
            }
            return def;
        }

        private static Color Tint(JToken t)
        {
            if (t is JObject o)
            {
                string type = Str(o, "m_nType", "");
                if (type == "PVEC_TYPE_LITERAL_COLOR") return Rgba(o["m_LiteralColor"], Color.white);
                if (type == "PVEC_TYPE_LITERAL" && o["m_vLiteralValue"] is JArray v && v.Count >= 3)
                    return new Color(Mathf.Clamp01((float)v[0]), Mathf.Clamp01((float)v[1]), Mathf.Clamp01((float)v[2]), 1f);
                return Color.white;
            }
            if (t is JArray a && a.Count >= 3)
            {
                float r = (float)a[0], g = (float)a[1], b = (float)a[2];
                float k = r > 1.001f || g > 1.001f || b > 1.001f ? 1f / 255f : 1f;
                return new Color(Mathf.Clamp01(r * k), Mathf.Clamp01(g * k), Mathf.Clamp01(b * k), 1f);
            }
            return Color.white;
        }

        private static Color Rgba(JToken t, Color def)
        {
            if (!(t is JArray a) || a.Count < 3) return def;
            return new Color((float)a[0] / 255f, (float)a[1] / 255f, (float)a[2] / 255f, a.Count > 3 ? (float)a[3] / 255f : 1f);
        }

        private static Color Mul(Color a, Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a);

        private static Vector3 U(Vector3 v) => new Vector3(-v.y, v.z, v.x);
        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
    }
}
