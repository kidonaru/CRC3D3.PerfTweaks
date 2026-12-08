using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class ScreenSizeRuleTests
    {
        /// <summary>1 ラジアンが 1000 ピクセルの画面。直径 d（m）の物は、距離 1000 * d / p（m）で p ピクセルに映る</summary>
        private const float PixelsPerRadian = 1000f;

        /// <summary>直径 0.1 m の物を pixels ピクセルに映す距離の 2 乗</summary>
        private static float DistanceSquaredFor(float pixels)
        {
            var distance = PixelsPerRadian * 0.1f / pixels;
            return distance * distance;
        }

        private static bool IsHidden(bool hidden, float pixels)
            => ScreenSizeRule.IsHidden(hidden, 0.1f, DistanceSquaredFor(pixels), PixelsPerRadian);

        [Fact]
        public void 遠くで2ピクセルより小さく映る物は描かない()
            => Assert.True(IsHidden(hidden: false, pixels: 1.9f));

        [Fact]
        public void 画面に2ピクセル以上に映る物は描く()
        {
            Assert.False(IsHidden(hidden: false, pixels: 2.1f));
            Assert.False(IsHidden(hidden: false, pixels: 100f));
        }

        [Fact]
        public void 描いていない物は2ピクセルを超えても2_5ピクセル未満なら描かないまま()
            => Assert.True(IsHidden(hidden: true, pixels: 2.4f));

        [Fact]
        public void 描いていない物は2_5ピクセルを超えたら描く()
            => Assert.False(IsHidden(hidden: true, pixels: 2.6f));

        [Fact]
        public void 境目を行き来しても2ピクセルと2_5ピクセルを越えたときだけ切り替わる()
        {
            var hidden = false;
            var changes = 0;
            foreach (var pixels in new[] { 3f, 2.2f, 1.9f, 2.2f, 1.9f, 2.4f, 2.6f, 2.2f, 2.4f, 1.9f })
            {
                var next = IsHidden(hidden, pixels);
                if (next != hidden)
                    changes++;
                hidden = next;
            }
            Assert.Equal(3, changes);
            Assert.True(hidden);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void 大きさを測れていない物は描く(bool hidden)
            => Assert.False(ScreenSizeRule.IsHidden(hidden, float.PositiveInfinity, 1e8f, PixelsPerRadian));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void カメラが物の中心にあれば描く(bool hidden)
            => Assert.False(ScreenSizeRule.IsHidden(hidden, 0.01f, 0f, PixelsPerRadian));

        [Fact]
        public void 画角が広いほど小さく映る()
        {
            var distanceSquared = DistanceSquaredFor(3f);
            Assert.False(ScreenSizeRule.IsHidden(false, 0.1f, distanceSquared, PixelsPerRadian));
            Assert.True(ScreenSizeRule.IsHidden(false, 0.1f, distanceSquared, PixelsPerRadian / 2f));
        }
    }
}
