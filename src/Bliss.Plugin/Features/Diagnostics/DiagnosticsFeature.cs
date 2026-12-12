using Bliss.Core;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace Bliss.Features.Diagnostics
{
    [Phase(0)]
    public sealed class DiagnosticsFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled = true;
            public float LogIntervalSeconds = 30f;
        }

        private readonly Config _cfg = new Config();
        public override string Id => "diagnostics";
        public override object Settings => _cfg;

        public override string MenuCard => Menu.MenuSystem.ConfigurationCard;
        public override int MenuOrder => 10;

        public override void DrawMenu(Menu.Ui ui)
        {
            ui.Separator();
            ui.Tip("Diagnostic tool for troubleshooting: writes Bliss's own frame cost, slow frames and raid start/end\n" +
                   "to BepInEx/LogOutput.log, to track down performance problems and conflicts with other mods.\n" +
                   "It changes nothing in the game.");
            ui.Toggle("Diagnostics log (dev tool)", ref _cfg.Enabled);
        }

        private bool _inRaid;
        private float _nextLog;
        private double _msSum;
        private double _msMax;
        private float _nextSpikeLog;
        private const double SpikeMs = 20.0;
        private int _frames;

        public override void Update()
        {
            if (!_cfg.Enabled) return;

            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            bool inRaid = world != null && world.MainPlayer != null;

            if (inRaid != _inRaid)
            {
                _inRaid = inRaid;
                if (inRaid)
                {
                    var me = world.MainPlayer;
                    Log.Info($"Raid started: {world.AllAlivePlayersList.Count} players alive, " +
                             $"you are {me.Profile.Nickname} ({me.Side}) at {me.Transform.position}");
                    _nextLog = Time.realtimeSinceStartup + _cfg.LogIntervalSeconds;
                    FeatureRegistry.CostReport(0);
                    _msSum = _msMax = 0; _frames = 0;
                }
                else Log.Info("Raid ended");
            }

            double ms = FeatureRegistry.PrevTotalMs;
            _msSum += ms; _frames++;
            if (ms > _msMax) _msMax = ms;

            if (_inRaid && ms >= SpikeMs && Time.realtimeSinceStartup >= _nextSpikeLog)
            {
                _nextSpikeLog = Time.realtimeSinceStartup + 5f;
                Log.Info($"Plugin spike: {ms:F1} ms ({FeatureRegistry.LastFrameBreakdown(4)})");
            }

            if (_inRaid && Time.realtimeSinceStartup >= _nextLog)
            {
                Log.Info($"Plugin cost: avg {_msSum / _frames:F3} ms, max {_msMax:F3} ms over {_frames} frames; " +
                         $"{world.AllAlivePlayersList.Count} players alive; FPS {1f / Time.smoothDeltaTime:F0}");
                Log.Info("  costliest (avg ms per frame): " + FeatureRegistry.CostReport(6));
                _msSum = _msMax = 0; _frames = 0;
                _nextLog = Time.realtimeSinceStartup + _cfg.LogIntervalSeconds;
            }
        }
    }
}
