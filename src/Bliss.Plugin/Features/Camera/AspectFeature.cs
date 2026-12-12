using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    [Phase(8)]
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
        private bool _set;

        public override void ListActive(List<string> into)
        {
            int pct = Mathf.RoundToInt(_cfg.Stretch);
            if (pct != 0) into.Add("aspect " + (pct > 0 ? "+" : "") + pct + "%");
        }

        public override void LateUpdate()
        {
            var cam = GameState.InRaid ? GameCamera.Current : null;
            if (cam != _cam)
            {
                if (_cam != null && _set) _cam.ResetAspect();
                _cam = cam;
                _set = false;
            }
            if (cam == null) return;

            float pct = Mathf.Clamp(_cfg.Stretch, -25f, 50f);
            if (Mathf.Abs(pct) < 0.5f)
            {
                if (_set) { cam.ResetAspect(); _set = false; }
                return;
            }
            float screen = (float)Screen.width / Mathf.Max(1, Screen.height);
            cam.aspect = screen / (1f + pct / 100f);
            _set = true;
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Stretched picture: higher values stretch it sideways (about 33% looks\nlike 4:3 stretched), lower values squeeze it for a wider view. 0 = off");
            ui.Slider("Aspect ratio", ref _cfg.Stretch, -25f, 50f, 0, "%");
        }
    }
}
