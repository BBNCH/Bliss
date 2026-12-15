using System;
using System.Collections.Generic;
using Bliss.Core;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace Bliss.Features.Loot
{
    internal static class Prices
    {
        private static Dictionary<string, float> _flea;
        private static float _askedAt = -10000f;
        private static bool _pending;
        private static readonly Dictionary<string, string> _names = new Dictionary<string, string>(1024);

        public static bool HaveFlea => _flea != null;

        public static bool UseFlea = true;

        public static void Ensure()
        {
            float now = Time.realtimeSinceStartup;
            if (_pending || now - _askedAt < (_flea == null ? 30f : 900f)) return;
            _askedAt = now;
            try
            {
                if (!TarkovApplication.Exist(out var app)) return;
                var session = app.GetClientBackEndSession();
                if (session == null) return;
                _pending = true;
                session.RagfairGetPrices(result =>
                {
                    _pending = false;
                    if (result.Failed || result.Value == null)
                    {
                        Log.Warn("Loot: no flea prices from the server (" + result.Error + "); using base prices");
                        return;
                    }
                    _flea = result.Value;
                    Log.Detail($"Loot: {_flea.Count} flea prices");
                });
            }
            catch (Exception ex) { _pending = false; Log.ErrorOnce("loot.prices", ex); }
        }

        public static float Unit(Item item)
        {
            string id = item.StringTemplateId;
            if (UseFlea && _flea != null && id != null && _flea.TryGetValue(id, out float p) && p > 0f) return p;
            var t = item.Template;
            return t != null ? t.CreditsPrice : 0f;
        }

        public static float Of(Item item) => Unit(item) * Mathf.Max(1, item.StackObjectsCount);

        public static int Cells(Item item)
        {
            try { var c = item.CalculateCellSize(); return Mathf.Max(1, c.X * c.Y); }
            catch { var t = item.Template; return t != null ? Mathf.Max(1, t.Width * t.Height) : 1; }
        }

        public static string ShortName(Item item)
        {
            string id = item.StringTemplateId ?? "";
            if (_names.TryGetValue(id, out var n)) return n;
            try { n = item.LocalizedShortName(); } catch { n = null; }
            if (string.IsNullOrEmpty(n)) n = item.Template?.Name ?? "?";
            _names[id] = n;
            return n;
        }

        public static string Format(float v)
        {
            if (v >= 1_000_000f) return (v / 1_000_000f).ToString("0.00") + "M";
            if (v >= 1_000f) return (v / 1_000f).ToString("0.0") + "k";
            return Mathf.RoundToInt(v).ToString();
        }
    }
}
