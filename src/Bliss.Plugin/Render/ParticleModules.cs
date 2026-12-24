using System;
using System.Collections.Generic;
using Bliss.Core;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Bindings;
using Curve = UnityEngine.ParticleSystem.MinMaxCurve;

namespace Bliss.Render
{
    internal static unsafe class ParticleModules
    {
        private static readonly Dictionary<string, IntPtr> _calls = new Dictionary<string, IntPtr>();

        private static IntPtr Call(string name)
        {
            if (_calls.TryGetValue(name, out IntPtr f)) return f;
            f = IL2CPP.il2cpp_resolve_icall("UnityEngine.ParticleSystem/" + name);
            if (f == IntPtr.Zero) throw new MissingMethodException("The engine has no " + name);
            _calls[name] = f;
            return f;
        }

        internal static void Set(ParticleSystem ps, string name, bool value)
        {
            IntPtr self = ps.Pointer;
            ((delegate* unmanaged<IntPtr*, byte, void>)Call(name))(&self, value ? (byte)1 : (byte)0);
            GC.KeepAlive(ps);
        }

        internal static void Set(ParticleSystem ps, string name, int value)
        {
            IntPtr self = ps.Pointer;
            ((delegate* unmanaged<IntPtr*, int, void>)Call(name))(&self, value);
            GC.KeepAlive(ps);
        }

        internal static void Set(ParticleSystem ps, string name, float value)
        {
            IntPtr self = ps.Pointer;
            ((delegate* unmanaged<IntPtr*, float, void>)Call(name))(&self, value);
            GC.KeepAlive(ps);
        }

        internal static void SetStruct<T>(ParticleSystem ps, string name, T value) where T : unmanaged
        {
            IntPtr self = ps.Pointer;
            ((delegate* unmanaged<IntPtr*, void*, void>)Call(name))(&self, &value);
            GC.KeepAlive(ps);
        }

        internal static void Set(ParticleSystem ps, string name, Curve value)
        {
            ParticleSystem.MinMaxCurveBlittable raw = value;
            SetStruct(ps, name, raw);
            GC.KeepAlive(value);
        }

        internal static void SetBursts(ParticleSystem ps, List<ParticleSystem.Burst> bursts)
        {
            Set(ps, "EmissionModule::set_burstCount", bursts.Count);
            IntPtr self = ps.Pointer;
            for (int i = 0; i < bursts.Count; i++)
            {
                var burst = bursts[i];
                ((delegate* unmanaged<IntPtr*, int, void*, void>)Call("EmissionModule::SetBurst_Injected"))(&self, i, &burst);
            }
            GC.KeepAlive(ps);
        }

        extension(ParticleSystem ps)
        {
            public ShapeModule shape => new ShapeModule(ps);
            public VelocityModule velocityOverLifetime => new VelocityModule(ps);
            public ForceModule forceOverLifetime => new ForceModule(ps);
            public NoiseModule noise => new NoiseModule(ps);
            public SizeModule sizeOverLifetime => new SizeModule(ps);
            public CollisionModule collision => new CollisionModule(ps);
            public TrailModule trails => new TrailModule(ps);
        }

        internal struct ShapeModule(ParticleSystem ps)
        {
            public bool enabled { set => Set(ps, "ShapeModule::set_enabled", value); }
            public ParticleSystemShapeType shapeType { set => Set(ps, "ShapeModule::set_shapeType", (int)value); }
            public Vector3 position { set => SetStruct(ps, "ShapeModule::set_position_Injected", value); }
            public Vector3 rotation { set => SetStruct(ps, "ShapeModule::set_rotation_Injected", value); }
            public Vector3 scale { set => SetStruct(ps, "ShapeModule::set_scale_Injected", value); }
            public float radius { set => Set(ps, "ShapeModule::set_radius", value); }
            public float radiusThickness { set => Set(ps, "ShapeModule::set_radiusThickness", value); }
            public float arc { set => Set(ps, "ShapeModule::set_arc", value); }
            public ParticleSystemShapeMultiModeValue arcMode { set => Set(ps, "ShapeModule::set_arcMode", (int)value); }
            public Curve arcSpeed { set => Set(ps, "ShapeModule::set_arcSpeedBlittable_Injected", value); }
            public float randomDirectionAmount { set => Set(ps, "ShapeModule::set_randomDirectionAmount", value); }
        }

        internal struct VelocityModule(ParticleSystem ps)
        {
            public bool enabled { set => Set(ps, "VelocityOverLifetimeModule::set_enabled", value); }
            public ParticleSystemSimulationSpace space { set => Set(ps, "VelocityOverLifetimeModule::set_space", (int)value); }
            public Curve x { set => Set(ps, "VelocityOverLifetimeModule::set_xBlittable_Injected", value); }
            public Curve y { set => Set(ps, "VelocityOverLifetimeModule::set_yBlittable_Injected", value); }
            public Curve z { set => Set(ps, "VelocityOverLifetimeModule::set_zBlittable_Injected", value); }
            public Curve radial { set => Set(ps, "VelocityOverLifetimeModule::set_radialBlittable_Injected", value); }
            public Curve orbitalX { set => Set(ps, "VelocityOverLifetimeModule::set_orbitalXBlittable_Injected", value); }
            public Curve orbitalY { set => Set(ps, "VelocityOverLifetimeModule::set_orbitalYBlittable_Injected", value); }
            public Curve orbitalZ { set => Set(ps, "VelocityOverLifetimeModule::set_orbitalZBlittable_Injected", value); }
        }

