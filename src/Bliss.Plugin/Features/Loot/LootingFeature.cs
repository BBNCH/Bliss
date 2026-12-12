using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using HarmonyLib;
using UnityEngine;

namespace Bliss.Features.Loot
{
    [Phase(7)]
    public sealed class LootingFeature : Feature
    {
        public sealed class Config
        {
            public bool InstantSearch;
            public bool InstantExamine;
            public bool LongReach;
            public KeyCode ReachKey = KeyCode.None;
            public float Reach = 3f;
            public bool ThroughWalls;
            public KeyCode WallsKey = KeyCode.None;
            public bool NoInventoryBlur;
            public bool SilentLoot;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "looting";
        public override object Settings => _cfg;
        public override string MenuCard => "Loot";
        public override int MenuOrder => 10;

        private static bool Allowed => GameState.CombatAllowed;

        private static AccessTools.FieldRef<ActiveSearchContentOperation, bool> _instant;
        private static AccessTools.FieldRef<ActiveSearchContentOperation, Profile> _profile;

        // Setup

        public override void Init()
        {
            try
            {
                _instant = AccessTools.FieldRefAccess<ActiveSearchContentOperation, bool>("Instant");
                _profile = AccessTools.FieldRefAccess<ActiveSearchContentOperation, Profile>("_profile");
                int n = 0;
                foreach (var type in new[] { typeof(ActiveSearchContentOperation), typeof(SinglePlayerSearchContentOperation) })
                    foreach (var ctor in AccessTools.GetDeclaredConstructors(type))
                    {
                        if (ctor.IsStatic) continue;
                        Plugin.Harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(LootingFeature), nameof(SearchPostfix)));
                        n++;
                    }
                if (n == 0) Log.Error("Looting: search operation constructors not found");
            }
            catch (Exception ex) { Log.ErrorOnce("looting.patch.search", ex); }

            Patch(typeof(Item), "get_ExamineTime", postfix: nameof(ExamineTimePostfix));
            InitThroughWalls();
            Patch(typeof(InventoryBlur), "OnRenderImage", prefix: nameof(BlurPrefix));
            InitSilentLoot();
        }

