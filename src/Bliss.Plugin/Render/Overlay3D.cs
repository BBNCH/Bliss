using System.Collections.Generic;
using Bliss.Game;
using UnityEngine;

namespace Bliss.Render
{
    public static class Overlay3D
    {
        private struct Run
        {
            public int Start, Count;
            public Color32 Color;
            public float Width, Hidden;
            public bool Closed, Smooth;
            public string Owner;
        }

        private static readonly Dictionary<string, int> _brokenBy = new Dictionary<string, int>();
        private static string _brokenSample;
        private static float _brokenLogAt;

        private static bool Fine(Vector3 p) => Mathf.Abs(p.x) < 1e7f && Mathf.Abs(p.y) < 1e7f && Mathf.Abs(p.z) < 1e7f;

        private static bool Refuse(int start)
        {
            for (int i = start; i < Pts.Count; i++)
            {
                if (Fine(Pts[i])) continue;
                string owner = Core.FeatureRegistry.Current ?? "other";
                _brokenBy.TryGetValue(owner, out int c);
                _brokenBy[owner] = c + 1;
                if (_brokenSample == null) _brokenSample = $"{owner} point {i - start} of {Pts.Count - start} at {Pts[i]}";
                Pts.RemoveRange(start, Pts.Count - start);
                return true;
            }
            return false;
        }

        private static void ReportBroken()
        {
            if (_brokenBy.Count == 0 || Time.unscaledTime < _brokenLogAt) return;
            _brokenLogAt = Time.unscaledTime + 10f;
            var sb = new System.Text.StringBuilder("World lines: refused lines with NaN or runaway points from ");
            bool first = true;
            foreach (var kv in _brokenBy) { sb.Append(first ? "" : ", ").Append(kv.Key).Append(" (").Append(kv.Value).Append(')'); first = false; }
            sb.Append("; first: ").Append(_brokenSample);
            Core.Log.Warn(sb.ToString());
            _brokenBy.Clear();
            _brokenSample = null;
        }

        private static readonly List<Vector3> Pts = new List<Vector3>(8192);
        private static readonly List<Run> Runs = new List<Run>(1024);
        private static int _lateRuns, _latePts;
        private static DrawLayer _layer;

        public static bool Available => _layer != null;
        public static int SegmentCount { get; private set; }

        internal static void Init()
        {
            _layer = DrawLayer.Create("World", -100);
        }

        internal static void Begin()
        {
            Pts.Clear();
            Runs.Clear();
            _lateRuns = _latePts = 0;
        }

        internal static void End()
        {
            _lateRuns = Runs.Count;
            _latePts = Pts.Count;
        }

        internal static void BeginDraw2D()
        {
            if (Runs.Count > _lateRuns) Runs.RemoveRange(_lateRuns, Runs.Count - _lateRuns);
            if (Pts.Count > _latePts) Pts.RemoveRange(_latePts, Pts.Count - _latePts);
        }

        // Drawing API

        public static void Line(Vector3 a, Vector3 b, Color32 color, float widthPx = 1.2f, float hiddenAlpha = 1f)
        {
            int s = Pts.Count;
            Pts.Add(a);
            Pts.Add(b);
            if (Refuse(s)) return;
            Runs.Add(new Run { Start = s, Count = 2, Color = color, Width = widthPx, Hidden = hiddenAlpha, Owner = Core.FeatureRegistry.Current });
        }

        public static void Polyline(List<Vector3> pts, Color32 color, float widthPx = 1.2f, float hiddenAlpha = 1f, bool closed = false, bool smooth = false)
        {
            if (pts.Count < 2) return;
            int s = Pts.Count;
            Pts.AddRange(pts);
            if (Refuse(s)) return;
            Runs.Add(new Run { Start = s, Count = pts.Count, Color = color, Width = widthPx, Hidden = hiddenAlpha, Closed = closed && pts.Count > 2, Smooth = smooth, Owner = Core.FeatureRegistry.Current });
        }

        public static void Circle(Vector3 center, Vector3 normal, float radius, Color32 color,
            float widthPx = 1.2f, float hiddenAlpha = 1f, int segments = 48)
        {
            normal = normal.normalized;
            Vector3 u = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.99f ? Vector3.up : Vector3.right).normalized;
            Vector3 v = Vector3.Cross(normal, u);
            int s = Pts.Count;
            for (int i = 0; i < segments; i++)
            {
                float t = i * 2f * Mathf.PI / segments;
                Pts.Add(center + (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * radius);
            }
            if (Refuse(s)) return;
            Runs.Add(new Run { Start = s, Count = segments, Color = color, Width = widthPx, Hidden = hiddenAlpha, Closed = true, Owner = Core.FeatureRegistry.Current });
        }

