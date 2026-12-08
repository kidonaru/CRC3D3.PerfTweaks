using System;

namespace CRC3D3.PerfTweaks
{
    /// <summary>隠した状態から表示に戻した箱を、戻した時点の写しで測った値</summary>
    public readonly struct RevealSample
    {
        /// <summary>頂点がすべて near より奥にあり、画面と重なる</summary>
        public readonly bool InView;

        /// <summary>
        /// 箱の矩形（広げない）のセルのうち、箱より奥まで見えているセルの割合。
        /// 途中で打ち切るので、<see cref="RevealMeasure.SuspectVisibleFraction"/> 以上か未満かだけが確か
        /// </summary>
        public readonly float VisibleFraction;

        /// <summary>画面に切り詰めた矩形の、長い方の辺の長さ（画面の画素）</summary>
        public readonly float ExtentPixels;

        public RevealSample(bool inView, float visibleFraction, float extentPixels)
        {
            InView = inView;
            VisibleFraction = visibleFraction;
            ExtentPixels = extentPixels;
        }
    }

    /// <summary>
    /// 表示に戻した箱が「正しく物陰から出てきた」のか「見えているのに隠していた」のかを見分ける実機確認用の測定
    /// </summary>
    public static class RevealMeasure
    {
        /// <summary>見えていたとみなすセルの割合の下限</summary>
        public const float SuspectVisibleFraction = 0.5f;

        /// <summary>見えていたとみなす画面上の大きさの下限（画素）</summary>
        public const float SuspectExtentPixels = 64f;

        /// <summary>
        /// snapshot で box を測る。screenWidth と screenHeight は画面の画素数
        /// </summary>
        public static RevealSample Measure(DepthSnapshot snapshot, in WorldBox box, float screenWidth, float screenHeight)
        {
            if (!BoxOcclusionTest.TryProject(snapshot, box, out var projected) || projected.IsOutsideView)
                return new RevealSample(false, 0f, 0f);

            var width = (Clip(projected.MaxX) - Clip(projected.MinX)) * 0.5f * screenWidth;
            var height = (Clip(projected.MaxY) - Clip(projected.MinY)) * 0.5f * screenHeight;
            var rect = BoxOcclusionTest.CellsOf(snapshot, projected, 0);
            var threshold = BoxOcclusionTest.VisibleThreshold(projected.NearestDepth);
            var total = rect.CellCount;
            var needed = (int)Math.Ceiling(total * SuspectVisibleFraction);
            var visible = 0;
            var seen = 0;
            for (var row = rect.RowStartFromTop; row <= rect.RowEndFromTop; row++)
            {
                for (var col = rect.ColumnStart; col <= rect.ColumnEnd; col++)
                {
                    seen++;
                    if (snapshot.At(col, row) >= threshold)
                        visible++;
                    // 全セルを数える形は採らない。画面いっぱいの箱では 5 万セルを読み、表示に戻した件数だけメインスレッドが止まる
                    if (visible >= needed || visible + (total - seen) < needed)
                        return new RevealSample(true, (float)visible / total, Math.Max(width, height));
                }
            }
            return new RevealSample(true, (float)visible / total, Math.Max(width, height));
        }

        /// <summary>見えていたセルの割合と画面上の大きさが、どちらも下限以上なら true（見えているのに隠していた疑い）</summary>
        public static bool IsSuspect(in RevealSample sample)
            => sample.InView && sample.VisibleFraction >= SuspectVisibleFraction && sample.ExtentPixels >= SuspectExtentPixels;

        private static float Clip(float ndc) => Math.Max(-1f, Math.Min(1f, ndc));
    }
}
