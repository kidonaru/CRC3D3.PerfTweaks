using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using kt.ik;
using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 描画されていない遠くのキャラの TBody.Update と TBody.LateUpdate を、数フレームに 1 回へ間引く。
    /// TBody.LateUpdate を飛ばしたフレームは、その体の揺れ物が Magica Cloth の物理の前後に受けるコールバックも飛ばす
    /// </summary>
    internal sealed class BodyThrottleFeature : IDisposable
    {
        /// <summary>判定に来なくなった記録を捨てる間隔（秒）</summary>
        private const float CleanupIntervalSeconds = 5f;

        /// <summary>このフレーム数のあいだ判定に来なかった体の記録を捨てる</summary>
        private const int StaleRecordFrames = 300;

        /// <summary>1 フレームに部品を集め直す体の数の上限。超えた体は、集め終えるまで間引かずに実行する</summary>
        private const int MaxCollectsPerFrame = 2;

        /// <summary>IK でつながっている体からこの距離（m）以内の体は、つながっているものとして扱う。IK の相手は手の届く距離にいる</summary>
        private const float LinkNeighborRadius = 5f;

        /// <summary>体に CharacterRenderGate が見つからなかったとき、次に探すまでのフレーム数</summary>
        private const int GateLookupFrames = 60;

        /// <summary>予約した IK の開始時刻を過ぎてから、間引かずに待つ時間（秒）。ゲームが IK を始めて isIKExec が立つまでの余裕</summary>
        private const float PendingIkGraceSeconds = 0.5f;

        /// <summary>判定の時間を覚えておくフレーム数</summary>
        private const int DecisionWindowFrames = 600;

        private const string StatusInactive = "停止";
        private const string StatusWaitingBody = "体の確認待ち";
        private const string StatusRunning = "動作中";
        private const string StatusFailed = "失敗";

        private static readonly double TicksPerMillisecond = Stopwatch.Frequency / 1000.0;
        private static readonly TickTimeWindow DecisionTimes = new TickTimeWindow(DecisionWindowFrames);
        private static BodyThrottleFeature s_active;

        /// <summary>実機確認用。今の状態（停止・体の確認待ち・動作中・失敗）</summary>
        internal static string Status = StatusInactive;

        /// <summary>
        /// 実機確認用。直近のフレームの、理由ごとの体の数。添え字は (int)BodyUpdateReason。
        /// 中身は Tick が書き換えるので、読む側は写しを取ること
        /// </summary>
        internal static readonly int[] ReasonCounts = new int[BodyUpdateRule.ReasonCount];

        /// <summary>実機確認用。直近のフレームで判定した体の数</summary>
        internal static int BodyCount;

        /// <summary>実機確認用。直近のフレームで、理由が Turn か Skip だった体の数</summary>
        internal static int ThrottledCount;

        /// <summary>実機確認用。直近のフレームで、ゲームが隠している体として長い間隔で間引いた数（順番が来た体を含む）</summary>
        internal static int GameHiddenCount;

        /// <summary>実機確認用。体の部品を集め直した回数（初回を含む）</summary>
        internal static int RecollectCount;

        /// <summary>実機確認用。直近のフレームで飛ばした Magica Cloth のコールバックの数</summary>
        internal static int MagicaSkippedCount;

        /// <summary>実機確認用。Magica Cloth のコールバックを受けた揺れ物の制御の数（体が分からない物を含む）</summary>
        internal static int MagicaTargetCount;

        /// <summary>実機確認用。true の間、prefix は何もせず元の Update と LateUpdate を通す。LateUpdate を手で実行して比べるときに使う</summary>
        internal static bool BypassForVerification { get; set; }

        /// <summary>実機確認用。直近 600 フレームの、1 フレームの判定の時間の合計の平均（ミリ秒）。判定が 1 件も無かったフレームは入れない</summary>
        internal static float DecisionAverageMilliseconds => DecisionTimes.Average;

        /// <summary>実機確認用。直近 600 フレームの、1 フレームの判定の時間の合計の最大（ミリ秒）</summary>
        internal static float DecisionMaxMilliseconds => DecisionTimes.Max;

        /// <summary>実機確認用。判定の時間の平均と最大に入っているフレーム数（最大 600）</summary>
        internal static int DecisionSampleCount => DecisionTimes.Count;

        private readonly Settings _settings;
        private readonly BodyLinkState _link;
        private readonly Dictionary<int, BodyRecord> _records = new Dictionary<int, BodyRecord>();
        private readonly List<int> _staleKeys = new List<int>();
        private readonly int[] _frameReasonCounts = new int[BodyUpdateRule.ReasonCount];

        private readonly Dictionary<object, MagicaTarget> _magicaTargetByController = new Dictionary<object, MagicaTarget>();

        private readonly List<object> _staleMagicaTargets = new List<object>();
        private readonly FieldInfo _dynamicBoneBodyField;
        private readonly FieldInfo _skirtBodyField;
        private Harmony _harmony;
        private Exception _prefixError;
        private TBody _verifyCandidate;
        private bool _verified;
        private bool _disposed;
        private int _nextStagger;
        private float _nextCleanupAt;
        private long _frameDecisionTicks;
        private int _collectsThisFrame;
        private int _frameMagicaSkips;
        private int _frameGameHidden;

        /// <summary>このフレームに、自分の IK でつながっていると判定した体の位置</summary>
        private List<Vector3> _linkedPositions = new List<Vector3>();

        /// <summary>前のフレームに、自分の IK でつながっていると判定した体の位置</summary>
        private List<Vector3> _previousLinkedPositions = new List<Vector3>();

        private bool _enabled;
        private int _frame;
        private float _time;
        private float _minDistance;
        private int _interval;
        private bool _hasCamera;
        private Vector3 _cameraPosition;

        /// <summary>
        /// TBody.Update・TBody.LateUpdate・Magica Cloth のコールバックに prefix を当てる。TBody の private メンバーを読めなければ、ログを出して何もしない。
        /// ほかのメンバーを読めないかパッチを当てられなければ、当てた分を外して例外を投げる
        /// </summary>
        public BodyThrottleFeature(Settings settings)
        {
            _settings = settings;
            _link = BodyLinkState.TryCreate();
            if (_link == null)
            {
                Status = StatusFailed;
                return;
            }
            try
            {
                var update = AccessTools.Method(typeof(TBody), "Update", Type.EmptyTypes);
                if (update == null || update.IsStatic || update.ReturnType != typeof(void))
                    throw new MissingMethodException("TBody.Update() が見つかりません");
                var lateUpdate = AccessTools.Method(typeof(TBody), "LateUpdate", Type.EmptyTypes);
                if (lateUpdate == null || lateUpdate.IsStatic || lateUpdate.ReturnType != typeof(void))
                    throw new MissingMethodException("TBody.LateUpdate() が見つかりません");
                var checkStartTime = AccessTools.Method(typeof(AIKCtrl), "CheckStartTime", new[] { typeof(IKAttachParam) });
                if (checkStartTime == null || checkStartTime.IsStatic || checkStartTime.ReturnType != typeof(bool))
                    throw new MissingMethodException("AIKCtrl.CheckStartTime(IKAttachParam) が見つかりません");
                _dynamicBoneBodyField = DeclaredField.Find(typeof(MagicaCloth2DynamicBoneController), "Body", typeof(TBody));
                _skirtBodyField = DeclaredField.Find(typeof(DynamicKCES2SkirtBone), "Body", typeof(TBody));
                // DynamicKCES2SkirtBone.OnMagica2PrePhysicsUpdate も飛ばす形は採らない。揺れ物が隠れている間に立てる印（returnFromCullingModeTrigger）を、順番のフレームが来ないうちに見えると立てそこね、見えたときに揺れ物を初期化しない
                var magicaCallbacks = new[]
                {
                    DeclaredMethod.Find(typeof(MagicaCloth2BodyPhysicBoneController), "OnPrePhysicsUpdate"),
                    DeclaredMethod.Find(typeof(MagicaCloth2BodyPhysicBoneController), "OnPostPhysicsUpdate"),
                    DeclaredMethod.Find(typeof(MagicaCloth2HipBoneController), "OnPrePhysicsUpdate"),
                    DeclaredMethod.Find(typeof(MagicaCloth2HipBoneController), "OnPostPhysicsUpdate"),
                    DeclaredMethod.Find(typeof(MagicaCloth2TamaController), "OnPostPhysicsUpdate"),
                    DeclaredMethod.Find(typeof(MagicaCloth2DynamicBoneController), "OnPrePhysicsUpdate"),
                    DeclaredMethod.Find(typeof(MagicaCloth2DynamicBoneController), "OnPostPhysicsUpdate"),
                    DeclaredMethod.Find(typeof(DynamicKCES2SkirtBone), "OnMagica2PostPhysicsUpdate"),
                };
                LogOtherPatchOwners(update);
                LogOtherPatchOwners(lateUpdate);

                _harmony = new Harmony(HarmonyId);
                _harmony.Patch(update, prefix: new HarmonyMethod(typeof(BodyThrottleFeature), nameof(UpdatePrefix)));
                _harmony.Patch(lateUpdate, prefix: new HarmonyMethod(typeof(BodyThrottleFeature), nameof(LateUpdatePrefix)));
                _harmony.Patch(checkStartTime, postfix: new HarmonyMethod(typeof(BodyThrottleFeature), nameof(CheckStartTimePostfix)));
                foreach (var callback in magicaCallbacks)
                    _harmony.Patch(callback, prefix: new HarmonyMethod(typeof(BodyThrottleFeature), nameof(MagicaCallbackPrefix)));
                s_active = this;
                Status = StatusWaitingBody;
            }
            catch
            {
                // 途中まで作ったまま投げる形は採らない。呼び出し側は null を受け取るので、当てた prefix が残る
                Status = StatusFailed;
                Dispose();
                throw;
            }
        }

        private static string HarmonyId => MyPluginInfo.PLUGIN_GUID + ".bodythrottle";

        /// <summary>実機確認用。理由ごとの体の数・集め直した回数・判定の時間の記録を 0 にする</summary>
        internal static void ResetCounters()
        {
            Array.Clear(ReasonCounts, 0, ReasonCounts.Length);
            BodyCount = 0;
            ThrottledCount = 0;
            GameHiddenCount = 0;
            RecollectCount = 0;
            DecisionTimes.Clear();
        }

        /// <summary>
        /// 毎フレーム Update から呼ぶ。前のフレームの集計を出し、このフレームの判定に使う設定とカメラの位置を取る。
        /// prefix で例外が出ていたか、private メンバーの読み書きが食い違えば例外を投げる。呼び出し側は Dispose して機能を止めること
        /// </summary>
        public void Tick()
        {
            if (_disposed || _harmony == null)
                return;
            if (_prefixError != null)
            {
                Status = StatusFailed;
                throw new InvalidOperationException("TBody.Update・TBody.LateUpdate・AIKCtrl.CheckStartTime・Magica Cloth のコールバックのパッチの中で例外が出ました", _prefixError);
            }
            if (!_verified)
                Verify();

            PublishFrameCounts();

            var linkedPositions = _previousLinkedPositions;
            _previousLinkedPositions = _linkedPositions;
            _linkedPositions = linkedPositions;
            _linkedPositions.Clear();

            _enabled = _settings.IsEnabled(_settings.BodyThrottleEnabled);
            _frame = Time.frameCount;
            _time = Time.time;
            _minDistance = _settings.BodyThrottleMinDistance.Value;
            _interval = _settings.BodyThrottleInterval.Value;
            var camera = Camera.main;
            _hasCamera = camera != null;
            if (_hasCamera)
                _cameraPosition = camera.transform.position;

            var now = Time.realtimeSinceStartup;
            if (now >= _nextCleanupAt)
            {
                _nextCleanupAt = now + CleanupIntervalSeconds;
                RemoveStaleRecords();
                RemoveStaleMagicaTargets();
            }

            if (!_enabled)
                Status = StatusInactive;
            else if (!_verified)
                Status = StatusWaitingBody;
            else
                Status = StatusRunning;
        }

        /// <summary>prefix を外し、体と揺れ物の制御の記録を捨てる。外した次の LateUpdate から元の動きに戻る。複数回呼び出してよい</summary>
        public void Dispose()
        {
            _disposed = true;
            if (s_active == this)
                s_active = null;
            Status = Status == StatusFailed ? StatusFailed : StatusInactive;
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
                _records.Clear();
                _magicaTargetByController.Clear();
                _linkedPositions.Clear();
                _previousLinkedPositions.Clear();
                _verifyCandidate = null;
                Array.Clear(_frameReasonCounts, 0, _frameReasonCounts.Length);
                PublishFrameCounts();
            }
        }

        private void Verify()
        {
            var body = _verifyCandidate;
            if (body == null)
                return;
            _verifyCandidate = null;
            var mismatch = _link.FindMismatch(body);
            if (mismatch != null)
            {
                Status = StatusFailed;
                throw new InvalidOperationException($"TBody の private メンバーの読み書きが、リフレクションで読んだ値と合いません: {mismatch}");
            }
            _verified = true;
        }

        private void PublishFrameCounts()
        {
            var bodies = 0;
            for (var i = 0; i < _frameReasonCounts.Length; i++)
            {
                ReasonCounts[i] = _frameReasonCounts[i];
                bodies += _frameReasonCounts[i];
            }
            BodyCount = bodies;
            ThrottledCount = _frameReasonCounts[(int)BodyUpdateReason.Turn] + _frameReasonCounts[(int)BodyUpdateReason.Skip];
            if (bodies > 0)
                DecisionTimes.Add((float)(_frameDecisionTicks / TicksPerMillisecond));
            Array.Clear(_frameReasonCounts, 0, _frameReasonCounts.Length);
            _frameDecisionTicks = 0;
            _collectsThisFrame = 0;
            GameHiddenCount = _frameGameHidden;
            _frameGameHidden = 0;
            MagicaSkippedCount = _frameMagicaSkips;
            MagicaTargetCount = _magicaTargetByController.Count;
            _frameMagicaSkips = 0;
        }

        private void RemoveStaleRecords()
        {
            _staleKeys.Clear();
            foreach (var pair in _records)
            {
                if (_frame - pair.Value.LastSeenFrame > StaleRecordFrames)
                    _staleKeys.Add(pair.Key);
            }
            for (var i = 0; i < _staleKeys.Count; i++)
                _records.Remove(_staleKeys[i]);
        }

        /// <summary>しばらく呼ばれていない揺れ物の制御と、記録を捨てた体の揺れ物の制御を忘れる。忘れた制御は、次に呼ばれたときに体を探し直す</summary>
        private void RemoveStaleMagicaTargets()
        {
            _staleMagicaTargets.Clear();
            foreach (var pair in _magicaTargetByController)
            {
                var target = pair.Value;
                // 捨てた体の記録を持ち続ける形は採らない。同じ体がまた判定に来ると新しい記録が作られ、古い記録を見る制御はずっと間引かれない
                if (_frame - target.LastSeenFrame > StaleRecordFrames
                    || (target.Record != null && !(_records.TryGetValue(target.BodyId, out var record) && record == target.Record)))
                    _staleMagicaTargets.Add(pair.Key);
            }
            for (var i = 0; i < _staleMagicaTargets.Count; i++)
                _magicaTargetByController.Remove(_staleMagicaTargets[i]);
            _staleMagicaTargets.Clear();
        }

        private static void LogOtherPatchOwners(MethodBase method)
        {
            var info = Harmony.GetPatchInfo(method);
            if (info == null)
                return;
            foreach (var owner in info.Owners)
            {
                if (owner != HarmonyId)
                    Plugin.Log.LogInfo($"TBody.{method.Name} には {owner} のパッチも当たっています。間引いたフレームでは元の処理を飛ばすので、元の処理が走る前提のパッチなら動きが変わります");
            }
        }

        private static bool UpdatePrefix(TBody __instance)
        {
            var self = s_active;
            if (self == null || BypassForVerification || !self._enabled || !self._verified || self._prefixError != null)
                return true;
            try
            {
                return self.RunUpdate(__instance);
            }
            catch (Exception e)
            {
                self._prefixError = e;
                return true;
            }
        }

        private static bool LateUpdatePrefix(TBody __instance)
        {
            var self = s_active;
            if (self == null || BypassForVerification || !self._enabled || self._prefixError != null)
                return true;
            try
            {
                return self.RunLateUpdate(__instance);
            }
            catch (Exception e)
            {
                // 例外をゲームへ投げ返す形は採らない。その体の後処理が止まり、同じ例外が毎フレーム出る
                // prefix の中でパッチを外す形は採らない。実行中のメソッドのパッチを外すことになる
                self._prefixError = e;
                return true;
            }
        }

        private static void CheckStartTimePostfix(AIKCtrl __instance, IKAttachParam param, bool __result)
        {
            var self = s_active;
            if (!__result || self == null || self._prefixError != null)
                return;
            try
            {
                // 各体の IK の予約の一覧を毎フレーム調べる形は採らない。25 体 × 十数個の IK を毎フレーム読むことになる。予約はここを必ず通る
                self.NotePendingIk(__instance, param.startTime);
            }
            catch (Exception e)
            {
                self._prefixError = e;
            }
        }

        private static bool MagicaCallbackPrefix(object __instance)
        {
            var self = s_active;
            if (self == null || BypassForVerification || !self._enabled || !self._verified || self._prefixError != null)
                return true;
            try
            {
                return self.RunMagicaCallback(__instance);
            }
            catch (Exception e)
            {
                self._prefixError = e;
                return true;
            }
        }

        /// <summary>揺れ物の制御のコールバックを実行するなら true を返す。体が分からない制御と、まだ判定していない体の制御は実行する</summary>
        private bool RunMagicaCallback(object controller)
        {
            if (!_magicaTargetByController.TryGetValue(controller, out var target))
            {
                // 呼ばれるたびに体を探す形は採らない。全部の制御で 1 フレームに 1000 回ほど呼ばれる
                target = new MagicaTarget(BodyIdOf(controller));
                _magicaTargetByController.Add(controller, target);
            }
            target.LastSeenFrame = _frame;
            if (target.Record == null && target.BodyId != MagicaTarget.NoBody)
                _records.TryGetValue(target.BodyId, out target.Record);
            var record = target.Record;
            if (record == null || !BodyUpdateRule.SkipsMagicaCallbacks(record.LastReason, record.LastDecidedFrame, _frame))
                return true;
            _frameMagicaSkips++;
            return false;
        }

        /// <summary>揺れ物の制御が属する体の InstanceID を返す。体が分からなければ MagicaTarget.NoBody</summary>
        private int BodyIdOf(object controller)
        {
            TBody body = null;
            if (controller is MagicaCloth2BodyPhysicBoneController bodyPhysic)
            {
                var cloth = bodyPhysic.Cloth;
                // 非アクティブな親を飛ばして探す形は採らない。非表示のキャラの制御が体の分からない物になり、表示に戻っても間引かない
                body = cloth != null ? cloth.GetComponentInParent<TBody>(true) : null;
            }
            else if (controller is MagicaCloth2DynamicBoneController dynamicBone)
            {
                body = (TBody)_dynamicBoneBodyField.GetValue(dynamicBone);
            }
            else if (controller is DynamicKCES2SkirtBone skirt)
            {
                body = (TBody)_skirtBodyField.GetValue(skirt);
            }
            return body != null ? body.GetInstanceID() : MagicaTarget.NoBody;
        }

        /// <summary>前のフレームの後処理の判定から、体の Update を実行するなら true を返す。飛ばすときは isLateUpdateEnd を下ろし、記録の無い体は実行する</summary>
        private bool RunUpdate(TBody body)
        {
            if (!_records.TryGetValue(body.GetInstanceID(), out var record))
                return true;
            // _frame を使う形は採らない。Tick と TBody.Update の順は決まっておらず、Tick より先に来ると前のフレームの番号になる
            if (!BodyUpdateRule.SkipsUpdate(record.LastReason, record.LastDecidedFrame, record.LastGameHidden, Time.frameCount, record.Stagger, _interval))
                return true;
            // isLateUpdateEnd を書かずに飛ばす形は採らない。前のフレームに立てた印が残り、このフレームに後からつながった体の IK が、まだ来ていない後処理を終えたものとして扱う
            _link.SetLateUpdateEnd(body, false);
            return false;
        }

        /// <summary>1 体の判定を行い、後処理を実行するなら true を返す。飛ばすときは isLateUpdateEnd を立てる</summary>
        private bool RunLateUpdate(TBody body)
        {
            if (!_verified)
            {
                if (_verifyCandidate == null && body.isLoadedBody)
                    _verifyCandidate = body;
                return true;
            }

            var start = Stopwatch.GetTimestamp();
            var reason = Decide(body);
            _frameReasonCounts[(int)reason]++;
            var run = reason != BodyUpdateReason.Skip;
            // isLateUpdateEnd を書かずに飛ばす形は採らない。Update で false に戻したままになり、同じフレームに後からつながった体の IK が、来ない LateUpdate の終わりを待つ
            if (!run)
                _link.SetLateUpdateEnd(body, true);
            _frameDecisionTicks += Stopwatch.GetTimestamp() - start;
            return run;
        }

        private BodyUpdateReason Decide(TBody body)
        {
            var record = RecordOf(body);
            var loaded = body.isLoadedBody;
            var linked = false;
            var gameHidden = false;
            var distanceSquared = 0f;
            if (loaded)
            {
                gameHidden = IsGameHidden(body, record);
                var position = PositionOf(body, record);
                if (_link.IsLinked(body, gameHidden) || _time <= record.PendingIkUntil)
                {
                    linked = true;
                    _linkedPositions.Add(position);
                }
                else
                {
                    // 自分の partnerList だけで決める形は採らない。相手が複数の部位でつながった後に一部だけ外すと、まだつながっているのに partnerList から消える
                    linked = IsNearLinkedBody(position);
                }
                if (_hasCamera)
                    distanceSquared = (position - _cameraPosition).sqrMagnitude;
            }

            // 最初から全部の入力をそろえる形は採らない。近い体やつながった体まで、部品を集めてレンダラーを毎フレーム走査することになる
            var inputs = new BodyUpdateInputs(isLoaded: loaded, isLinked: linked, isGameHidden: gameHidden, wasGameHidden: record.LastGameHidden,
                partsKnown: true, anyRendererVisible: false,
                hasCamera: _hasCamera, distanceSquared: distanceSquared, frame: _frame, stagger: record.Stagger);
            var reason = BodyUpdateRule.Decide(inputs, _minDistance, _interval);
            if (gameHidden && BodyUpdateRule.IsThrottled(reason))
            {
                _frameGameHidden++;
            }
            else if (BodyUpdateRule.IsThrottled(reason))
            {
                var partsKnown = TryCollect(body, record);
                inputs = new BodyUpdateInputs(isLoaded: loaded, isLinked: linked, isGameHidden: false, wasGameHidden: false,
                    partsKnown: partsKnown, anyRendererVisible: partsKnown && record.AnyRendererVisible(),
                    hasCamera: _hasCamera, distanceSquared: distanceSquared, frame: _frame, stagger: record.Stagger);
                reason = BodyUpdateRule.Decide(inputs, _minDistance, _interval);
            }
            record.LastGameHidden = gameHidden;
            record.LastReason = reason;
            record.LastDecidedFrame = _frame;
            return reason;
        }

        /// <summary>ゲームが遮蔽か距離の理由だけで体を隠していれば true。体に CharacterRenderGate が無ければ false</summary>
        private bool IsGameHidden(TBody body, BodyRecord record)
        {
            if (record.Gate == null)
            {
                // 毎フレーム探す形は採らない。ゲートの無い体で、体の数だけ TryGetComponent を毎フレーム呼ぶことになる
                if (_frame < record.NextGateLookupFrame)
                    return false;
                record.NextGateLookupFrame = _frame + GateLookupFrames;
                if (!body.TryGetComponent(out record.Gate))
                    return false;
            }
            // 隠す理由を問わず長い間隔にする形は採らない。衣装の読み込みで隠した体は、読み込みが終わればカメラとの位置に依らず表示に戻り、後処理の中の色の遅延更新は順番のフレームまで走らない
            return record.Gate.IsHiddenApplied
                && (record.Gate.HiddenReasons & ~(RenderHideReason.Occlusion | RenderHideReason.Distance)) == RenderHideReason.None;
        }

        private BodyRecord RecordOf(TBody body)
        {
            var id = body.GetInstanceID();
            if (!_records.TryGetValue(id, out var record))
            {
                record = new BodyRecord(body.transform, _nextStagger++);
                _records.Add(id, record);
            }
            record.LastSeenFrame = _frame;
            return record;
        }

        /// <summary>このフレームか前のフレームに IK でつながっていた体が、position の近くにあれば true</summary>
        private bool IsNearLinkedBody(Vector3 position)
            => IsNearAny(_linkedPositions, position) || IsNearAny(_previousLinkedPositions, position);

        private static bool IsNearAny(List<Vector3> positions, Vector3 position)
        {
            for (var i = 0; i < positions.Count; i++)
            {
                if ((positions[i] - position).sqrMagnitude < LinkNeighborRadius * LinkNeighborRadius)
                    return true;
            }
            return false;
        }

        /// <summary>開始時刻を予約した IK がある体を、その時刻を過ぎるまで間引かないように覚える</summary>
        private void NotePendingIk(AIKCtrl ik, float startTime)
        {
            var manager = ik.myIKMgr;
            var body = manager != null ? manager.body : null;
            if (body == null)
                return;
            var record = RecordOf(body);
            var until = Time.time + startTime + PendingIkGraceSeconds;
            if (until > record.PendingIkUntil)
                record.PendingIkUntil = until;
        }

        /// <summary>配下の部品が今の体と合っていれば true。合っていなければ集め直すが、このフレームの上限に達していたら集めずに false を返す</summary>
        private bool TryCollect(TBody body, BodyRecord record)
        {
            if (!record.NeedsCollect(body))
                return true;
            // 変わった体を同じフレームに全部集め直す形は採らない。階層は全部の体で共有なので、どこかに子が 1 つ増えるだけで 25 体を集め直し、そのフレームが 3.8 ms 伸びた
            if (_collectsThisFrame >= MaxCollectsPerFrame)
                return false;
            _collectsThisFrame++;
            record.Collect(body);
            RecollectCount++;
            return true;
        }

        private static Vector3 PositionOf(TBody body, BodyRecord record)
        {
            // 体の Transform で距離を測る形は採らない。原点に置かれたままの体があり、実際の位置と 30m 近くずれる
            var bones = body.m_trBones;
            return bones != null ? bones.position : record.Root.position;
        }

        /// <summary>Magica Cloth のコールバックを受ける揺れ物の制御 1 つの、体と直近に呼ばれたフレーム</summary>
        private sealed class MagicaTarget
        {
            public const int NoBody = 0;

            /// <summary>制御が属する体の InstanceID。制御を最初に見たときに決め、変えない</summary>
            public readonly int BodyId;

            /// <summary>BodyId の体の記録。まだ見つけていなければ null</summary>
            public BodyRecord Record;

            public int LastSeenFrame;

            public MagicaTarget(int bodyId)
            {
                BodyId = bodyId;
            }
        }
    }

    /// <summary>体 1 つ分の、判定に使う部品の参照と直近の判定</summary>
    internal sealed class BodyRecord
    {
        /// <summary>体の Transform。部品を探す根と hierarchyCount に使う</summary>
        public readonly Transform Root;

        public readonly List<Renderer> Renderers = new List<Renderer>();

        /// <summary>集めたときの goSlot.Version</summary>
        public int SlotVersion = -1;

        /// <summary>集めたときの Root.hierarchyCount</summary>
        public int HierarchyCount = -1;

        public readonly int Stagger;

        /// <summary>開始時刻を予約した IK があるとき、間引かずに実行し続ける期限（Time.time）</summary>
        public float PendingIkUntil = float.NegativeInfinity;

        /// <summary>直近に判定したか、IK の予約を見たフレーム。来なくなった記録を捨てるのに使う</summary>
        public int LastSeenFrame;

        /// <summary>直近の後処理の判定の理由。次のフレームの Update を飛ばすかを決めるのに使う</summary>
        public BodyUpdateReason LastReason;

        /// <summary>LastReason を判定したフレーム</summary>
        public int LastDecidedFrame;

        /// <summary>LastReason を判定したとき、ゲームが遮蔽か距離の理由だけで体を隠していた</summary>
        public bool LastGameHidden;

        /// <summary>体の CharacterRenderGate。まだ見つけていなければ null</summary>
        public CharacterRenderGate Gate;

        /// <summary>Gate が null のとき、次に探すフレーム</summary>
        public int NextGateLookupFrame;

        public BodyRecord(Transform root, int stagger)
        {
            Root = root;
            Stagger = stagger;
        }

        /// <summary>まだ集めていないか、衣装か配下の階層が変わっていれば true</summary>
        public bool NeedsCollect(TBody body)
            => SlotVersionOf(body) != SlotVersion || Root.hierarchyCount != HierarchyCount;

        /// <summary>配下のレンダラーを集め直す。リストは作り直さない</summary>
        public void Collect(TBody body)
        {
            // 数秒ごとに集め直す形は採らない。集め直すまでの間、増えたレンダラーを見落として飛ばし続ける
            Root.GetComponentsInChildren(true, Renderers);
            SlotVersion = SlotVersionOf(body);
            HierarchyCount = Root.hierarchyCount;
        }

        /// <summary>配下のレンダラーのどれかが、いずれかのカメラに描かれていれば true</summary>
        public bool AnyRendererVisible()
        {
            for (var i = 0; i < Renderers.Count; i++)
            {
                var renderer = Renderers[i];
                if (renderer != null && renderer.isVisible)
                    return true;
            }
            return false;
        }

        private static int SlotVersionOf(TBody body)
        {
            var slot = body.goSlot;
            return slot != null ? slot.Version : -1;
        }
    }
}
