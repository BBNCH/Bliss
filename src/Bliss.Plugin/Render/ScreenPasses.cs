using System;
using Bliss.Core;
using RenderStackStructure.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Render
{
    public enum ScreenFlip { Auto, Always, Never }

    // After the game's effects
    internal sealed class ScreenPasses
    {
        public delegate void Pass(CommandBuffer cmd, RenderTargetIdentifier src, RenderTargetIdentifier dst, RenderTextureDescriptor size, bool flip);

        public delegate void Layer(CommandBuffer cmd, Camera cam, RenderTargetIdentifier dst, int width, int height);

        public static ScreenFlip Flip = ScreenFlip.Auto;

        public const int Sky = 0, Filter = 1;
        public const int Ghosts = 0, Chams = 1;

        public static readonly ScreenPasses Main = new ScreenPasses("Bliss", false), Scope = new ScreenPasses("Bliss.Scope", true);

        private static readonly int TempA = Shader.PropertyToID("_BlissPicA"), TempB = Shader.PropertyToID("_BlissPicB");

        private readonly string _name;
        private readonly bool _optic;
        private readonly Pass[] _slots = new Pass[2];
        private readonly int[] _setAt = new int[2];
        private readonly Layer[] _layers = new Layer[2];
        private readonly int[] _layerAt = new int[2];
        private CommandBuffer _cmd;
        private FeatureContext _on;
        private InjectionPoint _point;
        private OrderedBufferCollection _order;
        private Camera _cam;
        private bool _drawn;

        private ScreenPasses(string name, bool optic) { _name = name; _optic = optic; }

        public void Set(int slot, Pass pass) { _slots[slot] = pass; _setAt[slot] = Time.frameCount; }

        public void Set(int slot, Layer layer) { _layers[slot] = layer; _layerAt[slot] = Time.frameCount; }

        private bool Any => _layers[Ghosts] != null || _layers[Chams] != null || _slots[Sky] != null || _slots[Filter] != null;

        internal static void Init() => Camera.onPreRender += (Camera.CameraCallback)new Action<Camera>(Record);

        internal static void Refresh()
        {
            Main.Refresh(GameCamera.Current);
            Scope.Refresh(GameCamera.Optic);
        }

        private void Refresh(Camera cam)
        {
            int frame = Time.frameCount;
            for (int i = 0; i < _slots.Length; i++) if (_setAt[i] != frame) _slots[i] = null;
            for (int i = 0; i < _layers.Length; i++) if (_layerAt[i] != frame) _layers[i] = null;
            Attach(cam);
        }

        // Render stack

        private void Attach(Camera cam)
        {
            try
            {
                if (!Any || cam == null) { Detach(); return; }
                var box = RenderStackDataContainer.Instance;
                var renderer = box != null && RenderStackInstance.IsInitialized ? RenderStackInstance.FindRenderer(_optic ? box.OpticCamera : box.FpsCamera) : null;
                if (renderer == null || renderer.Camera != cam) { Detach(); return; }

                var context = renderer._context;
                if (context != _on)
                {
                    Detach();
                    var point = renderer._imageEffects._injectionPoint;
                    _cmd ??= new CommandBuffer { name = _name };
                    context.AddCommandBuffer(point, _cmd);
                    _on = context;
                    _point = point;
                    _cam = cam;
                    _order = context._renderOrderManager._map.TryGetValue(point, out var order) ? order : null;
                }
                else if (!Last())
                {
                    _on.RemoveCommandBuffer(_point, _cmd);
                    _on.AddCommandBuffer(_point, _cmd);
                }
            }
            catch (Exception ex) { Log.ErrorOnce("screenpass.attach", ex); Detach(); }
        }

        private bool Last()
        {
            var list = _order?._containers;
            if (list == null) return true;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var c = list[i];
                if (c.Point == _point) return c.Buffer == _cmd;
            }
            return false;
        }

        private void Detach()
        {
            if (_on == null) return;
            try { _on.RemoveCommandBuffer(_point, _cmd); } catch { }
            _on = null;
            _point = null;
            _order = null;
            _cam = null;
            _cmd.Clear();
            _drawn = false;
        }

        // Recording

        private static void Record(Camera cam)
        {
            if (cam == null) return;
            if (cam == Main._cam) Main.Record();
            else if (cam == Scope._cam) Scope.Record();
        }

        private void Record()
        {
            if (_drawn) { _cmd.Clear(); _drawn = false; }
            if (_on == null || !Any) return;
            _drawn = true;
            try
            {
                var size = _on.GetActiveTargetDescriptor(_point);
                size.depthBufferBits = 0;
                size.msaaSamples = 1;
                size.useMipMap = false;
                size.autoGenerateMips = false;
                var target = _on.GetCameraTarget(_point);
                RunPasses(size, target);
                foreach (var layer in _layers) layer?.Invoke(_cmd, _cam, target, size.width, size.height);
            }
            catch (Exception ex) { Log.ErrorOnce("screenpass.record", ex); _cmd.Clear(); }
        }

        private void RunPasses(RenderTextureDescriptor size, RenderTargetIdentifier target)
        {
            int last = -1;
            for (int i = 0; i < _slots.Length; i++) if (_slots[i] != null) last = i;
            if (last < 0) return;

            _cmd.GetTemporaryRT(TempA, size, FilterMode.Bilinear);
            _cmd.Blit(_on.GetCurrentActive(_point), TempA);
            int from = TempA;
            bool flip = Flip == ScreenFlip.Always;
            for (int i = 0; i <= last; i++)
            {
                if (_slots[i] == null) continue;
                if (i == last) { _slots[i](_cmd, from, target, size, flip); break; }
                _cmd.GetTemporaryRT(TempB, size, FilterMode.Bilinear);
                _slots[i](_cmd, from, TempB, size, flip);
                from = TempB;
                flip = false;
            }
            _cmd.ReleaseTemporaryRT(TempA);
            if (from == TempB) _cmd.ReleaseTemporaryRT(TempB);
        }
    }
}