        public static void WireSphere(Vector3 center, float radius, Color32 color, int rings = 12, int meridians = 16,
            float widthPx = 1.2f, float hiddenAlpha = 1f, int segments = 48)
        {
            for (int r = 1; r < rings; r++)
            {
                float lat = Mathf.PI * r / rings - Mathf.PI / 2f;
                Circle(center + Vector3.up * (Mathf.Sin(lat) * radius), Vector3.up, Mathf.Cos(lat) * radius,
                    color, widthPx, hiddenAlpha, segments);
            }
            int circles = Mathf.Max(1, meridians / 2);
            for (int m = 0; m < circles; m++)
            {
                float lon = Mathf.PI * m / circles;
                Vector3 n = new Vector3(Mathf.Cos(lon), 0f, Mathf.Sin(lon));
                Circle(center, n, radius, color, widthPx, hiddenAlpha, segments);
            }
        }

        public static void Marker(Vector3 p, float size, Color32 color, float widthPx = 1.5f, float hiddenAlpha = 1f)
        {
            Line(p - Vector3.right * size, p + Vector3.right * size, color, widthPx, hiddenAlpha);
            Line(p - Vector3.up * size, p + Vector3.up * size, color, widthPx, hiddenAlpha);
            Line(p - Vector3.forward * size, p + Vector3.forward * size, color, widthPx, hiddenAlpha);
        }

        // The 2D pass

        private static Matrix4x4 _view, _proj;
        private static Rect _px;
        private static Vector3 _camPos;
        private static float _near;
        private static readonly List<Vector2> _stroke = new List<Vector2>(256);
        private static bool _strokeHidden;

        internal static void Draw()
        {
            SegmentCount = 0;
            ReportBroken();
            var cam = GameCamera.Current;
            if (_layer == null || cam == null || Runs.Count == 0) return;

            _view = cam.worldToCameraMatrix;
            _proj = cam.projectionMatrix;
            _px = GameCamera.OutputRect(cam);
            _camPos = cam.transform.position;
            _near = cam.nearClipPlane * 1.05f + 0.005f;
            _budget = RaysPerFrame;
            if (Time.frameCount != _cacheFrame) { _cacheFrame = Time.frameCount; PruneCache(); }

            using (_layer.Use())
                foreach (var r in Runs)
                {
                    DrawLayer.SetOwner(r.Owner ?? "world lines");
                    DrawRun(r);
                }
        }

        private static void DrawRun(Run r)
        {
            bool test = r.Hidden < 0.999f;
            int segs = r.Closed ? r.Count : r.Count - 1;
            _stroke.Clear();

            if (r.Closed && !test)
            {
                bool allFront = true;
                for (int i = 0; i < r.Count && allFront; i++) allFront = Depth(Pts[r.Start + i]) > _near;
                if (allFront)
                {
                    for (int i = 0; i < r.Count; i++) _stroke.Add(Project(Pts[r.Start + i]));
                    Emit(_stroke, true, r.Color, r.Width, false);
                    SegmentCount += r.Count;
                    _stroke.Clear();
                    return;
                }
            }

            for (int i = 0; i < segs; i++)
            {
                Vector3 a = Pts[r.Start + i];
                Vector3 b = Pts[r.Start + (i + 1) % r.Count];
                float da = Depth(a), db = Depth(b);
                if (da < _near && db < _near) { Flush(r); continue; }

                float t0 = 0f, t1 = 1f;
                if (da < _near) t0 = (_near - da) / (db - da);
                else if (db < _near) t1 = (_near - da) / (db - da);
                if (t0 > 0f) Flush(r);

                int n = test ? Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(a, b) / SampleSpacing), 1, MaxSamples) : 1;
                AddPoint(Vector3.LerpUnclamped(a, b, t0), test, r);
                for (int k = 1; k < n; k++)
                {
                    float t = (float)k / n;
                    if (t > t0 && t < t1) AddPoint(Vector3.LerpUnclamped(a, b, t), test, r);
                }
                AddPoint(Vector3.LerpUnclamped(a, b, t1), test, r);
                SegmentCount++;

