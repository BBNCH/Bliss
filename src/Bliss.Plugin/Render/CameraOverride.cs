using System.Collections;
using UnityEngine;

namespace Bliss.Render
{
    public static class CameraOverride
    {
        private static Camera _cam;
        private static bool _posed, _fovSet;
        private static Transform _parent;
        private static Vector3 _localPos;
        private static Quaternion _localRot;
        private static float _fov;

        public static void GamePose(Camera cam, out Vector3 pos, out Quaternion rot)
        {
            var t = cam.transform;
            if (_posed && cam == _cam && t.parent == _parent)
            {
                pos = _parent != null ? _parent.TransformPoint(_localPos) : _localPos;
                rot = _parent != null ? _parent.rotation * _localRot : _localRot;
                return;
            }
            pos = t.position;
            rot = t.rotation;
        }

        public static float GameFov(Camera cam) => _fovSet && cam == _cam ? _fov : cam.fieldOfView;

        public static void Pose(Camera cam, Vector3 pos, Quaternion rot)
        {
            if (cam == null) return;
            Use(cam);
            var t = cam.transform;
            if (!_posed)
            {
                _posed = true;
                _parent = t.parent;
                _localPos = t.localPosition;
                _localRot = t.localRotation;
            }
            t.SetPositionAndRotation(pos, rot);
        }

        public static void Fov(Camera cam, float fov)
        {
            if (cam == null) return;
            Use(cam);
            if (!_fovSet) { _fovSet = true; _fov = cam.fieldOfView; }
            cam.fieldOfView = fov;
        }

        private static void Use(Camera cam)
        {
            if (_cam == cam) return;
            Restore();
            _cam = cam;
        }

        private static void Restore()
        {
            var cam = _cam;
            if (cam != null)
            {
                var t = cam.transform;
                if (_posed && t.parent == _parent) { t.localPosition = _localPos; t.localRotation = _localRot; }
                if (_fovSet) cam.fieldOfView = _fov;
            }
            _posed = _fovSet = false;
            _parent = null;
            _cam = null;
        }

        public static event System.Action FrameEnded;

        internal static IEnumerator EndOfFrame()
        {
            var wait = new WaitForEndOfFrame();
            while (true)
            {
                yield return wait;
                try { Restore(); }
                catch (System.Exception ex) { Core.Log.ErrorOnce("camera.restore", ex); }
                if (FrameEnded != null)
                    try { FrameEnded(); }
                    catch (System.Exception ex) { Core.Log.ErrorOnce("camera.frameended", ex); }
            }
        }
    }
}
