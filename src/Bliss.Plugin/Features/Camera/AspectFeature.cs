using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    [Order(240)]
    public sealed class AspectFeature : Feature
    {
        public sealed class Config
        {
            public float Stretch = 0f;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "aspect";
        public override object Settings => _cfg;
        public override string MenuCard => "Camera";
        public override int MenuOrder => 60;

        private Camera _cam;
        private float _own, _mine;

        public override void ListActive(List<string> into)
        {
            int pct = Mathf.RoundToInt(_cfg.Stretch);
            if (pct != 0) into.Add("aspect " + (pct > 0 ? "+" : "") + pct + "%");
        }

        public override void LateUpdate()
        {
            var cam = GameState.InRaid && !GameState.Panic ? GameCamera.Current : null;
            if (cam != _cam) { Back(); _cam = cam; }
            if (cam == null) return;

            float pct = Mathf.Clamp(_cfg.Stretch, -25f, 50f);
            if (Mathf.Abs(pct) < 0.5f) { Back(); return; }
            float now = cam.aspect;
            if (_own <= 0f || Mathf.Abs(now - _mine) > 0.001f) _own = now;
            float screen = (float)Screen.width / Mathf.Max(1, Screen.height);
            cam.aspect = _mine = screen / (1f + pct / 100f);
        }

        private void Back()
        {
            if (_cam != null && _own > 0f) _cam.aspect = _own;
            _own = 0f;
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Stretched picture (about 33% looks like 4:3, 0 = off)");
            ui.Slider("Aspect ratio", ref _cfg.Stretch, -25f, 50f, 0, "%");
        }
    }
}