                if (t1 < 1f) Flush(r);
            }
            Flush(r);
        }

        private static void AddPoint(Vector3 world, bool test, Run r)
        {
            Vector2 s = Project(world);
            bool hidden = test && Hidden(world);
            if (_stroke.Count > 0 && hidden != _strokeHidden)
            {
                Vector2 last = _stroke[_stroke.Count - 1];
                Vector2 mid = (last + s) * 0.5f;
                _stroke.Add(mid);
                Flush(r);
                _stroke.Add(mid);
            }
            if (_stroke.Count == 0 || (_stroke[_stroke.Count - 1] - s).sqrMagnitude > 0.01f) _stroke.Add(s);
            _strokeHidden = hidden;
        }

        private static void Flush(Run r)
        {
            if (_stroke.Count >= 2)
            {
                Color32 c = r.Color;
                if (_strokeHidden) c.a = (byte)(c.a * Mathf.Clamp01(r.Hidden));
                if (c.a > 1) Emit(_stroke, false, c, r.Width, r.Smooth);
            }
            _stroke.Clear();
        }

        // Smoothing scope lens

        private static readonly List<Vector2> _smooth = new List<Vector2>(512);
        private static readonly List<Vector2> _piece = new List<Vector2>(256);

        private static void Emit(List<Vector2> pts, bool closed, Color32 c, float width, bool smooth)
        {
            if (smooth && pts.Count >= 3) { Smooth(pts, _smooth); pts = _smooth; }
            if (GameCamera.ScopeLens(out var lc, out var lr)) { OutsideLens(pts, closed, lc, lr, c, width); return; }
            Overlay2D.Stroke(pts, closed, c, width);
        }

        private const float SmoothStepPx = 5f;
        private const float GentleCos = 0.82f;

        private static void Smooth(List<Vector2> p, List<Vector2> o)
        {
            o.Clear();
            int n = p.Count;
            o.Add(p[0]);
            for (int i = 0; i < n - 1; i++)
            {
                Vector2 p1 = p[i], p2 = p[i + 1];
                float len = (p2 - p1).magnitude;
                int steps = Mathf.Clamp(Mathf.CeilToInt(len / SmoothStepPx), 1, 24);
                if (steps > 1)
                {
                    Vector2 p0 = i > 0 ? p[i - 1] : p1 - (p2 - p1);
                    Vector2 p3 = i + 2 < n ? p[i + 2] : p2 + (p2 - p1);
                    if (!Gentle(p0, p1, p2)) p0 = p1 - (p2 - p1);
                    if (!Gentle(p1, p2, p3)) p3 = p2 + (p2 - p1);
                    for (int k = 1; k < steps; k++) o.Add(CatmullRom(p0, p1, p2, p3, (float)k / steps));
                }
                o.Add(p2);
            }
        }

        private static bool Gentle(Vector2 a, Vector2 b, Vector2 c)
        {
            Vector2 u = b - a, v = c - b;
            float lu = u.magnitude, lv = v.magnitude;
            if (lu < 1e-3f || lv < 1e-3f) return true;
            return Vector2.Dot(u, v) / (lu * lv) > GentleCos;
        }

        private static Vector2 CatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float u)
        {
            float t0 = 0f;
            float t1 = t0 + Mathf.Max(Mathf.Sqrt((p1 - p0).magnitude), 1e-3f);
            float t2 = t1 + Mathf.Max(Mathf.Sqrt((p2 - p1).magnitude), 1e-3f);
            float t3 = t2 + Mathf.Max(Mathf.Sqrt((p3 - p2).magnitude), 1e-3f);
            float t = Mathf.Lerp(t1, t2, u);
            Vector2 a1 = (t1 - t) / (t1 - t0) * p0 + (t - t0) / (t1 - t0) * p1;
            Vector2 a2 = (t2 - t) / (t2 - t1) * p1 + (t - t1) / (t2 - t1) * p2;
            Vector2 a3 = (t3 - t) / (t3 - t2) * p2 + (t - t2) / (t3 - t2) * p3;
            Vector2 b1 = (t2 - t) / (t2 - t0) * a1 + (t - t0) / (t2 - t0) * a2;
            Vector2 b2 = (t3 - t) / (t3 - t1) * a2 + (t - t1) / (t3 - t1) * a3;
            return (t2 - t) / (t2 - t1) * b1 + (t - t1) / (t2 - t1) * b2;
        }

        private static void OutsideLens(List<Vector2> pts, bool closed, Vector2 c, Vector2 r, Color32 col, float width)
        {
            int n = pts.Count;
            int segs = closed ? n : n - 1;
            Vector2 inv = new Vector2(1f / r.x, 1f / r.y);

            bool touches = false;
            for (int i = 0; i < segs && !touches; i++)
            {
                Cut(pts[i], pts[(i + 1) % n], c, inv, out float tIn, out float tOut);
                touches = tOut > 0f && tIn < 1f;
            }
            if (!touches) { Overlay2D.Stroke(pts, closed, col, width); return; }

            _piece.Clear();
            if (Inside(pts[0], c, inv) == false) _piece.Add(pts[0]);
            for (int i = 0; i < segs; i++)
            {
                Vector2 a = pts[i], b = pts[(i + 1) % n];
                Cut(a, b, c, inv, out float tIn, out float tOut);
                if (tOut > 0f && tIn < 1f)
                {
                    if (tIn > 0f) { _piece.Add(Vector2.LerpUnclamped(a, b, tIn)); EmitPiece(col, width); }
                    _piece.Clear();
                    if (tOut < 1f) { _piece.Add(Vector2.LerpUnclamped(a, b, tOut)); _piece.Add(b); }
                }
                else _piece.Add(b);
            }
            EmitPiece(col, width);
        }

        private static void EmitPiece(Color32 col, float width)
        {
            if (_piece.Count >= 2) Overlay2D.Stroke(_piece, false, col, width);
            _piece.Clear();
        }

        private static bool Inside(Vector2 p, Vector2 c, Vector2 inv)
        {
            Vector2 q = Vector2.Scale(p - c, inv);
            return q.sqrMagnitude < 1f;
        }

        private static void Cut(Vector2 a, Vector2 b, Vector2 c, Vector2 inv, out float tIn, out float tOut)
        {
            Vector2 A = Vector2.Scale(a - c, inv), D = Vector2.Scale(b - a, inv);
            float qa = D.sqrMagnitude, qb = 2f * Vector2.Dot(A, D), qc = A.sqrMagnitude - 1f;
            tIn = 2f; tOut = -1f;
            if (qa < 1e-9f) { if (qc < 0f) { tIn = -1f; tOut = 2f; } return; }
            float disc = qb * qb - 4f * qa * qc;
            if (disc <= 0f) return;
            float sq = Mathf.Sqrt(disc);
            tIn = (-qb - sq) / (2f * qa);
            tOut = (-qb + sq) / (2f * qa);
        }

        private static float Depth(Vector3 world) => -_view.MultiplyPoint3x4(world).z;

        private static Vector2 Project(Vector3 world)
        {
            Vector3 v = _view.MultiplyPoint3x4(world);
            Vector4 c = _proj * new Vector4(v.x, v.y, v.z, 1f);
            float w = Mathf.Max(c.w, 1e-5f);
            return new Vector2(_px.x + (c.x / w * 0.5f + 0.5f) * _px.width,
                               _px.y + (c.y / w * 0.5f + 0.5f) * _px.height);
        }

        // Behind walls

        private const float SampleSpacing = 1f;
        private const int MaxSamples = 24;
        private const int RaysPerFrame = 400;
        private const int CacheFrames = 4;

        private struct Vis { public bool Hidden; public int Frame; }
        private static readonly Dictionary<long, Vis> _cache = new Dictionary<long, Vis>(4096);
        private static readonly List<long> _stale = new List<long>(1024);
        private static int _budget, _cacheFrame;

        private static bool Hidden(Vector3 p)
        {
            long key = Key(p);
            int frame = Time.frameCount;
            bool known = _cache.TryGetValue(key, out var v);
            if (known && frame - v.Frame < CacheFrames) return v.Hidden;
            if (_budget <= 0) return known && v.Hidden;
            _budget--;

            Vector3 to = p - _camPos;
            float dist = to.magnitude;
            bool hidden = dist > 0.3f &&
                          Physics.Raycast(_camPos, to / dist, dist - 0.1f, GameState.LineOfSightMask, QueryTriggerInteraction.Ignore);
            _cache[key] = new Vis { Hidden = hidden, Frame = frame };
            return hidden;
        }

        private static long Key(Vector3 p)
        {
            long x = Mathf.RoundToInt(p.x * 50f) & 0x1FFFFF;
            long y = Mathf.RoundToInt(p.y * 50f) & 0x1FFFFF;
            long z = Mathf.RoundToInt(p.z * 50f) & 0x1FFFFF;
            return (x << 42) | (y << 21) | z;
        }

        private static void PruneCache()
        {
            if (_cache.Count < 4096 || (Time.frameCount & 63) != 0) return;
            int frame = Time.frameCount;
            _stale.Clear();
            foreach (var kv in _cache) if (frame - kv.Value.Frame > 60) _stale.Add(kv.Key);
            foreach (var k in _stale) _cache.Remove(k);
        }
    }
}
