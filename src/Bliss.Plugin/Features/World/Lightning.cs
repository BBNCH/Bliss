using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Render;
using UnityEngine;

namespace Bliss.Features.World
{
    internal static class Lightning
    {
        private static readonly Vector3[] Pulses =
        {
            new Vector3(0f, 1f, 0.09f), new Vector3(0.13f, 0.55f, 0.07f), new Vector3(0.24f, 0.9f, 0.12f), new Vector3(0.5f, 0.35f, 0.3f),
        };
        private const float Length = 0.85f;

        private static float _start = -100f, _nextAuto;
        private static Vector3 _dir = Vector3.forward;
        private static readonly List<List<Vector3>> _bolt = new List<List<Vector3>>();
        private static readonly List<List<Vector3>> _pool = new List<List<Vector3>>();
        private static Light _light;

        private static AudioClip[] _thunder;
        private static bool _searched;
        private static AudioSource _audio;
        private static float _thunderAt = -1f, _thunderVolume;

        public static float Flash { get; private set; }
        public static Vector3 Dir => (_dir + Vector3.up * 0.35f).normalized;

        public static void Update(Camera cam, bool allowed, bool storm, float every, bool strikeKey, Color color, float strength, float thunderVolume)
        {
            float now = Time.time;
            if (!allowed || cam == null) { Off(); return; }

            if (strikeKey) Strike(cam, thunderVolume);
            if (storm)
            {
                if (_nextAuto <= 0f) _nextAuto = now + every * UnityEngine.Random.Range(0.2f, 0.8f);
                else if (now >= _nextAuto) { Strike(cam, thunderVolume); _nextAuto = now + Mathf.Max(2f, every) * UnityEngine.Random.Range(0.4f, 1.6f); }
            }
            else _nextAuto = 0f;

            float t = now - _start, f = 0f;
            if (t >= 0f && t < Length)
                foreach (var p in Pulses)
                {
                    float u = (t - p.x) / p.z;
                    if (u < 0f || u > 1f) continue;
                    float v = u < 0.15f ? u / 0.15f : Mathf.Pow(1f - (u - 0.15f) / 0.85f, 1.5f);
                    f = Mathf.Max(f, p.y * v);
                }
            Flash = f * Mathf.Clamp(strength / 100f, 0f, 2f);

            if (Flash > 0.001f)
            {
                if (_light == null)
                {
                    var go = new GameObject("Bliss.Lightning");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _light = go.AddComponent<Light>();
                    _light.type = LightType.Directional;
                    _light.shadows = LightShadows.None;
                    _light.renderMode = LightRenderMode.ForcePixel;
                }
                _light.enabled = true;
                _light.color = color;
                _light.intensity = Flash * 2.2f;
                _light.transform.rotation = Quaternion.LookRotation((-_dir + Vector3.down * 1.2f).normalized);
            }
            else if (_light != null && _light.enabled) _light.enabled = false;

            if (_thunderAt > 0f && now >= _thunderAt)
            {
                _thunderAt = -1f;
                PlayThunder();
            }
        }

        public static void Draw(Color color, bool bolts)
        {
            if (!bolts || Flash < 0.02f || _bolt.Count == 0) return;
            for (int i = 0; i < _bolt.Count; i++)
            {
                float a = Mathf.Clamp01(Flash * (i == 0 ? 1.4f : 0.9f));
                var c = new Color(color.r, color.g, color.b, a);
                Overlay3D.Polyline(_bolt[i], c, i == 0 ? 3.2f : 1.6f, 0f);
            }
        }

