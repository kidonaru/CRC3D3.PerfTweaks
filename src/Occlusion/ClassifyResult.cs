using System;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 深度の写し 1 枚に対する、ワーカーが書く再利用可能な判定結果。
    /// メインスレッドは、同じバッファを次に TrySubmit へ渡すまでに読み終えること
    /// </summary>
    public sealed class ClassifyResult
    {
        /// <summary>判定した候補の表の世代</summary>
        public int Generation;

        /// <summary>判定に使った写しを撮ったときのカメラのカットの通し番号</summary>
        public int CutSerial;

        /// <summary>判定に使った写しを撮った時刻（秒）</summary>
        public float CapturedAt;

        /// <summary>判定した候補の数。配列の長さ以下</summary>
        public int Count;

        /// <summary>判定に使った写し。メインスレッドが受け取るまで、写しの中身は変わらない</summary>
        public DepthSnapshot Snapshot;

        /// <summary>ワーカーが判定にかけた時間（ミリ秒）</summary>
        public double WorkerMilliseconds;

        /// <summary>候補ごとの判定</summary>
        public readonly OcclusionVerdict[] Verdicts;

        /// <summary>候補ごとの最も近い頂点の線形深度（m）</summary>
        public readonly float[] NearestDepth;

        public ClassifyResult(int capacity)
        {
            Verdicts = new OcclusionVerdict[capacity];
            NearestDepth = new float[capacity];
        }

        public int Capacity => Verdicts.Length;

        /// <summary>
        /// table のすべての箱を snapshot で判定して書き込む。Unity の API は呼ばない。容量が足りなければ例外を投げる
        /// </summary>
        public void Fill(DepthSnapshot snapshot, CandidateTable table)
        {
            if (table.Count > Capacity)
                throw new InvalidOperationException($"判定結果の容量が候補の数より小さいです: 容量 {Capacity} 件、候補 {table.Count} 件");
            var boxes = table.Boxes;
            for (var i = 0; i < boxes.Length; i++)
                Verdicts[i] = BoxOcclusionTest.Classify(snapshot, boxes[i], out NearestDepth[i]);
            Generation = table.Generation;
            CutSerial = snapshot.CutSerial;
            CapturedAt = snapshot.CapturedAt;
            Count = boxes.Length;
            Snapshot = snapshot;
        }

        /// <summary>今の候補の表の世代とカットの通し番号のどちらにも一致する結果だけ true を返す</summary>
        public bool Matches(int generation, int cutSerial) => Generation == generation && CutSerial == cutSerial;
    }
}
