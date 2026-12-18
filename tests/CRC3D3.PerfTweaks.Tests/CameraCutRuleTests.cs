using System;
using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class CameraCutRuleTests
    {
        private static CameraPose Pose(float x, float yawDegrees)
        {
            var half = yawDegrees * MathF.PI / 360f;
            return new CameraPose(x, 1.5f, 0f, 0f, MathF.Sin(half), 0f, MathF.Cos(half));
        }

        [Theory]
        [InlineData(3f, 0f, true)]
        [InlineData(2.9f, 0f, false)]
        [InlineData(0f, 25.5f, true)]
        [InlineData(0f, 24f, false)]
        [InlineData(0f, -30f, true)]
        public void 大きく動くか回ったら切り替わり(float move, float yaw, bool expected)
            => Assert.Equal(expected, CameraCutRule.IsCut(Pose(10f, 90f), Pose(10f + move, 90f + yaw), out _));

        [Fact]
        public void 同じ向きを表す符号違いの四元数は回っていない()
        {
            var a = Pose(0f, 30f);
            var b = new CameraPose(a.X, a.Y, a.Z, -a.Qx, -a.Qy, -a.Qz, -a.Qw);
            Assert.False(CameraCutRule.IsCut(a, b, out var angle));
            Assert.Equal(0f, angle);
        }

        [Fact]
        public void 角度の境界をまたぐ小さな回転も測れる()
        {
            Assert.False(CameraCutRule.IsCut(Pose(0f, 359.99f), Pose(0f, 0.01f), out var angle));
            Assert.InRange(angle, 0.0199f, 0.0201f);
        }

        [Theory]
        [InlineData(0f, 1)]
        [InlineData(0.019f, 1)]
        [InlineData(0.02f, 3)]
        [InlineData(1f, 3)]
        public void 止まっていれば矩形を1セル広げ動いていれば3セル広げる(float move, int expected)
            => Assert.Equal(expected, CameraCutRule.DilateCells(Pose(0f, 0f), Pose(move, 0f)));

        [Fact]
        public void その場で回るだけなら止まっている扱いで広げる()
            => Assert.Equal(1, CameraCutRule.DilateCells(Pose(0f, 0f), Pose(0f, 20f)));
    }
}
