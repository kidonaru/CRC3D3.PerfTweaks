using System;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// メインカメラの深度を縮小して読み戻し、他の物に完全に隠れている背景を描かないようにする
    /// </summary>
    internal sealed class OcclusionCullingFeature : IDisposable
    {
        internal const string ShaderName = "Hidden/CRC3D3/PerfTweaks/OcclusionDepth";

        /// <summary>候補を集め直す間隔（秒）。昼夜で切り替わる物を拾う</summary>
        private const float CollectIntervalSeconds = 15f;

        /// <summary>候補の収集に 1 フレームで使う時間の上限（ミリ秒）</summary>
        private const double CollectBudgetMilliseconds = 1.0;

        /// <summary>Tick の中で、判定結果の反映・書き込み・収集に使う時間の合計の目安（ミリ秒）。収集はこの残りの時間だけ行う</summary>
        private const double TickWorkBudgetMilliseconds = 1.2;

        /// <summary>集め終えた候補で表を置き換えるのに残しておく時間（ミリ秒）。残りが足りなければ次のフレームに回す</summary>
        private const double ReplaceReserveMilliseconds = 0.5;

        /// <summary>Tick の所要時間を覚えておくフレーム数</summary>
        private const int TickWindowFrames = 600;

        /// <summary>止めるときにワーカーの終了を待つ時間（ミリ秒）</summary>
        private const int WorkerJoinTimeoutMilliseconds = 1000;

        private const string StatusInactive = "停止";
        private const string StatusDisabled = "無効";
        private const string StatusNoBackground = "背景なし";
        private const string StatusWaitingGame = "ゲームの収集待ち";
        private const string StatusCollecting = "最初の収集中";
        private const string StatusRunning = "動作中";

        private static readonly double TicksPerMillisecond = Stopwatch.Frequency / 1000.0;
        private static readonly TickTimeWindow TickTimes = new TickTimeWindow(TickWindowFrames);
        private static OcclusionApplier s_applier;
        private static bool s_recollectRequested;

        /// <summary>実機確認用。パスを積んだ回数</summary>
        internal static int EnqueueCount;

        /// <summary>実機確認用。読み戻しが届いた回数</summary>
        internal static int ReadbackCount;

        /// <summary>実機確認用。読み戻しが失敗した回数</summary>
        internal static int ReadbackErrorCount;

        /// <summary>実機確認用。直近の読み戻しの、要求から届くまでのフレーム数</summary>
        internal static int LastReadbackLatencyFrames;

        /// <summary>実機確認用。届いた読み戻しの遅れ（フレーム）の合計</summary>
        internal static long ReadbackLatencyFramesSum;

        /// <summary>実機確認用。最新の再利用バッファ。同じバッファの次の撮影が始まるまで有効</summary>
        internal static DepthSnapshot LatestSnapshot { get; private set; }

        /// <summary>実機確認用。今の状態（停止・無効・背景なし・ゲームの収集待ち・最初の収集中・動作中）</summary>
        internal static string Status = StatusInactive;

        /// <summary>実機確認用。候補の数</summary>
        internal static int CandidateCount;

        /// <summary>実機確認用。影だけ残して隠しているレンダラーの数</summary>
        internal static int HiddenMainOnlyCount;

        /// <summary>実機確認用。影ごと隠しているレンダラーの数</summary>
        internal static int HiddenFullCount;

        /// <summary>実機確認用。まだ書いていない状態の変更の数</summary>
        internal static int PendingWriteCount;

        /// <summary>実機確認用。AABB が変わったので動く物として候補から外したレンダラーの数</summary>
        internal static int MovedRendererCount;

        /// <summary>実機確認用。候補の表の世代</summary>
        internal static int Generation;

        /// <summary>実機確認用。カメラのカットの通し番号</summary>
        internal static int CutSerial;

        /// <summary>実機確認用。収集を終えた回数（表が変わらなかった回も含む）</summary>
        internal static int CollectionCount;

        /// <summary>実機確認用。候補を集めている途中なら true</summary>
        internal static bool IsCollecting;

        /// <summary>実機確認用。直近の収集にかかったフレーム数</summary>
        internal static int LastCollectionFrames;

        /// <summary>実機確認用。直近の収集にかかったメインスレッドの時間の合計（ミリ秒）</summary>
        internal static double LastCollectionMilliseconds;

        /// <summary>実機確認用。ワーカーが判定を終えた回数</summary>
        internal static int WorkerRunCount;

        /// <summary>実機確認用。直近のワーカーの 1 回の時間（ミリ秒）</summary>
        internal static double LastWorkerMilliseconds;

        /// <summary>実機確認用。ワーカーの時間の合計（ミリ秒）</summary>
        internal static double WorkerMillisecondsSum;

        /// <summary>実機確認用。ワーカーの 1 回の時間の最大（ミリ秒）</summary>
        internal static double MaxWorkerMilliseconds;

        /// <summary>実機確認用。世代とカットの通し番号が一致して使った判定結果の数</summary>
        internal static int ResultAcceptedCount;

        /// <summary>実機確認用。世代かカットの通し番号が合わずに捨てた判定結果の数</summary>
        internal static int ResultRejectedCount;

        /// <summary>実機確認用。受け取る前に次の結果に置き換わった判定結果の数（累計、ResetCounters では消えない）</summary>
        internal static int ResultDroppedCount;

        /// <summary>実機確認用。ワーカーに渡さずに捨てた深度の写しの数</summary>
        internal static int SnapshotDroppedCount;

        /// <summary>実機確認用。隠した状態から、判定で表示に戻した物のうち、戻した時点で画面内にあった数</summary>
        internal static int RevealInViewCount;

        /// <summary>
        /// 実機確認用。RevealInViewCount のうち、戻した時点で矩形のセルの半分以上が見えていて、画面上 64px 以上だった数
        /// （見えているのに隠していた疑い）
        /// </summary>
        internal static int RevealSuspectCount;

        /// <summary>実機確認用。隠した状態から、判定で表示に戻した物のうち、戻した時点で画面外か near より手前にあった数</summary>
        internal static int RevealOutOfViewCount;

        /// <summary>実機確認用。判定結果 1 件あたりの測定の上限を超えたため、測らずに表示に戻した数</summary>
        internal static int RevealUnmeasuredCount;

        /// <summary>実機確認用。届いた読み戻しの遅れの平均（フレーム）</summary>
        internal static float AverageReadbackLatencyFrames
            => ReadbackCount > 0 ? (float)ReadbackLatencyFramesSum / ReadbackCount : 0f;

        /// <summary>実機確認用。ワーカーの 1 回の時間の平均（ミリ秒）</summary>
        internal static double AverageWorkerMilliseconds => WorkerRunCount > 0 ? WorkerMillisecondsSum / WorkerRunCount : 0.0;

        /// <summary>実機確認用。直近 600 フレームの Tick の平均（ミリ秒）</summary>
        internal static float TickAverageMilliseconds => TickTimes.Average;

        /// <summary>実機確認用。直近 600 フレームの Tick の最大（ミリ秒）</summary>
        internal static float TickMaxMilliseconds => TickTimes.Max;

        /// <summary>実機確認用。Tick の平均と最大に入っているフレーム数（最大 600）</summary>
        internal static int TickSampleCount => TickTimes.Count;

        private readonly Settings _settings;
        private readonly DepthSnapshot[] _snapshots =
        {
            new DepthSnapshot(DepthSnapshot.DefaultWidth, DepthSnapshot.DefaultHeight),
            new DepthSnapshot(DepthSnapshot.DefaultWidth, DepthSnapshot.DefaultHeight),
        };
        private readonly CandidateCollector _collector = new CandidateCollector();
        private readonly ClassifyResult[] _results = { new ClassifyResult(0), new ClassifyResult(0) };
        private Material _material;
        private RenderTexture _target;
        private OcclusionDepthPass _pass;
        private GameGateState _gate;
        private OcclusionWorker _worker;
        private OcclusionApplier _applier;
        private DepthSnapshot _latest;
        private DepthSnapshot _inFlight;
        private int _requestFrame;
        private bool _subscribed;
        private bool _disposed;
        private Exception _renderError;
        private int _generation;
        private int _cutSerial;
        private int _handledCutSerial;
        private int _rootId;
        private bool _wasEnabled;
        private bool _captureAllowed;
        private bool _collectFinished;
        private float _nextCollectAt;
        private int _collectStartFrame;
        private long _collectTicks;
        private CameraPose _pose;
        private double _totalRotationDegrees;
        private bool _hasPose;
        private int _poseFrame = -1;
        private int _dilateCells = CameraCutRule.MovingDilateCells;

        /// <summary>
        /// 遮蔽カリングを作る。gate か shader が null なら何もせず、ログも出さない。
        /// gate とシェーダーの所有権は呼び出し元に残る
        /// </summary>
        public OcclusionCullingFeature(Settings settings, GameGateState gate, Shader shader)
        {
            _settings = settings;
            if (gate == null || shader == null)
                return;
            if (!SystemInfo.supportsAsyncGPUReadback || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat))
            {
                Plugin.Log.LogError("この環境では深度を読み戻せないため、背景の遮蔽カリングを止めます");
                return;
            }
            try
            {
                _gate = gate;
                _applier = new OcclusionApplier(_gate);
                s_applier = _applier;
                _gate.GameWroteShown += _applier.OnGameWroteShown;
                _worker = new OcclusionWorker();
                _wasEnabled = _settings.IsEnabled(_settings.OcclusionEnabled);

                _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _target = new RenderTexture(DepthSnapshot.DefaultWidth, DepthSnapshot.DefaultHeight, 0,
                    RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
                {
                    name = "PerfTweaks.OcclusionDepth",
                    filterMode = FilterMode.Point,
                    useMipMap = false,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                _target.Create();
                _pass = new OcclusionDepthPass(_material, _target, OnRequested, OnReadback, OnRenderError);
                RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
                _subscribed = true;
            }
            catch
            {
                // 途中まで作ったまま投げる形は採らない。呼び出し側は null を受け取るので、当てた Postfix とワーカーが残る
                Dispose();
                throw;
            }
        }

        /// <summary>実機確認用。次の Tick で候補を集め直す</summary>
        internal static void RequestRecollect() => s_recollectRequested = true;

        /// <summary>実機確認用。読み戻し・ワーカー・判定結果・表示に戻した数・Tick の所要時間の記録を 0 にする</summary>
        internal static void ResetCounters()
        {
            EnqueueCount = 0;
            ReadbackCount = 0;
            ReadbackErrorCount = 0;
            ReadbackLatencyFramesSum = 0;
            WorkerRunCount = 0;
            WorkerMillisecondsSum = 0.0;
            MaxWorkerMilliseconds = 0.0;
            ResultAcceptedCount = 0;
            ResultRejectedCount = 0;
            SnapshotDroppedCount = 0;
            RevealInViewCount = 0;
            RevealSuspectCount = 0;
            RevealOutOfViewCount = 0;
            RevealUnmeasuredCount = 0;
            TickTimes.Clear();
        }

        /// <summary>
        /// 実機確認用。破棄されていない候補のうち、forceRenderingOff がゲームの値（BgRenderGate の hideCount &gt; 0）と違うか、
        /// shadowCastingMode が元の値と違う物の数を返す。無効にして戻し終えた後に 0 なら元どおり。候補の表が無ければ -1。
        /// 止めた後も、最後の表で数える
        /// </summary>
        internal static int CountRestoreMismatches() => s_applier != null && s_applier.Table != null ? s_applier.CountMismatches() : -1;

        /// <summary>
        /// 毎フレーム Update から呼ぶ。描画・読み戻し・判定・Postfix で例外が出ていたら例外を投げる。呼び出し側は Dispose して機能を止めること
        /// </summary>
        public void Tick()
        {
            var start = Stopwatch.GetTimestamp();
            try
            {
                TickCore(start);
            }
            finally
            {
                TickTimes.Add((float)ElapsedMilliseconds(start));
            }
        }

        /// <summary>
        /// 描画とゲームの表示の書き込みの購読を外し、すべてのレンダラーを表示に戻し、ワーカーを止めてから RT とマテリアルを破棄する。
        /// この後に届いた読み戻しは捨てる。複数回呼び出してよい
        /// </summary>
        public void Dispose()
        {
            _disposed = true;
            _captureAllowed = false;
            Status = StatusInactive;
            try
            {
                if (_subscribed)
                {
                    RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
                    _subscribed = false;
                }
            }
            finally
            {
                try
                {
                    if (_gate != null && _applier != null)
                        _gate.GameWroteShown -= _applier.OnGameWroteShown;
                }
                finally
                {
                    try
                    {
                        RestoreAllRenderers();
                        PublishCounts();
                    }
                    finally
                    {
                        StopWorker();
                        ReleaseResources();
                    }
                }
            }
        }

        private void TickCore(long start)
        {
            if (_renderError != null)
                throw new InvalidOperationException("背景の遮蔽カリングの深度の写しで例外が出ました", _renderError);
            if (_disposed || _applier == null)
                return;
            _gate.ThrowIfFailed();
            var workerError = _worker.Error;
            if (workerError != null)
                throw new InvalidOperationException("背景の遮蔽カリングの判定で例外が出ました", workerError);

            var result = _worker.TakeCompleted();
            if (result != null)
                RecordWorkerTime(result);

            var root = _gate.FindRoot(out var gameCollectCompleted);
            var rootId = root != null ? root.GetInstanceID() : 0;
            if (rootId != _rootId)
                ChangeRoot(rootId);

            var enabled = _settings.IsEnabled(_settings.OcclusionEnabled);
            if (enabled != _wasEnabled)
                ChangeEnabled(enabled);

            if (!enabled || root == null || !gameCollectCompleted)
            {
                _captureAllowed = false;
                _collector.Cancel();
                _collectFinished = false;
                // ゲームが収集し直している間も隠したままにする形は採らない。影だけ残した物は ShadowsOnly なので、ゲームの遮蔽判定に登録されなくなる
                if (enabled && root != null && _applier.Table != null)
                {
                    RestoreAllRenderers();
                    _applier.Clear();
                }
                _applier.Step(OcclusionApplier.WriteBudgetPerFrame);
                Status = !enabled ? StatusDisabled : root == null ? StatusNoBackground : StatusWaitingGame;
                PublishCounts();
                return;
            }

            if (_handledCutSerial != _cutSerial)
            {
                _handledCutSerial = _cutSerial;
                _applier.RevealAll();
            }

            if (result != null && _applier.Table != null)
            {
                if (result.Matches(_applier.Table.Generation, _cutSerial))
                {
                    ResultAcceptedCount++;
                    _applier.ApplyResult(result, new HideRule(_settings.OcclusionHideDelay.Value,
                        _settings.OcclusionShadowKeepDistance.Value, result.Snapshot.TotalRotationDegrees));
                    MeasureReveals(result);
                }
                else
                {
                    ResultRejectedCount++;
                }
            }

            _applier.Step(OcclusionApplier.WriteBudgetPerFrame);
            StepCollection(root, start);
            _captureAllowed = _applier.Table != null;
            Status = _applier.Table != null ? StatusRunning : StatusCollecting;
            PublishCounts();
        }

        private void ChangeRoot(int rootId)
        {
            // 前の背景の物を隠したまま次の背景へ移る形は採らない。背景が残っていれば、隠した物が戻らない
            RestoreAllRenderers();
            _applier.Clear();
            _collector.ForgetRoot();
            _collectFinished = false;
            _nextCollectAt = 0f;
            _rootId = rootId;
            _cutSerial++;
        }

        private void RestoreAllRenderers()
        {
            if (_applier == null)
                return;
            var fallbacks = _applier.RestoreAllNow();
            if (fallbacks > 0)
                Plugin.Log.LogWarning($"背景の遮蔽カリング: {fallbacks} 件のレンダラーはゲーム側の表示状態を読めなかったため、こちらが書いた分だけを元に戻しました");
        }

        private void ChangeEnabled(bool enabled)
        {
            _wasEnabled = enabled;
            if (enabled)
            {
                // 無効の間に撮った写しや、前のカメラの位置を使う形は採らない。無効の間にカメラが動いている
                _hasPose = false;
                _cutSerial++;
            }
            else
            {
                _applier.RevealAll();
            }
        }

        private void StepCollection(GameObject root, long tickStart)
        {
            if (_collectFinished)
            {
                if (TickWorkBudgetMilliseconds - ElapsedMilliseconds(tickStart) < ReplaceReserveMilliseconds)
                    return;
                _collectFinished = false;
                FinishCollection();
                return;
            }

            var now = Time.realtimeSinceStartup;
            if (!_collector.IsRunning)
            {
                if (_applier.Table != null && now < _nextCollectAt && !s_recollectRequested)
                    return;
                s_recollectRequested = false;
                _collector.Begin(root);
                _collectStartFrame = Time.frameCount;
                _collectTicks = 0;
            }

            var budget = Math.Min(CollectBudgetMilliseconds, TickWorkBudgetMilliseconds - ElapsedMilliseconds(tickStart));
            if (budget <= 0.0)
                return;
            var sliceStart = Stopwatch.GetTimestamp();
            var done = _collector.Step(_applier, sliceStart + (long)(budget * TicksPerMillisecond));
            _collectTicks += Stopwatch.GetTimestamp() - sliceStart;
            if (done)
            {
                // 集め終えたフレームで表まで置き換える形は採らない。収集の 1ms に置き換えの時間が足され、Tick の最大が延びる
                _collectFinished = true;
            }
        }

        private void FinishCollection()
        {
            CollectionCount++;
            LastCollectionFrames = Time.frameCount - _collectStartFrame;
            LastCollectionMilliseconds = _collectTicks / TicksPerMillisecond;
            _nextCollectAt = Time.realtimeSinceStartup + CollectIntervalSeconds;
            // 毎回世代を進める形は採らない。周期の集め直しのたびに表と結果のバッファを割り当て、判定中の結果も捨てることになる
            if (_applier.Table != null && _collector.MatchesCurrent(_applier))
                return;

            var table = new CandidateTable(++_generation, _collector.Boxes.ToArray());
            _applier.Replace(table, _collector);
            _results[0] = new ClassifyResult(table.Count);
            _results[1] = new ClassifyResult(table.Count);
        }

        private void MeasureReveals(ClassifyResult result)
        {
            var boxes = _applier.Table.Boxes;
            var sampleCount = _applier.RevealedInViewSampleCount;
            for (var k = 0; k < sampleCount; k++)
            {
                var sample = RevealMeasure.Measure(result.Snapshot, boxes[_applier.RevealedInViewSampleAt(k)], Screen.width, Screen.height);
                if (!sample.InView)
                {
                    RevealOutOfViewCount++;
                    continue;
                }
                RevealInViewCount++;
                if (RevealMeasure.IsSuspect(sample))
                    RevealSuspectCount++;
            }
            RevealOutOfViewCount += _applier.RevealedOutsideViewTotal;
            RevealUnmeasuredCount += _applier.RevealedInViewTotal - sampleCount;
        }

        private void RecordWorkerTime(ClassifyResult result)
        {
            WorkerRunCount++;
            LastWorkerMilliseconds = result.WorkerMilliseconds;
            WorkerMillisecondsSum += result.WorkerMilliseconds;
            MaxWorkerMilliseconds = Math.Max(MaxWorkerMilliseconds, result.WorkerMilliseconds);
        }

        private void PublishCounts()
        {
            if (_applier == null)
                return;
            CandidateCount = _applier.Count;
            HiddenMainOnlyCount = _applier.HiddenMainOnlyCount;
            HiddenFullCount = _applier.HiddenFullCount;
            PendingWriteCount = _applier.PendingWriteCount;
            MovedRendererCount = _collector.MovedRendererCount;
            Generation = _generation;
            CutSerial = _cutSerial;
            IsCollecting = _collector.IsRunning || _collectFinished;
            if (_worker != null)
                ResultDroppedCount = _worker.DroppedCount;
        }

        private void StopWorker()
        {
            if (_worker == null)
                return;
            if (!_worker.Stop(WorkerJoinTimeoutMilliseconds))
                Plugin.Log.LogWarning("背景の遮蔽カリングのワーカーが時間内に止まりませんでした。背景スレッドなので、ゲームの終了は妨げません");
            _worker = null;
        }

        private void ReleaseResources()
        {
            _pass = null;
            _inFlight = null;
            _latest = null;
            LatestSnapshot = null;
            if (_target != null)
            {
                _target.Release();
                UnityEngine.Object.Destroy(_target);
                _target = null;
            }
            if (_material != null)
            {
                UnityEngine.Object.Destroy(_material);
                _material = null;
            }
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            try
            {
                Enqueue(camera);
            }
            catch (Exception e)
            {
                // 例外を外へ出す形は採らない。描画のコールバックは Plugin.Update の try の外で走り、毎フレーム同じ例外を出し続ける
                OnRenderError(e);
            }
        }

        private void Enqueue(Camera camera)
        {
            if (_disposed || _renderError != null || !_settings.IsEnabled(_settings.OcclusionEnabled))
                return;
            // 鏡・肖像・サムネイルのカメラでも撮る形は採らない。隠すかの判定はメインカメラから見えるかで決める
            if (camera != Camera.main)
                return;
            TrackPose(camera);
            // 前の読み戻しが届く前に次を要求する形は採らない。写しのバッファが足りなくなり、遅れた分だけ古い深度が溜まる
            if (!_captureAllowed || _inFlight != null || _worker.IsBusy)
                return;

            var cameraData = camera.GetUniversalAdditionalCameraData();
            var renderer = cameraData != null ? cameraData.scriptableRenderer : null;
            if (renderer == null)
                return;

            _pass.Snapshot = _snapshots[0] == _latest ? _snapshots[1] : _snapshots[0];
            renderer.EnqueuePass(_pass);
            EnqueueCount++;
        }

        private void TrackPose(Camera camera)
        {
            // Update でカメラの位置を読む形は採らない。カメラは LateUpdate で動くので、1 フレーム前の位置になり、カットの直後に撮った写しを古い番号で出す
            var frame = Time.frameCount;
            if (frame == _poseFrame)
                return;
            _poseFrame = frame;
            var transform = camera.transform;
            var position = transform.position;
            var rotation = transform.rotation;
            var pose = new CameraPose(position.x, position.y, position.z, rotation.x, rotation.y, rotation.z, rotation.w);
            if (_hasPose)
            {
                if (CameraCutRule.IsCut(_pose, pose, out var angle))
                    _cutSerial++;
                else
                    _totalRotationDegrees += angle;
                _dilateCells = CameraCutRule.DilateCells(_pose, pose);
            }
            _pose = pose;
            _hasPose = true;
        }

        private void OnRequested(DepthSnapshot snapshot)
        {
            _inFlight = snapshot;
            _requestFrame = Time.frameCount;
            snapshot.MinDistance = _settings.OcclusionMinDistance.Value;
            snapshot.DilateCells = _dilateCells;
            snapshot.TotalRotationDegrees = (float)_totalRotationDegrees;
            snapshot.CutSerial = _cutSerial;
        }

        private void OnReadback(AsyncGPUReadbackRequest request)
        {
            if (_disposed)
                return;
            var snapshot = _inFlight;
            _inFlight = null;
            if (snapshot == null)
                return;
            try
            {
                if (request.hasError)
                {
                    ReadbackErrorCount++;
                    // 隠したまま次の読み戻しを待つ形は採らない。失敗が続くと新しい判定が届かず、見えるようになった物が隠れたまま残る。
                    // カットと同じ扱いにして全件を表示に戻し、次に届いた写しから判定し直す
                    _cutSerial++;
                    return;
                }
                var data = request.GetData<float>();
                if (data.Length != snapshot.FarDepth.Length)
                    throw new InvalidOperationException($"読み戻した深度の大きさが写しと違います: {data.Length} 件（写しは {snapshot.FarDepth.Length} 件）");
                data.CopyTo(snapshot.FarDepth);

                LastReadbackLatencyFrames = Time.frameCount - _requestFrame;
                ReadbackLatencyFramesSum += LastReadbackLatencyFrames;
                ReadbackCount++;
                _latest = snapshot;
                LatestSnapshot = snapshot;
                OnSnapshotReady(snapshot);
            }
            catch (Exception e)
            {
                // 例外を外へ出す形は採らない。読み戻しのコールバックは Plugin.Update の try の外で走る
                OnRenderError(e);
            }
        }

        /// <summary>読み戻しの済んだ深度の写しを、ワーカーが空いていれば判定に渡す</summary>
        private void OnSnapshotReady(DepthSnapshot snapshot)
        {
            // 撮ったときの動きだけで広げる形は採らない。読み戻しの遅れの間に動き出したカメラでは、手前の物の縁がずれる
            snapshot.DilateCells = Math.Max(snapshot.DilateCells, _dilateCells);
            var table = _applier.Table;
            if (!_captureAllowed || table == null)
            {
                SnapshotDroppedCount++;
                return;
            }
            // ワーカーが判定中なら待ち行列に積む形は採らない。古い深度の判定が溜まり、新しい写しの判定が遅れる
            var buffer = _results[0] == _worker.Completed ? _results[1] : _results[0];
            if (!_worker.TrySubmit(snapshot, table, buffer))
                SnapshotDroppedCount++;
        }

        private void OnRenderError(Exception error)
        {
            if (_renderError == null)
                _renderError = error;
        }

        private static double ElapsedMilliseconds(long start) => (Stopwatch.GetTimestamp() - start) / TicksPerMillisecond;
    }
}
