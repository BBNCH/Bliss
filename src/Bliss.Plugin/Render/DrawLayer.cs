using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Bliss.Render
{
    public sealed class DrawLayer
    {
        public const int MaxChunkVerts = 65000;

        // Registry

        private static readonly List<DrawLayer> _all = new List<DrawLayer>();
        private static Transform _canvas;

        public static DrawLayer Default { get; private set; }
        public static DrawLayer Current { get; private set; }

        public static int TotalVertices { get; private set; }
        public static int TotalLabels { get; private set; }

        public static DrawLayer Create(string name, int order)
        {
            var layer = new DrawLayer(name, order);
            _all.Add(layer);
            if (_canvas != null) { layer.Attach(_canvas); SortSiblings(); }
            return layer;
        }

        internal static void AttachAll(Transform canvas)
        {
            _canvas = canvas;
            if (Default == null) { Default = new DrawLayer("Default", 0); _all.Add(Default); }
            foreach (var l in _all) l.Attach(canvas);
            SortSiblings();
        }

        internal static void BeginAll()
        {
            foreach (var l in _all) l.Begin();
            Current = Default;
        }

        internal static void EndAll()
        {
            int verts = 0, labels = 0;
            foreach (var l in _all) { l.End(); verts += l.VertexCount; labels += l.LabelsUsed; }
            TotalVertices = verts;
            TotalLabels = labels;
            Current = Default;
        }

        private static void SortSiblings()
        {
            _all.Sort((a, b) => a.Order.CompareTo(b.Order));
            foreach (var l in _all)
                if (l._root != null) l._root.SetAsLastSibling();
        }

        // Instance

        private sealed class Chunk
        {
            public CanvasRenderer Renderer;
            public Mesh Mesh;
            public bool HasContent;
        }

        private sealed class ImageBatch
        {
            public Texture Texture;
            public CanvasRenderer Renderer;
            public Mesh Mesh;
            public bool HasContent;
            public readonly List<Vector3> V = new List<Vector3>(8);
            public readonly List<Color32> C = new List<Color32>(8);
            public readonly List<Vector2> UV = new List<Vector2>(8);
            public readonly List<int> I = new List<int>(12);
        }

        internal sealed class Label
        {
            public TextMeshProUGUI Tmp;
            public RectTransform Rect;
            public bool Active;
        }

        public string Name { get; }
        public int Order { get; private set; }

        public void SetOrder(int order)
        {
            if (order == Order) return;
            Order = order;
            if (_canvas != null) SortSiblings();
        }

        public Rect? Clip { get; set; }

        public float Scale { get; set; } = 1f;

        public float Alpha { get; set; } = 1f;

        public Vector2 Offset { get; set; }

        public int VertexCount { get; private set; }
        public int LabelsUsed => _labelsUsed;

        internal readonly List<Vector3> V = new List<Vector3>(1024);
        internal readonly List<Color32> C = new List<Color32>(1024);
        internal readonly List<int> I = new List<int>(2048);

        private RectTransform _root, _shapes, _images, _text;
        private readonly List<ImageBatch> _imageBatches = new List<ImageBatch>();
        private readonly List<Chunk> _chunks = new List<Chunk>();
        private int _chunkUsed, _flushedVerts;

        internal readonly List<Label> Labels = new List<Label>(32);
        private int _labelsUsed;

        private DrawLayer(string name, int order)
        {
            Name = name;
            Order = order;
        }

        internal Transform TextRoot => _text;

        public Scope Use()
        {
            var scope = new Scope(Current);
            Current = this;
            return scope;
        }

        public readonly struct Scope : System.IDisposable
        {
            private readonly DrawLayer _previous;
            internal Scope(DrawLayer previous) { _previous = previous; }
            public void Dispose() => Current = _previous ?? Default;
        }

        private void Attach(Transform canvas)
        {
            foreach (var c in _chunks) c.Renderer = null;
            foreach (var b in _imageBatches) b.Renderer = null;
            Labels.Clear();
            _labelsUsed = 0;

            _root = NewRect("Bliss.Layer." + Name, canvas);
            _shapes = NewRect("Shapes", _root);
            _images = NewRect("Images", _root);
            _text = NewRect("Text", _root);
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            Pin(rt);
            return rt;
        }

        internal static void Pin(RectTransform rt)
        {
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = Vector2.zero;
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
        }

        private void Begin()
        {
            V.Clear(); C.Clear(); I.Clear();
            _chunkUsed = 0;
            _flushedVerts = 0;
            _labelsUsed = 0;
            foreach (var b in _imageBatches) { b.V.Clear(); b.C.Clear(); b.UV.Clear(); b.I.Clear(); }
            Clip = null;
        }

        private void End()
        {
            Flush();
            for (int i = _chunkUsed; i < _chunks.Count; i++)
            {
                var c = _chunks[i];
                if (!c.HasContent || c.Renderer == null) continue;
                c.Mesh.Clear();
                c.Renderer.SetMesh(c.Mesh);
                c.HasContent = false;
            }
            VertexCount = _flushedVerts;
            FlushImages();

            for (int i = _labelsUsed; i < Labels.Count; i++)
            {
                if (!Labels[i].Active) continue;
                Labels[i].Active = false;
                Labels[i].Tmp.enabled = false;
            }

            ApplyAlphaAndOffset();
            ApplyClip();
        }

        private void ApplyAlphaAndOffset()
        {
            if (_root == null) return;
            var pos = new Vector2(Mathf.Round(Offset.x * Scale), Mathf.Round(Offset.y * Scale));
            if (_root.anchoredPosition != pos) _root.anchoredPosition = pos;

            float a = Mathf.Clamp01(Alpha);
            for (int i = 0; i < _chunkUsed; i++)
            {
                var r = _chunks[i].Renderer;
                if (r != null && r.GetAlpha() != a) r.SetAlpha(a);
            }
            for (int i = 0; i < _labelsUsed; i++)
            {
                var r = Labels[i].Tmp.canvasRenderer;
                if (r.GetAlpha() != a) r.SetAlpha(a);
            }
            foreach (var b in _imageBatches)
                if (b.Renderer != null && b.Renderer.GetAlpha() != a) b.Renderer.SetAlpha(a);
        }

        private void ApplyClip()
        {
            Rect canvasRect = default;
            bool clip = Clip.HasValue && _root != null;
            if (clip)
            {
                var c = Clip.Value;
                canvasRect = ToCanvasSpace(new Rect(c.x * Scale, c.y * Scale, c.width * Scale, c.height * Scale));
            }

            for (int i = 0; i < _chunkUsed; i++)
            {
                var r = _chunks[i].Renderer;
                if (r == null) continue;
                if (clip) r.EnableRectClipping(canvasRect); else r.DisableRectClipping();
            }
            for (int i = 0; i < _labelsUsed; i++)
            {
                var r = Labels[i].Tmp.canvasRenderer;
                if (clip) r.EnableRectClipping(canvasRect); else r.DisableRectClipping();
            }
            foreach (var b in _imageBatches)
            {
                if (b.Renderer == null) continue;
                if (clip) b.Renderer.EnableRectClipping(canvasRect); else b.Renderer.DisableRectClipping();
            }
        }

        private Rect ToCanvasSpace(Rect screen)
        {
            var canvas = _root.parent;
            Vector3 min = canvas.InverseTransformPoint(_root.TransformPoint(new Vector3(screen.xMin, screen.yMin)));
            Vector3 max = canvas.InverseTransformPoint(_root.TransformPoint(new Vector3(screen.xMax, screen.yMax)));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // Shapes

        internal void Reserve(int verts)
        {
            if (V.Count + verts > MaxChunkVerts) Flush();
        }

        private void Flush()
        {
            if (V.Count == 0 || _shapes == null) { V.Clear(); C.Clear(); I.Clear(); return; }

            var chunk = GetChunk(_chunkUsed++);
            chunk.Mesh.Clear();
            chunk.Mesh.SetVertices(V);
            chunk.Mesh.SetColors(C);
            chunk.Mesh.SetTriangles(I, 0, false);
            chunk.Renderer.SetMesh(chunk.Mesh);
            chunk.HasContent = true;

            _flushedVerts += V.Count;
            V.Clear(); C.Clear(); I.Clear();
        }

        private Chunk GetChunk(int index)
        {
            while (_chunks.Count <= index) _chunks.Add(new Chunk());
            var c = _chunks[index];

            if (c.Mesh == null)
            {
                c.Mesh = new Mesh { name = $"Bliss.{Name}.{index}", indexFormat = UnityEngine.Rendering.IndexFormat.UInt16 };
                c.Mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                c.Mesh.MarkDynamic();
            }
            if (c.Renderer == null)
            {
                var rt = NewRect("Chunk." + index, _shapes);
                c.Renderer = rt.gameObject.AddComponent<CanvasRenderer>();
                c.Renderer.materialCount = 1;
                c.Renderer.SetMaterial(Canvas.GetDefaultCanvasMaterial(), 0);
                c.Renderer.SetTexture(Texture2D.whiteTexture);
            }
            return c;
        }

        // Images

        internal void AddImage(Texture texture, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            if (texture == null || _images == null) return;
            ImageBatch batch = null;
            foreach (var x in _imageBatches) if (x.Texture == texture) { batch = x; break; }
            if (batch == null) { batch = new ImageBatch { Texture = texture }; _imageBatches.Add(batch); }

            int s = batch.V.Count;
            batch.V.Add(a); batch.V.Add(b); batch.V.Add(c); batch.V.Add(d);
            batch.UV.Add(new Vector2(0f, 0f)); batch.UV.Add(new Vector2(1f, 0f));
            batch.UV.Add(new Vector2(1f, 1f)); batch.UV.Add(new Vector2(0f, 1f));
            batch.C.Add(color); batch.C.Add(color); batch.C.Add(color); batch.C.Add(color);
            batch.I.Add(s); batch.I.Add(s + 1); batch.I.Add(s + 2);
            batch.I.Add(s); batch.I.Add(s + 2); batch.I.Add(s + 3);
        }

        private void FlushImages()
        {
            for (int i = 0; i < _imageBatches.Count; i++)
            {
                var b = _imageBatches[i];
                if (b.V.Count == 0)
                {
                    if (b.HasContent && b.Renderer != null) { b.Mesh.Clear(); b.Renderer.SetMesh(b.Mesh); }
                    b.HasContent = false;
                    continue;
                }
                if (_images == null) continue;
                if (b.Mesh == null)
                {
                    b.Mesh = new Mesh { name = $"Bliss.{Name}.Image{i}" };
                    b.Mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    b.Mesh.MarkDynamic();
                }
                if (b.Renderer == null)
                {
                    var rt = NewRect("Image." + i, _images);
                    b.Renderer = rt.gameObject.AddComponent<CanvasRenderer>();
                    b.Renderer.materialCount = 1;
                    b.Renderer.SetMaterial(Canvas.GetDefaultCanvasMaterial(), 0);
                    b.Renderer.SetTexture(b.Texture);
                }
                b.Mesh.Clear();
                b.Mesh.SetVertices(b.V);
                b.Mesh.SetColors(b.C);
                b.Mesh.SetUVs(0, b.UV);
                b.Mesh.SetTriangles(b.I, 0, false);
                b.Renderer.SetMesh(b.Mesh);
                b.HasContent = true;
            }
        }

        // Text

        internal bool CanDrawText => _text != null;

        internal Label NextLabel()
        {
            if (_labelsUsed < Labels.Count) return Labels[_labelsUsed++];

            var rt = NewRect("Label", _text);
            rt.pivot = new Vector2(0.5f, 0.5f);

            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.raycastTarget = false;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.richText = true;
            tmp.enabled = false;

            var label = new Label { Tmp = tmp, Rect = rt };
            Labels.Add(label);
            _labelsUsed++;
            return label;
        }

        internal TextMeshProUGUI MeasureTmp => Labels.Count > 0 ? Labels[0].Tmp : null;
    }
}
