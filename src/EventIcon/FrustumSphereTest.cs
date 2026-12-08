namespace CRC3D3.PerfTweaks
{
    /// <summary>球がカメラの視錐台の外にあるかを判定する</summary>
    public static class FrustumSphereTest
    {
        /// <summary>平面 1 枚の値の数（法線の x・y・z と距離）</summary>
        public const int PlaneStride = 4;

        /// <summary>
        /// 球全体がどれかの平面の外側にあれば true。planes は平面ごとに法線の x・y・z と距離を並べた配列で、
        /// 法線が視錐台の内側を向き、点 p の平面からの距離が「法線・p + 距離」になること（GeometryUtility.CalculateFrustumPlanes と同じ）
        /// </summary>
        public static bool IsOutside(float[] planes, float x, float y, float z, float radius)
        {
            for (var i = 0; i < planes.Length; i += PlaneStride)
            {
                if (planes[i] * x + planes[i + 1] * y + planes[i + 2] * z + planes[i + 3] < -radius)
                    return true;
            }
            return false;
        }
    }
}