        public static void Strike(Camera cam, float thunderVolume)
        {
            Vector3 eye = cam.transform.position;
            Vector3 fwd = cam.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            float yaw = UnityEngine.Random.value < 0.7f ? UnityEngine.Random.Range(-60f, 60f) : UnityEngine.Random.Range(-180f, 180f);
            _dir = Quaternion.Euler(0f, yaw, 0f) * fwd.normalized;
            float dist = UnityEngine.Random.Range(250f, 900f);

            Vector3 foot = eye + _dir * dist;
            float groundY = eye.y - 2f;
            if (Physics.Raycast(new Vector3(foot.x, eye.y + 300f, foot.z), Vector3.down, out var hit, 700f, Game.GameState.LineOfSightMask))
                groundY = hit.point.y;
            foot.y = groundY;
            Vector3 top = new Vector3(foot.x, eye.y + UnityEngine.Random.Range(180f, 260f), foot.z) +
                          Vector3.Cross(Vector3.up, _dir) * UnityEngine.Random.Range(-40f, 40f);

            foreach (var l in _bolt) { l.Clear(); _pool.Add(l); }
            _bolt.Clear();
            var main = Take();
            Jagged(top, foot, 0.3f, 5, main);
            _bolt.Add(main);
            int branches = UnityEngine.Random.Range(2, 5);
            for (int b = 0; b < branches && main.Count > 6; b++)
            {
                Vector3 from = main[UnityEngine.Random.Range(2, main.Count * 2 / 3)];
                float h = from.y - groundY;
                Vector3 side = Vector3.Cross(Vector3.up, _dir) * UnityEngine.Random.Range(-1f, 1f) + _dir * UnityEngine.Random.Range(-0.3f, 0.3f);
                Vector3 to = from + side.normalized * h * UnityEngine.Random.Range(0.15f, 0.35f) + Vector3.down * h * UnityEngine.Random.Range(0.2f, 0.45f);
                var br = Take();
                Jagged(from, to, 0.35f, 4, br);
                _bolt.Add(br);
            }
            _start = Time.time;

            if (thunderVolume > 0.5f)
            {
                _thunderAt = _start + dist / 343f;
                _thunderVolume = Mathf.Clamp01(thunderVolume / 100f) * Mathf.Lerp(1f, 0.4f, (dist - 250f) / 650f);
            }
        }

        private static List<Vector3> Take()
        {
            if (_pool.Count == 0) return new List<Vector3>(40);
            var l = _pool[_pool.Count - 1];
            _pool.RemoveAt(_pool.Count - 1);
            return l;
        }

        private static void Jagged(Vector3 a, Vector3 b, float rough, int levels, List<Vector3> into)
        {
            into.Add(a);
            Split(a, b, rough, levels, into);
        }

        private static void Split(Vector3 a, Vector3 b, float rough, int levels, List<Vector3> into)
        {
            if (levels <= 0) { into.Add(b); return; }
            Vector3 d = b - a;
            float len = d.magnitude;
            Vector3 n = Vector3.Cross(d, Vector3.up);
            if (n.sqrMagnitude < 1e-4f) n = Vector3.right;
            Vector3 m = (a + b) * 0.5f + (n.normalized * UnityEngine.Random.Range(-1f, 1f) + Vector3.Cross(d, n).normalized * UnityEngine.Random.Range(-0.5f, 0.5f)) * len * rough * 0.5f;
            Split(a, m, rough, levels - 1, into);
            Split(m, b, rough, levels - 1, into);
        }

        private static void PlayThunder()
        {
            try
            {
                if (!_searched)
                {
                    _searched = true;
                    var found = new List<AudioClip>();
                    foreach (var c in Resources.FindObjectsOfTypeAll<AudioClip>())
                        if (c != null && c.name.IndexOf("thunder", StringComparison.OrdinalIgnoreCase) >= 0) found.Add(c);
                    _thunder = found.ToArray();
                    Log.Detail(_thunder.Length > 0
                        ? "Atmosphere: thunder sounds found: " + string.Join(", ", Array.ConvertAll(_thunder, c => c.name))
                        : "Atmosphere: no thunder sound loaded in the game; lightning stays silent");
                }
                if (_thunder == null || _thunder.Length == 0) return;
                if (_audio == null)
                {
                    var go = new GameObject("Bliss.Thunder");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _audio = go.AddComponent<AudioSource>();
                    _audio.spatialBlend = 0f;
                    _audio.playOnAwake = false;
                }
                _audio.pitch = UnityEngine.Random.Range(0.85f, 1.05f);
                _audio.PlayOneShot(_thunder[UnityEngine.Random.Range(0, _thunder.Length)], _thunderVolume);
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.thunder", ex); }
        }

        public static void Off()
        {
            Flash = 0f;
            _start = -100f;
            _thunderAt = -1f;
            _nextAuto = 0f;
            if (_light != null) _light.enabled = false;
        }
    }
}
