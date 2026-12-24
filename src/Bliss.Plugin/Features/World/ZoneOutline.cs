using System;
using System.Collections.Generic;
using UnityEngine;

namespace Bliss.Features.World
{
    internal sealed class ZoneOutline
    {
        internal struct Point
        {
            public Vector3 P;
            public bool OnGround, Hidden;
        }

        private const float Step = 1.5f;
        private const int MaxSide = 260;

        public readonly List<Point[]> Loops = new List<Point[]>(2);
        public bool Traced { get; private set; }

        private readonly BoxCollider _box;
        private readonly Func<Vector3, bool> _check;

        public ZoneOutline(BoxCollider box, Func<Vector3, bool> check) { _box = box; _check = check; }

        public bool Inside(Vector3 p)
        {
            Vector3 v = _box.transform.InverseTransformPoint(p) - _box.center, half = _box.size * 0.5f;
            return Mathf.Abs(v.x) <= half.x && Mathf.Abs(v.z) <= half.z && _check(p);
        }

        public bool Holds(Vector3 p)
        {
            Vector3 v = _box.transform.InverseTransformPoint(p) - _box.center;
            float up = Mathf.Abs(_box.transform.lossyScale.y);
            return Mathf.Abs(v.y) * up <= _box.size.y * 0.5f * up + 2f && Inside(p);
        }

        public float Distance(Vector3 p)
        {
            Vector3 half = _box.size * 0.5f, v = _box.transform.InverseTransformPoint(p) - _box.center;
            v.x = Mathf.Clamp(v.x, -half.x, half.x);
            v.z = Mathf.Clamp(v.z, -half.z, half.z);
            Vector3 d = _box.transform.TransformPoint(_box.center + v) - p;
            d.y = 0f;
            return d.magnitude;
        }

        public bool Nearest(Vector3 from, ref float best, ref Vector3 at)
        {
            bool found = false;
            foreach (var loop in Loops)
                for (int i = 0; i < loop.Length; i++)
                {
                    Point a = loop[i], b = loop[(i + 1) % loop.Length];
                    if (a.Hidden || b.Hidden) continue;
                    float ex = b.P.x - a.P.x, ez = b.P.z - a.P.z;
                    float k = Mathf.Clamp01(((from.x - a.P.x) * ex + (from.z - a.P.z) * ez) / Mathf.Max(ex * ex + ez * ez, 1e-6f));
                    Vector3 p = Vector3.Lerp(a.P, b.P, k);
                    if (!a.OnGround || !b.OnGround) p.y = from.y;
                    float dx = p.x - from.x, dz = p.z - from.z, d = Mathf.Sqrt(dx * dx + dz * dz);
                    if (d >= best) continue;
                    best = d;
                    at = p;
                    found = true;
                }
            return found;
        }

        // Tracing

        private static readonly int[][] Lines =
        {
            new int[0], new[] { 3, 0 }, new[] { 0, 1 }, new[] { 3, 1 }, new[] { 1, 2 }, new[] { 3, 0, 1, 2 }, new[] { 0, 2 }, new[] { 3, 2 },
            new[] { 2, 3 }, new[] { 2, 0 }, new[] { 0, 1, 2, 3 }, new[] { 2, 1 }, new[] { 1, 3 }, new[] { 1, 0 }, new[] { 0, 3 }, new int[0],
        };

        public IEnumerator<int> Trace(List<ZoneOutline> others)
        {
            Transform t = _box.transform;
            Vector3 center = _box.center, half = _box.size * 0.5f, scale = t.lossyScale;
            int nx = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(half.x * 2f * scale.x) / Step), 2, MaxSide) + 3;
            int nz = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(half.z * 2f * scale.z) / Step), 2, MaxSide) + 3;
            float sx = half.x * 2f / (nx - 3), sz = half.z * 2f / (nz - 3);

            Vector3 At(float i, float j) => t.TransformPoint(center + new Vector3((i - 1f) * sx - half.x, 0f, (j - 1f) * sz - half.z));

            var inside = new bool[nx * nz];
            for (int j = 1; j < nz - 1; j++)
                for (int i = 1; i < nx - 1; i++)
                {
                    inside[j * nx + i] = _check(At(i, j));
                    if ((i & 31) == 0) yield return 0;
                }

            Vector3 Cross(int key)
            {
                int i = key / 2 % nx, j = key / 2 / nx;
                bool along = (key & 1) == 0, first = inside[j * nx + i];
                float lo = 0f, hi = 1f;
                for (int n = 0; n < 8; n++)
                {
                    float mid = (lo + hi) * 0.5f, x = along ? i + mid : i, z = along ? j : j + mid;
                    bool on = x >= 1f && z >= 1f && x <= nx - 2 && z <= nz - 2 && _check(At(x, z));
                    if (on == first) lo = mid; else hi = mid;
                }
                float k = (lo + hi) * 0.5f;
                return At(along ? i + k : i, along ? j : j + k);
            }

            var links = new Dictionary<int, Vector2Int>();
            void Link(int a, int b)
            {
                links[a] = links.TryGetValue(a, out var l) ? new Vector2Int(l.x, b) : new Vector2Int(b, -1);
            }
            var side = new int[4];
            for (int j = 0; j < nz - 1; j++)
            {
                for (int i = 0; i < nx - 1; i++)
                {
                    int c = j * nx + i;
                    int mix = (inside[c] ? 1 : 0) | (inside[c + 1] ? 2 : 0) | (inside[c + nx + 1] ? 4 : 0) | (inside[c + nx] ? 8 : 0);
                    var lines = Lines[mix];
                    if (lines.Length == 0) continue;
                    side[0] = c * 2; side[1] = (c + 1) * 2 + 1; side[2] = (c + nx) * 2; side[3] = c * 2 + 1;
                    for (int n = 0; n < lines.Length; n += 2)
                    {
                        Link(side[lines[n]], side[lines[n + 1]]);
                        Link(side[lines[n + 1]], side[lines[n]]);
                    }
                }
                yield return 0;
            }

            var keys = new List<int>(links.Keys);
            var loop = new List<Point>();
            foreach (int start in keys)
            {
                if (!links.ContainsKey(start)) continue;
                loop.Clear();
                int from = -1, at = start;
                while (links.TryGetValue(at, out var l))
                {
                    links.Remove(at);
                    var p = new Point { P = Cross(at) };
                    foreach (var o in others) if (o != this && o.Inside(p.P)) { p.Hidden = true; break; }
                    loop.Add(p);
                    int next = l.x != from ? l.x : l.y;
                    from = at;
                    at = next;
                    yield return 0;
                }
                if (loop.Count > 2) Loops.Add(loop.ToArray());
            }
            Traced = true;
        }
    }
}
