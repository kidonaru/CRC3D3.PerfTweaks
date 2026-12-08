namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 1 回の収集で集めた候補のワールド AABB。メインスレッドが作り、作った後は誰も書かない。ワーカーはこれを読むだけ
    /// </summary>
    public sealed class CandidateTable
    {
        /// <summary>集め直しで中身が変わるたびに進む通し番号</summary>
        public readonly int Generation;

        /// <summary>候補ごとのワールド AABB。添字はメインスレッドの候補の状態と同じ</summary>
        public readonly WorldBox[] Boxes;

        public CandidateTable(int generation, WorldBox[] boxes)
        {
            Generation = generation;
            Boxes = boxes;
        }

        public int Count => Boxes.Length;
    }
}
