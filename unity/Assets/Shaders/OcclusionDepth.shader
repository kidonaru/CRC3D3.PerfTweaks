// カメラの深度を縮小し、出力 1 画素に対応する元画像のブロックで最も遠い線形深度を書く。遮蔽カリングの判定に読み戻す
Shader "Hidden/CRC3D3/PerfTweaks/OcclusionDepth"
{
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always

            CGPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            Texture2D _CameraDepthTexture;
            // xy: 元の深度の幅と高さ (画素)、zw: 出力の幅と高さ (画素)
            float4 _PerfTweaksOcclusionSize;

            // ブロックの 1 辺で読む画素の上限。1 辺がこれを超えるときは間引く。2560×1440 から 320×180 への縮小は 8×8 で、間引かない
            #define MAX_TAPS_PER_AXIS 16u

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert(uint id : SV_VertexID)
            {
                v2f o;
                float2 uv = float2((id << 1) & 2, id & 2);
                o.pos = float4(uv * 2.0 - 1.0, 0.5, 1.0);
                return o;
            }

            float frag(v2f i) : SV_Target
            {
                // 出力の画素の座標を uv に直して元の画素を選ぶ形は採らない。描画先が上下反転しているかで Y の向きを手で合わせることになる。
                // 出力と元の深度を同じ格納の行の順で対応させ、行の向きは CPU 側が 1 か所で決める
                uint2 dst = uint2(i.pos.xy);
                uint2 srcSize = uint2(_PerfTweaksOcclusionSize.xy);
                uint2 dstSize = uint2(_PerfTweaksOcclusionSize.zw);
                // 割り切れないときに切り捨てて隣と重ねない形は採らない。どのブロックにも入らない画素ができ、そこだけ見える隙間を見落とす
                uint2 start = dst * srcSize / dstSize;
                uint2 end = min(((dst + 1u) * srcSize + dstSize - 1u) / dstSize, srcSize);
                uint2 step = max((end - start + MAX_TAPS_PER_AXIS - 1u) / MAX_TAPS_PER_AXIS, 1u);

            #if defined(UNITY_REVERSED_Z)
                float farthest = 1.0;
            #else
                float farthest = 0.0;
            #endif
                [loop]
                for (uint y = start.y; y < end.y; y += step.y)
                {
                    [loop]
                    for (uint x = start.x; x < end.x; x += step.x)
                    {
                        float raw = _CameraDepthTexture.Load(int3(x, y, 0)).r;
                    #if defined(UNITY_REVERSED_Z)
                        farthest = min(farthest, raw);
                    #else
                        farthest = max(farthest, raw);
                    #endif
                    }
                }
                return LinearEyeDepth(farthest);
            }
            ENDCG
        }
    }
}
