using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class FieldCursorRuleTests
    {
        [Fact]
        public void 表示中にフィールドの移動でロックされていれば外す()
        {
            Assert.Equal(FieldCursorRule.Action.Unlock,
                FieldCursorRule.Decide(isWindowShown: true, isCursorLocked: true, isFieldMoveMode: true, isUnlockedByPlugin: false));
        }

        [Fact]
        public void 表示中でもフィールドの移動中でなければロックに触らない()
        {
            Assert.Equal(FieldCursorRule.Action.None,
                FieldCursorRule.Decide(isWindowShown: true, isCursorLocked: true, isFieldMoveMode: false, isUnlockedByPlugin: false));
        }

        [Fact]
        public void 表示中にロックされていなければ何もしない()
        {
            Assert.Equal(FieldCursorRule.Action.None,
                FieldCursorRule.Decide(isWindowShown: true, isCursorLocked: false, isFieldMoveMode: true, isUnlockedByPlugin: true));
        }

        [Fact]
        public void 閉じたとき自分が外していて移動中なら掛け直す()
        {
            Assert.Equal(FieldCursorRule.Action.Relock,
                FieldCursorRule.Decide(isWindowShown: false, isCursorLocked: false, isFieldMoveMode: true, isUnlockedByPlugin: true));
        }

        [Fact]
        public void 閉じたとき自分が外していなければ掛け直さない()
        {
            Assert.Equal(FieldCursorRule.Action.None,
                FieldCursorRule.Decide(isWindowShown: false, isCursorLocked: false, isFieldMoveMode: true, isUnlockedByPlugin: false));
        }

        [Fact]
        public void 閉じたとき移動が止まっていれば掛け直さない()
        {
            Assert.Equal(FieldCursorRule.Action.None,
                FieldCursorRule.Decide(isWindowShown: false, isCursorLocked: false, isFieldMoveMode: false, isUnlockedByPlugin: true));
        }
    }
}
