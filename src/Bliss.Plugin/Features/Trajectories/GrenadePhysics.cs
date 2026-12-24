using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Bliss.Features.Trajectories
{
    internal sealed class GrenadeBody
    {
        public float Mass = 0.6f;
        public float Drag;
        public float AngularDrag = 0.05f;
        public float Radius = 0.035f;
        public bool Rolls = true;
        public float Bounciness;
        public float Friction = 0.6f;
        public PhysicsMaterialCombine BounceCombine = PhysicsMaterialCombine.Average;
        public PhysicsMaterialCombine FrictionCombine = PhysicsMaterialCombine.Average;
        public bool FromGame;
        public bool Live;

        public static GrenadeBody From(GameObject go)
        {
            var b = new GrenadeBody();
            if (go == null) return b;
            var rb = go.GetComponentInChildren<Rigidbody>(true);
            if (rb != null)
            {
                b.Mass = Mathf.Max(0.01f, rb.mass);
                b.Drag = rb.linearDamping;
                b.AngularDrag = rb.angularDamping;
                b.FromGame = true;
            }
            Collider col = null;
            foreach (var c in go.GetComponentsInChildren<Collider>(true))
                if (!c.isTrigger) { col = c; break; }
            if (col != null)
            {
                Vector3 s = col.transform.lossyScale;
                float k = Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
                switch (col)
                {
                    case SphereCollider sc: b.Radius = sc.radius * k; b.Rolls = true; break;
                    case CapsuleCollider cc: b.Radius = cc.radius * k; b.Rolls = true; break;
                    case BoxCollider bc:
                        b.Radius = 0.5f * Mathf.Min(bc.size.x * Mathf.Abs(s.x), bc.size.y * Mathf.Abs(s.y), bc.size.z * Mathf.Abs(s.z));
                        b.Rolls = false;
                        break;
                    case MeshCollider mc when mc.sharedMesh != null:
                        Vector3 e = Vector3.Scale(mc.sharedMesh.bounds.extents, s);
                        b.Radius = Mathf.Min(Mathf.Abs(e.x), Mathf.Abs(e.y), Mathf.Abs(e.z));
                        b.Rolls = false;
                        break;
                }
                b.Radius = Mathf.Clamp(b.Radius, 0.01f, 0.15f);
                var m = col.sharedMaterial;
                if (m != null)
                {
                    b.Bounciness = m.bounciness;
                    b.Friction = m.dynamicFriction;
                    b.BounceCombine = m.bounceCombine;
                    b.FrictionCombine = m.frictionCombine;
                }
            }
            return b;
        }
    }

    internal static class GrenadeSim
    {
        public sealed class Result
        {
            public readonly List<Vector3> Path = new List<Vector3>(256);
            public readonly List<Vector3> Bounces = new List<Vector3>(8);
            public Vector3 End;
            public float EndTime;
            public bool Rested;
            public bool Contact;

            public void Clear() { Path.Clear(); Bounces.Clear(); End = default; EndTime = 0f; Rested = false; Contact = false; }
        }

        private static readonly Il2CppStructArray<RaycastHit> _hits = new Il2CppStructArray<RaycastHit>(16);
        private static int _mask = -1;
        private const float Skin = 0.004f;

        internal static int Mask
        {
            get
            {
                if (_mask == -1)
                {
                    int layer = LayerMask.NameToLayer("Default");
                    if (layer < 0) _mask = Physics.DefaultRaycastLayers;
                    else
                    {
                        _mask = 0;
                        for (int i = 0; i < 32; i++)
                            if (!Physics.GetIgnoreLayerCollision(layer, i)) _mask |= 1 << i;
                    }
                }
                return _mask;
            }
        }

        public static void Run(Vector3 pos, Vector3 vel, Vector3 spin, GrenadeBody b, float maxTime, float contactArm,
            Transform ignore, Result r, Transform ignore2 = null)
        {
            r.Clear();
            float dt = Mathf.Clamp(Time.fixedDeltaTime, 0.005f, 0.05f);
            int steps = Mathf.Min(2000, Mathf.CeilToInt(maxTime / dt));
            Vector3 g = Physics.gravity;
            float bounceThreshold = Physics.bounceThreshold;
            float t = 0f;
            int still = 0;
            r.Path.Add(pos);

            for (int i = 0; i < steps; i++)
            {
                vel += g * dt;
                vel *= Mathf.Max(0f, 1f - b.Drag * dt);
                spin *= Mathf.Max(0f, 1f - b.AngularDrag * dt);

                float left = dt;
                bool touched = false;
                for (int iter = 0; iter < 3 && left > 1e-6f; iter++)
                {
                    Vector3 step = vel * left;
                    float dist = step.magnitude;
                    if (dist < 1e-6f) break;
                    Vector3 dir = step / dist;
                    if (!Cast(pos, b.Radius, dir, dist, ignore, ignore2, out var hit))
                    {
                        pos += step;
                        break;
                    }

                    float travel = Mathf.Max(0f, hit.distance - Skin);
                    pos += dir * travel;
                    left *= 1f - Mathf.Clamp01(hit.distance / dist);
                    touched = true;

                    Vector3 n = hit.normal;
                    float vn = Vector3.Dot(vel, n);
                    if (vn >= 0f) continue;

                    Combine(b, hit.collider != null ? hit.collider.sharedMaterial : null, out float e, out float mu);
                    if (-vn < bounceThreshold) e = 0f;
                    float jn = (1f + e) * -vn;

                    if (contactArm >= 0f && t + (dt - left) >= contactArm && b.Mass * jn * b.Mass * jn >= 0.2f)
                    {
                        r.End = pos; r.EndTime = t + (dt - left); r.Contact = true;
                        r.Path.Add(pos);
                        return;
                    }

                    Vector3 vN = vn * n;
                    Vector3 vT = vel - vN;
                    if (b.Rolls)
                    {
                        Vector3 rc = -n * b.Radius;
                        Vector3 slip = vT + Vector3.Cross(spin, rc);
                        Vector3 dv = -(2f / 7f) * slip;
                        float cap = mu * jn;
                        if (dv.sqrMagnitude > cap * cap) dv = dv.normalized * cap;
                        vT += dv;
                        spin += 2.5f / (b.Radius * b.Radius) * Vector3.Cross(rc, dv);
                    }
                    else
                    {
                        float vt = vT.magnitude;
                        if (vt > 1e-5f) vT *= Mathf.Max(0f, vt - mu * jn) / vt;
                    }
                    vel = vT - e * vN;
                    if (e * -vn > 0.4f) r.Bounces.Add(hit.point);
                }

                t += dt;
                r.Path.Add(pos);

                if (touched && vel.sqrMagnitude < 0.01f) { if (++still >= 6) { r.Rested = true; break; } }
                else still = 0;
            }

            r.End = pos;
            r.EndTime = t;
        }

        private static bool Cast(Vector3 from, float radius, Vector3 dir, float dist, Transform ignore, Transform ignore2, out RaycastHit best)
        {
            best = default;
            int n = Physics.SphereCastNonAlloc(from, radius, dir, _hits, dist, Mask, QueryTriggerInteraction.Ignore);
            float bestD = float.MaxValue;
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i];
                if (h.collider == null || h.distance <= 0f) continue;
                if (ignore != null && h.collider.transform.IsChildOf(ignore)) continue;
                if (ignore2 != null && h.collider.transform.IsChildOf(ignore2)) continue;
                if (h.distance < bestD) { bestD = h.distance; best = h; found = true; }
            }
            return found;
        }

        private static void Combine(GrenadeBody b, PhysicsMaterial other, out float bounce, out float friction)
        {
            float ob = 0f, of = 0.6f;
            var obm = PhysicsMaterialCombine.Average;
            var ofm = PhysicsMaterialCombine.Average;
            if (other != null) { ob = other.bounciness; of = other.dynamicFriction; obm = other.bounceCombine; ofm = other.frictionCombine; }
            bounce = Mathf.Clamp01(Mix(b.Bounciness, ob, Pick(b.BounceCombine, obm)));
            friction = Mathf.Max(0f, Mix(b.Friction, of, Pick(b.FrictionCombine, ofm)));
        }

        private static int Priority(PhysicsMaterialCombine m)
        {
            switch (m)
            {
                case PhysicsMaterialCombine.Minimum: return 1;
                case PhysicsMaterialCombine.Multiply: return 2;
                case PhysicsMaterialCombine.Maximum: return 3;
                default: return 0;
            }
        }

        private static PhysicsMaterialCombine Pick(PhysicsMaterialCombine a, PhysicsMaterialCombine b) => Priority(a) >= Priority(b) ? a : b;

        private static float Mix(float a, float b, PhysicsMaterialCombine m)
        {
            switch (m)
            {
                case PhysicsMaterialCombine.Minimum: return Mathf.Min(a, b);
                case PhysicsMaterialCombine.Multiply: return a * b;
                case PhysicsMaterialCombine.Maximum: return Mathf.Max(a, b);
                default: return 0.5f * (a + b);
            }
        }
    }
}
