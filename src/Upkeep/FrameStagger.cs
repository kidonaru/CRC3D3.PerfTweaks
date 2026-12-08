namespace CRC3D3.PerfTweaks
{
    /// <summary>数フレームに 1 回だけ実行する物の順番を、物ごとにずらして決める</summary>
    public static class FrameStagger
    {
        /// <summary>
        /// frame が key の物の順番なら true。続いた interval フレームの間にちょうど 1 回 true になり、key が違う物の順番はフレームに散らばる。
        /// key は負でもよく、interval は 1 以上であること
        /// </summary>
        public static bool IsTurn(int frame, int key, int interval)
        {
            // key をそのまま足す形は採らない。インスタンス ID のように 2 や 4 の倍数おきに並ぶ key だと、順番が一部のフレームに偏る
            var phase = (long)(((ulong)((uint)key * 2654435769u) * (uint)interval) >> 32);
            return (frame + phase) % interval == 0;
        }
    }
}
