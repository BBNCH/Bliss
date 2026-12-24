using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.Fun
{
    [Order(450)]
    public sealed class LandingFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public bool MenuColor = true;
            public Color Color = new Color(0.72f, 0.45f, 1f, 1f);
            public float Size = 100f;
            public float Time = 0.9f;
        }

        private sealed class Ring
        {
            public GameObject Go;
            public Material Mat;
            public float Age, Life;
        }

        private const float ShortestFall = 0.15f;

        private const float FullRadius = 1.8f;

        private static readonly Config _cfg = new Config();
        private static readonly List<Ring> _rings = new List<Ring>();
        private static Shader _shader;
        private static Mesh _box;
        private static float _air, _from, _top;
        private static bool _stood, _jumped;

        public override string Id => "landing";
        public override object Settings => _cfg;
        public override string MenuCard => "Fun";
        public override int MenuOrder => 45;

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Landing circle");
            try { Watch(); Animate(); }
            catch (Exception ex) { Log.ErrorOnce("landing", ex); }
        }

        private static void Watch()
        {
            var me = GameState.Local;
            if (!_cfg.Enabled || !GameState.InRaid || GameState.Panic || me.MovementContext == null) { _stood = false; return; }
            var move = me.MovementContext;
            var at = me.Position;
            if (!move.IsGrounded)
            {
                _air += Time.deltaTime;
                _top = Mathf.Max(_top, at.y);
                _jumped |= move.CurrentState.Name == EPlayerState.Jump;
                return;
            }

            bool landed = _top - at.y > 0.2f || (_jumped && _top - _from > 0.1f);
            if (_stood && landed && _air >= ShortestFall) Add(at, move.SurfaceNormal);
            _stood = true;
            _jumped = false;
            _air = 0f;
            _from = _top = at.y;
        }

        private static Color Tint => _cfg.MenuColor ? MenuSystem.Theme.Accent : _cfg.Color;

        private static void Add(Vector3 at, Vector3 normal)
        {
            _shader ??= BlissAssets.Get<Shader>("landingring");
            if (_shader == null) return;
            if (normal.y < 0.5f) normal = Vector3.up;
            float radius = FullRadius * Mathf.Clamp(_cfg.Size, 25f, 300f) / 100f;

            var ring = new Ring { Go = new GameObject("Bliss.Landing"), Life = Mathf.Clamp(_cfg.Time, 0.2f, 3f) };
            _rings.Add(ring);
            ring.Mat = new Material(_shader) { name = "Bliss.Landing", hideFlags = HideFlags.DontSave };
            Color c = Tint; c.a = 1f;
            ring.Mat.SetColor("_Color", c);
            normal = normal.normalized;
            ring.Mat.SetVector("_Center", new Vector4(at.x, at.y, at.z, 0f));
            ring.Mat.SetVector("_Normal", new Vector4(normal.x, normal.y, normal.z, 0f));
            ring.Mat.SetFloat("_Radius", radius);

            float wide = radius * 1.4f, tall = radius * 0.8f + 0.5f;
            ring.Go.transform.position = at;
            ring.Go.transform.localScale = new Vector3(wide, tall, wide);
            ring.Go.AddComponent<MeshFilter>().sharedMesh = Box();
            var r = ring.Go.AddComponent<MeshRenderer>();
            r.sharedMaterial = ring.Mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.allowOcclusionWhenDynamic = false;
        }

        private static Mesh Box()
        {
            if (_box != null) return _box;
            var corners = new Vector3[8];
            for (int i = 0; i < 8; i++) corners[i] = new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1);
            int[] sides = { 0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5 };
            _box = new Mesh { name = "Bliss.Box", hideFlags = HideFlags.DontSave };
            _box.Vertices(corners);
            _box.Triangles(sides);
            _box.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return _box;
        }

        private static void Animate()
        {
            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                var ring = _rings[i];
                ring.Age += Time.deltaTime;
                if (ring.Go != null && ring.Age < ring.Life && GameState.InRaid && !GameState.Panic)
                {
                    ring.Mat.SetFloat("_Age", ring.Age / ring.Life);
                    continue;
                }
                if (ring.Go != null) UnityEngine.Object.Destroy(ring.Go);
                if (ring.Mat != null) UnityEngine.Object.Destroy(ring.Mat);
                _rings.RemoveAt(i);
            }
        }

        public override void ListActive(List<string> into) { if (_cfg.Enabled) into.Add("landing circle"); }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("A circle opens where you land after a jump or fall");
            ui.Toggle("Landing circle", ref _cfg.Enabled, ref _cfg.Key);
            ui.Tip("Use the menu's accent color");
            ui.Toggle("Circle in menu color", ref _cfg.MenuColor);
            if (!_cfg.MenuColor) ui.ColorPicker("Circle color", ref _cfg.Color);
            ui.Slider("Circle size", ref _cfg.Size, 25f, 300f, 0, "%");
            ui.Slider("Circle time", ref _cfg.Time, 0.3f, 3f, 1, " s");
        }
    }
}