        internal struct ForceModule(ParticleSystem ps)
        {
            public bool enabled { set => Set(ps, "ForceOverLifetimeModule::set_enabled", value); }
            public ParticleSystemSimulationSpace space { set => Set(ps, "ForceOverLifetimeModule::set_space", (int)value); }
            public Curve x { set => Set(ps, "ForceOverLifetimeModule::set_xBlittable_Injected", value); }
            public Curve y { set => Set(ps, "ForceOverLifetimeModule::set_yBlittable_Injected", value); }
            public Curve z { set => Set(ps, "ForceOverLifetimeModule::set_zBlittable_Injected", value); }
        }

        internal struct NoiseModule(ParticleSystem ps)
        {
            public bool enabled { set => Set(ps, "NoiseModule::set_enabled", value); }
            public Curve strength { set => Set(ps, "NoiseModule::set_strengthBlittable_Injected", value); }
            public float frequency { set => Set(ps, "NoiseModule::set_frequency", value); }
            public Curve scrollSpeed { set => Set(ps, "NoiseModule::set_scrollSpeedBlittable_Injected", value); }
            public ParticleSystemNoiseQuality quality { set => Set(ps, "NoiseModule::set_quality", (int)value); }
        }

        internal struct SizeModule(ParticleSystem ps)
        {
            public bool enabled { set => Set(ps, "SizeOverLifetimeModule::set_enabled", value); }
            public Curve size { set => Set(ps, "SizeOverLifetimeModule::set_sizeBlittable_Injected", value); }
        }

        internal struct CollisionModule(ParticleSystem ps)
        {
            public bool enabled { set => Set(ps, "CollisionModule::set_enabled", value); }
            public ParticleSystemCollisionType type { set => Set(ps, "CollisionModule::set_type", (int)value); }
            public ParticleSystemCollisionMode mode { set => Set(ps, "CollisionModule::set_mode", (int)value); }
            public ParticleSystemCollisionQuality quality { set => Set(ps, "CollisionModule::set_quality", (int)value); }
            public int collidesWith { set => SetStruct(ps, "CollisionModule::set_collidesWith_Injected", value); }
            public bool enableDynamicColliders { set => Set(ps, "CollisionModule::set_enableDynamicColliders", value); }
            public Curve bounce { set => Set(ps, "CollisionModule::set_bounceBlittable_Injected", value); }
            public Curve dampen { set => Set(ps, "CollisionModule::set_dampenBlittable_Injected", value); }
            public Curve lifetimeLoss { set => Set(ps, "CollisionModule::set_lifetimeLossBlittable_Injected", value); }
            public int maxCollisionShapes { set => Set(ps, "CollisionModule::set_maxCollisionShapes", value); }
        }

        internal struct TrailModule(ParticleSystem ps)
        {
            public bool enabled { set => Set(ps, "TrailModule::set_enabled", value); }
            public ParticleSystemTrailMode mode { set => Set(ps, "TrailModule::set_mode", (int)value); }
            public int ribbonCount { set => Set(ps, "TrailModule::set_ribbonCount", value); }
            public ParticleSystemTrailTextureMode textureMode { set => Set(ps, "TrailModule::set_textureMode", (int)value); }
            public bool sizeAffectsWidth { set => Set(ps, "TrailModule::set_sizeAffectsWidth", value); }
            public bool inheritParticleColor { set => Set(ps, "TrailModule::set_inheritParticleColor", value); }
            public bool dieWithParticles { set => Set(ps, "TrailModule::set_dieWithParticles", value); }
            public Curve widthOverTrail { set => Set(ps, "TrailModule::set_widthOverTrailBlittable_Injected", value); }
        }
    }

    internal static class LifeTint
    {
        private const int Samples = 64;

        private static readonly int LifeTex = Shader.PropertyToID("_LifeTex"), LifeOn = Shader.PropertyToID("_LifeOn");

        public static Texture2D Bake(Func<float, Color> low, Func<float, Color> high = null)
        {
            var px = new Color32[Samples * 2];
            for (int i = 0; i < Samples; i++)
            {
                float t = i / (Samples - 1f);
                px[i] = low(t);
                px[Samples + i] = (high ?? low)(t);
            }
            var tex = new Texture2D(Samples, 2, TextureFormat.RGBA32, false)
            {
                name = "Bliss.LifeTint",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            tex.SetPixels32(px.ToGame());
            tex.Apply(false, true);
            return tex;
        }

        public static void Use(Material m, Texture2D life)
        {
            m.SetTexture(LifeTex, life);
            m.SetFloat(LifeOn, 1f);
        }

        private static readonly ParticleSystemVertexStream[] _streams =
        {
            ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color, ParticleSystemVertexStream.UV,
            ParticleSystemVertexStream.AgePercent, ParticleSystemVertexStream.StableRandomX,
        };

        public static void Streams(ParticleSystemRenderer r, bool trails = false)
        {
            Send(r, "SetActiveVertexStreams_Injected");
            if (trails) Send(r, "SetActiveTrailVertexStreams_Injected");
        }

        private static unsafe void Send(ParticleSystemRenderer r, string name)
        {
            IntPtr f = IL2CPP.il2cpp_resolve_icall("UnityEngine.ParticleSystemRenderer::" + name);
            if (f == IntPtr.Zero) throw new MissingMethodException("The engine has no " + name);
            fixed (ParticleSystemVertexStream* p = _streams)
            {
                var list = new MarshalledArray { data = (IntPtr)p, size = _streams.Length, capacity = _streams.Length };
                ((delegate* unmanaged<IntPtr, MarshalledArray*, void>)f)(r.m_CachedPtr, &list);
            }
        }

        public static Func<float, Color> Alpha(params float[] keys) => t =>
        {
            float at = t * (keys.Length - 1);
            int i = Mathf.Min((int)at, keys.Length - 2);
            return new Color(1f, 1f, 1f, Mathf.Lerp(keys[i], keys[i + 1], at - i));
        };
    }
}
