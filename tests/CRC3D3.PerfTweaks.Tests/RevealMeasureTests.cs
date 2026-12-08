using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class RevealMeasureTests
    {
        private const float ScreenWidth = 1920f;
        private const float ScreenHeight = 1080f;

        [Fact]
        public void 奥まで見えている大きな箱は見えているのに隠していた疑い()
        {
            var s = OcclusionTestSnapshots.Uniform(1000f);
            var sample = RevealMeasure.Measure(s, OcclusionTestSnapshots.LargeBox(50f), ScreenWidth, ScreenHeight);

            Assert.True(sample.InView);
            Assert.True(sample.VisibleFraction >= 0.5f);
            Assert.True(RevealMeasure.IsSuspect(sample));
        }

        [Fact]
        public void 手前の物がまだ大半を覆っている箱は物陰から出てきたところ()
        {
            var s = OcclusionTestSnapshots.Uniform(10f);
            OcclusionTestSnapshots.FillColumns(s, 4, 5, 1000f);
            var sample = RevealMeasure.Measure(s, OcclusionTestSnapshots.LargeBox(50f), ScreenWidth, ScreenHeight);

            Assert.True(sample.InView);
            Assert.True(sample.VisibleFraction < 0.5f);
            Assert.False(RevealMeasure.IsSuspect(sample));
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(-1, false)]
        public void 見えているセルが割合の下限ちょうどなら疑い1つ少なければ疑わない(int cellsAboveThreshold, bool expectedSuspect)
        {
            var s = OcclusionTestSnapshots.Uniform(10f);
            var boxWithEvenCellCount = new WorldBox(-42.5f, -25f, 50f, -0.5f, 25f, 51f);
            Assert.True(BoxOcclusionTest.TryProject(s, boxWithEvenCellCount, out var projected));
            var cells = BoxOcclusionTest.CellsOf(s, projected, 0);
            var thresholdCells = (int)(cells.CellCount * RevealMeasure.SuspectVisibleFraction);
            Assert.Equal(RevealMeasure.SuspectVisibleFraction, (float)thresholdCells / cells.CellCount);

            var remaining = thresholdCells + cellsAboveThreshold;
            for (var row = cells.RowStartFromTop; row <= cells.RowEndFromTop; row++)
                for (var col = cells.ColumnStart; col <= cells.ColumnEnd && remaining > 0; col++, remaining--)
                    s.FarDepth[s.RowIndex(row) * s.Width + col] = 1000f;
            var sample = RevealMeasure.Measure(s, boxWithEvenCellCount, ScreenWidth, ScreenHeight);

            Assert.True(sample.InView);
            Assert.True(sample.ExtentPixels >= RevealMeasure.SuspectExtentPixels);
            Assert.Equal(expectedSuspect, RevealMeasure.IsSuspect(sample));
        }

        [Fact]
        public void 画面上で小さい箱は疑いに数えない()
        {
            var s = OcclusionTestSnapshots.Uniform(1000f);
            var sample = RevealMeasure.Measure(s, new WorldBox(-0.5f, -0.5f, 50f, 0.5f, 0.5f, 51f), ScreenWidth, ScreenHeight);

            Assert.True(sample.InView);
            Assert.True(sample.ExtentPixels < RevealMeasure.SuspectExtentPixels);
            Assert.False(RevealMeasure.IsSuspect(sample));
        }

        [Theory]
        [InlineData(-1f, 1f)]
        [InlineData(500f, 501f)]
        public void カメラの後ろにかかる箱と画面外の箱は画面内に数えない(float minX, float maxX)
        {
            var s = OcclusionTestSnapshots.Uniform(1000f);
            var box = minX < 0f ? new WorldBox(minX, -1f, -1f, maxX, 1f, 50f) : new WorldBox(minX, -1f, 50f, maxX, 1f, 51f);
            var sample = RevealMeasure.Measure(s, box, ScreenWidth, ScreenHeight);

            Assert.False(sample.InView);
            Assert.False(RevealMeasure.IsSuspect(sample));
        }
    }
}
