using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 候補ごとの表示状態を持ち、判定結果から次の状態を決めて、メインスレッドでレンダラーへ書く。メインスレッドだけが使う
    /// </summary>
    internal sealed class OcclusionApplier
    {
        /// <summary>1 フレームに書くレンダラーの上限</summary>
        public const int WriteBudgetPerFrame = 1500;

        /// <summary>判定結果 1 件ごとに、実機確認のために覚えておく「画面内で表示に戻した候補」の上限</summary>
        public const int RevealSampleLimit = 32;

        private struct Orphan
        {
            public Renderer Renderer;
            public HideRecord Record;
        }

        private readonly GameGateState _gate;
        private readonly List<Orphan> _orphans = new List<Orphan>();
        private readonly int[] _revealSamples = new int[RevealSampleLimit];
        private Dictionary<int, int> _indexById = new Dictionary<int, int>();
        private Renderer[] _renderers = Array.Empty<Renderer>();
        private HideRecord[] _records = Array.Empty<HideRecord>();
        private HideState[] _targets = Array.Empty<HideState>();
        private int[] _revealQueue = Array.Empty<int>();
        private int[] _hideQueue = Array.Empty<int>();
        private int _revealCount;
        private int _revealCursor;
        private int _hideCount;
        private int _hideCursor;

        public OcclusionApplier(GameGateState gate)
        {
            _gate = gate;
        }

        /// <summary>今の候補の表。まだ集めていなければ null</summary>
        public CandidateTable Table { get; private set; }

        /// <summary>候補の数</summary>
        public int Count => _records.Length;

        /// <summary>影だけ残して隠しているレンダラーの数（表から外れて戻す途中の物を含む）</summary>
        public int HiddenMainOnlyCount { get; private set; }

        /// <summary>影ごと隠しているレンダラーの数（表から外れて戻す途中の物を含む）</summary>
        public int HiddenFullCount { get; private set; }

        /// <summary>まだ書いていない状態の変更の数の目安</summary>
        public int PendingWriteCount => _orphans.Count + (_revealCount - _revealCursor) + (_hideCount - _hideCursor);

        /// <summary>直近の <see cref="ApplyResult"/> で、判定が画面外以外で表示に戻すと決めた候補の数</summary>
        public int RevealedInViewTotal { get; private set; }

        /// <summary>直近の <see cref="ApplyResult"/> で、判定が画面外で表示に戻すと決めた候補の数</summary>
        public int RevealedOutsideViewTotal { get; private set; }

        /// <summary>直近の <see cref="ApplyResult"/> で控えた「画面外以外で表示に戻すと決めた候補」の数。<see cref="RevealSampleLimit"/> 以下</summary>
        public int RevealedInViewSampleCount => Math.Min(RevealedInViewTotal, RevealSampleLimit);

        /// <summary>直近の <see cref="ApplyResult"/> で控えた「画面外以外で表示に戻すと決めた候補」の k 番目の添字</summary>
        public int RevealedInViewSampleAt(int k) => _revealSamples[k];

        /// <summary>id のレンダラーの今の表での添字。無ければ <see cref="CandidateCarryOver.NotInOldTable"/></summary>
        public int IndexOf(int id) => _indexById.TryGetValue(id, out var index) ? index : CandidateCarryOver.NotInOldTable;

        public HideRecord RecordAt(int index) => _records[index];

        public WorldBox BoxAt(int index) => Table.Boxes[index];

        /// <summary>
        /// collector が集め終えた候補で表を置き換える。前の表の記録を引き継ぎ、新しい表に無い隠した物は表示に戻す予定に入れる。
        /// collector の InstanceID → 添字の表を受け取り、使い終えた表を collector へ返す
        /// </summary>
        public void Replace(CandidateTable table, CandidateCollector collector)
        {
            var count = table.Count;
            var carry = CandidateCarryOver.Carry(collector.OldIndices, _records, collector.FreshRecords);
            var targets = new HideState[count];
            for (var i = 0; i < count; i++)
            {
                var oldIndex = collector.OldIndices[i];
                targets[i] = oldIndex != CandidateCarryOver.NotInOldTable ? _targets[oldIndex] : HideState.Shown;
            }
            foreach (var oldIndex in carry.RestoreOldIndices)
                _orphans.Add(new Orphan { Renderer = _renderers[oldIndex], Record = _records[oldIndex] });

            Table = table;
            _renderers = collector.Renderers.ToArray();
            _records = carry.Records;
            _targets = targets;
            _indexById = collector.SwapIndexById(_indexById);
            _revealQueue = new int[count];
            _hideQueue = new int[count];
            RebuildQueues();
        }

        /// <summary>
        /// 判定結果から候補ごとの次の状態を決め、書く予定を作り直す。result は今の表の世代のものであること
        /// </summary>
        public void ApplyResult(ClassifyResult result, in HideRule rule)
        {
            _revealCount = _revealCursor = _hideCount = _hideCursor = 0;
            RevealedInViewTotal = 0;
            RevealedOutsideViewTotal = 0;
            var verdicts = result.Verdicts;
            var nearest = result.NearestDepth;
            var now = result.CapturedAt;
            for (var i = 0; i < _records.Length; i++)
            {
                var previousTarget = _targets[i];
                // 全件で HideHysteresis.Next を呼ぶ形は採らない。大半を占める「隠れていない表示中の物」でも記録の構造体を 2 回写し、結果 1 件ごとのメインスレッドの時間が延びる
                if (verdicts[i] != OcclusionVerdict.Occluded && previousTarget == HideState.Shown
                    && _records[i].Applied == HideState.Shown && !_records[i].Occluding)
                    continue;
                var record = HideHysteresis.Next(_records[i], verdicts[i], nearest[i], now, rule, out var target);
                _records[i] = record;
                _targets[i] = target;
                if (target == record.Applied)
                    continue;
                if (target != HideState.Shown)
                {
                    _hideQueue[_hideCount++] = i;
                    continue;
                }
                _revealQueue[_revealCount++] = i;
                // 表示に戻す予定のまま書けずに残った物を毎回数える形は採らない。1 回の戻しを何度も数える
                if (previousTarget == HideState.Shown)
                    continue;
                if (verdicts[i] == OcclusionVerdict.OutsideView)
                {
                    RevealedOutsideViewTotal++;
                    continue;
                }
                if (RevealedInViewTotal < RevealSampleLimit)
                    _revealSamples[RevealedInViewTotal] = i;
                RevealedInViewTotal++;
            }
        }

        /// <summary>すべての候補を表示に戻す予定にし、隠れ始めた時刻を消す。書くのは <see cref="Step"/></summary>
        public void RevealAll()
        {
            for (var i = 0; i < _records.Length; i++)
            {
                _records[i].Occluding = false;
                _targets[i] = HideState.Shown;
            }
            RebuildQueues();
        }

        /// <summary>
        /// 予定の変更を最大 budget 件書き、書いた件数を返す。表示に戻す方を先に書く
        /// </summary>
        public int Step(int budget)
        {
            var written = 0;
            while (written < budget && _orphans.Count > 0)
            {
                var last = _orphans.Count - 1;
                var orphan = _orphans[last];
                // 書く前に一覧から外す形は採らない。書き込みが例外で止まると、戻していないレンダラーの控えを失う
                Write(orphan.Renderer, ref orphan.Record, HideState.Shown);
                _orphans.RemoveAt(last);
                written++;
            }
            while (written < budget && _revealCursor < _revealCount)
                written += WriteIfPending(_revealQueue[_revealCursor++]);
            while (written < budget && _hideCursor < _hideCount)
                written += WriteIfPending(_hideQueue[_hideCursor++]);
            return written;
        }

        /// <summary>
        /// 上限を無視して、すべてのレンダラーをその場で表示に戻す。機能を止めるときと、背景が入れ替わるときに使う。
        /// 1 件の書き込みが例外を出しても残りを戻す。ゲームの値を読めずに、こちらが書いた分だけを戻したレンダラーの数を返す
        /// </summary>
        public int RestoreAllNow()
        {
            var fallbacks = 0;
            for (var k = _orphans.Count - 1; k >= 0; k--)
            {
                var orphan = _orphans[k];
                fallbacks += RestoreOne(orphan.Renderer, ref orphan.Record);
            }
            _orphans.Clear();
            for (var i = 0; i < _records.Length; i++)
            {
                _records[i].Occluding = false;
                _targets[i] = HideState.Shown;
                if (_records[i].Applied != HideState.Shown)
                    fallbacks += RestoreOne(_renderers[i], ref _records[i]);
            }
            _revealCount = _revealCursor = _hideCount = _hideCursor = 0;
            return fallbacks;
        }

        /// <summary>表を捨てる。先に <see cref="RestoreAllNow"/> で戻しておくこと</summary>
        public void Clear()
        {
            Table = null;
            _renderers = Array.Empty<Renderer>();
            _records = Array.Empty<HideRecord>();
            _targets = Array.Empty<HideState>();
            _revealQueue = Array.Empty<int>();
            _hideQueue = Array.Empty<int>();
            _revealCount = _revealCursor = _hideCount = _hideCursor = 0;
            _indexById.Clear();
            _orphans.Clear();
            HiddenMainOnlyCount = 0;
            HiddenFullCount = 0;
        }

        /// <summary>
        /// ゲームがレンダラーの forceRenderingOff に false を書いた直後に呼ぶ。影ごと隠している候補なら true に書き直す
        /// </summary>
        public void OnGameWroteShown(Renderer renderer)
        {
            if (_indexById.TryGetValue(renderer.GetInstanceID(), out var index) && _records[index].Applied == HideState.HiddenFull)
                renderer.forceRenderingOff = true;
        }

        /// <summary>
        /// 実機確認用。破棄されていない候補のうち、forceRenderingOff がゲームの値と違うか、shadowCastingMode が元の値と違う物の数を返す。
        /// 表示に戻し終えた後に 0 なら、すべて元どおり
        /// </summary>
        public int CountMismatches()
        {
            var mismatches = 0;
            for (var i = 0; i < _renderers.Length; i++)
            {
                var renderer = _renderers[i];
                if (renderer == null)
                    continue;
                if (renderer.forceRenderingOff != _gate.GameValue(renderer)
                    || (int)renderer.shadowCastingMode != _records[i].OriginalShadowMode)
                    mismatches++;
            }
            return mismatches;
        }

        private void RebuildQueues()
        {
            _revealCount = _revealCursor = _hideCount = _hideCursor = 0;
            for (var i = 0; i < _records.Length; i++)
            {
                var target = _targets[i];
                if (target == _records[i].Applied)
                    continue;
                if (target == HideState.Shown)
                    _revealQueue[_revealCount++] = i;
                else
                    _hideQueue[_hideCount++] = i;
            }
        }

        private int WriteIfPending(int index)
        {
            var target = _targets[index];
            if (target == _records[index].Applied)
                return 0;
            // 破棄されたレンダラーを表示に戻す予定にしない形は採らない。次の判定結果まで、書けない書き込みで毎フレームの上限を使う
            if (!Write(_renderers[index], ref _records[index], target))
                _targets[index] = HideState.Shown;
            return 1;
        }

        /// <summary>renderer を to の状態にする。renderer が破棄されていれば何も書かずに表示に戻したことにし、false を返す</summary>
        private bool Write(Renderer renderer, ref HideRecord record, HideState to)
        {
            var from = record.Applied;
            if (renderer == null)
            {
                // 破棄されたレンダラーへ書く形は採らない。MissingReferenceException で機能ごと止まる
                CountState(from, -1);
                record.Applied = HideState.Shown;
                return false;
            }
            var writes = HideHysteresis.Transition(from, to);
            if (writes.Shadow == ShadowModeWrite.ShadowsOnly)
                renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            else if (writes.Shadow == ShadowModeWrite.Original)
                renderer.shadowCastingMode = (ShadowCastingMode)record.OriginalShadowMode;
            if (writes.ForceOff == ForceOffWrite.On)
                renderer.forceRenderingOff = true;
            else if (writes.ForceOff == ForceOffWrite.GameValue)
                renderer.forceRenderingOff = _gate.GameValue(renderer);
            record.Applied = to;
            CountState(from, -1);
            CountState(to, 1);
            return true;
        }

        /// <summary>
        /// renderer を表示に戻す。通常の書き込みが例外を出したら、こちらが書いたプロパティだけを元へ戻して 1 を返す。例外は外へ出さない
        /// </summary>
        private int RestoreOne(Renderer renderer, ref HideRecord record)
        {
            try
            {
                Write(renderer, ref record, HideState.Shown);
                return 0;
            }
            catch (Exception)
            {
                // 例外を外へ出す形は採らない。機能を止める途中の 1 件の失敗で、残りのレンダラーが隠れたままになる
                var from = record.Applied;
                RestoreWithoutGameValue(renderer, from, record.OriginalShadowMode);
                CountState(from, -1);
                record.Applied = HideState.Shown;
                return 1;
            }
        }

        private static void RestoreWithoutGameValue(Renderer renderer, HideState from, int originalShadowMode)
        {
            try
            {
                // 両方のプロパティを書く形は採らない。影だけ残して隠した物の forceRenderingOff はゲームの値のままで、false を書くとゲームが隠している物を出す
                if (from == HideState.HiddenMainOnly)
                    renderer.shadowCastingMode = (ShadowCastingMode)originalShadowMode;
                else if (from == HideState.HiddenFull)
                    renderer.forceRenderingOff = false;
            }
            catch (Exception)
            {
                // ここで諦めて例外を出す形は採らない。破棄の途中のレンダラー 1 件のために、残りを戻す処理が止まる
            }
        }

        private void CountState(HideState state, int delta)
        {
            if (state == HideState.HiddenMainOnly)
                HiddenMainOnlyCount += delta;
            else if (state == HideState.HiddenFull)
                HiddenFullCount += delta;
        }
    }
}
