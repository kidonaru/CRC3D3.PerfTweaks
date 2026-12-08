using System;
using System.Diagnostics;
using System.Threading;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 候補の判定を受け持つ常駐の背景スレッド 1 本。状態は持たず、渡された写しと表から、渡された結果のバッファを埋めて返すだけ。
    /// Unity の API は呼ばない
    /// </summary>
    public sealed class OcclusionWorker : IDisposable
    {
        private readonly object _lock = new object();
        private readonly Thread _thread;
        private DepthSnapshot _snapshot;
        private CandidateTable _table;
        private ClassifyResult _target;
        private ClassifyResult _completed;
        private Exception _error;
        private bool _busy;
        private bool _stopping;
        private int _droppedCount;

        public OcclusionWorker()
        {
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "PerfTweaks.OcclusionWorker",
            };
            _thread.Start();
        }

        /// <summary>判定の途中なら true。受け取られていない結果があっても、判定が済んでいれば false</summary>
        public bool IsBusy
        {
            get
            {
                lock (_lock)
                    return _busy;
            }
        }

        /// <summary>済んだが、まだ受け取られていない結果。無ければ null</summary>
        public ClassifyResult Completed
        {
            get
            {
                lock (_lock)
                    return _completed;
            }
        }

        /// <summary>判定で出た例外。出たらワーカーは止まる</summary>
        public Exception Error
        {
            get
            {
                lock (_lock)
                    return _error;
            }
        }

        /// <summary>受け取られないまま、次の結果に置き換わった結果の数</summary>
        public int DroppedCount
        {
            get
            {
                lock (_lock)
                    return _droppedCount;
            }
        }

        /// <summary>
        /// 判定を頼む。判定中・停止後・例外の後は何もせず false を返す。
        /// 結果を受け取るまで、呼び出し側は snapshot と result に書かないこと。result は受け取られていない結果と別のバッファを渡すこと
        /// </summary>
        public bool TrySubmit(DepthSnapshot snapshot, CandidateTable table, ClassifyResult result)
        {
            lock (_lock)
            {
                if (_busy || _stopping || _error != null)
                    return false;
                _snapshot = snapshot;
                _table = table;
                _target = result;
                _busy = true;
                Monitor.Pulse(_lock);
                return true;
            }
        }

        /// <summary>済んだ結果を受け取る。無ければ null</summary>
        public ClassifyResult TakeCompleted()
        {
            lock (_lock)
            {
                var completed = _completed;
                _completed = null;
                return completed;
            }
        }

        /// <summary>
        /// スレッドを止めて、判定の途中なら終わるまで最大 timeoutMilliseconds 待つ。止まったら true を返す。複数回呼び出してよい
        /// </summary>
        public bool Stop(int timeoutMilliseconds)
        {
            lock (_lock)
            {
                _stopping = true;
                Monitor.Pulse(_lock);
            }
            return _thread.Join(timeoutMilliseconds);
        }

        /// <summary>スレッドを止めて、終わるまで最大 1 秒待つ</summary>
        public void Dispose() => Stop(1000);

        private void Run()
        {
            var stopwatch = new Stopwatch();
            while (true)
            {
                DepthSnapshot snapshot;
                CandidateTable table;
                ClassifyResult result;
                lock (_lock)
                {
                    while (!_busy && !_stopping)
                        Monitor.Wait(_lock);
                    if (_stopping)
                        return;
                    snapshot = _snapshot;
                    table = _table;
                    result = _target;
                }

                try
                {
                    stopwatch.Restart();
                    result.Fill(snapshot, table);
                    stopwatch.Stop();
                    result.WorkerMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
                }
                catch (Exception e)
                {
                    lock (_lock)
                    {
                        _error = e;
                        _busy = false;
                        ClearJob();
                    }
                    return;
                }

                lock (_lock)
                {
                    // 受け取られていない古い結果を残して新しい方を捨てる形は採らない。メインスレッドが古い深度で判定した結果を使う
                    if (_completed != null)
                        _droppedCount++;
                    _completed = result;
                    _busy = false;
                    ClearJob();
                }
            }
        }

        private void ClearJob()
        {
            _snapshot = null;
            _table = null;
            _target = null;
        }
    }
}
