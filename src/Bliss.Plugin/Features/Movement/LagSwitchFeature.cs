using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Features.Cameras;
using Bliss.Features.Hud;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Movement
{
    [Phase(8)]
    public sealed class LagSwitchFeature : Feature
    {
        public enum Mode { Hold, Toggle }

        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public Mode Mode = Mode.Hold;
            public float Speed = 4f;
            public bool Label = true;
            public Color OnColor = Hex.Parse("#FF6B6B");
            public Color OffColor = Hex.Parse("#BDBDBD");
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "lagswitch";
        public override object Settings => _cfg;
        public override string MenuCard => "Movement";
        public override int MenuOrder => 30;

        public static bool Active { get; private set; }

        public override void ListActive(List<string> into)
        {
            if (_cfg.Enabled) into.Add(Active ? "lag switch (on)" : "lag switch");
        }

        // Setup

        public override void Init()
        {
            OwnBody.Init();
            Overlay.BeforeDraw += Place;
            Patch("Move", nameof(MovePrefix));
            Patch("Jump", nameof(JumpPrefix));
        }

        private static void Patch(string method, string prefix)
        {
            try
            {
                var m = AccessTools.Method(typeof(Player), method);
                if (m == null) { Log.Error("Lag switch: Player." + method + " not found"); return; }
                Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(LagSwitchFeature), prefix) { priority = Priority.First });
            }
            catch (Exception ex) { Log.ErrorOnce("lagswitch.patch." + method, ex); }
        }

        private static bool Me(Player p) => Active && p != null && ReferenceEquals(p, GameState.Local);

        private static void MovePrefix(Player __instance, ref Vector2 direction)
        {
            if (Me(__instance)) direction = Vector2.zero;
        }

        private static bool JumpPrefix(Player __instance) => !Me(__instance);

        // Frame

        private static bool Allowed =>
            _cfg.Enabled && GameState.InRaid && GameState.CombatAllowed && !FreeCamFeature.Active;

        private Player _player;
        private GameObject _ghostGo;
        private CharacterController _ghost;
        private float _vy;
        private bool _bodyShown;
        private bool _toggled;

        public override void Update()
        {
            var me = GameState.Local;
            bool alive = me != null && me.HealthController != null && me.HealthController.IsAlive;

            bool want;
            if (_cfg.Mode == Mode.Toggle)
            {
                if (Hotkey.Down(_cfg.Key)) _toggled = !_toggled;
                want = _toggled;
            }
            else
            {
                _toggled = false;
                want = Hotkey.Held(_cfg.Key);
            }

            if (!Allowed || !alive)
            {
                if (Active) Stop(false);
                _toggled = false;
                return;
            }
            if (Active && !ReferenceEquals(me, _player)) Stop(false);

            if (want && !Active) Start(me);
            else if (!want && Active) Stop(true);
            if (!Active) return;

            Walk();
            if (_bodyShown) OwnBody.Keep();
        }

        // Start stop

        private void Start(Player me)
        {
            try
            {
                var body = FindController(me);
                _ghostGo = new GameObject("Bliss.LagGhost");
                UnityEngine.Object.DontDestroyOnLoad(_ghostGo);
                if (body != null) _ghostGo.layer = body.gameObject.layer;
                _ghostGo.transform.position = me.Position + Vector3.up * 0.05f;

                _ghost = _ghostGo.AddComponent<CharacterController>();
                float h = body != null ? Mathf.Clamp(body.height, 1.2f, 2f) : 1.75f;
                _ghost.height = h;
                _ghost.radius = body != null ? Mathf.Clamp(body.radius, 0.2f, 0.5f) : 0.3f;
                _ghost.center = new Vector3(0f, h * 0.5f, 0f);
                _ghost.stepOffset = body != null ? Mathf.Clamp(body.stepOffset, 0.2f, 0.6f) : 0.4f;
                _ghost.slopeLimit = body != null ? body.slopeLimit : 50f;
                _ghost.skinWidth = body != null ? Mathf.Max(0.01f, body.skinWidth) : 0.04f;
                _ghost.minMoveDistance = 0f;

                if (body != null) Physics.IgnoreCollision(_ghost, body, true);
                foreach (var c in me.GetComponentsInChildren<Collider>(true))
                    if (c != null) Physics.IgnoreCollision(_ghost, c, true);

                _player = me;
                _vy = 0f;
                Active = true;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("lagswitch.start", ex);
                DestroyGhost();
                Active = false;
            }
        }

        private void Stop(bool teleport)
        {
            try
            {
                if (teleport && _ghost != null && _player != null && _player.HealthController != null && _player.HealthController.IsAlive)
                {
                    Vector3 feet = _ghostGo.transform.position;
                    if (Ground(feet, out var ground))
                    {
                        if ((ground - _player.Position).sqrMagnitude > 0.01f) _player.Teleport(ground, false);
                    }
                    else MenuSystem.Toast("Lag switch: no ground under the ghost, staying put");
                }
            }
            catch (Exception ex) { Log.ErrorOnce("lagswitch.teleport", ex); }
            Active = false;
            if (_bodyShown) { OwnBody.Release(this); _bodyShown = false; }
            DestroyGhost();
            _player = null;
            if (_cfg.Mode == Mode.Toggle) _toggled = false;
        }

        private void DestroyGhost()
        {
            if (_ghostGo != null) UnityEngine.Object.Destroy(_ghostGo);
            _ghostGo = null;
            _ghost = null;
        }

        private static int _groundMask;

        private static bool Ground(Vector3 feet, out Vector3 point)
        {
            if (_groundMask == 0) _groundMask = LayerMask.GetMask("LowPolyCollider", "HighPolyCollider", "Terrain");
            if (Physics.Raycast(feet + Vector3.up * 0.5f, Vector3.down, out var hit, 50f, _groundMask, QueryTriggerInteraction.Ignore))
            {
                point = hit.point + Vector3.up * 0.02f;
                return true;
            }
            point = feet;
            return false;
        }

        private static CharacterController FindController(Player me)
        {
            try
            {
                var wrapper = me.CharacterController;
                if (wrapper != null)
                {
                    var f = AccessTools.Field(wrapper.GetType(), "_characterController");
                    if (f != null && f.GetValue(wrapper) is CharacterController cc && cc != null) return cc;
                }
            }
            catch { }
            return me.GetComponentInChildren<CharacterController>(true);
        }

        // The ghost

        private void Walk()
        {
            if (_ghost == null || _player == null) return;
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            Vector3 move = Vector3.zero;
            if (!MenuSystem.IsOpen)
            {
                Vector2 dir = Vector2.zero;
                if (Input.GetKey(KeyCode.W)) dir.y += 1f;
                if (Input.GetKey(KeyCode.S)) dir.y -= 1f;
                if (Input.GetKey(KeyCode.D)) dir.x += 1f;
                if (Input.GetKey(KeyCode.A)) dir.x -= 1f;
                if (dir != Vector2.zero)
                {
                    var look = Quaternion.Euler(0f, _player.MovementContext.Rotation.x, 0f);
                    float speed = Mathf.Clamp(_cfg.Speed, 1f, 8f) * (Input.GetKey(KeyCode.LeftShift) ? 1.5f : 1f);
                    move = look * new Vector3(dir.x, 0f, dir.y).normalized * speed;
                }
                if (_ghost.isGrounded && Input.GetKeyDown(KeyCode.Space)) _vy = 4.2f;
            }

            if (_ghost.isGrounded && _vy < 0f) _vy = -1f;
            _vy = Mathf.Max(_vy - 9.81f * dt, -40f);
            move.y = _vy;
            _ghost.Move(move * dt);

            bool away = (_ghostGo.transform.position - _player.Position).sqrMagnitude > 0.8f * 0.8f;
            if (away && !_bodyShown) { OwnBody.Acquire(this, _player); _bodyShown = true; }
            else if (!away && _bodyShown) { OwnBody.Release(this); _bodyShown = false; }
        }

        private int _placedFrame = -1;

        private void Place()
        {
            if (!Active || _ghostGo == null || _player == null || _placedFrame == Time.frameCount) return;
            var cam = GameCamera.Current;
            if (cam == null) return;
            try
            {
                _placedFrame = Time.frameCount;
                var t = cam.transform;
                CameraOverride.Pose(cam, t.position + (_ghostGo.transform.position - _player.Position), t.rotation);
            }
            catch (Exception ex) { Log.ErrorOnce("lagswitch.place", ex); }
        }

        // Label

        public override void Draw2D()
        {
            if (!_cfg.Enabled || !_cfg.Label || !GameState.InRaid || GameCamera.Current == null) return;
            try
            {
                bool pixel = Fonts.Get(Weight.Pixel) != null;
                var font = pixel ? Weight.Pixel : Fonts.For(TextScope.Hud, Weight.SemiBold);
                float size = pixel ? Fonts.PixelSize : 10f;
                Vector2 c = Overlay2D.Center;
                var at = new Vector2(Mathf.Round(c.x + 12f), Mathf.Round(c.y + 10f));
                using (HudLayer.Get().Use())
                    Text2D.Draw(Active ? "lag: ON" : "lag: OFF", at, size, Active ? _cfg.OnColor : _cfg.OffColor,
                        TextAlignmentOptions.BottomLeft, font);
            }
            catch (Exception ex) { Log.ErrorOnce("lagswitch.draw", ex); }
        }

        // Menu

        private static readonly string[] ModeNames = { "Hold", "Toggle" };

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Your body stays where it is (bots still see, hear and shoot it there)\nwhile your view walks off; let go and your body jumps to where you walked");
            ui.Toggle("Lag switch", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                int m = (int)_cfg.Mode;
                if (ui.Dropdown("Lag switch key", ref m, ModeNames)) _cfg.Mode = (Mode)m;
                ui.Slider("Ghost speed", ref _cfg.Speed, 1f, 8f, 1, " m/s");
                ui.Tip("\"lag: ON / OFF\" just to the top right of the crosshair");
                ui.Toggle("Lag label", ref _cfg.Label);
                ui.ColorPicker("Lag ON color", ref _cfg.OnColor);
                ui.ColorPicker("Lag OFF color", ref _cfg.OffColor);
            }
        }
    }
}
