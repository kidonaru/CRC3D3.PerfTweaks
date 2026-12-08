using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class TickTimeWindowTests
    {
        [Fact]
        public void 直近の件数だけの平均と最大を返す()
        {
            var window = new TickTimeWindow(3);
            window.Add(9f);
            window.Add(1f);
            window.Add(2f);
            window.Add(3f);

            Assert.Equal(3, window.Count);
            Assert.Equal(2f, window.Average, 4);
            Assert.Equal(3f, window.Max);
        }

        [Fact]
        public void 消した後は0を返す()
        {
            var window = new TickTimeWindow(3);
            window.Add(5f);
            window.Clear();

            Assert.Equal(0, window.Count);
            Assert.Equal(0f, window.Average);
            Assert.Equal(0f, window.Max);
        }
    }
}