        private static void Patch(Type type, string method, string prefix = null, string postfix = null)
        {
            try
            {
                var m = AccessTools.Method(type, method);
                if (m == null) { Log.Error($"Looting: {type.Name}.{method} not found"); return; }
                Plugin.Harmony.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(LootingFeature), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(LootingFeature), postfix) : null);
            }
            catch (Exception ex) { Log.ErrorOnce("looting.patch." + method, ex); }
        }

        // Instant search examine

        private static void SearchPostfix(ActiveSearchContentOperation __instance)
        {
            try
            {
                if (!_cfg.InstantSearch || !Allowed || _instant == null) return;
                var me = GameState.Local;
                if (me == null || !ReferenceEquals(_profile?.Invoke(__instance), me.Profile)) return;
                _instant(__instance) = true;
            }
            catch (Exception ex) { Log.ErrorOnce("looting.search", ex); }
        }

        private static void ExamineTimePostfix(ref float __result)
        {
            if (_cfg.InstantExamine && Allowed) __result = 0f;
        }

        // Loot through walls

        [ThreadStatic] private static bool _myRay;

        private void InitThroughWalls()
        {
            try
            {
                var find = AccessTools.Method(typeof(GameWorld), "FindInteractable");
                if (find == null) { Log.Error("Looting: GameWorld.FindInteractable not found"); return; }
                Plugin.Harmony.Patch(find, transpiler: new HarmonyMethod(typeof(LootingFeature), nameof(WallTranspiler)));
                foreach (var name in new[] { "InteractionRaycast", "ExternalInteraction" })
                {
                    var m = AccessTools.Method(typeof(Player), name);
                    if (m == null) { Log.Warn("Looting: Player." + name + " not found"); continue; }
                    Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(LootingFeature), nameof(RayPrefix)),
                        finalizer: new HarmonyMethod(typeof(LootingFeature), nameof(RayFinalizer)));
                }
            }
            catch (Exception ex) { Log.ErrorOnce("looting.patch.walls", ex); }
        }

        private static void RayPrefix(Player __instance) => _myRay = ReferenceEquals(__instance, GameState.Local);
        private static Exception RayFinalizer(Exception __exception) { _myRay = false; return __exception; }

        private static bool WallGate(Vector3 start, Vector3 end, int mask) =>
            !(_myRay && _cfg.ThroughWalls && GameState.InRaid && Allowed) && Physics.Linecast(start, end, mask);

        private static IEnumerable<CodeInstruction> WallTranspiler(IEnumerable<CodeInstruction> code)
        {
            var linecast = AccessTools.Method(typeof(Physics), "Linecast", new[] { typeof(Vector3), typeof(Vector3), typeof(int) });
            var gate = AccessTools.Method(typeof(LootingFeature), nameof(WallGate));
            int n = 0;
            foreach (var ins in code)
            {
                if (ins.opcode == OpCodes.Call && ins.operand is MethodInfo m && m.Equals(linecast))
                {
                    ins.operand = gate;
                    n++;
                }
                yield return ins;
            }
            if (n == 0) Log.Warn("Looting: the wall check in GameWorld.FindInteractable wasn't found");
        }

        // Silent loot

        [ThreadStatic] private static bool _myContainer;
        private static readonly HashSet<EFT.Interactive.WorldInteractiveObject> _quiet = new HashSet<EFT.Interactive.WorldInteractiveObject>();
        private static GameWorld _quietWorld;

        private static bool SilentNow => _cfg.SilentLoot && GameState.InRaid && Allowed;

        private void InitSilentLoot()
        {
            try
            {
                var start = AccessTools.Method(typeof(MovementContext), "StartInteraction");
                if (start == null) { Log.Error("Looting: MovementContext.StartInteraction not found"); return; }
                Plugin.Harmony.Patch(start,
                    prefix: new HarmonyMethod(typeof(LootingFeature), nameof(StartInteractionPrefix)),
                    finalizer: new HarmonyMethod(typeof(LootingFeature), nameof(StartInteractionFinalizer)),
                    transpiler: new HarmonyMethod(typeof(LootingFeature), nameof(NoiseTranspiler)));
                var sound = AccessTools.Method(typeof(EFT.Interactive.LootableContainer), "PlaySound",
                    new[] { typeof(EFT.Interactive.EDoorState), typeof(float) });
                if (sound != null && sound.DeclaringType != null && sound.DeclaringType != sound.ReflectedType)
                    sound = AccessTools.DeclaredMethod(sound.DeclaringType, "PlaySound", new[] { typeof(EFT.Interactive.EDoorState), typeof(float) }) ?? sound;
                if (sound != null) Plugin.Harmony.Patch(sound, prefix: new HarmonyMethod(typeof(LootingFeature), nameof(ContainerSoundPrefix)));
                else Log.Warn("Looting: LootableContainer.PlaySound not found (container sounds stay)");
            }
            catch (Exception ex) { Log.ErrorOnce("looting.patch.silent", ex); }
        }

        private static void StartInteractionPrefix(MovementContext __instance, EFT.Interactive.WorldInteractiveObject interactive)
        {
            _myContainer = false;
            try
            {
                if (!SilentNow || !(interactive is EFT.Interactive.LootableContainer)) return;
                var me = GameState.Local;
                if (me == null || !ReferenceEquals(__instance, me.MovementContext)) return;
                _myContainer = true;
                if (_quietWorld != GameState.World) { _quiet.Clear(); _quietWorld = GameState.World; }
                _quiet.Add(interactive);
            }
            catch (Exception ex) { Log.ErrorOnce("looting.silent.start", ex); }
        }

        private static Exception StartInteractionFinalizer(Exception __exception) { _myContainer = false; return __exception; }

        private static void NoiseGate(GlobalEventDispatcher dispatcher, IPlayer person, Vector3 position, float power, AISoundType type)
        {
            if (_myContainer && SilentNow) return;
            dispatcher.PlaySound(person, position, power, type);
        }

        private static IEnumerable<CodeInstruction> NoiseTranspiler(IEnumerable<CodeInstruction> code)
        {
            var play = AccessTools.Method(typeof(GlobalEventDispatcher), "PlaySound");
            var gate = AccessTools.Method(typeof(LootingFeature), nameof(NoiseGate));
            int n = 0;
            foreach (var ins in code)
            {
                if ((ins.opcode == OpCodes.Callvirt || ins.opcode == OpCodes.Call) && ins.operand is MethodInfo m && m.Equals(play))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = gate;
                    n++;
                }
                yield return ins;
            }
            if (n == 0) Log.Warn("Looting: the interaction noise in MovementContext.StartInteraction wasn't found");
        }

        private static bool ContainerSoundPrefix(EFT.Interactive.WorldInteractiveObject __instance) =>
            !(SilentNow && _quiet.Contains(__instance));

        // No inventory blur

        private static bool BlurPrefix(RenderTexture source, RenderTexture destination)
        {
            if (!_cfg.NoInventoryBlur) return true;
            try { Graphics.Blit(source, destination); return false; }
            catch { return true; }
        }

        // Long reach

        private float _lootDefault = -1f, _doorDefault = -1f;
        private bool _reachOn;

        private void UpdateReach()
        {
            EFTHardSettings hs = null;
            try { hs = EFTHardSettings.Instance; } catch { }
            if (hs == null) return;
            try
            {
                if (_cfg.LongReach && GameState.InRaid && Allowed)
                {
                    if (!_reachOn)
                    {
                        _lootDefault = hs.LOOT_RAYCAST_DISTANCE;
                        _doorDefault = hs.DOOR_RAYCAST_DISTANCE;
                        _reachOn = true;
                    }
                    float r = Mathf.Clamp(_cfg.Reach, 1f, 10f);
                    hs.LOOT_RAYCAST_DISTANCE = Mathf.Max(r, _lootDefault);
                    hs.DOOR_RAYCAST_DISTANCE = Mathf.Max(r, _doorDefault);
                }
                else if (_reachOn)
                {
                    _reachOn = false;
                    hs.LOOT_RAYCAST_DISTANCE = _lootDefault;
                    hs.DOOR_RAYCAST_DISTANCE = _doorDefault;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("looting.reach", ex); }
        }

        // Frame

        public override void Update()
        {
            if (Hotkey.Down(_cfg.ReachKey))
            {
                _cfg.LongReach = !_cfg.LongReach;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.LongReach ? "Long reach on" : "Long reach off");
            }
            if (Hotkey.Down(_cfg.WallsKey))
            {
                _cfg.ThroughWalls = !_cfg.ThroughWalls;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.ThroughWalls ? "Loot through walls on" : "Loot through walls off");
            }
            UpdateReach();
        }

        public override void ListActive(List<string> into)
        {
            if (_cfg.InstantSearch) into.Add("instant search");
            if (_cfg.InstantExamine) into.Add("instant examine");
            if (_cfg.LongReach) into.Add("reach " + Mathf.RoundToInt(_cfg.Reach) + "m");
            if (_cfg.ThroughWalls) into.Add("loot through walls");
            if (_cfg.NoInventoryBlur) into.Add("no inventory blur");
            if (_cfg.SilentLoot) into.Add("silent loot");
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Containers and bodies show everything at once, no searching");
            ui.Toggle("Instant search", ref _cfg.InstantSearch);
            ui.Tip("Examining an unknown item finishes at once");
            ui.Toggle("Instant examine", ref _cfg.InstantExamine);
            ui.Tip("Pick up loot and open doors from further away");
            ui.Toggle("Long reach", ref _cfg.LongReach, ref _cfg.ReachKey);
            using (ui.Disabled(!_cfg.LongReach)) ui.Slider("Reach", ref _cfg.Reach, 1f, 6f, 1, " m");
            ui.Tip("Pick up loot, search bodies and open doors through walls\n(within reach: pairs well with long reach)");
            ui.Toggle("Loot through walls", ref _cfg.ThroughWalls, ref _cfg.WallsKey);
            ui.Tip("Opening containers makes no noise for bots to hear (and no lid sound)");
            ui.Toggle("Silent loot", ref _cfg.SilentLoot);
            ui.Tip("The inventory screen keeps the raid sharp behind it");
            ui.Toggle("No inventory blur", ref _cfg.NoInventoryBlur);
        }
    }
}
