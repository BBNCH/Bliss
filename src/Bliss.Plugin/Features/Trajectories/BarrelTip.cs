using System.Collections.Generic;
using Bliss.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.Trajectories
{
    internal static class BarrelTip
    {
        private const float MaxBeyond = 0.6f;
        private const float OnBore = 0.035f;

        private sealed class Gun { public float Until; public readonly List<(MeshRenderer, Bounds)> Parts = new List<(MeshRenderer, Bounds)>(48); }
        private static readonly Dictionary<Transform, Gun> _guns = new Dictionary<Transform, Gun>();
        private static readonly List<MeshRenderer> _scan = new List<MeshRenderer>(64);

        public static float Beyond(Transform weapon, Vector3 fireport, Vector3 dir)
        {
            if (weapon == null || dir == Vector3.zero) return 0f;
            var gun = Parts(weapon);
            float best = 0f;
            foreach (var (r, b) in gun.Parts)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;
                Matrix4x4 m = r.localToWorldMatrix;

                Vector3 c = m.MultiplyPoint3x4(b.center) - fireport;
                float along = Vector3.Dot(c, dir);
                if ((c - dir * along).magnitude > OnBore) continue;

                Vector3 mn = b.min, mx = b.max;
                float far = float.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z);
                    far = Mathf.Max(far, Vector3.Dot(m.MultiplyPoint3x4(corner) - fireport, dir));
                }
                if (far > best && far <= MaxBeyond) best = far;
            }
            return best;
        }

        private static Gun Parts(Transform weapon)
        {
            float now = Time.unscaledTime;
            if (_guns.TryGetValue(weapon, out var g) && now < g.Until) return g;
            if (g == null)
            {
                if (_guns.Count > 64) { _guns.Clear(); }
                _guns[weapon] = g = new Gun();
            }
            g.Until = now + 2f;
            g.Parts.Clear();
            Bridge.Find(weapon, true, _scan);
            foreach (var r in _scan)
            {
                if (r == null || r.GetComponent<MuzzleJet>() != null) continue;
                string n = r.name;
                if (n.IndexOf("jet", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("flash", System.StringComparison.OrdinalIgnoreCase) >= 0 && n.IndexOf("hider", System.StringComparison.OrdinalIgnoreCase) < 0 ||
                    n.IndexOf("laser", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("beam", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("fume", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("smoke", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (Bridge.Box(r, out Bounds box)) g.Parts.Add((r, box));
            }
            return g;
        }
    }
}
