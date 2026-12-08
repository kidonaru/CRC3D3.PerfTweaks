using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class ClassifyResultTests
    {
        [Fact]
        public void 表の箱ごとに判定し世代とカットの通し番号と時刻を写す()
        {
            var snapshot = OcclusionTestSnapshots.Uniform(10f, cutSerial: 4, capturedAt: 12.5f);
            var table = new CandidateTable(7, new[]
            {
                new WorldBox(-5f, -5f, 50f, 5f, 5f, 60f),
                new WorldBox(-1f, -1f, 5f, 1f, 1f, 6f),
                new WorldBox(500f, -1f, 50f, 501f, 1f, 51f),
            });
            var result = new ClassifyResult(4);

            result.Fill(snapshot, table);

            Assert.Equal(new[] { OcclusionVerdict.Occluded, OcclusionVerdict.Visible, OcclusionVerdict.OutsideView },
                result.Verdicts[..3]);
            Assert.Equal(50f, result.NearestDepth[0], 3);
            Assert.Equal(3, result.Count);
            Assert.Equal(7, result.Generation);
            Assert.Equal(4, result.CutSerial);
            Assert.Equal(12.5f, result.CapturedAt);
            Assert.Same(snapshot, result.Snapshot);
        }

        [Fact]
        public void 容量より候補が多ければ例外を投げる()
        {
            var table = new CandidateTable(1, new WorldBox[3]);
            Assert.Throws<System.InvalidOperationException>(() => new ClassifyResult(2).Fill(OcclusionTestSnapshots.Uniform(10f), table));
        }

        [Theory]
        [InlineData(7, 4, true)]
        [InlineData(8, 4, false)]
        [InlineData(7, 5, false)]
        public void 世代とカットの通し番号がどちらも一致する結果だけ使う(int generation, int cutSerial, bool expected)
        {
            var result = new ClassifyResult(1);
            result.Fill(OcclusionTestSnapshots.Uniform(10f, cutSerial: 4), new CandidateTable(7, new WorldBox[1]));
            Assert.Equal(expected, result.Matches(generation, cutSerial));
        }
    }
}
