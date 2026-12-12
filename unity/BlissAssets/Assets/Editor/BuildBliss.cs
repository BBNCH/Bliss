using System.IO;
using UnityEditor;
using UnityEngine;

public static class BuildBliss
{
    private const string SourceDir = "Assets/Bliss";
    private const string BundleName = "bliss.bundle";

    [MenuItem("Bliss/Build Bundle")]
    public static void Build()
    {
        if (Application.unityVersion != "2022.3.43f1")
            Debug.LogWarning($"Building with Unity {Application.unityVersion}; the game uses 2022.3.43f1. The bundle may not load.");

        SetupImages();

        var guids = AssetDatabase.FindAssets("", new[] { SourceDir });
        var paths = new System.Collections.Generic.List<string>();
        foreach (var g in guids)
        {
            var p = AssetDatabase.GUIDToAssetPath(g);
            if (!AssetDatabase.IsValidFolder(p)) paths.Add(p);
        }

        var outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../build"));
        Directory.CreateDirectory(outDir);

        var build = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = paths.ToArray(),
            addressableNames = paths.ConvertAll(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant()).ToArray(),
        };

        BuildPipeline.BuildAssetBundles(outDir, new[] { build },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
            BuildTarget.StandaloneWindows64);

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
