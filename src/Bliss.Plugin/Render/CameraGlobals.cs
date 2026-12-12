using UnityEngine;

namespace Bliss.Render
{
    public static class CameraGlobals
    {
        public static bool FlipY = true;
        public static bool UseDepth = true;
        public static bool DepthFlip = false;

        private static readonly int ID_VP = Shader.PropertyToID("_BlissVP");
        private static readonly int ID_View = Shader.PropertyToID("_BlissView");
        private static readonly int ID_Screen = Shader.PropertyToID("_BlissScreen");
        private static readonly int ID_HasDepth = Shader.PropertyToID("_BlissHasDepth");
        private static readonly int ID_DepthFlip = Shader.PropertyToID("_BlissDepthFlip");

        private static bool _installed;

        internal static void Init()
        {
            if (_installed) return;
            _installed = true;
            Camera.onPreRender += OnPreRender;
        }

        public static void Write(UnityEngine.Rendering.CommandBuffer cmd, Camera cam) =>
            Write(cmd, cam, cam.pixelWidth, cam.pixelHeight);

        public static void Write(UnityEngine.Rendering.CommandBuffer cmd, Camera cam, float w, float h)
        {
            Matrix4x4 proj = GL.GetGPUProjectionMatrix(cam.nonJitteredProjectionMatrix, FlipY);
            Matrix4x4 view = cam.worldToCameraMatrix;
            cmd.SetGlobalMatrix(ID_VP, proj * view);
            cmd.SetGlobalMatrix(ID_View, view);
            cmd.SetGlobalVector(ID_Screen, new Vector4(w, h, 1f / w, 1f / h));
            bool depth = UseDepth &&
                         (cam.actualRenderingPath == RenderingPath.DeferredShading ||
                          (cam.depthTextureMode & DepthTextureMode.Depth) != 0);
            cmd.SetGlobalFloat(ID_HasDepth, depth ? 1f : 0f);
            cmd.SetGlobalFloat(ID_DepthFlip, DepthFlip ? 1f : 0f);
        }

        private static void OnPreRender(Camera cam)
        {
            if (cam == null || cam != GameCamera.Current) return;

            Matrix4x4 proj = GL.GetGPUProjectionMatrix(cam.nonJitteredProjectionMatrix, FlipY);
            Matrix4x4 view = cam.worldToCameraMatrix;
            Shader.SetGlobalMatrix(ID_VP, proj * view);
            Shader.SetGlobalMatrix(ID_View, view);
            float w = cam.pixelWidth, h = cam.pixelHeight;
            Shader.SetGlobalVector(ID_Screen, new Vector4(w, h, 1f / w, 1f / h));

            bool depth = UseDepth &&
                         (cam.actualRenderingPath == RenderingPath.DeferredShading ||
                          (cam.depthTextureMode & DepthTextureMode.Depth) != 0);
            Shader.SetGlobalFloat(ID_HasDepth, depth ? 1f : 0f);
            Shader.SetGlobalFloat(ID_DepthFlip, DepthFlip ? 1f : 0f);
        }
    }
}
