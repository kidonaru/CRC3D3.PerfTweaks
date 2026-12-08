using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class CandidateCarryOverTests
    {
        private const int ShadowModeOn = 1;
        private const int ShadowModeOff = 0;
        private const int New = CandidateCarryOver.NotInOldTable;

        [Fact]
        public void 影だけ残して隠した物は状態と元の影の設定を引き継ぐ()
        {
            var old = new HideRecord
            {
                Occluding = true,
                OccludedSince = 3f,
                Applied = HideState.HiddenMainOnly,
                CastsShadows = true,
                OriginalShadowMode = ShadowModeOn,
            };
            var result = CandidateCarryOver.Carry(new[] { 1 }, new[] { new HideRecord(), old },
                new[] { new HideRecord { OriginalShadowMode = 3 } });

            var carried = Assert.Single(result.Records);
            Assert.Equal(HideState.HiddenMainOnly, carried.Applied);
            Assert.Equal(ShadowModeOn, carried.OriginalShadowMode);
            Assert.True(carried.CastsShadows);
            Assert.True(carried.Occluding);
            Assert.Equal(3f, carried.OccludedSince);
        }

        [Fact]
        public void 新しく入った物は集めたときの記録を使う()
        {
            var fresh = new HideRecord { CastsShadows = false, OriginalShadowMode = ShadowModeOff };
            var result = CandidateCarryOver.Carry(new[] { 0, New }, new[] { new HideRecord { Applied = HideState.HiddenFull } },
                new[] { new HideRecord(), fresh });

            Assert.Equal(HideState.HiddenFull, result.Records[0].Applied);
            Assert.Equal(fresh, result.Records[1]);
        }

        [Fact]
        public void 集め直しで消えた隠した物は表示に戻す一覧に入る()
        {
            var oldRecords = new[]
            {
                new HideRecord { Applied = HideState.HiddenFull },
                new HideRecord { Applied = HideState.Shown },
                new HideRecord { Applied = HideState.HiddenMainOnly },
                new HideRecord { Applied = HideState.HiddenFull },
            };
            var result = CandidateCarryOver.Carry(new[] { 3 }, oldRecords, new[] { new HideRecord() });

            Assert.Equal(new[] { 0, 2 }, result.RestoreOldIndices);
        }
    }
}
