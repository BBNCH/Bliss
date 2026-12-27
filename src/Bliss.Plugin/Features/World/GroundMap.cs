using System;
using Bliss.Core;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.AI;

namespace Bliss.Features.World
{
    internal sealed unsafe class GroundMap
    {
        private const int N = 128, Wrap = N - 1, Cells = N * N;
        private const int Floors = 4;
        private const int Found = 8;
        private const int MaxHits = 16;
        private const int MaxBatch = 1024;
        private const float Merge = 0.2f;
        private const float Hidden = 0.6f;

        private const float Lowest = -512f, Steps = 64f;

        private const byte Ground = 1, Walkable = 2, Checked = 4;

        private sealed class Level
        {
            public readonly int Index;
            public readonly float Cell;
            public readonly float Link;
            public readonly int Bend;
            public readonly bool Outdoor;
            public readonly int Recast;

            public readonly int[] X = new int[Cells], Z = new int[Cells];
            public readonly float[] Y = new float[Cells * Found];
            public readonly byte[] Kind = new byte[Cells * Found];
            public readonly byte[] Count = new byte[Cells];
            public readonly bool[] Waiting = new bool[Cells];
            public readonly ushort[] Height = new ushort[Cells * Floors];
            public readonly byte[] Flat = new byte[Cells];

            public int Cx, Cz, Next, Again;
            public bool Dirty;

            public Level(int index, float cell, float link, float bend, bool outdoor, int recast)
            {
                Index = index; Cell = cell; Link = link; Bend = (int)(bend * Steps); Outdoor = outdoor; Recast = recast;
                Clear();
            }

            public void Clear()
            {
                for (int i = 0; i < Cells; i++) { X[i] = int.MinValue; Flat[i] = 255; }
                Array.Clear(Count, 0, Cells);
                Array.Clear(Waiting, 0, Cells);
                Array.Clear(Height, 0, Height.Length);
                Next = Again = 0;
                Dirty = true;
            }
        }

        private readonly Level[] _levels =
        {
            new Level(0, 0.5f, 0.3f, 0.6f, false, 96),
            new Level(1, 2f, 0.9f, 1.8f, false, 48),
            new Level(2, 8f, 3f, 7f, true, 16),
        };

        private static sbyte[] _orderX, _orderZ;

        private readonly RaycastCommand _groundRay, _otherRay;
        private readonly NativeArray<RaycastCommand> _rays;
        private readonly NativeArray<RaycastHit> _hits;
        private readonly RaycastCommand* _ray;
        private readonly RaycastHit* _hit;
        private readonly int[] _batch = new int[MaxBatch];
        private int _count;
        private bool _flying;
        private JobHandle _job;

        private readonly int[] _queue = new int[3 * Cells + 1];
        private int _head, _tail;

        private Texture2DArray _heights, _flat;
        private Texture2D _heightPage, _flatPage;
        private Vector3 _cam;
        private bool _started, _noNav, _topOld;
        private float _navNext, _topNext;
        private int _sinceUpload;

        public float Fade { get; private set; }

        public float Top { get; private set; }

