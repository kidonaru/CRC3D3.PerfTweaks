using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class DepthSnapshotTests
    {
        [Theory]
        [InlineData(2560, 320, 8)]
        [InlineData(1440, 180, 8)]
        public void 割り切れる縮小では1セルの画素数は比と同じ(int sourceSize, int targetSize, int expected)
        {
            Assert.Equal(expected, DepthSnapshot.MaxBlockSpan(sourceSize, targetSize));
        }

        [Theory]
        [InlineData(10, 3, 4)]
        [InlineData(10, 4, 3)]
        [InlineData(1366, 320, 6)]
        public void 割り切れない縮小では外側へ丸めた最も広いセルの画素数を返す(int sourceSize, int targetSize, int expected)
        {
            Assert.Equal(expected, DepthSnapshot.MaxBlockSpan(sourceSize, targetSize));
        }

        [Fact]
        public void 読む画素数の上限ちょうどの縮小と上限を超える縮小を見分けられる()
        {
            Assert.Equal(DepthSnapshot.MaxTapsPerAxis, DepthSnapshot.MaxBlockSpan(5120, 320));
            Assert.True(DepthSnapshot.MaxBlockSpan(7680, 320) > DepthSnapshot.MaxTapsPerAxis);
        }
    }
}
