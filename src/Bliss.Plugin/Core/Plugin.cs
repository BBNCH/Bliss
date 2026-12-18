using System;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;

namespace Bliss.Core
{
    [BepInPlugin(Guid, "Bliss", "0.10.1")]
    [BepInDependency(SptCore, BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency(SptSinglePlayer, BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency(FikaCore, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.bliss.plugin";
        private const string SptCore = "com.SPT.core";
        private const string SptSinglePlayer = "com.SPT.singleplayer";
        private const string FikaCore = "com.fika.core";

        private static readonly string[] SptAssemblies = { "spt-core", "spt-singleplayer", "spt-reflection" };

        private bool _started;
        private string _blocked;

        public static Plugin Instance { get; private set; }
        public static Harmony Harmony { get; private set; }

        private void Awake()
        {
            Instance = this;
            Log.Init(Logger);
            Log.Info($"Bliss starting (phase {Phase.Current}), game {GameVersion()}");

            var loaded = new System.Collections.Generic.HashSet<string>(
                AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name), StringComparer.OrdinalIgnoreCase);
            var missing = SptAssemblies.Where(n => !loaded.Contains(n)).ToArray();
            if (missing.Length > 0)
            {
                Log.Error($"Bliss is for SPT (single-player Tarkov) only and SPT isn't loaded (missing {string.Join(", ", missing)}). Bliss stays off.");
                enabled = false;
                return;
            }

            var fika = FindFika();
            if (fika != null)
            {
                Log.Error($"Fika is installed ({fika}). Bliss is for single-player SPT only and stays off. Remove Fika to use Bliss.");
                _blocked = "Bliss is off: Fika is installed.\n\nBliss is for single-player SPT only and doesn't run alongside co-op.\nRemove Fika to use Bliss.";
                return;
            }

            var pluginDir = Path.GetDirectoryName(Info.Location);
            BlissAssets.Load(pluginDir);
            Profiles.Init(BepInEx.Paths.ConfigPath);

            if (Phase.Current >= 1) Render.Overlay.Init(transform);
            StartCoroutine(Render.CameraOverride.EndOfFrame());

            Harmony = new Harmony(Guid);
            FeatureRegistry.Discover();
            Profiles.Load();

            _started = true;
            Log.Info("Bliss ready");
        }

        private static string GameVersion()
        {
            try
            {
                var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(BepInEx.Paths.ExecutablePath);
                return $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}";
            }
            catch { return "?"; }
        }

        private static string FindFika()
        {
            if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(FikaCore)) return FikaCore;
            try
            {
                foreach (var f in Directory.GetFiles(BepInEx.Paths.PluginPath, "*.dll", SearchOption.AllDirectories))
                    if (Path.GetFileName(f).StartsWith("Fika", StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(f);
            }
            catch (Exception ex) { Log.Warn($"Fika check: couldn't search the plugins folder ({ex.Message})"); }
            try
            {
                var mods = Path.Combine(BepInEx.Paths.GameRootPath, "SPT_Runtime", "user", "mods");
                if (Directory.Exists(mods))
                    foreach (var d in Directory.GetDirectories(mods))
                        if (Path.GetFileName(d).StartsWith("fika", StringComparison.OrdinalIgnoreCase)) return "server mod " + Path.GetFileName(d);
            }
            catch (Exception ex) { Log.Warn($"Fika check: couldn't search the server mods folder ({ex.Message})"); }
            return null;
        }

        private void OnGUI()
        {
            if (_blocked == null) return;
            const float w = 460f, h = 150f;
            var r = new UnityEngine.Rect((UnityEngine.Screen.width - w) / 2f, 40f, w, h);
            UnityEngine.GUI.depth = -1000;
            UnityEngine.GUI.Box(r, "");
            UnityEngine.GUI.Box(r, "");
            var style = new UnityEngine.GUIStyle(UnityEngine.GUI.skin.label)
            { alignment = UnityEngine.TextAnchor.UpperCenter, fontSize = 15, wordWrap = true };
            style.normal.textColor = new UnityEngine.Color(1f, 0.78f, 0.45f);
            UnityEngine.GUI.Label(new UnityEngine.Rect(r.x + 16f, r.y + 14f, w - 32f, h - 60f), _blocked, style);
            if (UnityEngine.GUI.Button(new UnityEngine.Rect(r.x + w / 2f - 50f, r.yMax - 38f, 100f, 26f), "OK"))
                _blocked = null;
        }

        private void Update()
        {
            if (!_started) return;
            long t0 = FeatureRegistry.Stamp();
            Render.GameCamera.Refresh();
            Game.GameState.Refresh();
            FeatureRegistry.AddCoreCost(t0);
            Render.Overlay.EnsureAlive();
            FeatureRegistry.Update();
        }

        private void LateUpdate()
        {
            if (!_started) return;
            Render.Overlay3D.Begin();
            FeatureRegistry.LateUpdate();
            Render.Overlay3D.End();
        }

        private void OnApplicationQuit() { if (_started) Profiles.Save(); }
    }
}
