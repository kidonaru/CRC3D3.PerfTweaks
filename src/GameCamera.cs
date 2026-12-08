using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>ゲームが画面を描くメインカメラ</summary>
    internal static class GameCamera
    {
        /// <summary>ゲームのメインカメラ（GameMain.MainCamera）を返す。ゲームの準備が済んでいないかカメラが無ければ false</summary>
        public static bool TryGet(out Camera camera)
        {
            // Camera.main を使う形は採らない。別のカメラに MainCamera のタグがあると、ゲームが画面を描くカメラと違うカメラで判定する
            var main = GameMain.isSetupCompleted ? GameMain.MainCamera : null;
            camera = main != null ? main.camera : null;
            return camera != null;
        }
    }
}
