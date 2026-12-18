using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Bliss.Features.Fun.Models
{
    internal sealed class Sway
    {
        private sealed class Bone
        {
            public Transform T;
            public int Anchor;
            public Quaternion Rest;
            public Vector3 Axis, Yaw, Pitch;
            public float Length, YawK, YawD, PitchK, PitchD, AlongK, AlongD, Gravity, CosLimit, Limit;
            public bool Flex, Limited, Live;
            public Vector3 Tip, Vel;
        }

        private sealed class Anchor
        {
            public Transform T;
            public Vector3 Was, Vel;
            public bool Live;
        }

        private const float Inch = 0.0254f;
        private const float Step = 1f / 90f;
        private const float Follow = 0.8f;
        private readonly List<Bone> _bones = new List<Bone>();
        private readonly List<Anchor> _anchors = new List<Anchor>();
        private readonly Dictionary<Transform, int> _anchorOf = new Dictionary<Transform, int>();

        public int Count => _bones.Count;

        public static bool Flexible(JObject j) => j != null && (int?)j["jiggle_type"] == 1;

        public void Add(Transform t, Vector3 axis, JObject j, float size)
        {
            float F(string k) => (float?)j[k] ?? 0f;
            var parent = t.parent;
            if (!_anchorOf.TryGetValue(parent, out int anchor))
            {
                anchor = _anchorOf[parent] = _anchors.Count;
                _anchors.Add(new Anchor { T = parent });
            }
            _anchorOf[t] = anchor;
            axis = axis.normalized;
            var yaw = Vector3.ProjectOnPlane(Vector3.up, axis);
            if (yaw.sqrMagnitude < 1e-6f) yaw = Vector3.ProjectOnPlane(Vector3.forward, axis);
            yaw.Normalize();
            float limit = Mathf.Clamp(F("angle_limit"), 0f, 180f) * Mathf.Deg2Rad;
            _bones.Add(new Bone
            {
                T = t,
                Anchor = anchor,
                Rest = t.localRotation,
                Axis = axis,
                Yaw = yaw,
                Pitch = Vector3.Cross(axis, yaw),
                Length = Mathf.Max(F("length") * Inch * size, 0.01f),
                YawK = F("yaw_stiffness"), YawD = F("yaw_damping"),
                PitchK = F("pitch_stiffness"), PitchD = F("pitch_damping"),
                AlongK = F("along_stiffness"), AlongD = F("along_damping"),
                Gravity = F("tip_mass") * Inch * size,
                Flex = (bool?)j["allow_flex_length"] ?? false,
                Limited = ((bool?)j["has_angle_constraint"] ?? false) && limit < Mathf.PI,
                Limit = limit,
                CosLimit = Mathf.Cos(limit),
            });
        }

        public void Tick(float dt)
        {
            if (dt <= 0f) return;
            bool reset = dt > 0.25f;
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / Step), 1, 8);
            float h = Mathf.Min(dt, 0.1f) / steps;
            foreach (var a in _anchors)
            {
                if (a.T == null) continue;
                var p = a.T.position;
                a.Vel = a.Live && !reset ? (p - a.Was) * (Follow / dt) : Vector3.zero;
                if (a.Vel.sqrMagnitude > 400f) a.Vel = Vector3.zero;
                a.Was = p;
                a.Live = true;
            }
            foreach (var b in _bones)
            {
                var t = b.T;
                if (t == null) continue;
                var parent = t.parent;
                if (parent == null) continue;
                var goal = parent.rotation * b.Rest;
                Vector3 at = t.position, fwd = goal * b.Axis;
                Vector3 goalTip = at + fwd * b.Length;
                if (reset || !b.Live || (b.Tip - goalTip).sqrMagnitude > 16f * b.Length * b.Length)
                {
                    b.Tip = goalTip; b.Vel = Vector3.zero; b.Live = true;
                    t.localRotation = b.Rest;
                    continue;
                }
                Vector3 carry = _anchors[b.Anchor].Vel;
                Vector3 yaw = goal * b.Yaw, pitch = goal * b.Pitch;
                for (int s = 0; s < steps; s++)
                {
                    Vector3 err = goalTip - b.Tip, vel = b.Vel - carry;
                    Vector3 acc = yaw * (b.YawK * Vector3.Dot(err, yaw) - b.YawD * Vector3.Dot(vel, yaw))
                                + pitch * (b.PitchK * Vector3.Dot(err, pitch) - b.PitchD * Vector3.Dot(vel, pitch));
                    if (b.Flex) acc += fwd * (b.AlongK * Vector3.Dot(err, fwd) - b.AlongD * Vector3.Dot(vel, fwd));
                    acc.y -= b.Gravity;
                    b.Vel += acc * h;
                    b.Tip += b.Vel * h;
                }
                Vector3 d = b.Tip - at;
                float dist = d.magnitude;
                if (dist < 1e-6f) { b.Tip = goalTip; b.Vel = Vector3.zero; t.localRotation = b.Rest; continue; }
                Vector3 dir = d / dist;
                if (b.Limited && Vector3.Dot(dir, fwd) < b.CosLimit) dir = Vector3.RotateTowards(fwd, dir, b.Limit, 0f);
                if (!b.Flex)
                {
                    dist = b.Length;
                    b.Vel -= Vector3.Dot(b.Vel, dir) * dir;
                }
                b.Tip = at + dir * dist;
                t.rotation = Quaternion.FromToRotation(fwd, dir) * goal;
            }
        }

        public void Rest()
        {
            foreach (var b in _bones)
            {
                if (b.T != null) b.T.localRotation = b.Rest;
                b.Live = false;
            }
            foreach (var a in _anchors) a.Live = false;
        }
    }
}
