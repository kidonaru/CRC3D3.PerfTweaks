using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class OcclusionWorkerTests
    {
        private static readonly WorldBox BoxBehindWall = new WorldBox(-5f, -5f, 50f, 5f, 5f, 60f);

        private static void WaitUntil(Func<bool> condition, string what)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                if (watch.ElapsedMilliseconds >= 5000)
                    throw new TimeoutException($"{what}まで待てませんでした");
                Thread.Sleep(1);
            }
        }

        private static ClassifyResult WaitCompleted(OcclusionWorker worker)
        {
            ClassifyResult result = null;
            WaitUntil(() => (result = worker.TakeCompleted()) != null || worker.Error != null, "ワーカーが判定を返す");
            return result;
        }

        /// <summary>
        /// ワーカーの内部のロックを返す。テストのスレッドがこれを握っている間、ワーカーは依頼を取り出せず、判定を終えたことも書けない。
        /// TrySubmit と Stop は同じスレッドから再入できる
        /// </summary>
        private static object WorkerLock(OcclusionWorker worker)
        {
            // 判定に時間の掛かる大きな依頼で判定中を作る形は採らない。次の依頼より先に判定が終わることがあり、結果が揺れる
            var field = typeof(OcclusionWorker).GetField("_lock", BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new InvalidOperationException("OcclusionWorker._lock が見つかりません");
            return field.GetValue(worker);
        }

        [Fact]
        public void 頼んだ判定を渡したバッファに書いて返す()
        {
            using var worker = new OcclusionWorker();
            var buffer = new ClassifyResult(1);
            var table = new CandidateTable(3, new[] { BoxBehindWall });

            Assert.True(worker.TrySubmit(OcclusionTestSnapshots.Uniform(10f), table, buffer));
            var result = WaitCompleted(worker);

            Assert.Same(buffer, result);
            Assert.Equal(OcclusionVerdict.Occluded, result.Verdicts[0]);
            Assert.Equal(3, result.Generation);
            Assert.False(worker.IsBusy);
            Assert.Null(worker.TakeCompleted());
        }

        [Fact]
        public void 判定の途中の依頼は断り走っている判定を変えない()
        {
            using var worker = new OcclusionWorker();
            var runningBuffer = new ClassifyResult(1);
            var refusedBuffer = new ClassifyResult(1);

            lock (WorkerLock(worker))
            {
                Assert.True(worker.TrySubmit(OcclusionTestSnapshots.Uniform(10f), new CandidateTable(1, new[] { BoxBehindWall }), runningBuffer));
                Assert.True(worker.IsBusy);
                Assert.False(worker.TrySubmit(OcclusionTestSnapshots.Uniform(1000f), new CandidateTable(2, new[] { BoxBehindWall }), refusedBuffer));
            }
            var result = WaitCompleted(worker);

            Assert.Same(runningBuffer, result);
            Assert.Equal(1, result.Generation);
            Assert.Equal(OcclusionVerdict.Occluded, result.Verdicts[0]);
            Assert.Null(refusedBuffer.Snapshot);
            Assert.Equal(0, refusedBuffer.Count);
            Assert.Null(worker.TakeCompleted());
        }

        [Fact]
        public void 受け取られていない結果は次の結果に置き換わり捨てた数を数える()
        {
            using var worker = new OcclusionWorker();
            var olderBuffer = new ClassifyResult(1);
            var newerBuffer = new ClassifyResult(1);

            Assert.True(worker.TrySubmit(OcclusionTestSnapshots.Uniform(10f), new CandidateTable(1, new[] { BoxBehindWall }), olderBuffer));
            WaitUntil(() => worker.Completed != null, "古い方の判定が済む");
            Assert.Equal(0, worker.DroppedCount);

            Assert.True(worker.TrySubmit(OcclusionTestSnapshots.Uniform(1000f), new CandidateTable(2, new[] { BoxBehindWall }), newerBuffer));
            WaitUntil(() => !worker.IsBusy, "新しい方の判定が済む");

            Assert.Equal(1, worker.DroppedCount);
            var result = worker.TakeCompleted();
            Assert.Same(newerBuffer, result);
            Assert.Equal(2, result.Generation);
            Assert.Equal(OcclusionVerdict.Visible, result.Verdicts[0]);
            Assert.Null(worker.TakeCompleted());
        }

        [Fact]
        public void 判定の途中で止めても止まり以後の依頼を断る()
        {
            var worker = new OcclusionWorker();

            lock (WorkerLock(worker))
            {
                Assert.True(worker.TrySubmit(OcclusionTestSnapshots.Uniform(10f), new CandidateTable(1, new[] { BoxBehindWall }), new ClassifyResult(1)));
                Assert.True(worker.IsBusy);
                worker.Stop(0);
            }

            Assert.True(worker.Stop(5000));
            Assert.False(worker.TrySubmit(OcclusionTestSnapshots.Uniform(10f), new CandidateTable(2, new[] { BoxBehindWall }), new ClassifyResult(1)));
        }

        [Fact]
        public void 判定の例外を覚えて以後の依頼を断る()
        {
            using var worker = new OcclusionWorker();
            var table = new CandidateTable(1, new WorldBox[2]);

            Assert.True(worker.TrySubmit(OcclusionTestSnapshots.Uniform(10f), table, new ClassifyResult(1)));
            Assert.Null(WaitCompleted(worker));

            Assert.IsType<InvalidOperationException>(worker.Error);
            Assert.False(worker.TrySubmit(OcclusionTestSnapshots.Uniform(10f), table, new ClassifyResult(2)));
        }

        [Fact]
        public void 止めた後は依頼を断る()
        {
            var worker = new OcclusionWorker();
            Assert.True(worker.Stop(1000));
            Assert.False(worker.TrySubmit(OcclusionTestSnapshots.Uniform(10f), new CandidateTable(1, new WorldBox[1]), new ClassifyResult(1)));
        }
    }
}