        public GroundMap(int groundMask, int otherMask)
        {
            _groundRay = new RaycastCommand(Vector3.zero, Vector3.down, new QueryParameters(groundMask, true, QueryTriggerInteraction.Ignore, false), 700f);
            _otherRay = new RaycastCommand(Vector3.zero, Vector3.down, new QueryParameters(otherMask, true, QueryTriggerInteraction.Ignore, false), 100f);
            _rays = new NativeArray<RaycastCommand>(MaxBatch * 2, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _hits = new NativeArray<RaycastHit>(MaxBatch * 2 * MaxHits, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            _ray = (RaycastCommand*)_rays.m_Buffer;
            _hit = (RaycastHit*)_hits.m_Buffer;
            _heights = new Texture2DArray(N, N, 3, TextureFormat.RGBA64, false, true)
                { name = "Bliss.Floors", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            _flat = new Texture2DArray(N, N, 3, TextureFormat.R8, false, true)
                { name = "Bliss.FloorsFlat", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave };
            _heightPage = new Texture2D(N, N, TextureFormat.RGBA64, false, true) { name = "Bliss.FloorsPage", hideFlags = HideFlags.DontSave };
            _flatPage = new Texture2D(N, N, TextureFormat.R8, false, true) { name = "Bliss.FloorsFlatPage", hideFlags = HideFlags.DontSave };
            Order();
        }

        public void Dispose()
        {
            if (_flying) _job.Complete();
            _flying = false;
            if (_rays.IsCreated) _rays.Dispose();
            if (_hits.IsCreated) _hits.Dispose();
            if (_heights != null) UnityEngine.Object.DestroyImmediate(_heights);
            if (_flat != null) UnityEngine.Object.DestroyImmediate(_flat);
            if (_heightPage != null) UnityEngine.Object.DestroyImmediate(_heightPage);
            if (_flatPage != null) UnityEngine.Object.DestroyImmediate(_flatPage);
            _heights = _flat = null;
            _heightPage = _flatPage = null;
        }

        private static void Order()
        {
            if (_orderX != null) return;
            var key = new int[Cells];
            var id = new int[Cells];
            for (int i = 0; i < Cells; i++)
            {
                int x = i % N - N / 2, z = i / N - N / 2;
                key[i] = x * x + z * z;
                id[i] = i;
            }
            Array.Sort(key, id);
            var ox = new sbyte[Cells];
            var oz = new sbyte[Cells];
            for (int i = 0; i < Cells; i++) { ox[i] = (sbyte)(id[i] % N - N / 2); oz[i] = (sbyte)(id[i] / N - N / 2); }
            _orderZ = oz;
            _orderX = ox;
        }

        public void Tick(Vector3 cam, float time, float dt)
        {
            _cam = cam;
            FindNavMesh(time);
            if (_flying)
            {
                _job.Complete();
                _flying = false;
                ReadBatch();
            }
            bool filling = _levels[2].Next < Cells;
            Work(filling ? 1.0 : 0.3);
            foreach (var l in _levels) Recenter(l);
            Cast();
            Upload(time);
            if (_levels[0].Next >= Cells && _started) Fade = Mathf.Min(1f, Fade + dt * 1.25f);
        }

        public void Bind(Material mat)
        {
            mat.SetTexture("_Floors", _heights);
            mat.SetTexture("_FloorsFlat", _flat);
        }

        private void Restart()
        {
            foreach (var l in _levels) l.Clear();
            _head = _tail = 0;
            Fade = 0f;
            _started = false;
        }

        private void FindNavMesh(float time)
        {
            if (time < _navNext) return;
            bool first = _navNext == 0f;
            if (!first && !_noNav) return;
            _navNext = time + 1f;
            bool none = !NavMesh.SamplePosition(_cam, out _, 40f, NavMesh.AllAreas);
            if (none == _noNav) return;
            _noNav = none;
            if (!first) Restart();
        }

        private void Recenter(Level l)
        {
            int x = Mathf.FloorToInt(_cam.x / l.Cell), z = Mathf.FloorToInt(_cam.z / l.Cell);
            if (x == l.Cx && z == l.Cz && _started) return;
            if (_started && (Mathf.Abs(x - l.Cx) > N / 4 || Mathf.Abs(z - l.Cz) > N / 4))
            {
                l.Clear();
                if (l == _levels[0]) Fade = 0f;
            }
            l.Cx = x;
            l.Cz = z;
            l.Next = 0;
        }

        // Rays

        private void Cast()
        {
            _started = true;
            _count = 0;
            foreach (var l in _levels) CastNew(l);
            foreach (var l in _levels) CastAgain(l);
            if (_count == 0) return;
            _rays.m_Length = _count * 2;
            _hits.m_Length = _count * 2 * MaxHits;
            _job = RaycastCommand.ScheduleBatch(_rays, _hits, 32, MaxHits, default);
            JobHandle.ScheduleBatchedJobs();
            _flying = true;
        }

        private void CastNew(Level l)
        {
            while (l.Next < Cells && _count < MaxBatch)
            {
                int x = l.Cx + _orderX[l.Next], z = l.Cz + _orderZ[l.Next];
                l.Next++;
                int c = (x & Wrap) + (z & Wrap) * N;
                if (l.X[c] == x && l.Z[c] == z) continue;
                l.X[c] = x;
                l.Z[c] = z;
                l.Count[c] = 0;
                Write(l, c);
                Add(l, c);
            }
        }

        private void CastAgain(Level l)
        {
            if (l.Next < Cells) return;
            for (int i = 0; i < l.Recast && _count < MaxBatch; i++)
            {
                int x = l.Cx + _orderX[l.Again], z = l.Cz + _orderZ[l.Again];
                l.Again = (l.Again + 1) % Cells;
                int c = (x & Wrap) + (z & Wrap) * N;
                if (l.X[c] == x && l.Z[c] == z) Add(l, c);
            }
        }

        private void Add(Level l, int c)
        {
            float x = (l.X[c] + 0.5f) * l.Cell, z = (l.Z[c] + 0.5f) * l.Cell;
            var ray = _ray + _count * 2;
            ray[0] = _groundRay;
            ray[0]._from_k__BackingField = new Vector3(x, _cam.y + 300f, z);
            ray[1] = _otherRay;
            ray[1]._from_k__BackingField = new Vector3(x, _cam.y + 25f, z);
            _batch[_count++] = l.Index * Cells + c;
        }

        private void ReadBatch()
        {
            for (int i = 0; i < _count; i++)
            {
                var l = _levels[_batch[i] / Cells];
                int c = _batch[i] % Cells;
                if (l.X[c] != int.MinValue) Read(l, c, _hit + i * 2 * MaxHits, _hit + (i * 2 + 1) * MaxHits);
            }
        }

        private void Read(Level l, int c, RaycastHit* ground, RaycastHit* other)
        {
            float* y = stackalloc float[Found];
            byte* kind = stackalloc byte[Found];
            int n = 0;
            for (int i = 0; i < MaxHits && ground[i].m_Collider.m_rawData != 0; i++)
                if (ground[i].m_Normal.y > 0.1f) Put(y, kind, ref n, ground[i].m_Point.y, Ground);
            if (!l.Outdoor || n == 0)
                for (int i = 0; i < MaxHits && other[i].m_Collider.m_rawData != 0; i++)
                    if (other[i].m_Normal.y > 0.6f) Put(y, kind, ref n, other[i].m_Point.y, 0);

            int at = c * Found, was = l.Count[c];
            bool same = n == was;
            for (int i = 0; same && i < n; i++)
                same = Mathf.Abs(l.Y[at + i] - y[i]) < 0.03f && ((l.Kind[at + i] ^ kind[i]) & Ground) == 0;
            if (same)
            {
                if (n > Floors) Write(l, c);
                return;
            }

            for (int i = 0; i < n; i++)
                for (int j = 0; j < was; j++)
                    if (Mathf.Abs(y[i] - l.Y[at + j]) < 0.1f) { kind[i] |= (byte)(l.Kind[at + j] & (Walkable | Checked)); break; }

            float dx = (l.X[c] + 0.5f) * l.Cell - _cam.x, dz = (l.Z[c] + 0.5f) * l.Cell - _cam.z;
            if (dx * dx + dz * dz > 25f * 25f)
                for (int j = 0; j < was; j++)
                    if ((l.Kind[at + j] & (Ground | Walkable)) != 0) Put(y, kind, ref n, l.Y[at + j], l.Kind[at + j]);

            for (int i = 0; i < n; i++) { l.Y[at + i] = y[i]; l.Kind[at + i] = kind[i]; }
            l.Count[c] = (byte)n;
            Queue(l, c);
        }

        private void Put(float* y, byte* kind, ref int n, float h, byte k)
        {
            int i = 0;
            while (i < n && y[i] > h) i++;
            if (i > 0 && y[i - 1] - h < Merge) { kind[i - 1] |= k; return; }
            if (i < n && h - y[i] < Merge) { y[i] = h; kind[i] |= k; return; }
            if (n == Found)
            {
                bool dropTop = y[0] - _cam.y > _cam.y - y[n - 1];
                if (dropTop ? i == 0 : i == n) return;
                if (dropTop)
                {
                    for (int j = 1; j < n; j++) { y[j - 1] = y[j]; kind[j - 1] = kind[j]; }
                    i--;
                }
                n--;
            }
            for (int j = n; j > i; j--) { y[j] = y[j - 1]; kind[j] = kind[j - 1]; }
            y[i] = h;
            kind[i] = k;
            n++;
        }

        // Floors

        private void Queue(Level l, int c)
        {
            if (l.Waiting[c]) return;
            l.Waiting[c] = true;
            _queue[_tail] = l.Index * Cells + c;
            _tail = (_tail + 1) % _queue.Length;
        }

        private void Work(double ms)
        {
            long end = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(ms * 0.001 * System.Diagnostics.Stopwatch.Frequency);
            for (int i = 0; _head != _tail; i++)
            {
                if ((i & 7) == 7 && System.Diagnostics.Stopwatch.GetTimestamp() > end) return;
                int id = _queue[_head];
                _head = (_head + 1) % _queue.Length;
                var l = _levels[id / Cells];
                l.Waiting[id % Cells] = false;
                Resolve(l, id % Cells);
            }
        }

        private void Resolve(Level l, int c)
        {
            int at = c * Found, n = l.Count[c], x = l.X[c], z = l.Z[c];
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                byte k = l.Kind[at + i];
                if ((k & (Ground | Walkable)) != 0) continue;
                float y = l.Y[at + i];
                bool ok = Linked(l, x - 1, z, y) || Linked(l, x + 1, z, y) || Linked(l, x, z - 1, y) || Linked(l, x, z + 1, y);
                if (!ok && (k & Checked) == 0)
                {
                    k |= Checked;
                    ok = OnNavMesh((x + 0.5f) * l.Cell, y, (z + 0.5f) * l.Cell);
                }
                if (ok) { k |= Walkable; found = true; }
                l.Kind[at + i] = k;
            }
            if (!Write(l, c) && !found) return;
            Wake(l, x - 1, z);
            Wake(l, x + 1, z);
            Wake(l, x, z - 1);
            Wake(l, x, z + 1);
        }

        private static bool Linked(Level l, int x, int z, float y)
        {
            int c = (x & Wrap) + (z & Wrap) * N;
            if (l.X[c] != x || l.Z[c] != z) return false;
            for (int i = c * Found, end = i + l.Count[c]; i < end; i++)
                if ((l.Kind[i] & (Ground | Walkable)) != 0 && Mathf.Abs(l.Y[i] - y) <= l.Link) return true;
            return false;
        }

        private void Wake(Level l, int x, int z)
        {
            int c = (x & Wrap) + (z & Wrap) * N;
            if (l.X[c] != x || l.Z[c] != z || l.Waiting[c]) return;
            for (int i = c * Found, end = i + l.Count[c]; i < end; i++)
                if ((l.Kind[i] & (Ground | Walkable)) == 0) { Queue(l, c); return; }
        }

        private bool OnNavMesh(float x, float y, float z)
        {
            if (_noNav) return true;
            return NavMesh.SamplePosition(new Vector3(x, y + 0.1f, z), out var hit, 0.7f, NavMesh.AllAreas) && Mathf.Abs(hit.position.y - y) <= 0.4f;
        }

        // Textures

        private bool Write(Level l, int c)
        {
            int at = c * Found, to = c * Floors, n = l.Count[c], known = 0, k = 0;
            float* floors = stackalloc float[Found];
            for (int i = 0; i < n; i++)
                if ((l.Kind[at + i] & (Ground | Walkable)) != 0 && (known == 0 || floors[known - 1] - l.Y[at + i] > Hidden)) floors[known++] = l.Y[at + i];
            int from = 0;
            while (known - from > Floors && floors[from] > _cam.y + 3f) from++;
            bool changed = false;
            for (int i = from; i < known && k < Floors; i++)
            {
                int v = Mathf.Clamp((int)((floors[i] - Lowest) * Steps + 0.5f), 1, 65535);
                changed |= l.Height[to + k] != v;
                l.Height[to + k++] = (ushort)v;
            }
            for (; k < Floors; k++) { changed |= l.Height[to + k] != 0; l.Height[to + k] = 0; }
            if (!changed) return false;
            int x = c & Wrap, z = c / N;
            Corners(l, x, z);
            Corners(l, (x - 1) & Wrap, z);
            Corners(l, x, (z - 1) & Wrap);
            Corners(l, (x - 1) & Wrap, (z - 1) & Wrap);
            l.Dirty = true;
            return true;
        }

        private static void Corners(Level l, int x, int z)
        {
            int x1 = (x + 1) & Wrap, z1 = (z + 1) & Wrap;
            int a = (x + z * N) * Floors, b = (x1 + z * N) * Floors, c = (x + z1 * N) * Floors, d = (x1 + z1 * N) * Floors;
            byte flat = 255;
            for (int i = 0; i < Floors; i++)
            {
                int p = l.Height[a + i], q = l.Height[b + i], r = l.Height[c + i], s = l.Height[d + i];
                int lo = Math.Min(Math.Min(p, q), Math.Min(r, s)), hi = Math.Max(Math.Max(p, q), Math.Max(r, s));
                if (hi - lo > l.Bend) { flat = 0; break; }
            }
            l.Flat[x + z * N] = flat;
        }

        private void Upload(float time)
        {
            if (_topOld && time >= _topNext) FindTop(time);
            if (++_sinceUpload < 2) return;
            bool any = false;
            for (int i = 0; i < _levels.Length; i++)
            {
                var l = _levels[i];
                if (!l.Dirty) continue;
                l.Dirty = false;
                any = true;
                Send(l.Height, _heightPage, _heights, i);
                Send(l.Flat, _flatPage, _flat, i);
            }
            if (!any) return;
            _sinceUpload = 0;
            _topOld = true;
        }

        private static void Send<T>(T[] data, Texture2D page, Texture2DArray to, int level) where T : unmanaged
        {
            page.Pixels(data);
            page.Apply(false, false);
            Graphics.CopyTexture(page, 0, to, level);
        }

        private void FindTop(float time)
        {
            _topOld = false;
            _topNext = time + 0.5f;
            int top = 0;
            foreach (var l in _levels)
                for (int i = 0; i < l.Height.Length; i += Floors) if (l.Height[i] > top) top = l.Height[i];
            Top = Lowest + top / Steps;
        }
    }
}
