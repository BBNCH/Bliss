using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Bliss.Core;
using Bliss.Features.Cameras;
using Bliss.Features.Esp;
using Bliss.Features.Fun.Models;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Fun
{
    [Phase(9)]
    public sealed class ModelFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public string Model = "";
            public bool FirstPerson = true;
            public bool Gear;
            public bool Sway = true;
            public string HandEffect = "";
            public bool RightHand;
            public string Trail = "";
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "custommodel";
        public override object Settings => _cfg;
        public override string MenuCard => "Fun";
        public override int MenuOrder => 25;

        private static string Dir => Path.Combine(Path.GetDirectoryName(typeof(ModelFeature).Assembly.Location) ?? "", "models");

        private string[] _files = Array.Empty<string>();
        private string[] _labels = Array.Empty<string>();
        private Task<GltfModel> _parse;
        private string _parsePath;
        private readonly Stopwatch _loadTime = new Stopwatch();
        private ModelAsset _asset;
        private string _failedPath;
        private string _status = "";

        private readonly BodySwap _swap = new BodySwap();
        private BodyFit _fit;
        private bool _swung;
        private Player _fitFor;
        private bool _swapped, _swappedFp, _swappedSeen;
        private int _refits;
        private float _retryAt, _nextCheck;

        private readonly Dictionary<Renderer, bool> _hidden = new Dictionary<Renderer, bool>();
        private readonly List<Renderer> _scan = new List<Renderer>(256);
        private readonly List<Renderer> _skin = new List<Renderer>();
        private readonly HashSet<Renderer> _skins = new HashSet<Renderer>();
        private readonly List<Renderer> _back = new List<Renderer>();
        private float _nextScan;
        private GameObject _handsWas;

        private ModelPack _pack;
        private EffectTextures _fxTextures;
        private List<ModelPack.Effect> _handList = new List<ModelPack.Effect>(), _feetList = new List<ModelPack.Effect>();
        private string[] _handLabels = Array.Empty<string>(), _feetLabels = Array.Empty<string>();
        private EffectInstance _hand, _feet;
        private ModelPack.Effect _handFx, _feetFx;
        private int _handSide;
        private readonly HashSet<string> _fxFailed = new HashSet<string>();
        private static int _groundMask;

        public override void Init()
        {
            try { Directory.CreateDirectory(Dir); } catch (Exception ex) { Log.ErrorOnce("model.dir", ex); }
            Rescan();
            try
            {
                var apply = AccessTools.Method(typeof(Diz.Skinning.Skin), "ApplySkin");
                var unskin = AccessTools.Method(typeof(Diz.Skinning.Skin), "Unskin");
                if (apply == null || unskin == null) Log.Error("Model: Skin.ApplySkin or Skin.Unskin not found");
                else
                {
                    Plugin.Harmony.Patch(apply, postfix: new HarmonyMethod(typeof(ModelFeature), nameof(ApplySkinPostfix)));
                    Plugin.Harmony.Patch(unskin, prefix: new HarmonyMethod(typeof(ModelFeature), nameof(UnskinPrefix)));
                }
            }
            catch (Exception ex) { Log.ErrorOnce("model.patch", ex); }
        }

        private static void ApplySkinPostfix(Diz.Skinning.Skin __instance)
        {
            if (!BodySwap.Any) return;
            try { BodySwap.Rebound(__instance.SkinnedMeshRenderer); }
            catch (Exception ex) { Log.ErrorOnce("model.rebound", ex); }
        }

        private static void UnskinPrefix(Diz.Skinning.Skin __instance)
        {
            if (!BodySwap.Any) return;
            try { BodySwap.Released(__instance.SkinnedMeshRenderer); }
            catch (Exception ex) { Log.ErrorOnce("model.released", ex); }
        }

        private void Rescan()
        {
            var files = new List<string>();
            try
            {
                if (Directory.Exists(Dir))
                    foreach (var f in Directory.GetFiles(Dir, "*.*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if ((ext == ".glb" || ext == ".gltf") && !Path.GetFileNameWithoutExtension(f).EndsWith("_physics", StringComparison.OrdinalIgnoreCase)) files.Add(f);
                    }
            }
            catch (Exception ex) { Log.ErrorOnce("model.scan", ex); }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            _files = files.ToArray();
            _labels = new string[_files.Length];
            for (int i = 0; i < _files.Length; i++) _labels[i] = Path.GetFileNameWithoutExtension(_files[i]);
            _failedPath = null;
            _wantedFor = null;
        }

        private string _wantedFor, _wanted;
        private float _wantedAt;

        private string Wanted()
        {
            if (string.IsNullOrEmpty(_cfg.Model)) return null;
            if (_cfg.Model != _wantedFor || Time.unscaledTime >= _wantedAt)
            {
                _wantedFor = _cfg.Model;
                _wantedAt = Time.unscaledTime + 2f;
                string full = Path.Combine(Dir, _cfg.Model);
                _wanted = File.Exists(full) ? full : null;
            }
            return _wanted;
        }

        public override void Update()
        {
            Hotkey.Toggle(_cfg.Key, ref _cfg.Enabled, "Custom model");
            string want = _cfg.Enabled ? Wanted() : null;
            if (_cfg.Enabled && want == null && !string.IsNullOrEmpty(_cfg.Model)) _status = "Model file not found";

            if (_asset != null && _asset.Path != want) Unload();
            if (want != null && want != _failedPath) Load(want);
            try { Swap(); }
            catch (Exception ex) { Log.ErrorOnce("model.swap", ex); }
        }

        private void Load(string want)
        {
            if (_asset == null && _parse == null)
            {
                _parsePath = want;
                _status = "Loading " + Path.GetFileNameWithoutExtension(want);
                _loadTime.Restart();
                _parse = Task.Run(() => GltfModel.Load(want));
                return;
            }
            if (_parse != null && _parse.IsCompleted)
            {
                var task = _parse;
                _parse = null;
                if (_parsePath != want) return;
                if (task.IsFaulted)
                {
                    var ex = task.Exception?.GetBaseException();
                    Fail(want, ex?.Message ?? "unknown error");
                    return;
                }
                _asset = new ModelAsset(task.Result, want);
                LoadPack(want);
                if (_pack != null) _asset.Glow = _pack.Glow;
            }
            if (_asset != null && !_asset.Ready)
            {
                _asset.Step();
                if (_asset.Error != null) { string p = _asset.Path, why = _asset.Error; Unload(); Fail(p, why); }
                else if (_asset.Ready)
                {
                    _loadTime.Stop();
                    _status = Path.GetFileNameWithoutExtension(want) + " loaded";
                    Log.Detail($"Model {Path.GetFileName(want)} built in {_loadTime.ElapsedMilliseconds} ms ({_asset.Drawn.Count} meshes)");
                }
            }
        }

        private void Fail(string path, string why)
        {
            _failedPath = path;
            _status = "Couldn't load: " + why;
            Log.Warn($"Model {Path.GetFileName(path)} failed: {why}");
        }

        private void Unload()
        {
            Unswap();
            _fit?.Dispose();
            _fit = null;
            _fitFor = null;
            _asset?.Dispose();
            _asset = null;
            _fxTextures?.Dispose();
            _fxTextures = null;
            _pack = null;
            _handList.Clear();
            _feetList.Clear();
            _handLabels = _feetLabels = Array.Empty<string>();
            _fxFailed.Clear();
        }

        private void LoadPack(string path)
        {
            try { _pack = ModelPack.Load(path); }
            catch (Exception ex) { _pack = null; Log.Warn($"Model {Path.GetFileName(path)}: bliss.json unreadable: {ex.Message}"); }
            if (_pack == null) return;
            _handList = _pack.Shown("hand");
            _feetList = _pack.Shown("feet");
            _handLabels = Labels(_handList);
            _feetLabels = Labels(_feetList);
        }

        private static string[] Labels(List<ModelPack.Effect> list)
        {
            var labels = new string[list.Count + 1];
            labels[0] = "None";
            for (int i = 0; i < list.Count; i++) labels[i + 1] = list[i].Label;
            return labels;
        }

        private void Swap()
        {
            var me = GameState.Local;
            bool on = _cfg.Enabled && !GameState.Panic && GameState.InRaid && me != null && _asset != null && _asset.Ready;
            if (!on || me != _fitFor)
            {
                Unswap();
                _fit?.Dispose();
                _fit = null;
                _fitFor = on ? me : null;
                _refits = 0;
                _retryAt = 0f;
                if (!on) return;
            }
            var body = me.PlayerBody;
            if (body == null || body.BodySkins == null) return;

            if (_fit == null)
            {
                if (Time.unscaledTime < _retryAt) return;
                _retryAt = Time.unscaledTime + 3f;
                if (!Fit(body)) return;
            }

            bool seen = OwnBody.Showing;
            if (!_swapped || _swappedFp != _cfg.FirstPerson || _swappedSeen != seen)
            {
                Unswap();
                ChamsFeature.Release(me);
                _swap.Apply(body, _fit, _cfg.FirstPerson, seen);
                _swapped = true;
                _swappedFp = _cfg.FirstPerson;
                _swappedSeen = seen;
                _nextCheck = Time.unscaledTime + 0.5f;
            }
            else if (Time.unscaledTime >= _nextCheck)
            {
                _nextCheck = Time.unscaledTime + 0.5f;
                if (!_swap.Intact(body, _fit, _swappedFp, _swappedSeen))
                {
                    Unswap();
                    _fit.Dispose();
                    _fit = null;
                    if (++_refits > 5)
                    {
                        _retryAt = float.MaxValue;
                        _status = "The game keeps putting your body back";
                        Log.Warn("Model: the game keeps replacing your body renderers, model left off");
                    }
                    else { _retryAt = 0f; Log.Detail("Model: the game replaced part of your body, fitting again"); }
                    return;
                }
            }
            Gear(me, body);
            Effects(me);
        }

        private void Effects(Player me)
        {
            if (_pack == null || _fit == null) { ClearEffects(); return; }
            bool alive = me.HealthController == null || me.HealthController.IsAlive;
            int side = _cfg.RightHand ? 1 : 0;
            var hand = _pack.Find(_cfg.HandEffect, "hand");
            if (_hand != null && (hand != _handFx || side != _handSide || _hand.Root == null)) { _hand.Dispose(); _hand = null; }
            if (_hand == null && hand != null && _fit.HandBone[side] != null && !_fxFailed.Contains(hand.Id))
            {
                _hand = Spawn(hand);
                _handFx = hand;
                _handSide = side;
                if (_hand != null) _hand.Root.transform.SetParent(_fit.HandBone[side], false);
            }
            if (_hand != null) _hand.Emitting = alive;

            var feet = _pack.Find(_cfg.Trail, "feet");
            if (_feet != null && (feet != _feetFx || _feet.Root == null)) { _feet.Dispose(); _feet = null; }
            if (_feet == null && feet != null && !_fxFailed.Contains(feet.Id))
            {
                _feet = Spawn(feet);
                _feetFx = feet;
            }
            if (_feet != null && !alive) _feet.Emitting = false;
        }

        private EffectInstance Spawn(ModelPack.Effect fx)
        {
            if (_fxTextures == null) _fxTextures = new EffectTextures(Path.Combine(_pack.EffectsDir, "textures"));
            var watch = Stopwatch.StartNew();
            var made = EffectBuilder.Build(_pack, fx, _fxTextures);
            if (made == null) { _fxFailed.Add(fx.Id); _status = "Couldn't build the effect " + fx.Label; return null; }
            Log.Detail($"Model effect {fx.Label} built in {watch.ElapsedMilliseconds} ms ({made.Systems.Count} particle systems)");
            return made;
        }

        public override void LateUpdate()
        {
            if (_fit?.Sway != null && _swapped) Swing(_fit.Sway);
            if (_hand != null || _feet != null) Follow();
        }

        private void Swing(Sway sway)
        {
            if (_cfg.Sway) { sway.Tick(Time.deltaTime); _swung = true; }
            else if (_swung) { sway.Rest(); _swung = false; }
        }

        private void Follow()
        {
            if (_hand != null && _hand.Root != null && _fit != null)
            {
                var bone = _fit.HandBone[_handSide];
                if (bone != null)
                {
                    var t = _hand.Root.transform;
                    t.SetPositionAndRotation(bone.TransformPoint(_fit.HandPoint[_handSide]) + _handFx.Offset, Quaternion.identity);
                    var lossy = bone.lossyScale;
                    if (Mathf.Abs(lossy.x - 1f) > 0.01f || Mathf.Abs(lossy.y - 1f) > 0.01f || Mathf.Abs(lossy.z - 1f) > 0.01f)
                        t.localScale = new Vector3(1f / Mathf.Max(lossy.x, 1e-3f), 1f / Mathf.Max(lossy.y, 1e-3f), 1f / Mathf.Max(lossy.z, 1e-3f));
                }
            }
            var me = GameState.Local;
            if (_feet != null && _feet.Root != null && me != null)
            {
                if (_groundMask == 0) _groundMask = LayerMask.GetMask("LowPolyCollider", "HighPolyCollider", "Terrain");
                Vector3 p = me.Position;
                bool ground = Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out var hit, 0.6f, _groundMask, QueryTriggerInteraction.Ignore);
                _feet.Root.transform.SetPositionAndRotation((ground ? hit.point : p) + _feetFx.Offset, Quaternion.identity);
                _feet.Emitting = ground && (me.HealthController == null || me.HealthController.IsAlive);
            }
        }

        private void ClearEffects()
        {
            _hand?.Dispose();
            _hand = null;
            _feet?.Dispose();
            _feet = null;
            _handFx = _feetFx = null;
        }

        private bool Fit(PlayerBody body)
        {
            var bones = body.SkeletonRootJoint?.Bones;
            var main = new List<SkinnedMeshRenderer>();
            var hands = new List<SkinnedMeshRenderer>();
            var slots = new List<string>();
            foreach (var kv in body.BodySkins)
            {
                if (kv.Value == null) continue;
                slots.Add(kv.Key.ToString());
                (kv.Key == EBodyModelPart.Hands ? hands : main).AddRange(kv.Value.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            }
            string error = "player skeleton not ready";
            var watch = Stopwatch.StartNew();
            _fit = bones == null || main.Count == 0 ? null : BodyFit.Build(_asset, bones, main, hands, out error, _pack?.Size ?? 1f);
            string name = Path.GetFileNameWithoutExtension(_asset.Path);
            if (_fit == null)
            {
                string status = "Couldn't fit the model: " + error;
                if (status != _status) Log.Warn("Model fit failed: " + error);
                _status = status;
                return false;
            }
            _status = $"{name}: {_fit.Mapped} bones matched";
            Log.Detail($"Model {name} fitted in {watch.ElapsedMilliseconds} ms to {string.Join(", ", slots)}: {_fit.Describe()}; {_fit.Note}");
            Log.Detail("Model bones: " + _fit.ModelMap);
            Log.Detail("Player bones: " + _fit.EftMap);
            return true;
        }

        private void Unswap()
        {
            ClearEffects();
            _swapped = false;
            if (_swap.Count > 0)
            {
                if (_fitFor != null) ChamsFeature.Release(_fitFor);
                _swap.Restore();
            }
            ShowGear();
        }

        private void Gear(Player me, PlayerBody body)
        {
            if (_cfg.Gear) { ShowGear(); return; }
            var hands = me.HandsController?.ControllerGameObject;
            if (Time.unscaledTime >= _nextScan || hands != _handsWas)
            {
                _nextScan = Time.unscaledTime + 0.5f;
                _handsWas = hands;
                var handsT = hands != null ? hands.transform : null;
                _skins.Clear();
                foreach (var skin in body.BodySkins.Values)
                    if (skin != null) { skin.GetComponentsInChildren(true, _skin); _skins.UnionWith(_skin); }
                _scan.Clear();
                body.GetRenderersNonAlloc(_scan);
                foreach (var r in _scan)
                {
                    if (r == null || r is ParticleSystemRenderer || _skins.Contains(r) || (handsT != null && r.transform.IsChildOf(handsT))) continue;
                    if (!_hidden.ContainsKey(r)) _hidden[r] = r.forceRenderingOff;
                }
                _back.Clear();
                foreach (var r in _hidden.Keys) if (r == null || (handsT != null && r.transform.IsChildOf(handsT))) _back.Add(r);
                foreach (var r in _back)
                {
                    if (r != null) r.forceRenderingOff = _hidden[r];
                    _hidden.Remove(r);
                }
            }
            foreach (var r in _hidden.Keys) if (r != null && !r.forceRenderingOff) r.forceRenderingOff = true;
        }

        private void ShowGear()
        {
            if (_hidden.Count == 0) return;
            foreach (var kv in _hidden)
                if (kv.Key != null)
                {
                    try { kv.Key.forceRenderingOff = kv.Value; }
                    catch (Exception ex) { Log.ErrorOnce("model.unhide", ex); }
                }
            _hidden.Clear();
            _handsWas = null;
            _nextScan = 0f;
        }

        public override void ListActive(List<string> into) { if (_cfg.Enabled) into.Add("custom model"); }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Swaps your character for a .glb model from the models folder");
            ui.Toggle("Custom model", ref _cfg.Enabled, ref _cfg.Key);
            using (ui.Disabled(!_cfg.Enabled))
            {
                if (_files.Length == 0) ui.Label("No models in BepInEx/plugins/Bliss/models");
                else
                {
                    int index = -1;
                    for (int i = 0; i < _files.Length; i++)
                        if (string.Equals(Relative(_files[i]), _cfg.Model, StringComparison.OrdinalIgnoreCase)) index = i;
                    int pick = Math.Max(0, index);
                    if (ui.Dropdown("Model", ref pick, _labels) || index < 0)
                    {
                        _cfg.Model = Relative(_files[pick]);
                        _failedPath = null;
                        MenuSystem.MarkDirty();
                    }
                }
                if (ui.Button("Rescan models")) Rescan();
                if (ui.Button("Open models folder"))
                {
                    try { Directory.CreateDirectory(Dir); Application.OpenURL(new Uri(Dir).AbsoluteUri); }
                    catch (Exception ex) { Log.ErrorOnce("model.open", ex); }
                }
                ui.Tip("The model's arms and legs in first person");
                ui.Toggle("Show in first person", ref _cfg.FirstPerson);
                ui.Tip("Your helmet, armor and backpack on the model");
                ui.Toggle("Show gear", ref _cfg.Gear);
                if (_asset != null && _asset.Sways)
                {
                    ui.Tip("Hair, ribbons and skirts swing as you move");
                    ui.Toggle("Hair and cloth sway", ref _cfg.Sway);
                }
                if (_handList.Count > 0)
                {
                    int pick = 0;
                    for (int i = 0; i < _handList.Count; i++)
                        if (string.Equals(_handList[i].Id, _cfg.HandEffect, StringComparison.OrdinalIgnoreCase)) pick = i + 1;
                    ui.Tip("A particle effect from the model held in your hand");
                    if (ui.Dropdown("Hand effect", ref pick, _handLabels))
                    {
                        _cfg.HandEffect = pick == 0 ? "" : _handList[pick - 1].Id;
                        _fxFailed.Clear();
                        MenuSystem.MarkDirty();
                    }
                    if (pick > 0)
                    {
                        ui.Tip("Off: left hand");
                        ui.Toggle("Effect on right hand", ref _cfg.RightHand);
                    }
                }
                if (_feetList.Count == 1)
                {
                    bool on = string.Equals(_feetList[0].Id, _cfg.Trail, StringComparison.OrdinalIgnoreCase);
                    ui.Tip(_feetList[0].Label + " around your feet");
                    if (ui.Toggle("Trail", ref on))
                    {
                        _cfg.Trail = on ? _feetList[0].Id : "";
                        _fxFailed.Clear();
                        MenuSystem.MarkDirty();
                    }
                }
                else if (_feetList.Count > 1)
                {
                    int pick = 0;
                    for (int i = 0; i < _feetList.Count; i++)
                        if (string.Equals(_feetList[i].Id, _cfg.Trail, StringComparison.OrdinalIgnoreCase)) pick = i + 1;
                    ui.Tip("The model's effect around your feet");
                    if (ui.Dropdown("Trail", ref pick, _feetLabels))
                    {
                        _cfg.Trail = pick == 0 ? "" : _feetList[pick - 1].Id;
                        _fxFailed.Clear();
                        MenuSystem.MarkDirty();
                    }
                }
                if (_status.Length > 0) ui.Label(_status);
            }
        }

        private static string Relative(string full)
        {
            string dir = Dir.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) ? full.Substring(dir.Length) : Path.GetFileName(full);
        }
    }
}
