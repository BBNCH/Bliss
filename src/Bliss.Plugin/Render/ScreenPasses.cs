using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Bliss.Core;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Render
{
    public enum ScreenFlip { Auto, Always, Never }

    internal sealed class ScreenPasses : MonoBehaviour
    {
        public delegate void Pass(RenderTexture src, RenderTexture dst, bool flip);

        public static ScreenFlip Flip = ScreenFlip.Auto;

        public const int Sky = 0, Filter = 1;
        private static readonly Pass[] _slots = new Pass[2];
        private static readonly int[] _setFrame = new int[2];
        private static ScreenPasses _on;
        private static Camera _cam;
        private static bool _inGame;

        public static void Set(Camera cam, int slot, Pass pass)
        {
            _slots[slot] = pass;
            _setFrame[slot] = Time.frameCount;
            if (cam != null && cam != _cam)
            {
                if (_on != null) _on.enabled = false;
                _on = null;
                _upscaler = null;
                _cam = cam;
            }
            bool any = LastFresh() >= 0;
            _inGame = any && _cam != null && InGameReady(_cam);
            if (!any || _cam == null || _inGame)
            {
                if (_on != null) _on.enabled = false;
                if (_inGame) Report(_cam, true, FlipNow(true));
                return;
            }
            if (_on == null)
            {
                _on = _cam.GetComponent<ScreenPasses>();
                if (_on == null) _on = _cam.gameObject.AddComponent<ScreenPasses>();
            }
            _on.enabled = true;
        }

        private static bool Fresh(int i) => _slots[i] != null && Time.frameCount - _setFrame[i] <= 1;

        private static int LastFresh()
        {
            for (int i = _slots.Length - 1; i >= 0; i--) if (Fresh(i)) return i;
            return -1;
        }

        private static int _reported = -1;

        private static void Report(Camera cam, bool inGame, bool flip)
        {
            int key = (inGame ? 1 : 0) + (flip ? 2 : 0) + 4 * (int)Flip;
            if (key == _reported) return;
            _reported = key;
            string at = inGame ? "inside the game upscaler's last draw" : "as the last image effect";
            string mode = Flip == ScreenFlip.Auto ? "" : " (Flip screen effects: " + Flip + ")";
            Log.Detail("Screen passes " + at + " on '" + (cam != null ? cam.name : "?") + "', picture " + (flip ? "flipped" : "not flipped") + mode);
        }

        // The games upscaler

        private static Type _ssaaType;
        private static FieldInfo _flippedV, _drawMaterial;
        private static Behaviour _upscaler;
        private static bool _hooked;
        private static int _wrapped;

        public static void Install()
        {
            try
            {
                _ssaaType = AccessTools.TypeByName("SSAAImpl");
                if (_ssaaType == null) { Log.Info("Screen passes: no game upscaler, effects run as the camera's last image effect"); return; }
                _flippedV = AccessTools.Field(_ssaaType, "FlippedV");
                _drawMaterial = AccessTools.Field(_ssaaType, "RenderTextureMaterialBicubic2");
                var draw = AccessTools.Method(_ssaaType, "OnRenderImage", new[] { typeof(RenderTexture), typeof(RenderTexture) });
                if (draw == null) { Log.Info("Screen passes: game upscaler has no draw to hook, effects run as the camera's last image effect"); return; }
                Plugin.Harmony.Patch(draw,
                    postfix: new HarmonyMethod(typeof(ScreenPasses), nameof(DrawPostfix)),
                    transpiler: new HarmonyMethod(typeof(ScreenPasses), nameof(DrawTranspiler)));
                _hooked = _wrapped > 0 && _drawMaterial != null;
                if (_hooked) Log.Detail("Screen passes: hooked the game upscaler's last draw");
                else Log.Info("Screen passes: game upscaler's draw not recognized, effects run as the camera's last image effect");
            }
            catch (Exception ex)
            {
                _hooked = false;
                Log.Info("Screen passes: couldn't hook the game upscaler (" + ex.Message + "), effects run as the camera's last image effect");
            }
        }

        private static IEnumerable<CodeInstruction> DrawTranspiler(IEnumerable<CodeInstruction> code)
        {
            var setTexture = AccessTools.Method(typeof(Material), nameof(Material.SetTexture), new[] { typeof(string), typeof(Texture) });
            var hook = AccessTools.Method(typeof(ScreenPasses), nameof(SetPicture));
            var list = new List<CodeInstruction>(code);
            _wrapped = 0;
            for (int i = 2; i < list.Count; i++)
            {
                if (!list[i].Calls(setTexture) || list[i - 2].opcode != OpCodes.Ldstr || list[i - 2].operand as string != "_MainTex") continue;
                list[i].opcode = OpCodes.Call;
                list[i].operand = hook;
                _wrapped++;
            }
            return list;
        }

        private static bool InGameReady(Camera cam)
        {
            if (_upscaler == null && _ssaaType != null) _upscaler = cam.GetComponent(_ssaaType) as Behaviour;
            return _hooked && _upscaler != null && _upscaler.isActiveAndEnabled;
        }

        private static RenderTexture _lent;
        private static Texture _lentFrom;
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");

        internal static void SetPicture(Material mat, string name, Texture tex) => mat.SetTexture(name, Picture(mat, tex));

        private static Texture Picture(Material mat, Texture tex)
        {
            if (_lent != null) { RenderTexture.ReleaseTemporary(_lent); _lent = null; }
            try
            {
                var src = tex as RenderTexture;
                if (!_inGame || src == null || _upscaler == null || !ReferenceEquals(_drawMaterial?.GetValue(_upscaler), mat)) return tex;
                _scaled = false;
                _finalDst = null;
                var result = Run(src, null, false, FlipNow(true));
                if (result == src) return tex;
                _lent = result;
                _lentFrom = tex;
                return result;
            }
            catch (Exception ex) { Log.ErrorOnce("screenpass.game", ex); return tex; }
        }

        private static void DrawPostfix(object __instance)
        {
            if (_lent == null) return;
            try
            {
                var mat = _drawMaterial?.GetValue(__instance) as Material;
                if (mat != null && mat.GetTexture(MainTex) == _lent) mat.SetTexture(MainTex, _lentFrom);
            }
            catch { }
            RenderTexture.ReleaseTemporary(_lent);
            _lent = null;
            _lentFrom = null;
        }

        private static bool FlipNow(bool inGame)
        {
            if (Flip == ScreenFlip.Always) return true;
            if (Flip == ScreenFlip.Never || inGame) return false;
            if (!SystemInfo.graphicsUVStartsAtTop || _upscaler == null || !_upscaler.isActiveAndEnabled) return false;
            try { return _flippedV == null || !(bool)_flippedV.GetValue(_upscaler); }
            catch { return true; }
        }

        // Drawing

        private static RenderTexture _finalDst;
        private static bool _scaled;
        private static Material _copy;

        public static void Blit(RenderTexture src, RenderTexture dst, Material mat, int pass = 0)
        {
            if (!_scaled || dst != _finalDst) { Graphics.Blit(src, dst, mat, pass); return; }
            mat.mainTexture = src;
            Quad(dst, mat, pass, false);
        }

        private static void Quad(RenderTexture dst, Material mat, int pass, bool flipV)
        {
            int w = dst != null ? dst.width : Screen.width, h = dst != null ? dst.height : Screen.height;
            Graphics.SetRenderTarget(dst);
            GL.Viewport(new Rect(0f, 0f, w, h));
            GL.PushMatrix();
            GL.LoadOrtho();
            mat.SetPass(pass);
            float v0 = flipV ? 1f : 0f, v1 = flipV ? 0f : 1f;
            GL.Begin(GL.QUADS);
            GL.TexCoord2(0f, v0); GL.Vertex3(0f, 0f, 0f);
            GL.TexCoord2(0f, v1); GL.Vertex3(0f, 1f, 0f);
            GL.TexCoord2(1f, v1); GL.Vertex3(1f, 1f, 0f);
            GL.TexCoord2(1f, v0); GL.Vertex3(1f, 0f, 0f);
            GL.End();
            GL.PopMatrix();
        }

        private static void Copy(RenderTexture src, RenderTexture dst, bool flip)
        {
            if (_copy == null)
            {
                var sh = Shader.Find("Hidden/BlitCopy");
                if (sh != null) _copy = new Material(sh) { hideFlags = HideFlags.DontSave };
            }
            if (_copy == null || (!flip && !(_scaled && dst == _finalDst))) { Graphics.Blit(src, dst); return; }
            _copy.mainTexture = src;
            Quad(dst, _copy, 0, flip);
        }

        private static RenderTexture Run(RenderTexture src, RenderTexture dst, bool toDst, bool flip)
        {
            int last = LastFresh();
            if (last < 0)
            {
                if (!toDst) return src;
                Copy(src, dst, flip);
                return dst;
            }
            var desc = src.descriptor;
            desc.depthBufferBits = 0;
            desc.msaaSamples = 1;
            desc.bindMS = false;
            desc.enableRandomWrite = false;
            desc.useMipMap = false;
            desc.autoGenerateMips = false;
            RenderTexture cur = src, held = null;
            bool first = true;
            for (int i = 0; i <= last; i++)
            {
                if (!Fresh(i)) continue;
                bool intoDst = i == last && toDst;
                RenderTexture to = intoDst ? dst : RenderTexture.GetTemporary(desc);
                bool f = first && flip;
                try { _slots[i](cur, to, f); }
                catch (Exception ex) { Log.ErrorOnce("screenpass." + i, ex); Copy(cur, to, f); }
                if (held != null) RenderTexture.ReleaseTemporary(held);
                held = intoDst ? null : to;
                cur = to;
                first = false;
            }
            return cur;
        }

        private Camera _self;

        private void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            if (_self == null) _self = GetComponent<Camera>();
            Rect r = _self != null ? _self.rect : new Rect(0f, 0f, 1f, 1f);
            _scaled = r.width < 0.999f || r.height < 0.999f;
            _finalDst = dst;
            bool flip = FlipNow(false);
            Report(_self, false, flip);
            Run(src, dst, true, flip);
        }
    }
}
