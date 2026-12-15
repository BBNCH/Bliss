using UnityEngine;

namespace Bliss.Render
{
    public static class GameCamera
    {
        public static Camera Current { get; private set; }

        public static Quaternion FillLightRotation(Camera cam)
        {
            Vector3 f = cam.transform.forward;
            float pitch = -Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg;
            float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            return Quaternion.Euler(Mathf.Max(pitch, 30f), yaw, 0f);
        }

        public static Camera Optic { get; private set; }

        private static EFT.CameraControl.OpticSight _sight;

        internal static void Refresh()
        {
            Camera cam = null, optic = null;
            EFT.CameraControl.OpticSight sight = null;
            try
            {
                var manager = EFT.CameraControl.CameraManager.Instance;
                if (manager != null)
                {
                    cam = manager.Camera;
                    var ocm = manager.OpticCameraManager;
                    if (ocm != null)
                    {
                        var oc = ocm.Camera;
                        sight = ocm.CurrentOpticSight;
                        if (oc != null && oc.isActiveAndEnabled && sight != null && sight.isActiveAndEnabled) optic = oc;
                    }
                }
            }
            catch {  }

            if (cam == null || !cam.isActiveAndEnabled) cam = Camera.main;
            Current = cam;
            Optic = optic;
            _sight = optic != null ? sight : null;
            if (_sight != null && _sight != _logged) LogScope();
        }

        private static EFT.CameraControl.OpticSight _logged;

        private static void LogScope()
        {
            _logged = _sight;
            try
            {
                var lens = _sight.LensRenderer;
                var mat = lens != null ? lens.sharedMaterial : null;
                var tex = Optic.targetTexture;
                Core.Log.Detail($"Scope '{_sight.name}': scope cam fov {Optic.fieldOfView:0.##} target {(tex != null ? tex.width + "x" + tex.height : "screen")}, " +
                              $"main fov {(Current != null ? Current.fieldOfView : 0f):0.##}, lens '{(lens != null ? lens.name : "-")}' " +
                              $"bounds {(lens != null ? lens.localBounds.size.ToString("F3") : "-")} shader '{(mat != null ? mat.shader.name : "-")}' " +
                              $"tex {(mat != null ? string.Join(",", mat.GetTexturePropertyNames()) : "-")}");
            }
            catch (System.Exception ex) { Core.Log.Warn("Scope info: " + ex.Message); }
        }

        public static Rect OutputRect(Camera cam) =>
            cam != null && cam == Current ? new Rect(0f, 0f, Screen.width, Screen.height) : cam != null ? cam.pixelRect : default;

        public static Vector2 ViewportToOverlay(Camera cam, Vector3 viewport)
        {
            var r = OutputRect(cam);
            return new Vector2(r.x + viewport.x * r.width, r.y + viewport.y * r.height);
        }

        public static bool WorldToScreen(Vector3 world, out Vector2 screen)
        {
            screen = default;
            var cam = Current;
            if (cam == null) return false;
            Vector3 p = cam.WorldToViewportPoint(world);
            screen = ViewportToOverlay(cam, p);
            return p.z > 0.01f;
        }

        // Scope lens

        private static int _lensFrame = -1;
        private static bool _lensOn;
        private static Vector2 _lensCenter, _lensRadius;

        public static bool ScopeLens(out Vector2 center, out Vector2 radius)
        {
            int frame = Time.frameCount;
            if (frame != _lensFrame)
            {
                _lensFrame = frame;
                _lensOn = ComputeLens(out _lensCenter, out _lensRadius);
            }
            center = _lensCenter;
            radius = _lensRadius;
            return _lensOn;
        }

        public static bool InScopeLens(Vector2 screen)
        {
            if (!ScopeLens(out var c, out var r)) return false;
            float dx = (screen.x - c.x) / r.x, dy = (screen.y - c.y) / r.y;
            return dx * dx + dy * dy < 1f;
        }

        private static readonly Vector3[] _corners = new Vector3[8];

        private static bool ComputeLens(out Vector2 center, out Vector2 radius)
        {
            center = radius = default;
            var cam = Current;
            if (Optic == null || cam == null || _sight == null) return false;
            try
            {
                var lens = _sight.LensRenderer;
                if (lens == null || !lens.enabled) return false;
                Bounds b = lens.localBounds;
                Matrix4x4 m = lens.transform.localToWorldMatrix;
                Vector3 mn = b.min, mx = b.max;
                int k = 0;
                for (int i = 0; i < 8; i++)
                {
                    var local = new Vector3((i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z);
                    Vector3 v = cam.WorldToViewportPoint(m.MultiplyPoint3x4(local));
                    if (v.z <= 0.01f) return false;
                    _corners[k++] = ViewportToOverlay(cam, v);
                }
                float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    x0 = Mathf.Min(x0, _corners[i].x); x1 = Mathf.Max(x1, _corners[i].x);
                    y0 = Mathf.Min(y0, _corners[i].y); y1 = Mathf.Max(y1, _corners[i].y);
                }
                center = new Vector2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f);
                radius = new Vector2((x1 - x0) * 0.5f, (y1 - y0) * 0.5f);
                return radius.x > 4f && radius.y > 4f;
            }
            catch { return false; }
        }
    }
}
