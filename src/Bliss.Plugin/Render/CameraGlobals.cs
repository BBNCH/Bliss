using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Render
{
    public static class CameraGlobals
    {
        private static readonly int ID_VP = Shader.PropertyToID("_BlissVP");
        private static readonly int ID_View = Shader.PropertyToID("_BlissView");
        private static readonly int ID_Screen = Shader.PropertyToID("_BlissScreen");
        private static readonly int ID_HasDepth = Shader.PropertyToID("_BlissHasDepth");
        private static readonly int ID_DepthFlip = Shader.PropertyToID("_BlissDepthFlip");

        public static void Write(CommandBuffer cmd, Camera cam, float w, float h)
        {
            Matrix4x4 proj = GL.GetGPUProjectionMatrix(cam.nonJitteredProjectionMatrix, true);
            Matrix4x4 view = cam.worldToCameraMatrix;
            cmd.SetGlobalMatrix(ID_VP, proj * view);
            cmd.SetGlobalMatrix(ID_View, view);
            cmd.SetGlobalVector(ID_Screen, new Vector4(w, h, 1f / w, 1f / h));
            bool depth = cam.actualRenderingPath == RenderingPath.DeferredShading || (cam.depthTextureMode & DepthTextureMode.Depth) != 0;
            cmd.SetGlobalFloat(ID_HasDepth, depth ? 1f : 0f);
            cmd.SetGlobalFloat(ID_DepthFlip, 0f);
        }
    }
}
