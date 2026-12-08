using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class FrameStaggerTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(8)]
        public void 続いたintervalフレームの間にちょうど1回順番が来る(int interval)
        {
            foreach (var key in new[] { 0, 1, 2, -1, -2, -123456, 987654, int.MinValue, int.MaxValue })
            {
                for (var start = 0; start < interval * 3; start++)
                {
                    var turns = 0;
                    for (var frame = start; frame < start + interval; frame++)
                    {
                        if (FrameStagger.IsTurn(frame, key, interval))
                            turns++;
                    }
                    Assert.Equal(1, turns);
                }
            }
        }

        [Fact]
        public void フレーム番号が上限に近くても順番はintervalフレームに1回来る()
        {
            const int interval = 4;
            foreach (var key in new[] { 0, -7, int.MaxValue })
            {
                var turns = 0;
                for (var offset = 0; offset < interval; offset++)
                {
                    if (FrameStagger.IsTurn(int.MaxValue - offset, key, interval))
                        turns++;
                }
                Assert.Equal(1, turns);
            }
        }

        [Theory]
        [InlineData(3, 1)]
        [InlineData(3, 2)]
        [InlineData(4, 2)]
        [InlineData(4, 4)]
        [InlineData(4, 8)]
        [InlineData(3, -2)]
        [InlineData(4, -4)]
        public void 一定おきに並ぶkeyの順番はどのフレームにも偏らない(int interval, int step)
        {
            const int count = 253;
            var perFrame = new int[interval];
            for (var i = 0; i < count; i++)
            {
                var key = -100000 + i * step;
                for (var frame = 0; frame < interval; frame++)
                {
                    if (FrameStagger.IsTurn(frame, key, interval))
                        perFrame[frame]++;
                }
            }
            var even = (float)count / interval;
            foreach (var turns in perFrame)
                Assert.InRange(turns, even * 0.9f, even * 1.1f);
        }
    }
}
