namespace CRC3D3.PerfTweaks.Tests
{
    /// <summary>原点から +Z を向く縦の画角 90° のカメラで撮った、16×9 セルの深度の写しを作る</summary>
    internal static class OcclusionTestSnapshots
    {
        public const int Columns = 16;
        public const int Rows = 9;
        private const float Aspect = 16f / 9f;
        private const float Near = 0.1f;
        public const float Far = 1000f;

        public static DepthSnapshot Uniform(float depth, int cutSerial = 0, float capturedAt = 0f,
            float minDistance = 0f, int dilate = 0, bool firstRowIsTop = true)
        {
            var s = new DepthSnapshot(Columns, Rows)
            {
                Near = Near,
                MinDistance = minDistance,
                DilateCells = dilate,
                FirstRowIsTop = firstRowIsTop,
                CutSerial = cutSerial,
                CapturedAt = capturedAt,
            };
            var m = s.ViewProjection;
            m[0] = 1f / Aspect;
            m[5] = 1f;
            m[10] = (Far + Near) / (Far - Near);
            m[11] = 2f * Far * Near / (Near - Far);
            m[14] = 1f;
            for (var i = 0; i < s.FarDepth.Length; i++)
                s.FarDepth[i] = depth;
            return s;
        }

        /// <summary>列 fromColumn から toColumn まで（両端を含む）の全行を depth にする</summary>
        public static void FillColumns(DepthSnapshot s, int fromColumn, int toColumn, float depth)
        {
            for (var row = 0; row < s.Height; row++)
                for (var col = fromColumn; col <= toColumn; col++)
                    s.FarDepth[row * s.Width + col] = depth;
        }

        /// <summary>距離 z の正面の左寄りに置いた、列 4〜8・行 2〜6 のセルに掛かる箱</summary>
        public static WorldBox LargeBox(float z) => new WorldBox(-z * 0.85f, -z * 0.5f, z, 0f, z * 0.5f, z + 1f);
    }
}
