using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using UnityEngine;

namespace Bliss.Features.Trajectories
{
    [Order(100)]
    public sealed class TracerFeature : Feature
    {
        public enum Whose { Mine, Everyone }

        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public Whose Shots = Whose.Mine;
            public bool MatchChams = true;
            public Color Color = Hex.Parse("#F2F2F2E6");
            public Color OthersColor = Hex.Parse("#FF8A8A");
            public bool Ricochets = true;
            public float Time = 2.5f;
            public float Width = 1.6f;
            public float BehindWalls = 0.4f;
            public bool Limit;
            public int MaxTracers = 15;
        }

        private static Config _cfg = new Config();
        public override string Id => "tracers";
        public override object Settings => _cfg;
        public override string MenuCard => "Visuals";
        public override int MenuOrder => 5;

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (_cfg.Enabled) into.Add("bullet tracers");
        }

        public override void Init() => ShotTrails.Install();

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Tracers");
            ShotTrails.WantMyBullets = _cfg.Enabled;
            ShotTrails.WantAllBullets = _cfg.Enabled && _cfg.Shots == Whose.Everyone;
            ShotTrails.WantRicochets = _cfg.Ricochets;
            ShotTrails.WantOthersFragments = _cfg.Shots == Whose.Everyone;
        }

        private readonly List<Vector3> _scratch = new List<Vector3>(128);

        public override void LateUpdate()
        {
            if (_cfg.Enabled && _cfg.Limit) ShotTrails.TrimBullets(Mathf.Clamp(_cfg.MaxTracers, 1, 100));
            ShotTrails.Sync();
            ShotTrails.Prune(TrailKind.Bullet, Mathf.Max(0.2f, _cfg.Time));
        }

        public override void Draw2D()
        {
            if (!_cfg.Enabled || !GameState.InRaid) return;

            try
            {
                foreach (var t in ShotTrails.Trails)
                {
                    if (t.Kind != TrailKind.Bullet || !t.Ready) continue;
                    var path = t.Path;
                    if (path.Count < 2) continue;
                    if (!t.Mine && _cfg.Shots != Whose.Everyone) continue;
                    if (t.Depth > 0 && !_cfg.Ricochets) continue;
                    if (t.MuzzleFrom != null) t.ResolveMuzzle();
                    Color32 c = t.Mine ? MyColor : _cfg.OthersColor;

                    _scratch.Clear();
                    _scratch.Add(t.HasMuzzle ? t.Muzzle : path[0]);
                    for (int i = 1; i < path.Count; i++)
                        if (i == path.Count - 1 || (path[i] - _scratch[_scratch.Count - 1]).sqrMagnitude > 0.04f) _scratch.Add(path[i]);
                    Overlay3D.Polyline(_scratch, c, _cfg.Width, _cfg.BehindWalls, smooth: true);
                }
            }
            catch (Exception ex) { Log.ErrorOnce("tracers.draw", ex); }
        }

        private static Color MyColor
        {
            get
            {
                if (!_cfg.MatchChams) return _cfg.Color;
                Color c = Esp.ChamsFeature.SelfColor;
                c.a = 1f;
                return c;
            }
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("The real path of each bullet");
            ui.Toggle("Bullet tracers", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Enum("Shots", ref _cfg.Shots);
                ui.Tip("Your tracers take your self chams color");
                ui.Toggle("Match self chams", ref _cfg.MatchChams);
                using (ui.Disabled(_cfg.MatchChams)) ui.ColorPicker("Tracer color", ref _cfg.Color);
                using (ui.Disabled(_cfg.Shots != Whose.Everyone)) ui.ColorPicker("Others' color", ref _cfg.OthersColor);
                ui.Tip("Also draw ricochets and penetrations");
                ui.Toggle("Ricochets", ref _cfg.Ricochets);
                ui.Tip("How long a tracer stays after the bullet stops");
                ui.Slider("Tracer time", ref _cfg.Time, 0.5f, 10f, 1, "s");
                ui.Slider("Tracer width", ref _cfg.Width, 1f, 4f, 1, "px");
                float pct = _cfg.BehindWalls * 100f;
                ui.Tip("How visible tracers are behind walls");
                if (ui.Slider("Behind walls", ref pct, 0f, 100f, 0, "%")) _cfg.BehindWalls = pct / 100f;
                ui.Tip("Keeps only the newest tracers so big fights stay smooth");
                ui.Toggle("Limit tracers", ref _cfg.Limit);
                using (ui.Disabled(!_cfg.Limit)) ui.SliderInt("Max tracers", ref _cfg.MaxTracers, 1, 100);
            }
        }
    }
}
