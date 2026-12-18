using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.Animations;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    [Phase(4)]
    public sealed class FovFeature : Feature
    {
        public sealed class Config
        {
            public bool OverrideFov;
            public KeyCode FovKey = KeyCode.None;
            public float Fov = 85f;

            public bool OverrideViewmodel;
            public float ViewmodelFov = 50f;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "fov";
        public override object Settings => _cfg;
        public override string MenuCard => "Camera";
        public override int MenuOrder => 40;

        private const float ScopeFov = 35f;
        private const float MaxFov = 179f;

        private static MethodInfo _onFovChange, _calcScale, _setScale;
        private static AccessTools.FieldRef<Player, float> _compensated;

        public override void Init()
        {
            try
            {
                var cm = typeof(EFT.CameraControl.CameraManager);
                var setFov = AccessTools.Method(cm, "SetFov");
                if (setFov == null) Log.Error("FOV: CameraManager.SetFov not found");
                else Plugin.Harmony.Patch(setFov, prefix: new HarmonyMethod(typeof(FovFeature), nameof(SetFovPrefix)));
                var applyFov = AccessTools.Method(cm, "ApplyFoV");
                if (applyFov == null) Log.Error("FOV: CameraManager.ApplyFoV not found");
                else Plugin.Harmony.Patch(applyFov, prefix: new HarmonyMethod(typeof(FovFeature), nameof(ApplyFovPrefix)));
                _onFovChange = AccessTools.Method(typeof(ProceduralWeaponAnimation), "OnFovChange");
            }
            catch (Exception ex) { Log.ErrorOnce("fov.patch", ex); }

            try
            {
                _compensated = AccessTools.FieldRefAccess<Player, float>("_ribcageScaleCompensated");
                _calcScale = AccessTools.Method(typeof(Player), "CalculateScaleValueByFov");
                _setScale = AccessTools.Method(typeof(Player), "SetCompensationScale");
                if (_calcScale == null || _setScale == null) Log.Error("FOV: Player hands scale methods not found");
                else Plugin.Harmony.Patch(_calcScale, postfix: new HarmonyMethod(typeof(FovFeature), nameof(ScalePostfix)));
                var shot = AccessTools.Method(typeof(Player.FirearmController), "AdjustShotVectors");
                if (shot == null) Log.Error("FOV: FirearmController.AdjustShotVectors not found");
                else Plugin.Harmony.Patch(shot, postfix: new HarmonyMethod(typeof(FovFeature), nameof(ShotPostfix)));
            }
            catch (Exception ex) { Log.ErrorOnce("fov.viewmodel.patch", ex); }
        }

        public override void ListActive(List<string> into)
        {
            if (_cfg.OverrideFov) into.Add("fov " + Mathf.RoundToInt(_cfg.Fov));
            if (_cfg.OverrideViewmodel) into.Add("viewmodel fov " + Mathf.RoundToInt(_cfg.ViewmodelFov));
        }

        public override void Update()
        {
            Hotkey.Toggle(_cfg.FovKey, ref _cfg.OverrideFov, "Camera FOV");
            UpdateFov();
            UpdateViewmodel();
        }

        // Camera FOV

        private float _fovApplied = -1f;

        private static bool FovActive => _cfg.OverrideFov && GameState.InRaid && !GameState.Panic;
        private static float CameraFov => Mathf.Min(_cfg.Fov, MaxFov);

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
                x = Mathf.Clamp(x + CameraFov - SettingFov(), 20f, MaxFov);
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
            try { if (FovActive) fov = Mathf.Clamp(Mathf.RoundToInt(fov + CameraFov - SettingFov()), 20, (int)MaxFov); }
            catch { }
        }

        private void UpdateFov()
        {
            float want = FovActive ? CameraFov : 0f;
            if (Mathf.Approximately(want, _fovApplied)) return;
            _fovApplied = want;
            if (!GameState.InRaid) return;
            try
            {
                var pwa = GameState.Local?.ProceduralWeaponAnimation;
                if (pwa != null && pwa.IsAiming && _onFovChange != null) _onFovChange.Invoke(pwa, new object[] { Mathf.RoundToInt(SettingFov()) });
                else EFT.CameraControl.CameraManager.Instance?.SetFov(SettingFov(), 0.25f, true);
            }
            catch (Exception ex) { Log.ErrorOnce("fov.camera", ex); }
        }

        // Viewmodel FOV

        private static float _gameFov = -1f;
        private float _scaleApplied = float.NaN;
        private Player _player;

        private static bool ViewmodelActive => _cfg.OverrideViewmodel && GameState.InRaid && !GameState.Panic && !ThirdPersonFeature.Active && !FreeCamFeature.Active;

        private static float ViewmodelScale()
        {
            float cam = FovActive ? CameraFov : SettingFov();
            float vm = Mathf.Min(_cfg.ViewmodelFov, MaxFov);
            float s = Mathf.Tan(vm * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(cam * 0.5f * Mathf.Deg2Rad);
            return Mathf.Clamp(s, 0.05f, 10f);
        }

        private static void ScalePostfix(Player __instance, float fov)
        {
            try
            {
                if (!__instance.IsYourPlayer) return;
                _gameFov = fov;
                if (ViewmodelActive && _compensated != null) _compensated(__instance) = ViewmodelScale();
            }
            catch { }
        }

        private void UpdateViewmodel()
        {
            var me = GameState.InRaid ? GameState.Local : null;
            if (!ReferenceEquals(me, _player)) { _player = me; _scaleApplied = float.NaN; }
            if (me == null || _compensated == null || _calcScale == null || _setScale == null) return;
            try
            {
                if (me.HandsController == null || me.ProceduralWeaponAnimation == null) return;
                float want = ViewmodelActive ? ViewmodelScale() : -1f;
                if (Mathf.Approximately(want, _scaleApplied)) return;
                _scaleApplied = want;
                float before = _compensated(me);
                _calcScale.Invoke(me, new object[] { _gameFov > 0f ? _gameFov : SettingFov() });
                if (Mathf.Approximately(me.RibcageScaleCurrentTarget, before)) _setScale.Invoke(me, new object[] { true });
            }
            catch (Exception ex) { Log.ErrorOnce("fov.viewmodel", ex); }
        }

        private static void ShotPostfix(Player.FirearmController __instance, ref Vector3 position)
        {
            try
            {
                var me = GameState.Local;
                if (me == null || !ReferenceEquals(me.HandsController, __instance)) return;
                float s = me.RibcageScaleCurrent;
                if (s <= 1.001f) return;
                var self = __instance.HandsHierarchy?.Self;
                var fp = __instance.CurrentFireport?.Original;
                if (self == null || fp == null) return;
                Vector3 drawn = fp.position;
                Vector3 local = self.InverseTransformPoint(drawn);
                local.z /= s;
                Vector3 real = self.TransformPoint(local);
                if ((position - drawn).sqrMagnitude < (position - real).sqrMagnitude) position += real - drawn;
            }
            catch { }
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Field of view in raids beyond the game's 50 to 75");
            ui.Toggle("Override camera FOV", ref _cfg.OverrideFov, ref _cfg.FovKey);
            using (ui.Disabled(!_cfg.OverrideFov)) ui.Slider("Camera FOV", ref _cfg.Fov, 50f, 180f, 0, "°");
            ui.Tip("Hands and weapon drawn as if at this FOV");
            ui.Toggle("Override viewmodel FOV", ref _cfg.OverrideViewmodel);
            using (ui.Disabled(!_cfg.OverrideViewmodel)) ui.Slider("Viewmodel FOV", ref _cfg.ViewmodelFov, 30f, 180f, 0, "°");
        }
    }
}
