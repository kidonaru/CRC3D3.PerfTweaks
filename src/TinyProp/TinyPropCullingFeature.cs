using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 背景の Animator の配下にある MeshRenderer のうち、画面に 2 ピクセルより小さく映る物を forceRenderingOff で描かないようにする。
    /// ゲームが CullCompletely にした Animator は、配下をすべて描かない間 Unity が評価も止める
    /// </summary>
    internal sealed class TinyPropCullingFeature : IDisposable
    {
        /// <summary>レンダラーの大きさを測り直す周期（フレーム）。1 フレームに全体のこの数分の 1 ずつ測る</summary>
        private const int MeasureSlices = 64;

        /// <summary>無効の間かカメラが無い間に、破棄された物の記録を捨てる間隔（フレーム）</summary>
        private const int StalePruneFrames = 256;

        private static TinyPropCullingFeature s_active;

        /// <summary>実機確認用。登録したレンダラーの数</summary>
        internal static int RendererCount;

        /// <summary>実機確認用。この機能が今描かないようにしているレンダラーの数</summary>
        internal static int HiddenCount;

        private readonly Settings _settings;
        private readonly GameGateState _gate;
        private readonly List<PropRenderer> _renderers = new List<PropRenderer>();

        /// <summary>_renderers と同じ並びの、毎フレームの判定で読む値</summary>
        private readonly List<PropSize> _sizes = new List<PropSize>();
        private readonly Dictionary<int, PropRenderer> _rendererById = new Dictionary<int, PropRenderer>();
        private readonly List<Animator> _animators = new List<Animator>();
        private readonly List<MeshRenderer> _meshRenderers = new List<MeshRenderer>();
        private Harmony _harmony;
        private Exception _patchError;
        private int _slice;
        private int _hiddenCount;

        /// <summary>
        /// BgAnimatorCulling.Apply に postfix を当てて以後に読み込まれた背景と置かれた小物を登録し、gate でゲームの表示の書き込みを購読する。
        /// ゲームの仕組みを読めないかパッチを当てられなければ、当てた分を外して例外を投げる。gate は null でないこと。gate の所有権は呼び出し元に残る
        /// </summary>
        public TinyPropCullingFeature(Settings settings, GameGateState gate)
        {
            _settings = settings;
            _gate = gate;
            try
            {
                var apply = AccessTools.DeclaredMethod(typeof(BgAnimatorCulling), nameof(BgAnimatorCulling.Apply), new[] { typeof(GameObject) });
                if (apply == null || !apply.IsStatic)
                    throw new MissingMethodException("BgAnimatorCulling.Apply(GameObject) が見つかりません");
                _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".tinyprop");
                _harmony.Patch(apply, postfix: new HarmonyMethod(typeof(TinyPropCullingFeature), nameof(ApplyPostfix)));
                _gate.GameWroteShown += OnGameWroteShown;
                s_active = this;
            }
            catch
            {
                // 途中まで作ったまま投げる形は採らない。呼び出し側は null を受け取るので、当てた postfix が残る
                Dispose();
                throw;
            }
        }

        /// <summary>
        /// 毎フレーム Update から呼ぶ。無効のときかカメラが無いときは、描かないようにした物をすべて戻す。
        /// postfix かゲームの表示の書き込みの購読で例外が出ていれば例外を投げるので、呼び出し側は Dispose して機能を止めること
        /// </summary>
        public void Tick()
        {
            if (_patchError != null)
                throw new InvalidOperationException("BgAnimatorCulling.Apply のパッチの中で例外が出ました", _patchError);
            _gate.ThrowIfFailed();

            // 平行投影のカメラで判定する形は採らない。画面上の大きさが距離で変わらないので、近くの物まで描かなくなる
            if (_settings.IsEnabled(_settings.TinyPropCullingEnabled) && GameCamera.TryGet(out var camera) && !camera.orthographic)
                UpdateRenderers(camera);
            else if (_hiddenCount > 0 || Time.frameCount % StalePruneFrames == 0)
                RestoreAll();
            RendererCount = _renderers.Count;
            HiddenCount = _hiddenCount;
        }

        /// <summary>postfix と購読を外し、描かないようにした物をすべて戻して記録を捨てる。複数回呼び出してよい</summary>
        public void Dispose()
        {
            if (s_active == this)
                s_active = null;
            try
            {
                _gate.GameWroteShown -= OnGameWroteShown;
                if (_harmony != null)
                {
                    _harmony.UnpatchSelf();
                    _harmony = null;
                }
            }
            finally
            {
                RestoreAll();
                _renderers.Clear();
                _sizes.Clear();
                _rendererById.Clear();
                RendererCount = 0;
                HiddenCount = 0;
            }
        }

        /// <summary>
        /// レンダラーの大きさを 64 個おきに測り直し、すべてのレンダラーについて、画面に小さく映る物を描かないようにし、大きく映るようになった物を戻す
        /// </summary>
        private void UpdateRenderers(Camera camera)
        {
            var cameraPosition = camera.transform.position;
            var pixelsPerRadian = camera.pixelHeight / (camera.fieldOfView * Mathf.Deg2Rad);
            // 全部のレンダラーを毎フレーム測る形は採らない。数千のレンダラーの bounds を毎フレーム読むことになる
            _slice = (_slice + 1) % MeasureSlices;
            for (var i = _sizes.Count - 1; i >= 0; i--)
            {
                if (i % MeasureSlices == _slice)
                {
                    var renderer = _renderers[i].Renderer;
                    if (renderer == null)
                    {
                        Forget(i);
                        continue;
                    }
                    _sizes[i] = PropSize.Measure(renderer, _sizes[i].Hidden);
                }
                // レンダラーごとの記録を毎フレーム辿る形は採らない。数千の記録がメモリに散らばっていて、読むだけで 0.3 ms かかる
                var size = _sizes[i];
                var dx = size.X - cameraPosition.x;
                var dy = size.Y - cameraPosition.y;
                var dz = size.Z - cameraPosition.z;
                var hidden = ScreenSizeRule.IsHidden(size.Hidden, size.Diameter, dx * dx + dy * dy + dz * dz, pixelsPerRadian);
                if (hidden != size.Hidden)
                    Write(i, hidden);
            }
        }

        /// <summary>描かないようにした物をすべて戻し、破棄された物の記録を捨てる</summary>
        private void RestoreAll()
        {
            for (var i = _renderers.Count - 1; i >= 0; i--)
            {
                var entry = _renderers[i];
                if (entry.Renderer == null)
                    Forget(i);
                else if (entry.Hidden)
                    Write(i, false);
            }
        }

        /// <summary>レンダラーを描かないようにするか、ゲームの値へ戻す。破棄されていれば何も書かず、次に測るときに記録を捨てる</summary>
        private void Write(int index, bool hidden)
        {
            var entry = _renderers[index];
            var renderer = entry.Renderer;
            // 破棄されたレンダラーへ書く形は採らない。MissingReferenceException で機能ごと止まる
            if (renderer == null)
                return;
            // 戻すときに false を書く形は採らない。ゲームの BgRenderGate が隠している物まで描く
            renderer.forceRenderingOff = hidden || _gate.GameValue(renderer);
            entry.Hidden = hidden;
            var size = _sizes[index];
            size.Hidden = hidden;
            _sizes[index] = size;
            _hiddenCount += hidden ? 1 : -1;
        }

        private void Forget(int index)
        {
            var entry = _renderers[index];
            if (entry.Hidden)
                _hiddenCount--;
            _rendererById.Remove(entry.Id);
            _renderers.RemoveAt(index);
            _sizes.RemoveAt(index);
        }

        /// <summary>ゲームが forceRenderingOff に false を書いたレンダラーが、この機能が描かないようにしている物なら true に書き直す</summary>
        private void OnGameWroteShown(Renderer renderer)
        {
            if (_rendererById.TryGetValue(renderer.GetInstanceID(), out var entry) && entry.Hidden)
                renderer.forceRenderingOff = true;
        }

        private static void ApplyPostfix(GameObject root)
        {
            var self = s_active;
            if (self == null || self._patchError != null || root == null)
                return;
            try
            {
                self.Register(root);
            }
            catch (Exception e)
            {
                // 例外をゲームへ投げ返す形は採らない。背景の読み込みか小物の配置が途中で止まる
                self._patchError = e;
            }
        }

        /// <summary>root の配下の Animator（非アクティブな物を含む）ごとに、その配下の MeshRenderer を登録する。キャラの配下の Animator は除く</summary>
        private void Register(GameObject root)
        {
            root.GetComponentsInChildren(true, _animators);
            try
            {
                for (var i = 0; i < _animators.Count; i++)
                {
                    var animator = _animators[i];
                    // キャラの配下も登録する形は採らない。キャラのレンダラーの forceRenderingOff はゲームの CharacterRenderGate が書き、表示に戻すときに false で上書きする
                    if (IsUnderCharacter(animator))
                        continue;
                    animator.GetComponentsInChildren(true, _meshRenderers);
                    for (var j = 0; j < _meshRenderers.Count; j++)
                    {
                        var renderer = _meshRenderers[j];
                        var id = renderer.GetInstanceID();
                        if (_rendererById.ContainsKey(id))
                            continue;
                        var entry = new PropRenderer(renderer, id);
                        _rendererById.Add(id, entry);
                        _renderers.Add(entry);
                        _sizes.Add(PropSize.Unmeasured);
                    }
                }
            }
            finally
            {
                _animators.Clear();
                _meshRenderers.Clear();
            }
        }

        /// <summary>ゲームの BgAnimatorCulling.IsSafeToCull と同じく、Maid・TBody・CharacterRenderGate のどれかの配下なら true</summary>
        private static bool IsUnderCharacter(Animator animator)
            => animator.GetComponentInParent<Maid>(true) != null || animator.GetComponentInParent<TBody>(true) != null
                || animator.GetComponentInParent<CharacterRenderGate>(true) != null;

        private sealed class PropRenderer
        {
            public readonly MeshRenderer Renderer;

            /// <summary>Renderer の InstanceID。破棄された後に記録を捨てるのに使う</summary>
            public readonly int Id;

            /// <summary>この機能が描かないようにしている</summary>
            public bool Hidden;

            public PropRenderer(MeshRenderer renderer, int id)
            {
                Renderer = renderer;
                Id = id;
            }
        }

        /// <summary>レンダラー 1 つの、最後に測った bounds と今描いていないか</summary>
        private struct PropSize
        {
            /// <summary>まだ測っていないレンダラーの値。描く側に倒れる</summary>
            public static readonly PropSize Unmeasured = new PropSize { Diameter = float.PositiveInfinity };

            /// <summary>bounds の中心</summary>
            public float X, Y, Z;

            /// <summary>bounds を囲む球の直径（m）。まだ測っていないか大きさが 0 なら正の無限大</summary>
            public float Diameter;

            /// <summary>PropRenderer.Hidden と同じ値</summary>
            public bool Hidden;

            /// <summary>bounds を測る。renderer は破棄されていないこと</summary>
            public static PropSize Measure(MeshRenderer renderer, bool hidden)
            {
                var bounds = renderer.bounds;
                var center = bounds.center;
                var diameter = 2f * bounds.extents.magnitude;
                // 大きさ 0 の bounds のまま判定する形は採らない。中身の無い bounds を返すレンダラーを、大きさを測れるまで描かない
                return new PropSize { X = center.x, Y = center.y, Z = center.z, Diameter = diameter > 0f ? diameter : float.PositiveInfinity, Hidden = hidden };
            }
        }
    }
}
