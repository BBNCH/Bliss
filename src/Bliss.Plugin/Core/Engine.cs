using System;
using Il2CppInterop.Runtime;
using UnityEngine;
using Mix = UnityEngine.PhysicsMaterialCombine;

namespace Bliss.Core
{
    // Not on every install
    internal static class Engine
    {
        private static readonly bool
            _occlusion = Has("Renderer::get_allowOcclusionWhenDynamic_Injected"),
            _box = Has("Renderer::get_localBounds_Injected"),
            _damping = Has("Rigidbody::get_linearDamping_Injected", "Rigidbody::get_angularDamping_Injected"),
            _surface = Has("PhysicsMaterial::get_bounciness_Injected", "PhysicsMaterial::get_dynamicFriction_Injected",
                "PhysicsMaterial::get_bounceCombine_Injected", "PhysicsMaterial::get_frictionCombine_Injected");

        public static readonly bool Particles = Has("ParticleSystem/MainModule::set_simulationSpace", "ParticleSystem/ShapeModule::set_enabled",
            "ParticleSystem/VelocityOverLifetimeModule::set_enabled", "ParticleSystem/LimitVelocityOverLifetimeModule::set_enabled",
            "ParticleSystem/SizeOverLifetimeModule::set_enabled", "ParticleSystem/RotationOverLifetimeModule::set_enabled",
            "ParticleSystem/NoiseModule::set_enabled", "ParticleSystem/CollisionModule::set_enabled",
            "ParticleSystemRenderer::set_renderMode_Injected", "ParticleSystemRenderer::SetActiveVertexStreams_Injected");

        public const string NoParticles = "Not available on this SPT install";

        private static bool Has(params string[] names) =>
            Array.TrueForAll(names, n => IL2CPP.il2cpp_resolve_icall("UnityEngine." + n) != IntPtr.Zero);

        public static bool Occluded(Renderer r) => !_occlusion || r.allowOcclusionWhenDynamic;

        public static Bounds Box(SkinnedMeshRenderer r)
        {
            if (_box) return r.localBounds;
            Bounds b = Bridge.Box(r);
            return new Bounds(b.center, Vector3.Min(b.size, Vector3.one * 3f));
        }

        // Grenade physics

        public const float BounceThreshold = 2f;

        public static float Drag(Rigidbody r) => _damping ? r.linearDamping : 0.1f;
        public static float SpinDrag(Rigidbody r) => _damping ? r.angularDamping : 0.1f;

        public static (float bounce, float friction, Mix bounces, Mix rubs) Surface(PhysicsMaterial m)
        {
            if (m == null) return (0f, 0.6f, Mix.Average, Mix.Average);
            if (_surface) return (m.bounciness, m.dynamicFriction, m.bounceCombine, m.frictionCombine);
            string name = m.name;
            int end = name.IndexOf(' ');
            switch (end > 0 ? name.Substring(0, end) : name)
            {
                case "concrete": case "plastic": case "soil": return (0.1f, 1f, Mix.Average, Mix.Maximum);
                case "metal": return (0.1f, 0.4f, Mix.Average, Mix.Average);
                case "glass": case "loot": case "wood": return (0f, 0.4f, Mix.Average, Mix.Average);
                case "flesh": return (0.5f, 0.6f, Mix.Average, Mix.Average);
                default: return (0f, 0.6f, Mix.Average, Mix.Average);
            }
        }
    }
}
