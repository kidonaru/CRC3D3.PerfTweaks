using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>crcperftweaks シェーダーバンドルを AssetBundles/ に作る</summary>
public static class BuildBundles
{
    private const string OutputDir = "AssetBundles";
    private const string BundleName = "crcperftweaks";

    [MenuItem("CRC3D3/Build Shader Bundles")]
    public static void Build()
    {
        Directory.CreateDirectory(OutputDir);

        var build = new AssetBundleBuild
        {
            assetBundleName = BundleName,
            assetNames = Directory.GetFiles("Assets/Shaders", "*.shader"),
        };

        AssetBundleManifest manifest;
        try
        {
            // 増分ビルドは採らない。キャッシュから古いシェーダーが混ざる
            manifest = BuildPipeline.BuildAssetBundles(
                OutputDir,
                new[] { build },
                BuildAssetBundleOptions.ForceRebuildAssetBundle,
                BuildTarget.StandaloneWindows64);
        }
        catch (System.Exception e)
        {
            Debug.LogError("AssetBundle のビルドで例外が発生しました: " + e);
            EditorApplication.Exit(1);
            return;
        }

        if (manifest == null)
        {
            Debug.LogError("AssetBundle のビルドに失敗しました");
            EditorApplication.Exit(1);
        }
    }
}
