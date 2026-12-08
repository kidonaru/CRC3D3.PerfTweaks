using System;

namespace CRC3D3.PerfTweaks
{
    /// <summary>ワールド座標の軸平行な箱</summary>
    public struct WorldBox
    {
        public float MinX, MinY, MinZ;
        public float MaxX, MaxY, MaxZ;

        public WorldBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
        {
            MinX = minX;
            MinY = minY;
            MinZ = minZ;
            MaxX = maxX;
            MaxY = maxY;
            MaxZ = maxZ;
        }
    }

    /// <summary>箱 1 件の遮蔽の判定結果。Occluded だけが隠す候補で、ほかは表示する</summary>
    public enum OcclusionVerdict : byte
    {
        /// <summary>頂点が near より手前にあるか、最も近い頂点が MinDistance 未満</summary>
        Near,
        /// <summary>画面の矩形と重ならない</summary>
        OutsideView,
        /// <summary>矩形のどこかのセルで、箱より奥まで見えている</summary>
        Visible,
        /// <summary>矩形のすべてのセルで、箱より手前に物がある</summary>
        Occluded,
    }

    /// <summary>箱の 8 頂点を射影した画面上の範囲（NDC、y が上）と、最も近い頂点の線形深度（m）</summary>
    public struct ProjectedBox
    {
        public float MinX, MaxX, MinY, MaxY;
        public float NearestDepth;

        /// <summary>画面の矩形と重ならないなら true</summary>
        public bool IsOutsideView => MaxX < -1f || MinX > 1f || MaxY < -1f || MinY > 1f;
    }

    /// <summary>写しのセルの矩形。両端を含む</summary>
    public struct CellRect
    {
        public int ColumnStart, ColumnEnd;
        public int RowStartFromTop, RowEndFromTop;

        public int CellCount => (ColumnEnd - ColumnStart + 1) * (RowEndFromTop - RowStartFromTop + 1);
    }

    /// <summary>
    /// 深度の写しに対して、箱が手前の物に完全に隠れているかを判定する
    /// </summary>
    public static class BoxOcclusionTest
    {
        /// <summary>見えているとみなす深度の、箱の最も近い頂点の深度に対する比</summary>
        public const float DepthScaleTolerance = 0.995f;

        /// <summary>見えているとみなす深度の、比に加えて引く幅（m）</summary>
        public const float DepthOffsetTolerance = 0.05f;

        /// <summary>
        /// 箱の 8 頂点を snapshot の行列で射影して判定する。nearestDepth には最も近い頂点の線形深度（m）を返す
        /// </summary>
        public static OcclusionVerdict Classify(DepthSnapshot snapshot, in WorldBox box, out float nearestDepth)
        {
            var inFront = TryProject(snapshot, box, out var projected);
            nearestDepth = projected.NearestDepth;
            if (!inFront || nearestDepth < snapshot.MinDistance)
                return OcclusionVerdict.Near;
            if (projected.IsOutsideView)
                return OcclusionVerdict.OutsideView;

            var rect = CellsOf(snapshot, projected, snapshot.DilateCells);
            var threshold = VisibleThreshold(nearestDepth);
            for (var row = rect.RowStartFromTop; row <= rect.RowEndFromTop; row++)
            {
                for (var col = rect.ColumnStart; col <= rect.ColumnEnd; col++)
                {
                    if (snapshot.At(col, row) >= threshold)
                        return OcclusionVerdict.Visible;
                }
            }
            return OcclusionVerdict.Occluded;
        }

        /// <summary>
        /// 箱の 8 頂点を射影する。頂点が 1 つでも near より手前にあれば false を返す（projected はそこまでの頂点の値）
        /// </summary>
        public static bool TryProject(DepthSnapshot snapshot, in WorldBox box, out ProjectedBox projected)
        {
            var m = snapshot.ViewProjection;
            var nearest = float.PositiveInfinity;
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            var inFront = true;
            for (var corner = 0; corner < 8; corner++)
            {
                var x = (corner & 1) == 0 ? box.MinX : box.MaxX;
                var y = (corner & 2) == 0 ? box.MinY : box.MaxY;
                var z = (corner & 4) == 0 ? box.MinZ : box.MaxZ;
                var w = m[12] * x + m[13] * y + m[14] * z + m[15];
                // near より手前の頂点を near の面で切って続ける形は採らない。カメラを囲む箱で矩形の計算が複雑になり、どのみち近くの物は隠さない
                if (!(w >= snapshot.Near))
                {
                    inFront = false;
                    break;
                }
                var ndcX = (m[0] * x + m[1] * y + m[2] * z + m[3]) / w;
                var ndcY = (m[4] * x + m[5] * y + m[6] * z + m[7]) / w;
                nearest = Math.Min(nearest, w);
                minX = Math.Min(minX, ndcX);
                maxX = Math.Max(maxX, ndcX);
                minY = Math.Min(minY, ndcY);
                maxY = Math.Max(maxY, ndcY);
            }
            // 射影の途中で out の構造体へ直接書く形は採らない。Mono はフィールドをレジスタに載せず、ワーカーの 1 回が遅くなる
            projected = new ProjectedBox { MinX = minX, MaxX = maxX, MinY = minY, MaxY = maxY, NearestDepth = nearest };
            return inFront;
        }

        /// <summary>射影した範囲が掛かるセルの矩形を、上下左右に dilate セル広げ、写しの内側に切り詰めて返す</summary>
        public static CellRect CellsOf(DepthSnapshot snapshot, in ProjectedBox projected, int dilate) => new CellRect
        {
            ColumnStart = ClampCell(CellOf(projected.MinX * 0.5f + 0.5f, snapshot.Width) - dilate, snapshot.Width),
            ColumnEnd = ClampCell(CellOf(projected.MaxX * 0.5f + 0.5f, snapshot.Width) + dilate, snapshot.Width),
            RowStartFromTop = ClampCell(CellOf(0.5f - projected.MaxY * 0.5f, snapshot.Height) - dilate, snapshot.Height),
            RowEndFromTop = ClampCell(CellOf(0.5f - projected.MinY * 0.5f, snapshot.Height) + dilate, snapshot.Height),
        };

        /// <summary>セルの最も遠い深度がこの値以上なら、最も近い頂点が nearestDepth の箱はそのセルで見えているとみなす</summary>
        public static float VisibleThreshold(float nearestDepth) => nearestDepth * DepthScaleTolerance - DepthOffsetTolerance;

        private static int CellOf(float unit, int count) => (int)MathF.Floor(unit * count);

        private static int ClampCell(int cell, int count) => Math.Max(0, Math.Min(count - 1, cell));
    }
}
