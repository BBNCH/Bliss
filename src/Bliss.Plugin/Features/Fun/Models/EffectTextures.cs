using System;
using System.Collections.Generic;
using System.IO;
using Bliss.Core;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Bliss.Features.Fun.Models
{
    internal sealed class EffectTextures : IDisposable
    {
        public sealed class Entry
        {
            public Texture2D Texture;
            public int Cols = 1, Rows = 1;
            public bool Drawn;
        }

        private readonly string _dir;
        private readonly Dictionary<string, Entry> _cache = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Texture2D> _drawn = new Dictionary<string, Texture2D>();

        public EffectTextures(string dir) { _dir = dir; }

        public Entry Get(string path)
        {
            string name = Stem(path);
            if (_cache.TryGetValue(name, out var e)) return e;
            e = new Entry();
            string png = name.Length > 0 ? Path.Combine(_dir, name + ".png") : null;
            if (png != null && File.Exists(png))
            {
                try
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = "Bliss.Fx." + name, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                    if (tex.LoadImage((Il2CppStructArray<byte>)File.ReadAllBytes(png), true)) e.Texture = tex;
                    else { UnityEngine.Object.Destroy(tex); Log.Warn($"Model effect texture {name}.png could not be read"); }
                    string sheet = Path.Combine(_dir, name + ".json");
                    if (e.Texture != null && File.Exists(sheet))
                    {
                        var j = JObject.Parse(File.ReadAllText(sheet));
                        e.Cols = Mathf.Max(1, (int?)j["cols"] ?? 1);
                        e.Rows = Mathf.Max(1, (int?)j["rows"] ?? 1);
                    }
                }
                catch (Exception ex) { Log.ErrorOnce("model.fxtex." + name, ex); }
            }
            if (e.Texture == null) { e.Texture = Drawn(Kind(name)); e.Drawn = true; }
            _cache[name] = e;
            return e;
        }

        public void Dispose()
        {
            foreach (var e in _cache.Values) if (!e.Drawn && e.Texture != null) UnityEngine.Object.Destroy(e.Texture);
            _cache.Clear();
        }

        public static string Stem(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string s = path.Replace('\\', '/');
            s = s.Substring(s.LastIndexOf('/') + 1);
            int dot = s.IndexOf('.');
            return (dot >= 0 ? s.Substring(0, dot) : s).ToLowerInvariant();
        }

        // Stand ins

        private static string Kind(string name)
        {
            bool Has(params string[] words) { foreach (var w in words) if (name.Contains(w)) return true; return false; }
            if (Has("ring", "wave", "circle", "halo")) return "ring";
            if (Has("beam", "rope", "crack", "edge", "laser", "line", "streak", "lightning", "trail")) return "beam";
            if (Has("fire", "flame", "gas", "burn", "ember", "torch", "inferno")) return "flame";
            if (Has("smoke", "steam", "dust", "cloud", "fog", "puff", "mist")) return "smoke";
            if (Has("leaf", "petal", "feather")) return "leaf";
            if (Has("flare", "star", "spark", "lens", "twinkle")) return "flare";
            return "glow";
        }

        private static Texture2D Drawn(string kind)
        {
            if (_drawn.TryGetValue(kind, out var t) && t != null) return t;
            const int n = 128;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(Shape(kind, u, v));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            t = new Texture2D(n, n, TextureFormat.RGBA32, true, false)
            {
                name = "Bliss.Fx." + kind, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave, filterMode = FilterMode.Trilinear,
            };
            t.SetPixels32(px.ToGame());
            t.Apply(true, true);
            _drawn[kind] = t;
            return t;
        }

        private static float Shape(string kind, float u, float v)
        {
            float r = Mathf.Sqrt(u * u + v * v);
            float edge = Mathf.Clamp01(1f - r);
            switch (kind)
            {
                case "ring":
                {
                    float ang = Mathf.Atan2(v, u);
                    float wob = 0.75f + 0.25f * Noise(ang * 3f + 10f, 0.5f);
                    float d = (r - 0.72f) / 0.07f;
                    return Mathf.Exp(-d * d) * wob + 0.2f * Mathf.Exp(-(r - 0.72f) * (r - 0.72f) / 0.04f);
                }
                case "beam":
                {
                    float d = v / 0.34f;
                    return Mathf.Exp(-d * d) + 0.35f * Mathf.Exp(-v * v / 0.25f);
                }
                case "smoke":
                {
                    float f = 0.5f * Noise(u * 3f, v * 3f) + 0.3f * Noise(u * 6f + 5f, v * 6f) + 0.2f * Noise(u * 12f, v * 12f + 3f);
                    return Mathf.Pow(edge, 1.4f) * (0.35f + 0.65f * f) * 1.3f;
                }
                case "flame":
                {
                    float h = (v + 0.85f) / 1.75f;
                    if (h <= 0f || h >= 1f) return 0f;
                    float sway = 0.18f * (Noise(v * 2.5f + 7f, 1.3f) - 0.5f) * h;
                    float w = 0.62f * Mathf.Pow(1f - h, 0.65f) * Mathf.Sqrt(Mathf.Clamp01(h / 0.22f));
                    float body = Mathf.Clamp01((w - Mathf.Abs(u - sway)) / 0.12f);
                    return body * (0.75f + 0.25f * Noise(u * 4f, v * 3f - 2f));
                }
                case "leaf":
                {
                    float along = v, across = u;
                    float w = 0.42f * Mathf.Pow(Mathf.Clamp01(1f - along * along), 0.8f) * (1f + 0.15f * along);
                    float body = Mathf.Clamp01((w - Mathf.Abs(across)) * 40f);
                    float rib = 1f - 0.4f * Mathf.Exp(-across * across / 0.0016f) * (along < 0.9f ? 1f : 0f);
                    float stem = along < -0.82f && Mathf.Abs(across) < 0.025f ? 1f : 0f;
                    return Mathf.Max(body * rib, stem);
                }
                case "flare":
                {
                    float h = Mathf.Exp(-v * v / 0.0005f) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(u)), 2f);
                    float k = Mathf.Exp(-u * u / 0.0005f) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(v)), 2f);
                    return 0.6f * Mathf.Pow(edge, 4f) + 0.6f * (h + k) + 0.8f * Mathf.Exp(-r * r / 0.006f);
                }
                default:
                    return 0.8f * Mathf.Pow(edge, 2.4f) + 0.5f * Mathf.Exp(-r * r / 0.015f);
            }
        }

        private static float Noise(float x, float y)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Hash(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xffff) / 65535f;
        }
    }
}
