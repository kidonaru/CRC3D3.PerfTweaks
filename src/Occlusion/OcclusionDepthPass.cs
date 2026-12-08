using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 不透明描画の後に、カメラの深度を縮小して最も遠い線形深度の RT に書き、その RT の読み戻しを要求する URP のパス
    /// </summary>
    internal sealed class OcclusionDepthPass : ScriptableRenderPass
    {
        private const string ProfilerTag = "PerfTweaks.OcclusionDepth";

        private static readonly int SizeId = Shader.PropertyToID("_PerfTweaksOcclusionSize");

        private readonly Material _material;
        private readonly RenderTexture _target;
        private readonly Action<DepthSnapshot> _onRequested;
        private readonly Action<AsyncGPUReadbackRequest> _onReadback;
        private readonly Action<Exception> _onError;
        private int _checkedWidth;
        private int _checkedHeight;

        /// <summary>カメラの値を書き込む写し。積む直前に設定する</summary>
        public DepthSnapshot Snapshot { get; set; }

        /// <summary>
        /// material と target は呼び出し側が持ち、破棄も呼び出し側が行う。target は写しと同じ大きさの RFloat。
        /// 読み戻しを要求したら onRequested を、結果が届いたら onReadback を呼ぶ。描画中の例外は外へ出さず onError へ渡す
        /// </summary>
        public OcclusionDepthPass(Material material, RenderTexture target, Action<DepthSnapshot> onRequested,
            Action<AsyncGPUReadbackRequest> onReadback, Action<Exception> onError)
        {
            _material = material;
            _target = target;
            _onRequested = onRequested;
            _onReadback = onReadback;
            _onError = onError;
            renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            try
            {
                Capture(context, ref renderingData.cameraData);
            }
            catch (Exception e)
            {
                _onError(e);
            }
        }

        /// <summary>
        /// 深度テクスチャの格納の 0 行目が画面の上端かを返す。写しの行の向きを決めるのはここだけ
        /// </summary>
        internal static bool FirstRowIsTop(ref CameraData cameraData)
        {
            // 常に下の行が先とみなす形は採らない。深度テクスチャはカメラの描画先と同じ向きに格納され、
            // D3D で中間の RT を使わずに描くカメラでは上の行が先になる
            return SystemInfo.graphicsUVStartsAtTop && !cameraData.IsCameraProjectionMatrixFlipped();
        }

        private void Capture(ScriptableRenderContext context, ref CameraData cameraData)
        {
            var descriptor = cameraData.cameraTargetDescriptor;
            EnsureEveryPixelIsRead(descriptor.width, descriptor.height);

            var camera = cameraData.camera;
            var snapshot = Snapshot;
            // GPU 用の射影行列は採らない。判定は OpenGL の向きのクリップ座標で行い、行の向きは FirstRowIsTop で別に扱う
            WriteRowMajor(camera.projectionMatrix * camera.worldToCameraMatrix, snapshot.ViewProjection);
            snapshot.Near = camera.nearClipPlane;
            snapshot.FirstRowIsTop = FirstRowIsTop(ref cameraData);
            snapshot.CapturedAt = Time.realtimeSinceStartup;

            var renderer = cameraData.renderer;
            var cmd = CommandBufferPool.Get(ProfilerTag);
            try
            {
                cmd.SetGlobalVector(SizeId, new Vector4(descriptor.width, descriptor.height, _target.width, _target.height));
                cmd.SetRenderTarget(_target);
                cmd.DrawProcedural(Matrix4x4.identity, _material, 0, MeshTopology.Triangles, 3);
                // 描画先を戻さない形は採らない。URP は自分の記録と同じ描画先なら再設定を省くため、後続の半透明の描画が縮小した RT へ向かう
                cmd.SetRenderTarget(renderer.cameraColorTargetHandle, renderer.cameraDepthTargetHandle);
                // AsyncGPUReadback.Request を直接呼ぶ形は採らない。このコマンドバッファより先に実行され、前のフレームの中身を読む
                cmd.RequestAsyncReadback(_target, 0, TextureFormat.RFloat, _onReadback);
                context.ExecuteCommandBuffer(cmd);
            }
            finally
            {
                CommandBufferPool.Release(cmd);
            }
            _onRequested(snapshot);
        }

        private void EnsureEveryPixelIsRead(int sourceWidth, int sourceHeight)
        {
            if (sourceWidth == _checkedWidth && sourceHeight == _checkedHeight)
                return;
            // 上限を超えたら間引いて読む形は採らない。読まなかった画素にだけ見える隙間を見落とし、見えている背景を隠す
            if (DepthSnapshot.MaxBlockSpan(sourceWidth, _target.width) > DepthSnapshot.MaxTapsPerAxis
                || DepthSnapshot.MaxBlockSpan(sourceHeight, _target.height) > DepthSnapshot.MaxTapsPerAxis)
                throw new NotSupportedException($"描画先 {sourceWidth}x{sourceHeight} は大きすぎて、深度を全画素読めません");
            _checkedWidth = sourceWidth;
            _checkedHeight = sourceHeight;
        }

        private static void WriteRowMajor(Matrix4x4 matrix, float[] destination)
        {
            for (var row = 0; row < 4; row++)
                for (var col = 0; col < 4; col++)
                    destination[row * 4 + col] = matrix[row, col];
        }
    }
}
