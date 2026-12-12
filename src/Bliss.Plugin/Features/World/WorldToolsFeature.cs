using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Interactive;
using EFT.Weather;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.World
{
    [Phase(8)]
    public sealed class WorldToolsFeature : Feature
    {
        public sealed class Config
        {
            public bool Fullbright;
            public KeyCode FullbrightKey = KeyCode.None;
            public float Brightness = 50f;
            public float Ambient = 0f;

            public bool TimeLock;
            public KeyCode TimeKey = KeyCode.None;
            public float Hour = 12f;
            public bool NoRain;
            public bool NoFog;
            public bool ClearSky;

            public bool UnlockDoors;
            public bool AutoOpen;
            public KeyCode DoorsKey = KeyCode.None;
            public float DoorRange = 2.5f;

            public bool Stationary;
            public float StationarySpeed = 1.6f;

            public bool NoAfk;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "worldtools";
        public override object Settings => _cfg;
        public override string MenuCard => "World";
        public override int MenuOrder => 10;

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;

        public override void ListActive(List<string> into)
        {
            if (_cfg.Fullbright) into.Add("fullbright");
            if (_cfg.UnlockDoors) into.Add("unlock doors");
            if (_cfg.AutoOpen) into.Add("auto open doors");
            if (_cfg.Stationary) into.Add("unmount stationary");
            if (_cfg.NoAfk) into.Add("anti-afk");
        }

        // Setup

        private static Vector2 _fullYaw = new Vector2(-360f, 360f), _standPitch = new Vector2(-70f, 70f);

        public override void Init()
        {
            try
            {
                var consts = AccessTools.Inner(typeof(Player), "Constants");
                if (consts != null)
                {
                    if (AccessTools.Field(consts, "FULL_YAW_RANGE")?.GetValue(null) is Vector2 y) _fullYaw = y;
                    if (AccessTools.Field(consts, "STAND_POSE_ROTATION_PITCH_RANGE")?.GetValue(null) is Vector2 p) _standPitch = p;
                }
            }
            catch { }

            Patch(typeof(StationaryPlayerState), "Enter", postfix: nameof(StationaryEnterPostfix));
            Patch(typeof(StationaryPlayerState), "ManualAnimatorMoveUpdate", postfix: nameof(StationaryMovePostfix));
            Patch(typeof(StationaryPlayerState), "Exit", postfix: nameof(StationaryExitPostfix));
            Patch(typeof(AFKMonitor), "TryQuitApplication", prefix: nameof(AfkPrefix));
            Patch(typeof(AFKMonitor), "QuitApplication", prefix: nameof(AfkPrefix));
        }

        private static void Patch(Type type, string method, string prefix = null, string postfix = null)
        {
            try
            {
                var m = AccessTools.Method(type, method);
                if (m == null) { Log.Error($"World tools: {type.Name}.{method} not found"); return; }
                Plugin.Harmony.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(WorldToolsFeature), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(WorldToolsFeature), postfix) : null);
            }
            catch (Exception ex) { Log.ErrorOnce("worldtools.patch." + method, ex); }
        }

        // Frame

        private GameWorld _world;

        public override void Update()
        {
            if (Hotkey.Down(_cfg.FullbrightKey)) Flip(ref _cfg.Fullbright, "Fullbright");
            if (Hotkey.Down(_cfg.DoorsKey))
            {
                bool on = !(_cfg.UnlockDoors || _cfg.AutoOpen);
                _cfg.UnlockDoors = _cfg.AutoOpen = on;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(on ? "Door tools on" : "Door tools off");
            }

            if (GameState.World != _world) { ResetRaid(); _world = GameState.World; }
            UpdateDoors();
            UpdateSwitches();
        }

        public override void LateUpdate()
        {
            UpdateFullbright();
        }

        private static void Flip(ref bool value, string name)
        {
            value = !value;
            MenuSystem.MarkDirty();
            MenuSystem.Toast(value ? name + " on" : name + " off");
        }

        private void ResetRaid()
        {
            LightOff();
            AmbientOff();
            _doors.Clear(); _switches.Clear(); _opened.Clear(); _brokenSwitches.Clear();
            _objectsFound = false; _nextObjects = 0f;
            _switchUntil = 0f;
            Drop();
        }

        // Fullbright

        private const float FullIntensity = 0.6f;
        private Light _light;
        private TOD_Sky _ambientSky;
        private float _dayAmbient, _nightAmbient;

        private void UpdateFullbright()
        {
            var cam = GameCamera.Current;
            bool want = _cfg.Fullbright && Allowed && cam != null;
            try
            {
                if (!want) { LightOff(); AmbientOff(); return; }
                if (_light == null)
                {
                    var go = new GameObject("Bliss.Fullbright");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _light = go.AddComponent<Light>();
                    _light.type = LightType.Directional;
                    _light.shadows = LightShadows.None;
                    _light.color = new Color(1f, 0.97f, 0.92f);
                    _light.renderMode = LightRenderMode.ForcePixel;
                }
                _light.intensity = Mathf.Clamp(_cfg.Brightness, 0f, 100f) / 100f * FullIntensity;
                _light.transform.rotation = GameCamera.FillLightRotation(cam);

                if (_cfg.Ambient > 0.5f) AmbientOn();
                else AmbientOff();
            }
            catch (Exception ex) { Log.ErrorOnce("worldtools.fullbright", ex); LightOff(); }
        }

        private void LightOff()
        {
            if (_light != null) UnityEngine.Object.Destroy(_light.gameObject);
            _light = null;
        }

        private void AmbientOn()
        {
            var sky = Sky();
            if (sky == null || sky.Day == null || sky.Night == null) return;
            if (_ambientSky != sky)
            {
                AmbientOff();
                _ambientSky = sky;
                _dayAmbient = sky.Day.AmbientMultiplier;
                _nightAmbient = sky.Night.AmbientMultiplier;
            }
            float k = 1f + Mathf.Clamp(_cfg.Ambient, 0f, 100f) / 100f * 4f;
            sky.Day.AmbientMultiplier = _dayAmbient * k;
            sky.Night.AmbientMultiplier = Mathf.Max(_nightAmbient, 0.2f) * k;
        }

        private void AmbientOff()
        {
            if (_ambientSky == null) return;
            try
            {
                if (_ambientSky.Day != null) _ambientSky.Day.AmbientMultiplier = _dayAmbient;
                if (_ambientSky.Night != null) _ambientSky.Night.AmbientMultiplier = _nightAmbient;
            }
            catch { }
            _ambientSky = null;
        }

        private static TOD_Sky Sky()
        {
            try { return MonoBehaviourSingleton<TOD_Sky>.Instantiated ? MonoBehaviourSingleton<TOD_Sky>.Instance : null; }
            catch { return null; }
        }

        // Doors and switches

        private readonly List<Door> _doors = new List<Door>(256);
        private readonly List<Switch> _switches = new List<Switch>(32);
        private readonly HashSet<Switch> _brokenSwitches = new HashSet<Switch>();
        private readonly Dictionary<WorldInteractiveObject, float> _opened = new Dictionary<WorldInteractiveObject, float>();
        private bool _objectsFound;
        private float _nextObjects, _nextDoors, _switchUntil, _nextSwitch;
        private int _switched;

        private void FindObjects()
        {
            _doors.Clear();
            _switches.Clear();
            var scenes = LocationScene.LoadedScenes;
            if (scenes == null) return;
            foreach (var scene in scenes)
            {
                if (scene == null || scene.WorldInteractiveObjects == null) continue;
                foreach (var o in scene.WorldInteractiveObjects)
                {
                    if (o is Door d && d != null) _doors.Add(d);
                    else if (o is Switch s && s != null) _switches.Add(s);
                }
            }
            if (_doors.Count > 0 || _switches.Count > 0)
            {
                _objectsFound = true;
                Log.Info($"World tools: {_doors.Count} doors, {_switches.Count} switches");
            }
        }

        private bool EnsureObjects()
        {
            if (_objectsFound) return true;
            float now = Time.unscaledTime;
            if (now < _nextObjects) return false;
            _nextObjects = now + 5f;
            try { FindObjects(); } catch (Exception ex) { Log.ErrorOnce("worldtools.objects", ex); }
            return _objectsFound;
        }

        private void UpdateDoors()
        {
            if (!(_cfg.UnlockDoors || _cfg.AutoOpen) || !Allowed) return;
            float now = Time.unscaledTime;
            if (now < _nextDoors) return;
            _nextDoors = now + 0.2f;
            var me = GameState.Local;
            var cam = GameCamera.Current;
            if (me == null || cam == null || !EnsureObjects()) return;
            try
            {
                Vector3 pos = me.Position;
                Vector3 look = cam.transform.forward; look.y = 0f; look.Normalize();
                float range = Mathf.Clamp(_cfg.DoorRange, 1f, 6f);
                foreach (var d in _doors)
                {
                    if (d == null || !d.enabled || !d.gameObject.activeInHierarchy) continue;
                    if ((d.transform.position - pos).sqrMagnitude > 64f) continue;
                    if (_opened.TryGetValue(d, out var until) && now < until) continue;

                    Vector3 at = d.GetInteractionPosition(pos);
                    Vector3 to = at - pos; to.y = 0f;
                    if (to.magnitude > range) continue;
                    if (to.magnitude > 0.6f && Vector3.Dot(to.normalized, look) < 0.2f) continue;

                    var state = d.DoorState;
                    if (state == EDoorState.Locked && _cfg.UnlockDoors && Unlockable(d))
                    {
                        d.Unlock();
                        _opened[d] = now + 3f;
                    }
                    else if (state == EDoorState.Shut && _cfg.AutoOpen)
                    {
                        d.Interact(new InteractionResult(EInteractionType.Open));
                        _opened[d] = now + 10f;
                    }
                }
            }
            catch (Exception ex) { Log.ErrorOnce("worldtools.doors", ex); }
        }

        private static bool Unlockable(Door d) => !string.IsNullOrEmpty(d.KeyId) || d.CanBeBreached || d is KeycardDoor;

        private void StartSwitches()
        {
            if (!Allowed) { MenuSystem.Toast("Not in a raid (or other players present)"); return; }
            _switched = 0;
            _switchUntil = Time.unscaledTime + 20f;
            _nextSwitch = 0f;
            MenuSystem.Toast("Turning on switches...");
        }

        private void UpdateSwitches()
        {
            float now = Time.unscaledTime;
            if (now >= _switchUntil || now < _nextSwitch) return;
            _nextSwitch = now + 1f;
            if (!Allowed) { _switchUntil = 0f; return; }
            if (!EnsureObjects()) return;
            try
            {
                int turned = 0;
                foreach (var s in _switches)
                {
                    if (s == null || !s.gameObject.activeInHierarchy) continue;
                    if (s.DoorState != EDoorState.Shut) continue;
                    if (_brokenSwitches.Contains(s)) continue;
                    try
                    {
                        s.Interact(new InteractionResult(EInteractionType.Open));
                        turned++;
                    }
                    catch (Exception ex)
                    {
                        _brokenSwitches.Add(s);
                        Log.Info($"World tools: switch '{s.name}' can't be turned on ({ex.GetType().Name} in the game); skipped");
                    }
                }
                _switched += turned;
                if (turned > 0) Log.Info($"World tools: turned on {turned} switches");
                if (now + 1f >= _switchUntil) MenuSystem.Toast(_switched > 0 ? "Switches: " + _switched + " turned on" : "No switches left to turn on");
            }
            catch (Exception ex) { Log.ErrorOnce("worldtools.switches", ex); _switchUntil = 0f; }
        }

        // Stationary weapons

        private static bool MyStationary(MovementState state) =>
            _cfg.Stationary && Allowed && state != null && ReferenceEquals(state.MovementContext, GameState.Local?.MovementContext);

        private static void StationaryEnterPostfix(StationaryPlayerState __instance)
        {
            try
            {
                if (!MyStationary(__instance)) return;
                __instance.MovementContext.SetRotationLimit(_fullYaw, _standPitch);
            }
            catch (Exception ex) { Log.ErrorOnce("worldtools.stationary.enter", ex); }
        }

        private static StationaryPlayerState _carryState;
        private static StationaryWeapon _carryGun;
        private static Vector3 _hingeOffset;
        private static float _carryYaw0;
        private static Quaternion _gunRot0;
        private static readonly List<Collider> _gunColliders = new List<Collider>();
        private static readonly List<Collider> _colliderScan = new List<Collider>();

        private static void StationaryMovePostfix(StationaryPlayerState __instance, float deltaTime)
        {
            try
            {
                if (!MyStationary(__instance) || __instance.Stage != StationaryPlayerState.EStationaryStage.Main) return;
                var me = GameState.Local;
                var mc = __instance.MovementContext;
                var gun = mc.StationaryWeapon;
                if (me == null || gun == null || gun.Hinge == null) return;
                if (!ReferenceEquals(_carryState, __instance) || _carryGun != gun) Pick(__instance, gun, me, mc);

                if (!MenuSystem.IsOpen)
                {
                    Vector2 dir = Vector2.zero;
                    if (Input.GetKey(KeyCode.W)) dir.y += 1f;
                    if (Input.GetKey(KeyCode.S)) dir.y -= 1f;
                    if (Input.GetKey(KeyCode.D)) dir.x += 1f;
                    if (Input.GetKey(KeyCode.A)) dir.x -= 1f;
                    if (dir != Vector2.zero)
                    {
                        var look = Quaternion.Euler(0f, mc.Rotation.x, 0f);
                        Vector3 move = (look * new Vector3(dir.x, 0f, dir.y)).normalized * Mathf.Clamp(_cfg.StationarySpeed, 0.5f, 4f) * deltaTime;
                        move.y = -2f * deltaTime;
                        mc.DirectApplyMotion(move, deltaTime);
                    }
                }

                var turn = Quaternion.Euler(0f, Mathf.DeltaAngle(_carryYaw0, mc.Rotation.x), 0f);
                var root = gun.transform;
                root.rotation = turn * _gunRot0;
                root.position += me.Position + turn * _hingeOffset - gun.Hinge.position;
            }
            catch (Exception ex) { Log.ErrorOnce("worldtools.stationary.move", ex); }
        }

        private static void Pick(StationaryPlayerState state, StationaryWeapon gun, Player me, MovementContext mc)
        {
            Drop();
            _carryState = state;
            _carryGun = gun;
            _hingeOffset = gun.Hinge.position - me.Position;
            _carryYaw0 = mc.Rotation.x;
            _gunRot0 = gun.transform.rotation;
            gun.GetComponentsInChildren(false, _colliderScan);
            foreach (var c in _colliderScan)
                if (c != null && c.enabled && !c.isTrigger) { c.enabled = false; _gunColliders.Add(c); }
            Log.Info($"World tools: carrying '{gun.name}' ({_gunColliders.Count} colliders off)");
        }

        private static void Drop()
        {
            foreach (var c in _gunColliders) if (c != null) c.enabled = true;
            _gunColliders.Clear();
            _carryState = null;
            _carryGun = null;
        }

        private static void StationaryExitPostfix(StationaryPlayerState __instance)
        {
            if (ReferenceEquals(_carryState, __instance)) Drop();
        }

        // AFK timer

        private static bool AfkPrefix()
        {
            if (!_cfg.NoAfk) return true;
            Log.Info("World tools: AFK quit skipped");
            return false;
        }

        internal static bool TakeLegacy(out bool timeLock, out KeyCode timeKey, out float hour, out bool noRain, out bool noFog, out bool clearSky)
        {
            timeLock = _cfg.TimeLock; timeKey = _cfg.TimeKey; hour = _cfg.Hour;
            noRain = _cfg.NoRain; noFog = _cfg.NoFog; clearSky = _cfg.ClearSky;
            bool any = timeLock || timeKey != KeyCode.None || Mathf.Abs(hour - 12f) > 0.01f || noRain || noFog || clearSky;
            _cfg.TimeLock = false; _cfg.TimeKey = KeyCode.None; _cfg.Hour = 12f;
            _cfg.NoRain = _cfg.NoFog = _cfg.ClearSky = false;
            return any;
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Lights up whatever you look at, day or night, indoors or out");
            ui.Toggle("Fullbright", ref _cfg.Fullbright, ref _cfg.FullbrightKey);
            using (ui.Disabled(!_cfg.Fullbright))
            {
                ui.Slider("Brightness", ref _cfg.Brightness, 10f, 100f, 0, "%");
                ui.Tip("Raises the sky's ambient light as well (night maps)");
                ui.Slider("Ambient boost", ref _cfg.Ambient, 0f, 100f, 0, "%");
            }

            ui.Separator();
            ui.Tip("Locked doors (keys and keycards) unlock as you walk up to them");
            ui.Toggle("Unlock doors", ref _cfg.UnlockDoors, ref _cfg.DoorsKey);
            ui.Tip("Closed doors open as you walk up to them");
            ui.Toggle("Auto open doors", ref _cfg.AutoOpen);
            using (ui.Disabled(!_cfg.UnlockDoors && !_cfg.AutoOpen)) ui.Slider("Door range", ref _cfg.DoorRange, 1f, 5f, 1, " m");
            ui.Tip("Turns on every switch on the map: power, exfil and alarm switches");
            if (ui.Button("Enable switches")) StartSwitches();

            ui.Separator();
            ui.Tip("On a mounted gun: turn all the way around and walk with WASD,\nthe gun and its tripod come along");
            ui.Toggle("Unmount stationary weapons", ref _cfg.Stationary);
            using (ui.Disabled(!_cfg.Stationary)) ui.Slider("Walk speed", ref _cfg.StationarySpeed, 0.5f, 4f, 1, " m/s");
            ui.Tip("The menus stop quitting the game after a while without input");
            ui.Toggle("Disable AFK timer", ref _cfg.NoAfk);
        }
    }
}
