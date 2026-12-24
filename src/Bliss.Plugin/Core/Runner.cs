using System;
using UnityEngine;

namespace Bliss.Core
{
    public sealed class Runner : MonoBehaviour
    {
        public Runner(IntPtr pointer) : base(pointer) { }

        public static Runner Instance { get; private set; }

        private bool _started;

        internal void Begin()
        {
            Instance = this;
            StartCoroutine(Render.CameraOverride.EndOfFrame());
            _started = true;
        }

        private void Update()
        {
            if (!_started) return;
            try
            {
                Render.GameCamera.Refresh();
                Game.GameState.Refresh();
                Render.FireSmoke.Refresh();
                Render.Overlay.EnsureAlive();
                FeatureRegistry.Update();
            }
            catch (Exception ex) { Log.ErrorOnce("runner.update", ex); }
        }

        private void LateUpdate()
        {
            if (!_started) return;
            try
            {
                Render.Overlay3D.Begin();
                FeatureRegistry.LateUpdate();
                Game.WorldSky.UpdateAmbient();
                Render.Overlay3D.End();
                Render.ScreenPasses.Refresh();
            }
            catch (Exception ex) { Log.ErrorOnce("runner.late", ex); }
        }

        private void OnApplicationQuit()
        {
            if (!_started) return;
            try { Profiles.Save(); }
            catch (Exception ex) { Log.ErrorOnce("runner.quit", ex); }
        }
    }
}
