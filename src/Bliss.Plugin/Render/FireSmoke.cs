using System;
using Bliss.Core;
using Bliss.Game;
using EFT;
using UnityEngine;

namespace Bliss.Render
{
    // Smoke stuck on screen
    internal static class FireSmoke
    {
        private const string Broken = "Global Fog/Particle Alpha Blended Lighted", Working = "Global Fog/Alpha Blended Lighted";
        private static GameWorld _world;

        public static void Refresh()
        {
            var world = GameState.InRaid ? GameState.World : null;
            if (ReferenceEquals(world, _world)) return;
            _world = world;
            if (world == null) return;
            try
            {
                var working = Shader.Find(Working);
                if (working == null) return;
                foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                {
                    if (m == null || m.shader == null || m.shader.name != Broken) continue;
                    int queue = m.renderQueue;
                    m.shader = working;
                    m.renderQueue = queue;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("render.smoke", ex); }
        }
    }
}
