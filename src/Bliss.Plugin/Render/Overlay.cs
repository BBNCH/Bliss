using Bliss.Core;
using UnityEngine;

namespace Bliss.Render
{
    public static class Overlay
    {
        public const int SortingOrder = 30000;

        public static Canvas Canvas { get; private set; }

        private static Transform _host;

        internal static void Init(Transform host)
        {
            _host = host;
            Fonts.Init();
            ScreenPasses.Init();
            Overlay3D.Init();
            CreateCanvas();
            // After every LateUpdate
            Canvas.preWillRenderCanvases += Draw2D;
        }

        private static void CreateCanvas()
        {
            var go = new GameObject("Bliss.Overlay");
            go.layer = 5;
            go.transform.SetParent(_host, false);

            Canvas = go.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            Canvas.sortingOrder = SortingOrder;
            Canvas.pixelPerfect = false;
            Canvas.scaleFactor = 1f;

            go.AddComponent<UnityEngine.UI.GraphicRaycaster>();
            var blockGo = new GameObject("Bliss.InputBlocker");
            blockGo.layer = go.layer;
            var brt = blockGo.AddComponent<RectTransform>();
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

        internal static void EnsureAlive()
        {
            if (_host == null || Canvas != null) return;
            Log.Warn("Overlay canvas was destroyed, building a new one");
            CreateCanvas();
        }

        public static System.Action BeforeDraw;
        public static event System.Action AfterFeatures;

        private static void Draw2D()
        {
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
    }
}
