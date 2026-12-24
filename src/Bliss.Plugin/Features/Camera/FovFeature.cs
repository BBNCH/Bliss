using System;
using System.Collections.Generic;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.CameraControl;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace Bliss.Features.Cameras
{
    [Order(60)]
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

        public override void Init()
        {
            Hooks.Enable(new SetFovPatch());
            Hooks.Enable(new SetFovNowPatch());
            Hooks.Enable(new SettingPatch());
            Hooks.Enable(new HandsPatch());
            Hooks.Enable(new ShotPatch());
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

        private static float Wanted(float x)
        {
            if (!FovActive || (Mathf.Abs(x - ScopeFov) < 0.01f && Scoped())) return x;
            return Mathf.Clamp(x + CameraFov - SettingFov(), 20f, MaxFov);
        }

        private sealed class SetFovPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(CameraManagerRs), nameof(CameraManagerRs.SetFov), new[] { typeof(float), typeof(float), typeof(bool) });

            [PatchPrefix]
            private static void Prefix(ref float x)
            {
                try { x = Wanted(x); }
                catch { }
            }
        }

        private sealed class SetFovNowPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(CameraManagerRs), nameof(CameraManagerRs.SetFov), new[] { typeof(float) });

            [PatchPrefix]
            private static void Prefix(ref float targetFov)
            {
                try { if (Mathf.Abs(targetFov - CameraFov) > 0.01f) targetFov = Wanted(targetFov); }
                catch { }
            }
        }

        private sealed class SettingPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(CameraManagerRs), nameof(CameraManagerRs._SetCamera_b__85_0));

            [PatchPrefix]
            private static void Prefix(ref int value)
            {
                try { if (FovActive) value = Mathf.Clamp(Mathf.RoundToInt(value + CameraFov - SettingFov()), 20, (int)MaxFov); }
                catch { }
            }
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

        private void UpdateFov()
        {
            float want = FovActive ? CameraFov : 0f;
            if (Mathf.Approximately(want, _fovApplied)) return;
            _fovApplied = want;
            if (!GameState.InRaid) return;
            try
            {
                var pwa = GameState.Local?.ProceduralWeaponAnimation;
                if (pwa != null && pwa.IsAiming) pwa.OnFovChange(Mathf.RoundToInt(SettingFov()));
                else CameraManager.Instance?.SetFov(SettingFov(), 0.25f, true);
            }
            catch (Exception ex) { Log.ErrorOnce("fov.camera", ex); }
        }

        // Viewmodel FOV

        private static bool ViewmodelActive => _cfg.OverrideViewmodel && GameState.InRaid && !GameState.Panic && !ThirdPersonFeature.Active && !FreeCamFeature.Active;

        private static float ViewmodelScale()
        {
            float cam = FovActive ? CameraFov : SettingFov();
            float vm = Mathf.Min(_cfg.ViewmodelFov, MaxFov);
            float s = Mathf.Tan(vm * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(cam * 0.5f * Mathf.Deg2Rad);
            return Mathf.Clamp(s, 0.05f, 10f);
        }

        private static bool _handsOurs;

        private sealed class HandsPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(Player), nameof(Player.EnqueueLocalSceneFovPlayer));

            [PatchPostfix]
            private static void Postfix(Player player)
            {
                try
                {
                    if (!Bridge.Same(player, GameState.Local)) return;
                    bool ours = ViewmodelActive;
                    if (!ours && !_handsOurs) return;
                    _handsOurs = ours;
                    if (ours)
                    {
                        float s = ViewmodelScale();
                        player._ribcageScaleCompensated = player.RibcageScaleCurrentTarget = s;
                        player.ProceduralWeaponAnimation.SetFovParams(s);
                    }
                    player.RibcageScaleCurrent = player.RibcageScaleCurrentTarget;
                }
                catch (Exception ex) { Log.ErrorOnce("fov.hands", ex); }
            }
        }

        private sealed class ShotPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.AdjustShotVectors));

            [PatchPostfix]
            private static void Postfix(Player.FirearmController __instance, ref UnityEngine.Vector3 position)
            {
                try
                {
                    var me = GameState.Local;
                    if (me == null || !ReferenceEquals(me.HandsController, __instance)) return;
                    var self = __instance.HandsHierarchy?.Self;
                    var fp = __instance.CurrentFireport?.Original;
                    if (self == null || fp == null) return;
                    float s = self.localScale.z;
                    if (s <= 1.001f) return;
                    Vector3 from = position;
                    Vector3 drawn = fp.position;
                    Vector3 local = self.InverseTransformPoint(drawn);
                    local.z /= s;
                    Vector3 real = self.TransformPoint(local);
                    if ((from - drawn).sqrMagnitude < (from - real).sqrMagnitude) position = from + real - drawn;
                }
                catch (Exception ex) { Log.ErrorOnce("fov.shot", ex); }
            }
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
