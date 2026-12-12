using System.Collections.Generic;
using UnityEngine;

namespace Bliss.Render
{
    public static class Overlay2D
    {
        private static DrawLayer L => DrawLayer.Current;
        private static List<Vector3> V => L.V;
        private static List<Color32> C => L.C;
        private static List<int> I => L.I;
        private static void Reserve(int verts) => L.Reserve(verts);

        private static readonly List<Vector2> _scratch = new List<Vector2>(512);
        private static readonly List<Vector2> _scaled = new List<Vector2>(512);

        private static float K => L.Scale;
        private static Vector2 P(Vector2 v) => v * K;
        private static Rect R(Rect r) { float k = K; return new Rect(r.x * k, r.y * k, r.width * k, r.height * k); }
        private static List<Vector2> Scaled(List<Vector2> pts)
        {
            float k = K;
            if (k == 1f) return pts;
            _scaled.Clear();
            foreach (var p in pts) _scaled.Add(p * k);
            return _scaled;
        }

        public static int VertexCount => DrawLayer.TotalVertices;
        public static float Width => Screen.width;
        public static float Height => Screen.height;
        public static Vector2 Center => new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

        // Pixel snapping

        public static float SnapStroke(float v, float width)
        {
            int w = Mathf.Max(1, Mathf.RoundToInt(width));
            return (w & 1) == 1 ? Mathf.Floor(v) + 0.5f : Mathf.Round(v);
        }

        public static Vector2 SnapStroke(Vector2 p, float width) => new Vector2(SnapStroke(p.x, width), SnapStroke(p.y, width));

        public static Rect SnapFill(Rect r) =>
            UnityEngine.Rect.MinMaxRect(Mathf.Round(r.xMin), Mathf.Round(r.yMin), Mathf.Round(r.xMax), Mathf.Round(r.yMax));

        public static Rect SnapStroke(Rect r, float width) =>
            UnityEngine.Rect.MinMaxRect(SnapStroke(r.xMin, width), SnapStroke(r.yMin, width), SnapStroke(r.xMax, width), SnapStroke(r.yMax, width));

        // Strokes

        public static void Line(Vector2 a, Vector2 b, Color32 color, float width = 1f, bool snap = true)
        {
            a = P(a); b = P(b); width *= K;
            if (snap)
            {
                if (Mathf.Abs(a.x - b.x) < 0.01f) { a.x = b.x = SnapStroke(a.x, width); }
                if (Mathf.Abs(a.y - b.y) < 0.01f) { a.y = b.y = SnapStroke(a.y, width); }
            }
            _scratch.Clear();
            _scratch.Add(a);
            _scratch.Add(b);
            StrokePx(_scratch, false, color, width);
        }

        public static void Stroke(List<Vector2> pts, bool closed, Color32 color, float width = 1f) =>
            StrokePx(Scaled(pts), closed, color, width * K);

        private static void StrokePx(List<Vector2> pts, bool closed, Color32 color, float width)
        {
            int n = pts.Count;
            if (n < 2) return;

            float core = Mathf.Max(width * 0.5f - 0.5f, 0f);
            float fringe = core + 1f;
            if (width < 1f) color.a = (byte)(color.a * Mathf.Max(width, 0.05f));
            Color32 clear = color; clear.a = 0;

            Reserve(n * 4 + (closed ? 0 : 8));
            int start = V.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 p = pts[i];
                bool hasPrev = closed || i > 0;
                bool hasNext = closed || i < n - 1;
                Vector2 nPrev = hasPrev ? Normal(pts[(i - 1 + n) % n], p) : Vector2.zero;
                Vector2 nNext = hasNext ? Normal(p, pts[(i + 1) % n]) : Vector2.zero;

                Vector2 offset;
                if (!hasPrev) offset = nNext;
                else if (!hasNext) offset = nPrev;
                else
                {
                    Vector2 m = nPrev + nNext;
                    float len = m.magnitude;
                    if (len < 1e-4f) offset = nNext;
                    else
                    {
                        m /= len;
                        offset = m / Mathf.Max(Vector2.Dot(m, nNext), 0.3f);
                    }
                }

                V.Add(p + offset * fringe); C.Add(clear);
                V.Add(p + offset * core);   C.Add(color);
                V.Add(p - offset * core);   C.Add(color);
                V.Add(p - offset * fringe); C.Add(clear);
            }

            int segments = closed ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                int a = start + i * 4;
                int b = start + ((i + 1) % n) * 4;
                Quad(a, a + 1, b + 1, b);
                Quad(a + 1, a + 2, b + 2, b + 1);
                Quad(a + 2, a + 3, b + 3, b + 2);
            }

