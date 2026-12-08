using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using CrcMove.UI;
using CrcNavigation;
using HarmonyLib;
using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 画面に映っていないイベント地点の円とアイコン、画面の外かカメラから遠いキャンバス、透明度の部品を付け終えた説明パネルの Update を、
    /// Behaviour.enabled を下ろして止める。画面の外のキャンバスは Canvas も止めて、描画の準備を省く
    /// </summary>
    internal sealed class EventIconGateFeature : IDisposable
    {
        /// <summary>キャンバスをカメラへ向ける処理を動かす距離（m）。これより遠いキャンバスは止める</summary>
        private const float CanvasActiveDistance = 50f;

        /// <summary>円とアイコンの組とキャンバスの位置と大きさを測り直す周期（フレーム）。1 フレームに全体のこの数分の 1 ずつ測る</summary>
        private const int MeasureSlices = 32;

        /// <summary>円とアイコンの組やキャンバスを囲む球の半径に足す余裕（m）</summary>
        private const float BoundsMargin = 1f;

        /// <summary>無効の間かカメラが無い間に、破棄された物の記録を捨てる間隔（フレーム）</summary>
        private const int StalePruneFrames = 256;

        /// <summary>判定の時間を覚えておくフレーム数</summary>
        private const int PassWindowFrames = 600;

        private static readonly double TicksPerMillisecond = Stopwatch.Frequency / 1000.0;
        private static readonly TickTimeWindow PassTimes = new TickTimeWindow(PassWindowFrames);
        private static readonly BehaviourGateTally Tally = new BehaviourGateTally();
        private static EventIconGateFeature s_active;

        /// <summary>実機確認用。登録した円とアイコンの組の数</summary>
        internal static int SpriteGroupCount;

        /// <summary>実機確認用。登録したキャンバス（LookCameraCanvas）の数</summary>
        internal static int CanvasCount;

        /// <summary>実機確認用。この機能が今止めている Behaviour の数（円・アイコン・カメラへ向ける処理・Canvas・説明パネルの合計）</summary>
        internal static int DisabledCount => Tally.DisabledCount;

        /// <summary>実機確認用。直近 600 フレームの、1 フレームの判定の時間の平均（ミリ秒）</summary>
        internal static float PassAverageMilliseconds => PassTimes.Average;

        /// <summary>実機確認用。直近 600 フレームの、1 フレームの判定の時間の最大（ミリ秒）</summary>
        internal static float PassMaxMilliseconds => PassTimes.Max;

        private readonly Settings _settings;
        private readonly FieldInfo _circleSpriteField;
        private readonly FieldInfo _iconField;
        private readonly FieldInfo _iconSpriteField;
        private readonly List<SpriteGroup> _groups = new List<SpriteGroup>();
        private readonly List<CanvasEntry> _canvases = new List<CanvasEntry>();
        private readonly Plane[] _frustumPlanes = new Plane[6];
        private readonly float[] _frustumPlaneValues = new float[6 * FrustumSphereTest.PlaneStride];
        private readonly Vector3[] _corners = new Vector3[4];
        private Harmony _harmony;
        private Exception _patchError;
        private int _measureSlice;

        /// <summary>
        /// EventAreaCircleAnimation.Start と LookCameraCanvas.Awake に postfix を当て、以後に現れた物を登録する。
        /// ゲームの仕組みを読めないかパッチを当てられなければ、当てた分を外して例外を投げる
        /// </summary>
        public EventIconGateFeature(Settings settings)
        {
            _settings = settings;
            try
            {
                _circleSpriteField = DeclaredField.Find(typeof(EventAreaCircleAnimation), "m_1stCircle", typeof(SpriteRenderer));
                _iconField = DeclaredField.Find(typeof(EventAreaCircleAnimation), "m_icon", typeof(EventPointIcon));
                _iconSpriteField = DeclaredField.Find(typeof(EventPointIcon), "m_iconSpriteRenderer", typeof(SpriteRenderer));
                var circleStart = DeclaredMethod.Find(typeof(EventAreaCircleAnimation), "Start");
                var canvasAwake = DeclaredMethod.Find(typeof(LookCameraCanvas), "Awake");
                // 各 Update に prefix を当てて飛ばす形は採らない。数百ある軽い Update の 1 回ずつに prefix の手間が乗り、別の部品で試したときは飛ばさない方が軽かった
                _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".eventicongate");
                _harmony.Patch(circleStart, postfix: new HarmonyMethod(typeof(EventIconGateFeature), nameof(CircleStartPostfix)));
                _harmony.Patch(canvasAwake, postfix: new HarmonyMethod(typeof(EventIconGateFeature), nameof(CanvasAwakePostfix)));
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
        /// 毎フレーム Update から呼ぶ。無効のときかカメラが無いときは、止めた物をすべて戻す。
        /// postfix で例外が出ていれば例外を投げるので、呼び出し側は Dispose して機能を止めること
        /// </summary>
        public void Tick()
        {
            if (_patchError != null)
                throw new InvalidOperationException("EventAreaCircleAnimation.Start か LookCameraCanvas.Awake のパッチの中で例外が出ました", _patchError);

            var start = Stopwatch.GetTimestamp();
            if (_settings.IsEnabled(_settings.EventIconGateEnabled) && GameCamera.TryGet(out var camera))
            {
                ReadFrustum(camera);
                _measureSlice = (_measureSlice + 1) % MeasureSlices;
                UpdateSpriteGroups();
                UpdateCanvases(camera.transform.position);
            }
            else if (DisabledCount > 0 || Time.frameCount % StalePruneFrames == 0)
            {
                // 無効の間も毎フレーム全部を戻す形は採らない。有効のときより多くの物を毎フレーム調べることになり、無効にして負荷を比べるときの基準に、この機能の走査が混ざる
                RestoreAll();
            }
            PassTimes.Add((float)((Stopwatch.GetTimestamp() - start) / TicksPerMillisecond));
            SpriteGroupCount = _groups.Count;
            CanvasCount = _canvases.Count;
        }

        /// <summary>postfix を外し、止めた物をすべて戻して記録を捨てる。複数回呼び出してよい</summary>
        public void Dispose()
        {
            if (s_active == this)
                s_active = null;
            try
            {
                if (_harmony != null)
                {
                    _harmony.UnpatchSelf();
                    _harmony = null;
                }
            }
            finally
            {
                RestoreAll();
                _groups.Clear();
                _canvases.Clear();
                SpriteGroupCount = 0;
                CanvasCount = 0;
            }
        }

        /// <summary>カメラの視錐台の 6 枚の平面を読む。このフレームの球の判定はこの値を使う</summary>
        private void ReadFrustum(Camera camera)
        {
            GeometryUtility.CalculateFrustumPlanes(camera, _frustumPlanes);
            for (var i = 0; i < _frustumPlanes.Length; i++)
            {
                var normal = _frustumPlanes[i].normal;
                var offset = i * FrustumSphereTest.PlaneStride;
                _frustumPlaneValues[offset] = normal.x;
                _frustumPlaneValues[offset + 1] = normal.y;
                _frustumPlaneValues[offset + 2] = normal.z;
                _frustumPlaneValues[offset + 3] = _frustumPlanes[i].distance;
            }
        }

        /// <summary>
        /// 円とアイコンの組の位置と大きさを 32 個おきに測り直し、すべての組について、アクティブでどちらのスプライトも描かれていない組を止め、
        /// それ以外の組を戻す。画面の外の組はスプライトを調べずに止める
        /// </summary>
        private void UpdateSpriteGroups()
        {
            for (var i = _groups.Count - 1; i >= 0; i--)
            {
                var group = _groups[i];
                if (!group.HasBounds || i % MeasureSlices == _measureSlice)
                {
                    if (group.IsDestroyed)
                    {
                        group.Restore();
                        _groups.RemoveAt(i);
                        continue;
                    }
                    group.Measure();
                }

                // 非アクティブな組も止める形は採らない。Update はもともと走っておらず軽くならないうえ、画面の中で表示に戻ったフレームにアイコンが古い向きのまま描かれる
                if (!group.Active)
                {
                    group.Restore();
                    continue;
                }

                var center = group.Center;
                // 全部の組のスプライトを毎フレーム調べる形は採らない。170 組あまりの isVisible などを毎フレーム読むことになり、判定だけで 0.2 ms かかる
                if (FrustumSphereTest.IsOutside(_frustumPlaneValues, center.x, center.y, center.z, group.Radius))
                    group.Disable();
                else if (group.IsDestroyed)
                    group.Restore();
                else if (group.CircleSprite.isVisible || group.IconSprite.isVisible || !group.CircleObject.activeInHierarchy)
                    group.Restore();
                else
                    group.Disable();
            }
        }

        /// <summary>
        /// キャンバスの位置と大きさを 32 個おきに測り直し、すべてのキャンバスについて、画面の外のキャンバスとカメラから遠いキャンバスを止め、
        /// 画面に入ったキャンバスと近づいたキャンバスを戻す。透明度の部品を付け終えた説明パネルも止める
        /// </summary>
        private void UpdateCanvases(Vector3 cameraPosition)
        {
            // 全部のキャンバスを毎フレーム測る形は採らない。キャンバスの位置と四隅を毎フレーム 140 個あまり読むことになる
            for (var i = _canvases.Count - 1; i >= 0; i--)
            {
                var entry = _canvases[i];
                if (!entry.HasBounds || i % MeasureSlices == _measureSlice)
                {
                    if (entry.Look.Target == null)
                    {
                        entry.Restore();
                        _canvases.RemoveAt(i);
                        continue;
                    }
                    MeasureBounds(entry);
                    var panel = entry.Panel;
                    if (panel != null && !panel.DisabledByUs && panel.Target != null && panel.Target.TryGetComponent<CanvasGroup>(out _))
                        panel.Disable();
                }

                var center = entry.Center;
                var outside = FrustumSphereTest.IsOutside(_frustumPlaneValues, center.x, center.y, center.z, entry.Radius);
                if (outside)
                    entry.Canvas?.Disable();
                else
                    entry.Canvas?.Restore();

                if (outside || (center - cameraPosition).sqrMagnitude >= CanvasActiveDistance * CanvasActiveDistance)
                {
                    entry.Look.Disable();
                }
                else if (entry.Look.DisabledByUs && entry.Look.Target != null)
                {
                    // 有効に戻すだけの形は採らない。LookCameraCanvas.Update は向きを 1 フレームに 1 割ずつしか近づけないので、止めていた間の向きから回って見える
                    entry.Transform.rotation = FacingRotation(entry.Transform.position, cameraPosition);
                    entry.Look.Restore();
                }
            }
        }

        /// <summary>キャンバスの位置と、どう回っても四隅が収まる球の半径を測る。キャンバスは破棄されていないこと</summary>
        private void MeasureBounds(CanvasEntry entry)
        {
            var center = entry.Transform.position;
            entry.Transform.GetWorldCorners(_corners);
            var radiusSquared = 0f;
            for (var i = 0; i < _corners.Length; i++)
                radiusSquared = Mathf.Max(radiusSquared, (_corners[i] - center).sqrMagnitude);
            entry.Center = center;
            entry.Radius = Mathf.Sqrt(radiusSquared) + BoundsMargin;
            entry.HasBounds = true;
        }

        /// <summary>止めた物をすべて戻し、破棄された物の記録を捨てる</summary>
        private void RestoreAll()
        {
            for (var i = _groups.Count - 1; i >= 0; i--)
            {
                var group = _groups[i];
                group.Restore();
                if (group.IsDestroyed)
                    _groups.RemoveAt(i);
            }
            for (var i = _canvases.Count - 1; i >= 0; i--)
            {
                var entry = _canvases[i];
                entry.Restore();
                if (entry.Look.Target == null)
                    _canvases.RemoveAt(i);
            }
        }

        /// <summary>LookCameraCanvas.Update が近づけていく先の向き。ゲームと同じ式で求める</summary>
        private static Quaternion FacingRotation(Vector3 canvasPosition, Vector3 cameraPosition)
        {
            // カメラへの向き（canvasPosition - cameraPosition）にする形は採らない。ゲームの Update はこの式の向きへ近づけるので、戻した後にキャンバスが回る
            var forward = 2f * canvasPosition - cameraPosition;
            forward.y = 0f;
            return Quaternion.LookRotation(forward, Vector3.up);
        }

        private static void CircleStartPostfix(EventAreaCircleAnimation __instance)
        {
            var self = s_active;
            if (self == null || self._patchError != null)
                return;
            try
            {
                self.RegisterCircle(__instance);
            }
            catch (Exception e)
            {
                // 例外をゲームへ投げ返す形は採らない。イベント地点が現れるたびにゲームのログへ例外が出て、この機能も止まらない
                self._patchError = e;
            }
        }

        private static void CanvasAwakePostfix(LookCameraCanvas __instance)
        {
            var self = s_active;
            if (self == null || self._patchError != null)
                return;
            try
            {
                self.RegisterCanvas(__instance);
            }
            catch (Exception e)
            {
                self._patchError = e;
            }
        }

        private void RegisterCircle(EventAreaCircleAnimation circle)
        {
            var circleSprite = (SpriteRenderer)_circleSpriteField.GetValue(circle);
            var icon = (EventPointIcon)_iconField.GetValue(circle);
            var iconSprite = icon != null ? (SpriteRenderer)_iconSpriteField.GetValue(icon) : null;
            // 見つかった方のスプライトだけで判定する形は採らない。調べていない方が描かれていても止めてしまう
            if (circleSprite == null || iconSprite == null)
                return;
            _groups.Add(new SpriteGroup(circle, icon, circleSprite, iconSprite));
        }

        private void RegisterCanvas(LookCameraCanvas look)
        {
            var canvas = look.TryGetComponent<Canvas>(out var found) ? new BehaviourGate(found, Tally) : null;
            var panel = look.GetComponentInChildren<EventPointInfoPanel>(true);
            _canvases.Add(new CanvasEntry(look, canvas, panel != null ? new BehaviourGate(panel, Tally) : null));
        }

        /// <summary>イベント地点の円 1 つと、その上のアイコン。どちらかのスプライトが描かれている間だけ両方を動かす</summary>
        private sealed class SpriteGroup
        {
            public readonly BehaviourGate Circle;
            public readonly BehaviourGate Icon;
            public readonly SpriteRenderer CircleSprite;
            public readonly SpriteRenderer IconSprite;

            /// <summary>円の GameObject。アイコンはこの子にある</summary>
            public readonly GameObject CircleObject;

            /// <summary>最後に測った、2 つのスプライトを囲む球の中心。HasBounds が false の間は使わない</summary>
            public Vector3 Center;

            /// <summary>最後に測った、2 つのスプライトを囲む球の半径に余裕を足した値（m）</summary>
            public float Radius;

            /// <summary>最後に測ったときに円の GameObject がアクティブだったか</summary>
            public bool Active;

            public bool HasBounds;

            public SpriteGroup(EventAreaCircleAnimation circle, EventPointIcon icon, SpriteRenderer circleSprite, SpriteRenderer iconSprite)
            {
                Circle = new BehaviourGate(circle, Tally);
                Icon = new BehaviourGate(icon, Tally);
                CircleSprite = circleSprite;
                IconSprite = iconSprite;
                CircleObject = circle.gameObject;
            }

            /// <summary>円・アイコン・2 つのスプライトのどれかが破棄されていれば true</summary>
            public bool IsDestroyed => Circle.Target == null || Icon.Target == null || CircleSprite == null || IconSprite == null;

            /// <summary>アクティブかどうかと、2 つのスプライトを囲む球を測り直す。どれも破棄されていないこと</summary>
            public void Measure()
            {
                Active = CircleObject.activeInHierarchy;
                var bounds = CircleSprite.bounds;
                bounds.Encapsulate(IconSprite.bounds);
                Center = bounds.center;
                Radius = bounds.extents.magnitude + BoundsMargin;
                HasBounds = true;
            }

            public void Disable()
            {
                Circle.Disable();
                Icon.Disable();
            }

            public void Restore()
            {
                Circle.Restore();
                Icon.Restore();
            }
        }

        /// <summary>カメラへ向くキャンバス 1 つと、その Canvas と、その中のイベントの説明パネル</summary>
        private sealed class CanvasEntry
        {
            public readonly BehaviourGate Look;

            /// <summary>LookCameraCanvas と同じ GameObject の Canvas。無ければ null</summary>
            public readonly BehaviourGate Canvas;

            public readonly RectTransform Transform;

            /// <summary>説明パネル。キャンバスの中に無ければ null</summary>
            public readonly BehaviourGate Panel;

            /// <summary>最後に測ったキャンバスの位置。HasBounds が false の間は使わない</summary>
            public Vector3 Center;

            /// <summary>Center を中心に、キャンバスがどう回っても四隅が収まる球の半径（m）。余裕を含む</summary>
            public float Radius;

            /// <summary>Center と Radius を一度でも測った</summary>
            public bool HasBounds;

            public CanvasEntry(LookCameraCanvas look, BehaviourGate canvas, BehaviourGate panel)
            {
                Look = new BehaviourGate(look, Tally);
                Canvas = canvas;
                Transform = (RectTransform)look.transform;
                Panel = panel;
            }

            public void Restore()
            {
                Look.Restore();
                Canvas?.Restore();
                Panel?.Restore();
            }
        }
    }
}
