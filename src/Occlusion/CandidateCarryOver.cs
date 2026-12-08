using System.Collections.Generic;

namespace CRC3D3.PerfTweaks
{
    /// <summary>集め直した候補へ引き継いだ記録と、表示に戻す古い候補</summary>
    public sealed class CarryOverResult
    {
        /// <summary>新しい表の並びの記録</summary>
        public readonly HideRecord[] Records;

        /// <summary>新しい表に無く、隠した状態のままの古い候補の添字</summary>
        public readonly List<int> RestoreOldIndices;

        public CarryOverResult(HideRecord[] records, List<int> restoreOldIndices)
        {
            Records = records;
            RestoreOldIndices = restoreOldIndices;
        }
    }

    /// <summary>
    /// 候補を集め直したときに、前の表の記録を新しい表へ移す。前の表の何番目と同じレンダラーかは、集める側が InstanceID で引いて渡す
    /// </summary>
    public static class CandidateCarryOver
    {
        /// <summary>前の表に無いレンダラーを表す oldIndexOfNew の値</summary>
        public const int NotInOldTable = -1;

        /// <summary>
        /// 新しい表の記録を返す。oldIndexOfNew[i] が前の表の添字なら前の記録（経過・適用済みの状態・元の shadowCastingMode）をそのまま使い、
        /// <see cref="NotInOldTable"/> なら freshRecords[i] を使う。引数の配列は書き換えない
        /// </summary>
        public static CarryOverResult Carry(IReadOnlyList<int> oldIndexOfNew, IReadOnlyList<HideRecord> oldRecords,
            IReadOnlyList<HideRecord> freshRecords)
        {
            var records = new HideRecord[oldIndexOfNew.Count];
            var carried = new bool[oldRecords.Count];
            for (var i = 0; i < records.Length; i++)
            {
                var oldIndex = oldIndexOfNew[i];
                if (oldIndex != NotInOldTable)
                {
                    // 新しく集めた値で元の shadowCastingMode を取り直す形は採らない。HiddenMainOnly の物は今の値が ShadowsOnly で、元の値が失われる
                    records[i] = oldRecords[oldIndex];
                    carried[oldIndex] = true;
                }
                else
                {
                    records[i] = freshRecords[i];
                }
            }

            var restore = new List<int>();
            for (var i = 0; i < carried.Length; i++)
            {
                if (!carried[i] && oldRecords[i].Applied != HideState.Shown)
                    restore.Add(i);
            }
            return new CarryOverResult(records, restore);
        }
    }
}
