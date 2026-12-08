using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class BoxOcclusionTestTests
    {
        private const float Far = OcclusionTestSnapshots.Far;
        private const float WallDepth = 10f;
        private const int WallLastColumn = 7;
        private static readonly WorldBox BoxEndingAtWallEdge = new WorldBox(-20f, -1f, 50f, -1f, 1f, 51f);

        private static void FillStoredRows(DepthSnapshot s, int fromRow, int toRow, float depth)
        {
            for (var row = fromRow; row <= toRow; row++)
                for (var col = 0; col < s.Width; col++)
                    s.FarDepth[row * s.Width + col] = depth;
        }

        private static OcclusionVerdict Classify(DepthSnapshot s, WorldBox box) => BoxOcclusionTest.Classify(s, box, out _);

        private static CellRect UndilatedCellsOf(DepthSnapshot s, WorldBox box)
        {
            Assert.True(BoxOcclusionTest.TryProject(s, box, out var projected));
            return BoxOcclusionTest.CellsOf(s, projected, 0);
        }

        [Fact]
        public void 手前に壁がある箱は隠れている()
        {
            var s = OcclusionTestSnapshots.Uniform(10f);
            Assert.Equal(OcclusionVerdict.Occluded, Classify(s, new WorldBox(-5f, -5f, 50f, 5f, 5f, 60f)));
        }

        [Fact]
        public void 箱より奥まで見えているセルがあれば見えている()
        {
            var s = OcclusionTestSnapshots.Uniform(100f);
            Assert.Equal(OcclusionVerdict.Visible, Classify(s, new WorldBox(-5f, -5f, 50f, 5f, 5f, 60f)));
        }

        [Fact]
        public void 箱の面にほぼ接する深度は見えているとみなす()
        {
            var s = OcclusionTestSnapshots.Uniform(49.8f);
            Assert.Equal(OcclusionVerdict.Visible, Classify(s, new WorldBox(-1f, -1f, 50f, 1f, 1f, 51f)));
        }

        [Fact]
        public void 壁の端から広げたセルの内側にはみ出す箱は見えている()
        {
            var s = OcclusionTestSnapshots.Uniform(Far, dilate: 1);
            OcclusionTestSnapshots.FillColumns(s, 0, WallLastColumn, WallDepth);
            Assert.Equal(WallLastColumn, UndilatedCellsOf(s, BoxEndingAtWallEdge).ColumnEnd);
            Assert.Equal(OcclusionVerdict.Visible, Classify(s, BoxEndingAtWallEdge));
        }

        [Fact]
        public void 広げないときは壁の内側に収まる箱は隠れている()
        {
            var s = OcclusionTestSnapshots.Uniform(Far, dilate: 0);
            OcclusionTestSnapshots.FillColumns(s, 0, WallLastColumn, WallDepth);
            Assert.Equal(WallLastColumn, UndilatedCellsOf(s, BoxEndingAtWallEdge).ColumnEnd);
            Assert.Equal(OcclusionVerdict.Occluded, Classify(s, BoxEndingAtWallEdge));
        }

        [Fact]
        public void nearをまたぐ箱は近い扱い()
        {
            var s = OcclusionTestSnapshots.Uniform(1f);
            Assert.Equal(OcclusionVerdict.Near, Classify(s, new WorldBox(-1f, -1f, -1f, 1f, 1f, 5f)));
        }

        [Fact]
        public void 画面外の箱は画面外()
        {
            var s = OcclusionTestSnapshots.Uniform(10f);
            Assert.Equal(OcclusionVerdict.OutsideView, Classify(s, new WorldBox(1000f, -1f, 50f, 1010f, 1f, 51f)));
        }

        [Fact]
        public void MinDistance未満の箱は近い扱い()
        {
            var s = OcclusionTestSnapshots.Uniform(10f, minDistance: 30f);
            Assert.Equal(OcclusionVerdict.Near, Classify(s, new WorldBox(-1f, -1f, 20f, 1f, 1f, 21f)));
        }

        [Fact]
        public void 最も近い頂点の深度を返す()
        {
            var s = OcclusionTestSnapshots.Uniform(10f);
            BoxOcclusionTest.Classify(s, new WorldBox(-1f, -1f, 50f, 1f, 1f, 60f), out var nearest);
            Assert.Equal(50f, nearest, 3);
        }

        [Theory]
        [InlineData(true, OcclusionVerdict.Occluded)]
        [InlineData(false, OcclusionVerdict.Visible)]
        public void 行の並びの向きに従って画面の上のセルを読む(bool firstRowIsTop, OcclusionVerdict expected)
        {
            const int wallLastStoredRow = 3;
            var boxNearTop = new WorldBox(-1f, 20f, 50f, 1f, 30f, 51f);
            var s = OcclusionTestSnapshots.Uniform(Far, firstRowIsTop: firstRowIsTop);
            FillStoredRows(s, 0, wallLastStoredRow, WallDepth);
            var cells = UndilatedCellsOf(s, boxNearTop);
            Assert.Equal((1, 2), (cells.RowStartFromTop, cells.RowEndFromTop));
            Assert.Equal(expected, Classify(s, boxNearTop));
        }
    }
}
