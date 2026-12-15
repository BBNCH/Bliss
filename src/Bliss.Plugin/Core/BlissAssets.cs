using System.IO;
using UnityEngine;

namespace Bliss.Core
{
    public static class BlissAssets
    {
        public const string BundleName = "bliss.bundle";

        public static AssetBundle Bundle { get; private set; }
        public static bool Loaded => Bundle != null;

        internal static void Load(string pluginDir)
        {
            var path = Path.Combine(pluginDir, BundleName);
            if (!File.Exists(path))
            {
                Log.Warn($"{BundleName} not found in {pluginDir}. Visuals that need it will stay off until it's built.");
                return;
            }

            Bundle = AssetBundle.LoadFromFile(path);
            if (Bundle == null)
            {
                Log.Error($"{BundleName} failed to load. Was it built with Unity 2022.3.43f1?");
                return;
            }
            Log.Detail($"Loaded {BundleName}: {string.Join(", ", Bundle.GetAllAssetNames())}");
        }

        public static T Get<T>(string name) where T : Object
        {
            if (Bundle == null) return null;
            var asset = Bundle.LoadAsset<T>(name);
            if (asset == null) Log.Warn($"Asset '{name}' ({typeof(T).Name}) missing from {BundleName}");
            return asset;
        }
    }
}
