using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    [Phase(7)]
    public sealed class ThirdPersonFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.Keypad1;
            public float Distance = 2.2f;
            public float Height = 0.15f;
            public float Side = 0.45f;
            public bool FirstPersonWhenAiming = true;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "thirdperson";
        public override object Settings => _cfg;
        public override string MenuCard => "Camera";
        public override int MenuOrder => 20;

        public static bool Active { get; private set; }

        private float _dist;

        public override void Init()
        {
            OwnBody.Init();
            Overlay.BeforeDraw += Place;
        }

        public override void Update()
        {
            if (Hotkey.Down(_cfg.Key))
            {
                _cfg.Enabled = !_cfg.Enabled;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.Enabled ? "Third person on" : "Third person off");
            }
        }

        public override void ListActive(List<string> into)
        {
            if (Active) into.Add("third person");
        }

        private void Place()
        {
            try
            {
                var me = GameState.Local;
                var cam = GameCamera.Current;
                bool want = _cfg.Enabled && GameState.InRaid && GameState.CombatAllowed && !FreeCamFeature.Active
                            && me != null && cam != null && me.HealthController != null && me.HealthController.IsAlive;
                if (want && _cfg.FirstPersonWhenAiming && me.HandsController is Player.FirearmController fc && fc.IsAiming) want = false;

                if (!want) { Stop(); return; }
                if (!Active)
                {
                    Active = true;
                    _dist = 0f;
                    OwnBody.Acquire(this, me);
                }
                OwnBody.Keep();

                CameraOverride.GamePose(cam, out var eye, out var rot);
                Vector3 offset = rot * new Vector3(_cfg.Side, _cfg.Height, -_cfg.Distance);
                float full = offset.magnitude;
                if (full < 0.01f) return;
                Vector3 dir = offset / full;

                float room = full;
                if (Physics.SphereCast(eye, 0.15f, dir, out var hit, full, GameState.LineOfSightMask, QueryTriggerInteraction.Ignore))
                    room = Mathf.Max(0f, hit.distance - 0.05f);
                _dist = room < _dist ? room : Mathf.MoveTowards(_dist, room, Time.unscaledDeltaTime * 5f);

                CameraOverride.Pose(cam, eye + dir * _dist, rot);
            }
            catch (Exception ex) { Log.ErrorOnce("thirdperson", ex); Stop(); }
        }

        private void Stop()
        {
            if (!Active) return;
            Active = false;
            OwnBody.Release(this);
        }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Puts the camera behind your shoulder; you keep playing normally");
            ui.Toggle("Third person", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                ui.Slider("Distance", ref _cfg.Distance, 0.8f, 5f, 1, " m");
                ui.Slider("Height", ref _cfg.Height, -0.5f, 1f, 2, " m");
                ui.Slider("Shoulder offset", ref _cfg.Side, -1f, 1f, 2, " m");
                ui.Toggle("First person when aiming", ref _cfg.FirstPersonWhenAiming);
            }
        }
    }
}
