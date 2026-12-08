namespace CRC3D3.PerfTweaks
{
    /// <summary>画面に小さく映る物を描かないかを、物の大きさとカメラからの距離で決める</summary>
    public static class ScreenSizeRule
    {
        /// <summary>描いている物は、画面上の大きさがこれ未満になったら描かない（ピクセル）</summary>
        public const float HidePixels = 2f;

        /// <summary>描いていない物は、画面上の大きさがこれ以上になったら描く（ピクセル）。境目でちらつかないよう HidePixels より大きい</summary>
        public const float ShowPixels = 2.5f;

        /// <summary>
        /// 描かないなら true を返す。hidden は今描いていないか、diameter は物を囲む球の直径（m）で、測れていなければ正の無限大。
        /// distanceSquared はカメラから球の中心までの距離の 2 乗（m²）、pixelsPerRadian は画面の縦のピクセル数を縦の画角（ラジアン）で割った値
        /// </summary>
        public static bool IsHidden(bool hidden, float diameter, float distanceSquared, float pixelsPerRadian)
        {
            var limit = hidden ? ShowPixels : HidePixels;
            // 距離の平方根を取る形は採らない。数百の物ごとに、毎フレーム平方根を計算することになる
            var size = diameter * pixelsPerRadian;
            return size * size < limit * limit * distanceSquared;
        }
    }
}
