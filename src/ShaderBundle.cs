using System;
using System.IO;
using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    internal sealed class ShaderBundle : IDisposable
    {
        private const string FeatureNames = "背景の遮蔽カリング";

        private AssetBundle _bundle;

        private ShaderBundle() { }

        public bool IsLoaded => _bundle != null;

        public static ShaderBundle Load(string path)
        {
            var result = new ShaderBundle();
            try
            {
                if (!File.Exists(path))
                {
                    Plugin.Log.LogError($"シェーダーバンドルが無いため、シェーダーを使う機能（{FeatureNames}）を止めます: {path}");
                    return result;
                }
                result._bundle = AssetBundle.LoadFromFile(path);
                if (result._bundle == null)
                    Plugin.Log.LogError($"シェーダーバンドルを読めないため、シェーダーを使う機能（{FeatureNames}）を止めます: {path}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"シェーダーバンドルの読み込みで例外が出たため、シェーダーを使う機能（{FeatureNames}）を止めます: {path} ({e})");
            }
            return result;
        }

        public Shader Find(string shaderName)
        {
            if (!IsLoaded)
                return null;
            foreach (var shader in _bundle.LoadAllAssets<Shader>())
            {
                if (shader != null && shader.name == shaderName && shader.isSupported)
                    return shader;
            }
            return null;
        }

        public void Dispose()
        {
            var bundle = _bundle;
            _bundle = null;
            if (bundle != null)
                bundle.Unload(true);
        }
    }
}
