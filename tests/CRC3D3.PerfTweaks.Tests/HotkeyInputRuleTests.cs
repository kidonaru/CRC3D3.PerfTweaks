using Xunit;
using static CRC3D3.PerfTweaks.HotkeyInputRule;

namespace CRC3D3.PerfTweaks.Tests
{
    public class HotkeyInputRuleTests
    {
        private enum Key
        {
            M,
            P,
        }

        [Fact]
        public void プラグインのキーと同じ組み合わせならゲームのキーを止める()
        {
            Assert.True(IsReserved(Key.M, Modifiers.Alt, Key.M, Modifiers.Alt));
        }

        [Fact]
        public void 修飾キーが無ければゲームのキーを止めない()
        {
            Assert.False(IsReserved(Key.M, Modifiers.Alt, Key.M, Modifiers.None));
        }

        [Fact]
        public void 修飾キーが余分に押されていればゲームのキーを止めない()
        {
            Assert.False(IsReserved(Key.M, Modifiers.Alt, Key.M, Modifiers.Alt | Modifiers.Ctrl));
        }

        [Fact]
        public void 別のキーならゲームのキーを止めない()
        {
            Assert.False(IsReserved(Key.M, Modifiers.Alt, Key.P, Modifiers.Alt));
        }

        [Fact]
        public void 押されている修飾キーをフラグにまとめる()
        {
            Assert.Equal(Modifiers.Ctrl | Modifiers.Alt, ToModifiers(ctrl: true, shift: false, alt: true));
            Assert.Equal(Modifiers.Ctrl | Modifiers.Shift, ToModifiers(ctrl: true, shift: true, alt: false));
            Assert.Equal(Modifiers.None, ToModifiers(ctrl: false, shift: false, alt: false));
        }
    }
}
