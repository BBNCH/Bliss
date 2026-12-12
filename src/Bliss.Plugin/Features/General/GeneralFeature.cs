using System;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Animations;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.General
{
    [Phase(4)]
    public sealed class GeneralFeature : Feature
    {
        public enum CrossStyle { Cross, CrossDot, Dot, Circle }

        public sealed class Config
        {
            public bool NoSway;
            public KeyCode NoSwayKey = KeyCode.None;
            public bool NoHeadBob;

            public bool OverrideFov;
            public KeyCode FovKey = KeyCode.None;
            public float Fov = 85f;

            public bool Crosshair;
            public KeyCode CrosshairKey = KeyCode.None;
            public CrossStyle Style = CrossStyle.Cross;
            public float Size = 6f;
            public float Gap = 3f;
            public float Thickness = 2f;
            public Color Color = Hex.Parse("#A66FFE");
            public bool Outline = true;
            public bool HideWhenAiming = true;
            public bool FollowBarrel;
        }

        private static Config _cfg = new Config();
        public override string Id => "general";
        public override object Settings => _cfg;
        public override string MenuCard => "General";

        // Setup

        private static AccessTools.FieldRef<EFT.Animations.ValProcessor, bool> _isHeadBob;

        public override void Init()
        {
            try
            {
                _isHeadBob = AccessTools.FieldRefAccess<EFT.Animations.ValProcessor, bool>("_isHeadBobbing");
                var getter = AccessTools.PropertyGetter(typeof(EFT.Animations.ValProcessor), "HeadBobbing");
                if (getter == null) Log.Error("General: EFT.Animations.ValProcessor.HeadBobbing not found");
                else Plugin.Harmony.Patch(getter, postfix: new HarmonyMethod(typeof(GeneralFeature), nameof(HeadBobPostfix)));
            }
            catch (Exception ex) { Log.ErrorOnce("general.headbob.patch", ex); }

            try
            {
                var set = AccessTools.Method(typeof(ObjectInHandsAnimator), "SetPlayerState");
                if (set == null) Log.Error("General: ObjectInHandsAnimator.SetPlayerState not found");
                else Plugin.Harmony.Patch(set, prefix: new HarmonyMethod(typeof(GeneralFeature), nameof(HandsStatePrefix)));
            }
            catch (Exception ex) { Log.ErrorOnce("general.jump.patch", ex); }

            try
            {
                var cm = typeof(EFT.CameraControl.CameraManager);
                var setFov = AccessTools.Method(cm, "SetFov");
                if (setFov == null) Log.Error("General: CameraManager.SetFov not found");
                else Plugin.Harmony.Patch(setFov, prefix: new HarmonyMethod(typeof(GeneralFeature), nameof(SetFovPrefix)));
                var applyFov = AccessTools.Method(cm, "ApplyFoV");
                if (applyFov == null) Log.Error("General: CameraManager.ApplyFoV not found");
                else Plugin.Harmony.Patch(applyFov, prefix: new HarmonyMethod(typeof(GeneralFeature), nameof(ApplyFovPrefix)));
                _onFovChange = AccessTools.Method(typeof(ProceduralWeaponAnimation), "OnFovChange");
            }
            catch (Exception ex) { Log.ErrorOnce("general.fov.patch", ex); }
        }

        // FOV override

        private const float ScopeFov = 35f;
        private static System.Reflection.MethodInfo _onFovChange;
        private float _fovApplied = -1f;

        private static bool FovActive => _cfg.OverrideFov && GameState.InRaid;

        private static float SettingFov()
        {
            try { return Comfort.Common.Singleton<EFT.Settings.SettingsManager>.Instance.Game.Settings.FieldOfView.Value; }
            catch { return 75f; }
        }

        private static void SetFovPrefix(ref float x)
        {
            try
            {
                if (!FovActive || (Mathf.Abs(x - ScopeFov) < 0.01f && Scoped())) return;
                x = Mathf.Clamp(x + _cfg.Fov - SettingFov(), 20f, 150f);
            }
            catch { }
        }

        private static bool Scoped()
        {
            try
            {
                var pwa = GameState.Local?.ProceduralWeaponAnimation;
                return pwa != null && pwa.IsAiming && pwa.CurrentScope != null && pwa.CurrentScope.IsOptic;
            }
            catch { return true; }
        }

        private static void ApplyFovPrefix(ref int fov)
        {
            try { if (FovActive) fov = Mathf.Clamp(Mathf.RoundToInt(fov + _cfg.Fov - SettingFov()), 20, 150); }
            catch { }
        }

        private void UpdateFov()
        {
            float want = FovActive ? _cfg.Fov : 0f;
            if (Mathf.Approximately(want, _fovApplied)) return;
            _fovApplied = want;
            if (!GameState.InRaid) return;
            try
            {
                var pwa = GameState.Local?.ProceduralWeaponAnimation;
                if (pwa != null && pwa.IsAiming && _onFovChange != null) _onFovChange.Invoke(pwa, new object[] { Mathf.RoundToInt(SettingFov()) });
                else EFT.CameraControl.CameraManager.Instance?.SetFov(SettingFov(), 0.25f, true);
            }
            catch (Exception ex) { Log.ErrorOnce("general.fov", ex); }
        }

        private static bool HandsStatePrefix(ObjectInHandsAnimator __instance, ObjectInHandsAnimator.PlayerState state)
        {
            try
            {
                if (state != ObjectInHandsAnimator.PlayerState.Jump || !_cfg.NoSway || !GameState.InRaid) return true;
                var me = GameState.Local;
                return me == null || !ReferenceEquals(me.HandsAnimator, __instance);
            }
            catch { return true; }
        }

        private static void HeadBobPostfix(EFT.Animations.ValProcessor __instance, ref float __result)
        {
            try
            {
                if (_cfg.NoHeadBob && GameState.InRaid && _isHeadBob != null && _isHeadBob(__instance)) __result = 0f;
            }
            catch { }
        }

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (_cfg.NoSway) into.Add("no sway");
            if (_cfg.NoHeadBob) into.Add("no head bob");
            if (_cfg.OverrideFov) into.Add("fov " + Mathf.RoundToInt(_cfg.Fov));
            if (_cfg.Crosshair) into.Add("crosshair");
        }

        // Frame

        public override void Update()
        {
            if (Hotkey.Down(_cfg.NoSwayKey)) { _cfg.NoSway = !_cfg.NoSway; MenuSystem.MarkDirty(); MenuSystem.Toast(_cfg.NoSway ? "No sway on" : "No sway off"); }
            if (Hotkey.Down(_cfg.CrosshairKey)) { _cfg.Crosshair = !_cfg.Crosshair; MenuSystem.MarkDirty(); MenuSystem.Toast(_cfg.Crosshair ? "Crosshair on" : "Crosshair off"); }
            if (Hotkey.Down(_cfg.FovKey)) { _cfg.OverrideFov = !_cfg.OverrideFov; MenuSystem.MarkDirty(); MenuSystem.Toast(_cfg.OverrideFov ? "FOV override on" : "FOV override off"); }
            Sway();
            UpdateFov();
        }

        public override void LateUpdate() => Sway();

        // No sway

        private ProceduralWeaponAnimation _pwa;
        private bool _swayOff;
        private float _breath, _motion;
        private Vector3 _swayFactors;
        private Vector3 _aimSwayMin, _aimSwayMax;
        private EProceduralAnimationMask _clearedBits;

        private void Sway()
        {
            ProceduralWeaponAnimation pwa = null;
            try { pwa = GameState.InRaid ? GameState.Local?.ProceduralWeaponAnimation : null; } catch { }

            if (!ReferenceEquals(pwa, _pwa))
            {
                if (_swayOff) RestoreSway();
                if (_walkOff) RestoreWalk();
                _pwa = pwa;
            }
            if (_pwa == null) return;
            Walk();

            if (!_cfg.NoSway)
            {
                if (_swayOff) RestoreSway();
                return;
            }

            try
            {
                if (!_swayOff)
                {
                    _swayOff = true;
                    _breath = _motion = 0f;
                    _aimSwayMin = _aimSwayMax = _swayFactors = Vector3.zero;
                    _clearedBits = 0;
                }

                var breath = _pwa.Breath;
                if (breath != null && breath.Intensity != 0f) { _breath = breath.Intensity; breath.Intensity = 0f; }
                var motion = _pwa.MotionReact;
                if (motion != null && motion.Intensity != 0f) { _motion = motion.Intensity; motion.Intensity = 0f; }
                if (motion != null && motion.SwayFactors != Vector3.zero) { _swayFactors = motion.SwayFactors; motion.SwayFactors = Vector3.zero; }
                if (_pwa.AimSwayMin != Vector3.zero || _pwa.AimSwayMax != Vector3.zero)
                {
                    _aimSwayMin = _pwa.AimSwayMin; _aimSwayMax = _pwa.AimSwayMax;
                    _pwa.AimSwayMin = Vector3.zero; _pwa.AimSwayMax = Vector3.zero;
                }
                if ((_pwa.Mask & EProceduralAnimationMask.HandShake) != 0)
                {
                    _clearedBits |= EProceduralAnimationMask.HandShake;
                    _pwa.HandShakeEffectorEnabled = false;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("general.sway", ex); }
        }

        // No weapon bob

        private bool _walkOff;

        private void Walk()
        {
            try
            {
                if (_cfg.NoHeadBob)
                {
                    if ((_pwa.Mask & EProceduralAnimationMask.Walking) != 0) { _pwa.WalkEffectorEnabled = false; _walkOff = true; }
                }
                else if (_walkOff) RestoreWalk();
            }
            catch (Exception ex) { Log.ErrorOnce("general.walk", ex); }
        }

        private void RestoreWalk()
        {
            _walkOff = false;
            try { if (_pwa != null) _pwa.WalkEffectorEnabled = true; }
            catch { }
        }

        private void RestoreSway()
        {
            _swayOff = false;
            var pwa = _pwa;
            if (pwa == null) return;
            try
            {
                if (_breath != 0f && pwa.Breath != null && pwa.Breath.Intensity == 0f) pwa.Breath.Intensity = _breath;
                if (_motion != 0f && pwa.MotionReact != null && pwa.MotionReact.Intensity == 0f) pwa.MotionReact.Intensity = _motion;
                if (_swayFactors != Vector3.zero && pwa.MotionReact != null && pwa.MotionReact.SwayFactors == Vector3.zero) pwa.MotionReact.SwayFactors = _swayFactors;
                if (_aimSwayMin != Vector3.zero || _aimSwayMax != Vector3.zero)
                {
                    pwa.AimSwayMin = _aimSwayMin; pwa.AimSwayMax = _aimSwayMax;
                }
                if ((_clearedBits & EProceduralAnimationMask.HandShake) != 0) pwa.HandShakeEffectorEnabled = true;
            }
            catch { }
            _clearedBits = 0;
        }

        // Crosshair

        private static readonly Color32 OutlineColor = new Color32(0, 0, 0, 190);

        public override void Draw2D()
        {
            if (!_cfg.Crosshair || !GameState.InRaid || Cameras.FreeCamFeature.Active) return;
            var me = GameState.Local;
            if (me == null) return;
            try
            {
                var fc = me.HandsController as Player.FirearmController;
                if (_cfg.HideWhenAiming && fc != null && fc.IsAiming) return;

                Vector2 c = Overlay2D.Center;
                if ((_cfg.FollowBarrel || Cameras.ThirdPersonFeature.Active) && fc != null && BarrelPoint(fc, out var sp)) c = sp;
                DrawCrosshair(c);
            }
            catch (Exception ex) { Log.ErrorOnce("general.crosshair", ex); }
        }

        private static bool BarrelPoint(Player.FirearmController fc, out Vector2 screen)
        {
            screen = default;
            var fp = fc.CurrentFireport;
            if (fp == null) return false;
            Vector3 o = fp.position, d = fc.WeaponDirection;
            if (d.sqrMagnitude < 0.5f) return false;
            Vector3 p = Physics.Raycast(o, d, out var hit, 1000f, GameState.LineOfSightMask) ? hit.point : o + d * 300f;
            return GameCamera.WorldToScreen(p, out screen);
        }

        private static void DrawCrosshair(Vector2 c)
        {
            float t = Mathf.Max(1f, Mathf.Round(_cfg.Thickness));
            float size = Mathf.Round(_cfg.Size), gap = Mathf.Round(_cfg.Gap);
            c = Overlay2D.SnapStroke(c, t);
            Color32 col = _cfg.Color;
            bool cross = _cfg.Style == CrossStyle.Cross || _cfg.Style == CrossStyle.CrossDot;
            bool dot = _cfg.Style == CrossStyle.CrossDot || _cfg.Style == CrossStyle.Dot;

            if (_cfg.Outline)
            {
                if (cross) Arms(c, size, gap, t, 1f, OutlineColor);
                if (dot) Square(c, DotSize(t) + 2f, OutlineColor);
                if (_cfg.Style == CrossStyle.Circle) Overlay2D.Circle(c, size, OutlineColor, t + 2f, 0, false);
            }
            if (cross) Arms(c, size, gap, t, 0f, col);
            if (dot) Square(c, DotSize(t), col);
            if (_cfg.Style == CrossStyle.Circle) Overlay2D.Circle(c, size, col, t, 0, false);
        }

        private static float DotSize(float t) => Mathf.Max(2f, t + (_cfg.Style == CrossStyle.Dot ? 2f : 0f));

        private static void Arms(Vector2 c, float len, float gap, float t, float grow, Color32 col)
        {
            float h = t * 0.5f;
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x + gap - grow, c.y - h - grow, c.x + gap + len + grow, c.y + h + grow), col);
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x - gap - len - grow, c.y - h - grow, c.x - gap + grow, c.y + h + grow), col);
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x - h - grow, c.y + gap - grow, c.x + h + grow, c.y + gap + len + grow), col);
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x - h - grow, c.y - gap - len - grow, c.x + h + grow, c.y - gap + grow), col);
        }

        private static void Square(Vector2 c, float s, Color32 col)
        {
            float h = s * 0.5f;
            Overlay2D.FilledRect(Rect.MinMaxRect(c.x - h, c.y - h, c.x + h, c.y + h), col);
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("Keeps your weapon steady: no breathing sway, hand shake,\narm swing when you look around, or dip when you jump");
            ui.Toggle("No sway", ref _cfg.NoSway, ref _cfg.NoSwayKey);
            ui.Tip("Removes the camera bob and the weapon bob when you walk and run");
            ui.Toggle("No head bob", ref _cfg.NoHeadBob);

            ui.Separator();
            ui.Tip("Your field of view in raids, beyond the game's 50-75.\nAiming and sprinting keep the game's zoom; scopes are unchanged");
            ui.Toggle("Override FOV", ref _cfg.OverrideFov, ref _cfg.FovKey);
            using (ui.Disabled(!_cfg.OverrideFov)) ui.Slider("FOV", ref _cfg.Fov, 50f, 120f, 0, "°");

            ui.Separator();
            ui.Toggle("Crosshair", ref _cfg.Crosshair, ref _cfg.CrosshairKey);
            using (ui.Disabled(!_cfg.Crosshair))
            {
                ui.Enum("Style", ref _cfg.Style);
                bool hasArms = _cfg.Style != CrossStyle.Dot;
                using (ui.Disabled(!hasArms))
                    ui.Slider(_cfg.Style == CrossStyle.Circle ? "Radius" : "Size", ref _cfg.Size, 2f, 30f, 0, "px");
                using (ui.Disabled(_cfg.Style != CrossStyle.Cross && _cfg.Style != CrossStyle.CrossDot))
                    ui.Slider("Gap", ref _cfg.Gap, 0f, 20f, 0, "px");
                ui.Slider("Thickness", ref _cfg.Thickness, 1f, 6f, 0, "px");
                ui.ColorPicker("Color", ref _cfg.Color);
                ui.Toggle("Outline", ref _cfg.Outline);
                ui.Tip("Hide it while aiming down sights (the sight has its own)");
                ui.Toggle("Hide when aiming", ref _cfg.HideWhenAiming);
                ui.Tip("Put it where your barrel points instead of the screen center");
                ui.Toggle("Follow barrel", ref _cfg.FollowBarrel);
            }
        }
    }
}
