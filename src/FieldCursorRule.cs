namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// フィールドの移動中にゲームがロックして隠すカーソルを、ウィンドウの表示中だけ出すための判断
    /// </summary>
    public static class FieldCursorRule
    {
        public enum Action
        {
            None,
            Unlock,
            Relock,
        }

        /// <summary>
        /// このフレームでカーソルのロックをどうするかを返す。
        /// isUnlockedByPlugin は、今の表示の間にこのプラグインがロックを外したかどうか
        /// </summary>
        public static Action Decide(bool isWindowShown, bool isCursorLocked, bool isFieldMoveMode, bool isUnlockedByPlugin)
        {
            if (isWindowShown)
                return isCursorLocked && isFieldMoveMode ? Action.Unlock : Action.None;

            if (!isUnlockedByPlugin)
                return Action.None;

            // 外したら必ず掛け直す形は採らない。表示中にメニューを開くなどしてゲームが移動を止めた後だと、メニューの上でカーソルが消える
            return !isCursorLocked && isFieldMoveMode ? Action.Relock : Action.None;
        }
    }
}
