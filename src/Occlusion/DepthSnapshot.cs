namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// メインカメラの深度を縮小した写しと、それを撮ったときのカメラの値。
    /// バッファは使い回す。読み戻しのコールバックが書き、判定に渡した後は判定が返すまで誰も書かない
    /// </summary>
    public sealed class DepthSnapshot
    {
        public const int DefaultWidth = 320;
        public const int DefaultHeight = 180;

        /// <summary>縮小のシェーダーが 1 セルあたり 1 辺に読む画素数の上限。OcclusionDepth.shader の MAX_TAPS_PER_AXIS と同じ値にすること</summary>
        public const int MaxTapsPerAxis = 16;

        /// <summary>
        /// 1 辺 sourceSize 画素を targetSize セルへ縮小するとき、1 セルが受け持つ画素数の最大を返す。
        /// 割り切れないときは隣と重ねるので、切り上げた比より 1 大きくなることがある
        /// </summary>
        public static int MaxBlockSpan(int sourceSize, int targetSize)
        {
            var max = 0;
            for (var cell = 0; cell < targetSize; cell++)
            {
                var start = cell * sourceSize / targetSize;
                var end = System.Math.Min(((cell + 1) * sourceSize + targetSize - 1) / targetSize, sourceSize);
                if (end - start > max)
                    max = end - start;
            }
            return max;
        }

        /// <summary>セルの列数</summary>
        public readonly int Width;

        /// <summary>セルの行数</summary>
        public readonly int Height;

        /// <summary>
        /// セルごとの、対応する画面の範囲で最も遠い線形深度（m）。添字は「行 × Width + 列」で、行の並びは <see cref="FirstRowIsTop"/> が決める。
        /// 空の画素はカメラの far の値になる
        /// </summary>
        public readonly float[] FarDepth;

        /// <summary>
        /// projectionMatrix × worldToCameraMatrix の 16 要素。添字は「行 × 4 + 列」。
        /// クリップ座標は OpenGL の向き（y が上、w が視線方向の距離）で、GPU 用の上下反転は含まない
        /// </summary>
        public readonly float[] ViewProjection = new float[16];

        /// <summary>FarDepth の 0 行目が画面の上端なら true、下端なら false</summary>
        public bool FirstRowIsTop;

        /// <summary>カメラの near（m）</summary>
        public float Near;

        /// <summary>最も近い頂点がこれより近い箱は、隠さずに表示する（m）</summary>
        public float MinDistance;

        /// <summary>判定で箱の矩形を上下左右に広げるセル数</summary>
        public int DilateCells;

        /// <summary>撮影時点までのカメラの累積回転角（度）</summary>
        public float TotalRotationDegrees;

        /// <summary>深度を撮った時刻（秒、Time.realtimeSinceStartup）</summary>
        public float CapturedAt;

        /// <summary>深度を撮ったときのカメラのカットの通し番号</summary>
        public int CutSerial;

        public DepthSnapshot(int width, int height)
        {
            Width = width;
            Height = height;
            FarDepth = new float[width * height];
        }

        /// <summary>画面の上から数えた行が、FarDepth の何行目かを返す</summary>
        public int RowIndex(int rowFromTop) => FirstRowIsTop ? rowFromTop : Height - 1 - rowFromTop;

        /// <summary>列と、画面の上から数えた行のセルの最も遠い線形深度を返す</summary>
        public float At(int column, int rowFromTop) => FarDepth[RowIndex(rowFromTop) * Width + column];
    }
}
