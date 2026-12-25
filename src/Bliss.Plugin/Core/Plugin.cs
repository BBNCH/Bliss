using System;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace Bliss.Core
{
    using Paths = BepInEx.Paths;

    [BepInPlugin(Guid, "Bliss", "1.0.1")]
    [BepInDependency(SptCore, BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency(SptSinglePlayer, BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency(FikaCore, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BasePlugin
    {
        public const string Guid = "com.bliss.plugin";
        private const string SptCore = "com.sptushonka.core";
        private const string SptSinglePlayer = "com.sptushonka.singleplayer";
        private const string FikaCore = "com.fika.core";

        private static readonly string[] SptAssemblies = { "SPTushonka.Core", "SPTushonka.SinglePlayer", "SPTushonka.Reflection" };

        internal const int GameBuild = 48982;   // SPT 5.0.0

        public static Plugin Instance { get; private set; }

        public override void Load()
        {
            Instance = this;
            Core.Log.Init(Log);
            int build = GameVersion(out string version);
            Core.Log.Info($"Bliss starting, game {version}");

            var loaded = new System.Collections.Generic.HashSet<string>(
                AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name), StringComparer.OrdinalIgnoreCase);
            var missing = SptAssemblies.Where(n => !loaded.Contains(n)).ToArray();
            if (missing.Length > 0)
            {
                Core.Log.Error($"Bliss is for SPT (single-player Tarkov) only and SPT isn't loaded (missing {string.Join(", ", missing)}). Bliss stays off.");
                return;
            }

            var fika = FindFika();
            if (fika != null)
            {
                Core.Log.Error($"Fika is installed ({fika}). Bliss is for single-player SPT only and stays off. Remove Fika to use Bliss.");
                Block("Bliss is off: Fika is installed.\n\nBliss is for single-player SPT only and doesn't run alongside co-op.\nRemove Fika to use Bliss.");
                return;
            }

            if (build != GameBuild)
            {
                Core.Log.Error($"Bliss is made for game build {GameBuild} and this is {version}. Bliss stays off.");
                Block($"Bliss is off: this is a different game version.\n\nBliss is made for game build {GameBuild} and this is {version}.\nGet the Bliss version for this SPT version.");
                return;
            }

            var pluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            BlissAssets.Load(pluginDir);
            Profiles.Init(Paths.ConfigPath);

            var runner = AddComponent<Runner>();
            Render.Overlay.Init(runner.transform);
            FeatureRegistry.Discover();
            SPTushonka.Reflection.Patching.ModulePatch.Summarise("Bliss");
            Profiles.Load();

            runner.Begin();
            Core.Log.Info("Bliss ready");
        }

        private void Block(string why) => AddComponent<Notice>().Text = why;

        private static int GameVersion(out string version)
        {
            try
            {
                var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(Paths.ExecutablePath);
                version = $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}";
                return v.FilePrivatePart;
            }
            catch { version = "unknown"; return -1; }
        }

        private static string FindFika()
        {
            if (IL2CPPChainloader.Instance.Plugins.ContainsKey(FikaCore)) return FikaCore;
            try
            {
                foreach (var f in Directory.GetFiles(Paths.PluginPath, "*.dll", SearchOption.AllDirectories))
                    if (Path.GetFileName(f).StartsWith("Fika", StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(f);
            }
            catch (Exception ex) { Core.Log.Warn($"Fika check: couldn't search the plugins folder ({ex.Message})"); }
            try
            {
                var mods = Path.Combine(Paths.GameRootPath, "SPT_Runtime", "user", "mods");
                if (Directory.Exists(mods))
                    foreach (var d in Directory.GetDirectories(mods))
                        if (Path.GetFileName(d).StartsWith("fika", StringComparison.OrdinalIgnoreCase)) return "server mod " + Path.GetFileName(d);
            }
            catch (Exception ex) { Core.Log.Warn($"Fika check: couldn't search the server mods folder ({ex.Message})"); }
            return null;
        }
    }
}
