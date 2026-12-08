using System;

namespace CRC3D3.PerfTweaks
{
    /// <summary>カメラの位置と向き（正規化済みの四元数）</summary>
    public readonly struct CameraPose
    {
        public readonly float X, Y, Z;
        public readonly float Qx, Qy, Qz, Qw;

        public CameraPose(float x, float y, float z, float qx, float qy, float qz, float qw)
        {
            X = x;
            Y = y;
            Z = z;
            Qx = qx;
            Qy = qy;
            Qz = qz;
            Qw = qw;
        }
    }

    /// <summary>
    /// 前フレームからのカメラの動きで、場面の切り替わりと、判定で矩形を広げるセル数を決める
    /// </summary>
    public static class CameraCutRule
    {
        /// <summary>これ以上動いたら切り替わりとみなす距離（m）</summary>
        public const float CutDistance = 3f;

        /// <summary>これ以上回ったら切り替わりとみなす角度（度）</summary>
        public const float CutAngleDegrees = 25f;

        /// <summary>これ未満の移動なら止まっているとみなす距離（m）</summary>
        public const float StillDistance = 0.02f;

        /// <summary>止まっているときに矩形を広げるセル数</summary>
        public const int StillDilateCells = 1;

        /// <summary>動いているときに矩形を広げるセル数</summary>
        public const int MovingDilateCells = 3;

        /// <summary>前フレームから 3m 以上動くか 25° 以上回ったら true を返す</summary>
        public static bool IsCut(in CameraPose previous, in CameraPose current)
            => Distance(previous, current) >= CutDistance || AngleDegrees(previous, current) >= CutAngleDegrees;

        /// <summary>前フレームからの移動が 2cm 未満なら 1、それ以上なら 3 を返す</summary>
        public static int DilateCells(in CameraPose previous, in CameraPose current)
        {
            // 回転も含めて広げる形は採らない。カメラの位置を中心に回るだけなら、手前の物と奥の物の重なりは変わらない
            return Distance(previous, current) < StillDistance ? StillDilateCells : MovingDilateCells;
        }

        private static float Distance(in CameraPose a, in CameraPose b)
        {
            var dx = a.X - b.X;
            var dy = a.Y - b.Y;
            var dz = a.Z - b.Z;
            return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static float AngleDegrees(in CameraPose a, in CameraPose b)
        {
            var dot = Math.Abs(a.Qx * b.Qx + a.Qy * b.Qy + a.Qz * b.Qz + a.Qw * b.Qw);
            return 2f * MathF.Acos(Math.Min(dot, 1f)) * (180f / MathF.PI);
        }
    }
}