            if (!closed)
            {
                Cap(start, (pts[0] - pts[1]).normalized, clear, false);
                Cap(start + (n - 1) * 4, (pts[n - 1] - pts[n - 2]).normalized, clear, true);
            }
        }

        private static void Cap(int row, Vector2 outward, Color32 clear, bool atEnd)
        {
            int cap = V.Count;
            for (int j = 0; j < 4; j++) { V.Add(V[row + j] + (Vector3)outward); C.Add(clear); }
            int a = atEnd ? row : cap, b = atEnd ? cap : row;
            Quad(a, a + 1, b + 1, b);
            Quad(a + 1, a + 2, b + 2, b + 1);
            Quad(a + 2, a + 3, b + 3, b + 2);
        }

        public static void Circle(Vector2 center, float radius, Color32 color, float width = 1f, int segments = 0, bool snap = true)
        {
            if (radius <= 0f) return;
            center = P(center); radius *= K; width *= K;
            if (snap) center = SnapStroke(center, width);
            BuildCircle(center, radius, segments);
            StrokePx(_scratch, true, color, width);
        }

        public static void Rect(Rect r, Color32 color, float width = 1f, bool snap = true)
        {
            r = R(r); width *= K;
            if (snap) r = SnapStroke(r, width);
            _scratch.Clear();
            _scratch.Add(new Vector2(r.xMin, r.yMin));
            _scratch.Add(new Vector2(r.xMax, r.yMin));
            _scratch.Add(new Vector2(r.xMax, r.yMax));
            _scratch.Add(new Vector2(r.xMin, r.yMax));
            StrokePx(_scratch, true, color, width);
        }

        public static void RoundedRect(Rect r, float radius, Color32 color, float width = 1f, bool snap = true)
        {
            r = R(r); radius *= K; width *= K;
            float inset = width * 0.5f;
            r = UnityEngine.Rect.MinMaxRect(r.xMin + inset, r.yMin + inset, r.xMax - inset, r.yMax - inset);
            if (snap) r = SnapStroke(r, width);
            BuildRoundedRect(r, Mathf.Max(radius - inset, 0f));
            StrokePx(_scratch, true, color, width);
        }

        public static void Check(Rect box, Color32 color, float width = 2f)
        {
            box = R(box); width *= K;
            float s = Mathf.Min(box.width, box.height);
            Vector2 c = box.center;
            _scratch.Clear();
            _scratch.Add(c + new Vector2(-0.30f, 0.02f) * s);
            _scratch.Add(c + new Vector2(-0.08f, -0.20f) * s);
            _scratch.Add(c + new Vector2(0.30f, 0.22f) * s);
            StrokePx(_scratch, false, color, width);
        }

        // Fills

        public static void FilledCircle(Vector2 center, float radius, Color32 color, int segments = 0)
        {
            if (radius <= 0f) return;
            BuildCircle(P(center), radius * K, segments);
            FillConvexPx(_scratch, color);
        }

        public static void Triangle(Vector2 a, Vector2 b, Vector2 c, Color32 color)
        {
            _scratch.Clear();
            _scratch.Add(P(a)); _scratch.Add(P(b)); _scratch.Add(P(c));
            FillConvexPx(_scratch, color);
        }

        public static void Arrow(Vector2 center, Vector2 dir, float size, Color32 color)
        {
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector2.up;
            Vector2 side = new Vector2(-dir.y, dir.x);
            Vector2 baseMid = center - dir * (size * 0.5f);
            float halfBase = size * 0.5f;
            Triangle(center + dir * size, baseMid + side * halfBase, baseMid - side * halfBase, color);
        }

        public static void FilledRect(Rect r, Color32 color, bool snap = true)
        {
            r = R(r);
            if (snap) r = SnapFill(r);
            Reserve(4);
            int s = V.Count;
            V.Add(new Vector2(r.xMin, r.yMin)); V.Add(new Vector2(r.xMax, r.yMin));
            V.Add(new Vector2(r.xMax, r.yMax)); V.Add(new Vector2(r.xMin, r.yMax));
            C.Add(color); C.Add(color); C.Add(color); C.Add(color);
            Quad(s, s + 1, s + 2, s + 3);
        }

        public static void Image(Texture texture, Rect r, Color32 color)
        {
            if (texture == null) return;
            r = SnapFill(R(r));
            L.AddImage(texture, new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin),
                new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), color);
        }

        public static void Image(Texture texture, Vector2 center, float size, float degrees, Color32 color)
        {
            if (texture == null) return;
            Vector2 c = P(center);
            float h = size * K * 0.5f;
            float rad = degrees * Mathf.Deg2Rad;
            Vector2 x = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * h, y = new Vector2(-x.y, x.x);
            L.AddImage(texture, c - x - y, c + x - y, c + x + y, c - x + y, color);
        }

        public static void GradientRect(Rect r, Color32 bl, Color32 br, Color32 tr, Color32 tl, bool snap = true)
        {
            r = R(r);
            if (snap) r = SnapFill(r);
            Reserve(4);
            int s = V.Count;
            V.Add(new Vector2(r.xMin, r.yMin)); C.Add(bl);
            V.Add(new Vector2(r.xMax, r.yMin)); C.Add(br);
            V.Add(new Vector2(r.xMax, r.yMax)); C.Add(tr);
            V.Add(new Vector2(r.xMin, r.yMax)); C.Add(tl);
            Quad(s, s + 1, s + 2, s + 3);
        }

        public static void FilledRoundedRect(Rect r, float radius, Color32 color, bool snap = true)
        {
            r = R(r);
            if (snap) r = SnapFill(r);
            BuildRoundedRect(r, radius * K);
            FillConvexPx(_scratch, color);
        }

        public static void FillConvex(List<Vector2> pts, Color32 color) => FillConvexPx(Scaled(pts), color);

        private static void FillConvexPx(List<Vector2> pts, Color32 color)
        {
            int n = pts.Count;
            if (n < 3) return;
            Color32 clear = color; clear.a = 0;

            float area = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector2 p = pts[i], q = pts[(i + 1) % n];
                area += p.x * q.y - q.x * p.y;
            }
            float outward = area > 0f ? -1f : 1f;

            Vector2 centroid = Vector2.zero;
            for (int i = 0; i < n; i++) centroid += pts[i];
            centroid /= n;

            Reserve(1 + n * 2);
            int center = V.Count;
            V.Add(centroid); C.Add(color);
            int ring = V.Count;
            for (int i = 0; i < n; i++)
            {
                Vector2 p = pts[i];
                Vector2 nNext = Normal(p, pts[(i + 1) % n]);
                Vector2 m = Normal(pts[(i - 1 + n) % n], p) + nNext;
                float len = m.magnitude;
                m = len > 1e-4f ? m / len : Vector2.zero;
                m = m / Mathf.Max(Mathf.Abs(Vector2.Dot(m, nNext)), 0.5f) * outward;
                V.Add(p - m * 0.5f); C.Add(color);
                V.Add(p + m * 0.5f); C.Add(clear);
            }
            for (int i = 0; i < n; i++)
            {
                int a = ring + i * 2, b = ring + ((i + 1) % n) * 2;
                I.Add(center); I.Add(a); I.Add(b);
                Quad(a, a + 1, b + 1, b);
            }
        }

        // Helpers

        public static int SegmentsFor(float radius) => Mathf.Clamp(Mathf.CeilToInt(2f * Mathf.PI * radius / 3f), 16, 360);

        private static void BuildCircle(Vector2 center, float radius, int segments)
        {
            if (segments <= 0) segments = SegmentsFor(radius);
            _scratch.Clear();
            float step = 2f * Mathf.PI / segments;
            for (int i = 0; i < segments; i++)
                _scratch.Add(center + new Vector2(Mathf.Cos(i * step), Mathf.Sin(i * step)) * radius);
        }

        private static void BuildRoundedRect(Rect r, float radius)
        {
            radius = Mathf.Clamp(radius, 0f, Mathf.Min(r.width, r.height) * 0.5f);
            _scratch.Clear();
            int perCorner = Mathf.Clamp(Mathf.CeilToInt(radius * 0.6f), 2, 16);
            AddArc(new Vector2(r.xMax - radius, r.yMin + radius), radius, -90f, 0f, perCorner);
            AddArc(new Vector2(r.xMax - radius, r.yMax - radius), radius, 0f, 90f, perCorner);
            AddArc(new Vector2(r.xMin + radius, r.yMax - radius), radius, 90f, 180f, perCorner);
            AddArc(new Vector2(r.xMin + radius, r.yMin + radius), radius, 180f, 270f, perCorner);
        }

        private static void AddArc(Vector2 c, float radius, float fromDeg, float toDeg, int steps)
        {
            for (int i = 0; i <= steps; i++)
            {
                float a = Mathf.Lerp(fromDeg, toDeg, i / (float)steps) * Mathf.Deg2Rad;
                _scratch.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
            }
        }

        private static Vector2 Normal(Vector2 from, Vector2 to)
        {
            Vector2 d = to - from;
            float len = d.magnitude;
            return len > 1e-5f ? new Vector2(-d.y, d.x) / len : Vector2.zero;
        }

        private static void Quad(int a, int b, int c, int d)
        {
            I.Add(a); I.Add(b); I.Add(c);
            I.Add(a); I.Add(c); I.Add(d);
        }
    }
}
