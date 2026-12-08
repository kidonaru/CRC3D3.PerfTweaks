using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class FrustumSphereTestTests
    {
        /// <summary>x と y が -1〜1、z が 0〜10 の箱を、内側を向いた 6 枚の平面で表したもの</summary>
        private static readonly float[] Box =
        {
            1f, 0f, 0f, 1f,
            -1f, 0f, 0f, 1f,
            0f, 1f, 0f, 1f,
            0f, -1f, 0f, 1f,
            0f, 0f, 1f, 0f,
            0f, 0f, -1f, 10f,
        };

        [Fact]
        public void 中にある球は外とみなさない()
            => Assert.False(FrustumSphereTest.IsOutside(Box, 0f, 0f, 5f, 0.5f));

        [Theory]
        [InlineData(3f, 0f, 5f)]
        [InlineData(-3f, 0f, 5f)]
        [InlineData(0f, 3f, 5f)]
        [InlineData(0f, -3f, 5f)]
        [InlineData(0f, 0f, -2f)]
        [InlineData(0f, 0f, 12f)]
        public void どれか1枚の平面の外側にある球は外とみなす(float x, float y, float z)
            => Assert.True(FrustumSphereTest.IsOutside(Box, x, y, z, 0.5f));

        [Fact]
        public void 中心が外でも平面にかかる球は外とみなさない()
            => Assert.False(FrustumSphereTest.IsOutside(Box, 1.4f, 0f, 5f, 0.5f));

        [Fact]
        public void 平面にちょうど接する球は外とみなさない()
            => Assert.False(FrustumSphereTest.IsOutside(Box, 1.5f, 0f, 5f, 0.5f));

        [Fact]
        public void 平面の距離の値で平面の位置が決まる()
        {
            var shifted = (float[])Box.Clone();
            shifted[3] = 5f;
            Assert.True(FrustumSphereTest.IsOutside(Box, -3f, 0f, 5f, 0.5f));
            Assert.False(FrustumSphereTest.IsOutside(shifted, -3f, 0f, 5f, 0.5f));
        }
    }
}
