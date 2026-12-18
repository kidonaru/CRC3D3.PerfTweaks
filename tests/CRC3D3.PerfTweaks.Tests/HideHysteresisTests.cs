using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class HideHysteresisTests
    {
        private static readonly HideRule Rule = new HideRule(1f, 150f);

        private static HideState Step(ref HideRecord record, OcclusionVerdict verdict, float now, float nearestDepth = 400f)
        {
            record = HideHysteresis.Next(record, verdict, nearestDepth, now, Rule, out var target);
            return target;
        }

        [Fact]
        public void 回転中も短い遮蔽は無視し停止後も隠し続ける()
        {
            var record = new HideRecord();
            HideState Turn(float now, float degrees, OcclusionVerdict verdict = OcclusionVerdict.Occluded)
            {
                var rule = new HideRule(1f, 150f, degrees);
                record = HideHysteresis.Next(record, verdict, 400f, now, rule, out var target);
                return target;
            }

            Assert.Equal(HideState.Shown, Turn(0f, 30f));
            Assert.Equal(HideState.Shown, Turn(0.1f, 40f));
            Assert.Equal(HideState.HiddenFull, Turn(0.2f, 40f));
            Assert.Equal(HideState.HiddenFull, Turn(0.3f, 40f));
            Assert.Equal(HideState.Shown, Turn(0.4f, 50f, OcclusionVerdict.Visible));
            Assert.Equal(HideState.Shown, Turn(0.5f, 60f));
            Assert.Equal(HideState.Shown, Turn(0.9f, 69f));
            Assert.Equal(HideState.HiddenFull, Turn(1f, 70f));
        }

        [Fact]
        public void 隠れてから遅延の間は表示のまま()
        {
            var record = new HideRecord();
            Assert.Equal(HideState.Shown, Step(ref record, OcclusionVerdict.Occluded, 10f));
            Assert.Equal(HideState.Shown, Step(ref record, OcclusionVerdict.Occluded, 10.9f));
        }

        [Fact]
        public void 遅延の秒数だけ隠れ続けたら隠す()
        {
            var record = new HideRecord();
            Step(ref record, OcclusionVerdict.Occluded, 10f);
            Assert.Equal(HideState.HiddenFull, Step(ref record, OcclusionVerdict.Occluded, 11f));
        }

        [Theory]
        [InlineData(OcclusionVerdict.Visible)]
        [InlineData(OcclusionVerdict.Near)]
        [InlineData(OcclusionVerdict.OutsideView)]
        public void 隠れていない判定が1回出たらその場で表示に戻し遅延も数え直す(OcclusionVerdict verdict)
        {
            var record = new HideRecord();
            Step(ref record, OcclusionVerdict.Occluded, 10f);
            Step(ref record, OcclusionVerdict.Occluded, 12f);

            Assert.Equal(HideState.Shown, Step(ref record, verdict, 12.1f));
            Assert.Equal(HideState.Shown, Step(ref record, OcclusionVerdict.Occluded, 12.2f));
            Assert.Equal(HideState.HiddenFull, Step(ref record, OcclusionVerdict.Occluded, 13.2f));
        }

        [Fact]
        public void 影を落とす近い物は影を残して隠す()
        {
            var record = new HideRecord { CastsShadows = true };
            Step(ref record, OcclusionVerdict.Occluded, 0f, 100f);
            Assert.Equal(HideState.HiddenMainOnly, Step(ref record, OcclusionVerdict.Occluded, 2f, 100f));
        }

        [Fact]
        public void 影を落とす遠い物は影ごと隠す()
        {
            var record = new HideRecord { CastsShadows = true };
            Step(ref record, OcclusionVerdict.Occluded, 0f, 150f);
            Assert.Equal(HideState.HiddenFull, Step(ref record, OcclusionVerdict.Occluded, 2f, 150f));
        }

        [Fact]
        public void 影を落とさない近い物は影ごと隠す()
        {
            var record = new HideRecord { CastsShadows = false };
            Step(ref record, OcclusionVerdict.Occluded, 0f, 50f);
            Assert.Equal(HideState.HiddenFull, Step(ref record, OcclusionVerdict.Occluded, 2f, 50f));
        }

        [Fact]
        public void 適用済みの状態は変えない()
        {
            var record = new HideRecord { Applied = HideState.HiddenMainOnly };
            record = HideHysteresis.Next(record, OcclusionVerdict.Visible, 10f, 0f, Rule, out _);
            Assert.Equal(HideState.HiddenMainOnly, record.Applied);
        }

        [Theory]
        [InlineData(HideState.Shown, HideState.HiddenMainOnly, ShadowModeWrite.ShadowsOnly, ForceOffWrite.Keep)]
        [InlineData(HideState.Shown, HideState.HiddenFull, ShadowModeWrite.Keep, ForceOffWrite.On)]
        [InlineData(HideState.HiddenMainOnly, HideState.HiddenFull, ShadowModeWrite.Original, ForceOffWrite.On)]
        [InlineData(HideState.HiddenFull, HideState.HiddenMainOnly, ShadowModeWrite.ShadowsOnly, ForceOffWrite.GameValue)]
        [InlineData(HideState.HiddenMainOnly, HideState.Shown, ShadowModeWrite.Original, ForceOffWrite.Keep)]
        [InlineData(HideState.HiddenFull, HideState.Shown, ShadowModeWrite.Keep, ForceOffWrite.GameValue)]
        public void 遷移ごとに書く値(HideState from, HideState to, ShadowModeWrite shadow, ForceOffWrite forceOff)
        {
            var writes = HideHysteresis.Transition(from, to);
            Assert.Equal(shadow, writes.Shadow);
            Assert.Equal(forceOff, writes.ForceOff);
        }

        [Theory]
        [InlineData(HideState.Shown)]
        [InlineData(HideState.HiddenMainOnly)]
        [InlineData(HideState.HiddenFull)]
        public void 同じ状態のままなら何も書かない(HideState state)
            => Assert.True(HideHysteresis.Transition(state, state).IsEmpty);
    }
}
