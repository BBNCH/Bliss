using System;
using System.Collections.Generic;
using Bliss.Core;
using EFT;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.Cameras
{
    internal static class OwnBody
    {
        private struct RendererState
        {
            public ShadowCastingMode Shadows;
            public bool Enabled, ForceOff;
            public int Layer;
        }

        private static readonly HashSet<object> _users = new HashSet<object>();
        private static readonly Dictionary<Renderer, RendererState> _saved = new Dictionary<Renderer, RendererState>();
        private static readonly List<Renderer> _renderers = new List<Renderer>(64);
        private static Player _player;
        private static EPointOfView _savedView;
        private static bool _haveView, _snapshot, _patched;
        private static float _next;

        public static bool Showing => _player != null && _users.Count > 0;

        public static void Init()
        {
            if (_patched) return;
            _patched = true;
            try
            {
                var getter = AccessTools.PropertyGetter(typeof(Player), "PointOfView");
                if (getter == null) Log.Error("OwnBody: Player.PointOfView not found");
                else Plugin.Harmony.Patch(getter, postfix: new HarmonyMethod(typeof(OwnBody), nameof(PointOfViewPostfix)));
            }
            catch (Exception ex) { Log.ErrorOnce("ownbody.patch", ex); }
        }

        private static void PointOfViewPostfix(Player __instance, ref EPointOfView __result)
        {
            if (_haveView && _users.Count > 0 && ReferenceEquals(__instance, _player)) __result = _savedView;
        }

        public static void Acquire(object user, Player player)
        {
            if (player == null) return;
            if (_player != null && !ReferenceEquals(_player, player)) { _users.Clear(); Restore(); }
            if (!_users.Add(user) || _users.Count > 1) return;

            _player = player;
            _saved.Clear();
            _snapshot = false;
            _haveView = false;
            _next = 0f;
            try
            {
                var body = player.PlayerBody;
                if (body != null) { _savedView = body.PointOfView.Value; _haveView = true; }
            }
            catch (Exception ex) { Log.ErrorOnce("ownbody.view", ex); }
        }

        public static void Release(object user)
        {
            if (!_users.Remove(user) || _users.Count > 0) return;
            Restore();
        }

        public static void Keep()
        {
            if (_player == null || _users.Count == 0 || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            try
            {
                var body = _player.PlayerBody;
                if (body == null) return;
                if (!_snapshot) { _snapshot = true; Snapshot(body); }
                body.UpdatePlayerRenders(EPointOfView.ThirdPerson, _player.Side);
            }
            catch (Exception ex) { Log.ErrorOnce("ownbody.show", ex); _users.Clear(); Restore(); }
        }

        private static void Snapshot(PlayerBody body)
        {
            if (body.BodySkins == null) return;
            foreach (var skin in body.BodySkins.Values)
            {
                if (skin == null) continue;
                skin.GetComponentsInChildren(true, _renderers);
                foreach (var r in _renderers)
                    if (r != null && !_saved.ContainsKey(r))
                        _saved[r] = new RendererState
                        {
                            Shadows = r.shadowCastingMode, Enabled = r.enabled, ForceOff = r.forceRenderingOff, Layer = r.gameObject.layer,
                        };
            }
        }

        private static void Restore()
        {
            var player = _player;
            bool haveView = _haveView;
            _haveView = false;
            if (player != null && haveView)
            {
                try { player.PlayerBody?.UpdatePlayerRenders(_savedView, player.Side); }
                catch (Exception ex) { Log.ErrorOnce("ownbody.view", ex); }
            }
            foreach (var kv in _saved)
            {
                var r = kv.Key;
                if (r == null) continue;
                try
                {
                    var st = kv.Value;
                    r.shadowCastingMode = st.Shadows;
                    r.enabled = st.Enabled;
                    r.forceRenderingOff = st.ForceOff;
                    r.gameObject.layer = st.Layer;
                }
                catch (Exception ex) { Log.ErrorOnce("ownbody.restore", ex); }
            }
            _saved.Clear();
            _snapshot = false;
            _player = null;
        }
    }
}
