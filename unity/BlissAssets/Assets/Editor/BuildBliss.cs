using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Builds bliss.bundle from Assets/Bliss
public static class BuildBliss
{
    private const string GameVersion = "6000.5.7f1";
    private const string SourceDir = "Assets/Bliss";
    private const string BundleName = "bliss.bundle";

    [MenuItem("Bliss/Build Bundle")]
    public static void Build()
    {
        if (Application.unityVersion != GameVersion)
            Debug.LogWarning($"Building with Unity {Application.unityVersion}; the game uses {GameVersion}. The bundle may not load.");

        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        SetupImages();

        var guids = AssetDatabase.FindAssets("", new[] { SourceDir });
        var paths = new System.Collections.Generic.List<string>();
        foreach (var g in guids)
        {
            var p = AssetDatabase.GUIDToAssetPath(g);
            if (!AssetDatabase.IsValidFolder(p) && !p.EndsWith(".cginc")) paths.Add(p);
        }

        var outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../build"));
        Directory.CreateDirectory(outDir);

        var build = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = paths.ToArray(),
            addressableNames = paths.ConvertAll(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant()).ToArray(),
        };

        var built = BuildPipeline.BuildAssetBundles(outDir, new[] { build },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
            BuildTarget.StandaloneWindows64);
        if (built == null) throw new System.Exception("The bundle wasn't built, see the errors above");

        Debug.Log($"Built {BundleName} with {paths.Count} assets into {outDir}");
    }

    private static void SetupImages()
    {
        foreach (var g in AssetDatabase.FindAssets("t:Texture2D", new[] { SourceDir + "/Images" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) continue;
            bool changed = ti.textureType != TextureImporterType.Default || !ti.alphaIsTransparency || !ti.mipmapEnabled ||
                           ti.wrapMode != TextureWrapMode.Clamp || ti.textureCompression != TextureImporterCompression.Uncompressed ||
                           !ti.sRGBTexture;
            if (!changed) continue;
            ti.textureType = TextureImporterType.Default;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = true;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.sRGBTexture = true;
            ti.SaveAndReimport();
        }
    }
}
