using System.Collections.Generic;
using System.Linq;
using System.Text;
using Bliss.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Bliss.Render
{
    public static class Overlay
    {
        public const int SortingOrder = 30000;

        public static Canvas Canvas { get; private set; }

        public static int ModeIndex { get; private set; }
        public static string ModeName { get; private set; } = "Overlay";

        private static Transform _host;
        private static int _preWillCalls;
        private static int _rebuilds;
        private static List<Camera> _candidates = new List<Camera>();

        internal static void Init(Transform host)
        {
            _host = host;
            Fonts.Init();
            CameraGlobals.Init();
            Overlay3D.Init();
            CreateCanvas();
            Canvas.preWillRenderCanvases += Draw2D;
        }

        private static void CreateCanvas()
        {
            var go = new GameObject("Bliss.Overlay");
            go.layer = 5;
            go.transform.SetParent(_host, false);
            go.AddComponent<OverlayGuard>();

            Canvas = go.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.sortingOrder = SortingOrder;
            Canvas.pixelPerfect = false;
            Canvas.scaleFactor = 1f;
            ModeIndex = 0;
            ModeName = "Overlay";

            go.AddComponent<UnityEngine.UI.GraphicRaycaster>();
            var blockGo = new GameObject("Bliss.InputBlocker", typeof(RectTransform));
            blockGo.layer = go.layer;
            var brt = (RectTransform)blockGo.transform;
            brt.SetParent(go.transform, false);
            brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one;
            brt.offsetMin = brt.offsetMax = Vector2.zero;
            _blocker = blockGo.AddComponent<UnityEngine.UI.Image>();
            _blocker.color = new Color(0f, 0f, 0f, 0f);
            _blocker.canvasRenderer.cullTransparentMesh = true;
            _blocker.enabled = _blockGameUi;

            DrawLayer.AttachAll(go.transform);
        }

        private static UnityEngine.UI.Image _blocker;
        private static bool _blockGameUi;

        public static bool BlockGameUi
        {
            get => _blockGameUi;
            set { _blockGameUi = value; if (_blocker != null) _blocker.enabled = value; }
        }

        public static event System.Action AfterFeatures;

        internal static void EnsureAlive()
        {
            if (_host == null || Canvas != null) return;
            _rebuilds++;
            Log.Warn($"Overlay canvas was destroyed (scene '{SceneManager.GetActiveScene().name}'); rebuilding (#{_rebuilds})");
            CreateCanvas();
        }

        public static System.Action BeforeDraw;

        private static void Draw2D()
        {
            _preWillCalls++;
            if (BeforeDraw != null)
            {
                try { BeforeDraw(); }
                catch (System.Exception ex) { Log.ErrorOnce("overlay.before", ex); }
            }
            if (Canvas == null) return;
            DrawLayer.BeginAll();
            Overlay3D.BeginDraw2D();
            if (!Game.GameState.Panic)
            {
                FeatureRegistry.Draw2D();
                DrawLayer.SetOwner("world lines");
                try { Overlay3D.Draw(); }
                catch (System.Exception ex) { Log.ErrorOnce("overlay.world", ex); }
            }
            DrawLayer.SetOwner("menu");
            if (AfterFeatures != null)
            {
                try { AfterFeatures(); }
                catch (System.Exception ex) { Log.ErrorOnce("overlay.after", ex); }
            }
            DrawLayer.EndAll();
        }

        public static void CycleMode()
        {
            if (Canvas == null) { Log.Warn("No overlay canvas to switch"); return; }
            _candidates = Camera.allCameras.Where(c => c != null && c.isActiveAndEnabled)
                                           .OrderBy(c => c.depth).ToList();
            ModeIndex = (ModeIndex + 1) % (_candidates.Count + 1);
            ApplyMode();
            DumpState();
        }

        private static void ApplyMode()
        {
            if (ModeIndex == 0 || ModeIndex > _candidates.Count)
            {
                ModeIndex = 0;
                Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                Canvas.worldCamera = null;
                ModeName = "Overlay";
            }
            else
            {
                var cam = _candidates[ModeIndex - 1];
                Canvas.renderMode = RenderMode.ScreenSpaceCamera;
                Canvas.worldCamera = cam;
                Canvas.planeDistance = cam.nearClipPlane + 0.05f;
                Canvas.sortingOrder = SortingOrder;
                ModeName = $"Camera '{cam.name}'";
            }
            Log.Detail($"2D overlay mode {ModeIndex}: {ModeName}");
        }

        public static void DumpState()
        {
            var sb = new StringBuilder();
            sb.AppendLine("==== Bliss overlay state ====");
            sb.AppendLine($"mode {ModeIndex} ({ModeName}); preWillRenderCanvases calls so far: {_preWillCalls}; rebuilds {_rebuilds}");
            sb.AppendLine($"2D verts {Overlay2D.VertexCount}, labels {Text2D.LabelsUsed}, fonts ready {Fonts.Ready}");
            if (Canvas != null)
                sb.AppendLine($"canvas active {Canvas.isActiveAndEnabled}, renderMode {Canvas.renderMode}, " +
                              $"scale {Canvas.scaleFactor}, pixelRect {Canvas.pixelRect}, sorting {Canvas.sortingOrder}, " +
                              $"layer {Canvas.gameObject.layer}, screen {Screen.width}x{Screen.height}");
            else
                sb.AppendLine("canvas: DESTROYED");

            sb.AppendLine("-- cameras (by depth)");
            foreach (var c in Camera.allCameras.OrderBy(c => c.depth))
                sb.AppendLine($"  '{c.name}' depth {c.depth} enabled {c.isActiveAndEnabled} target " +
                              $"{(c.targetTexture != null ? c.targetTexture.name + " " + c.targetTexture.width + "x" + c.targetTexture.height : "screen")} " +
                              $"clear {c.clearFlags} mask 0x{c.cullingMask:X} path {c.actualRenderingPath}");

            sb.AppendLine("-- root canvases");
            foreach (var cv in Object.FindObjectsOfType<Canvas>().Where(cv => cv.isRootCanvas))
                sb.AppendLine($"  '{cv.name}' mode {cv.renderMode} camera {(cv.worldCamera != null ? cv.worldCamera.name : "-")} " +
                              $"sort {cv.sortingOrder} layer {cv.gameObject.layer} active {cv.isActiveAndEnabled}");
            Log.Detail(sb.ToString());
        }
    }

    internal sealed class OverlayGuard : MonoBehaviour
    {
        private void OnDestroy()
        {
            if (_quitting) return;
            Log.Warn($"Overlay canvas destroyed at frame {Time.frameCount}, scene '{SceneManager.GetActiveScene().name}', " +
                     $"quitting {_quitting}\n{System.Environment.StackTrace}");
        }

        private static bool _quitting;
        private void OnApplicationQuit() => _quitting = true;
    }
}
