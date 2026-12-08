using System.Collections.Generic;
using Xunit;

namespace CRC3D3.PerfTweaks.Tests
{
    public class BodyUpdateRuleTests
    {
        private const float MinDistance = 30f;
        private const int Interval = 8;
        private const float FarSquared = 100f * 100f;

        /// <summary>既定では、読み込み済み・つながりなし・ゲームが隠していない・遠い・部品を集め済み・見えていない・順番でない体</summary>
        private static BodyUpdateInputs Body(bool isLoaded = true, bool isLinked = false, bool isGameHidden = false, bool wasGameHidden = false,
            bool partsKnown = true, bool anyRendererVisible = false, bool hasCamera = true, float distanceSquared = FarSquared, int frame = 1, int stagger = 0)
            => new BodyUpdateInputs(isLoaded, isLinked, isGameHidden, wasGameHidden, partsKnown, anyRendererVisible, hasCamera, distanceSquared, frame, stagger);

        private static BodyUpdateReason Decide(in BodyUpdateInputs inputs) => BodyUpdateRule.Decide(inputs, MinDistance, Interval);

        [Fact]
        public void 遠くで見えていない体は順番でなければ飛ばす()
            => Assert.Equal(BodyUpdateReason.Skip, Decide(Body()));

        [Fact]
        public void 遠くで見えていない体も順番が来れば実行する()
            => Assert.Equal(BodyUpdateReason.Turn, Decide(Body(frame: Interval * 3)));

        [Fact]
        public void 読み込み前の体は他の条件に依らず実行する()
            => Assert.Equal(BodyUpdateReason.NotLoaded,
                Decide(Body(isLoaded: false, isLinked: true, anyRendererVisible: true, hasCamera: false, distanceSquared: 0f)));

        [Fact]
        public void つながっている体は近さや見え方に依らず実行する()
            => Assert.Equal(BodyUpdateReason.Linked,
                Decide(Body(isLinked: true, anyRendererVisible: true, hasCamera: false, distanceSquared: 0f)));

        [Fact]
        public void カメラが無ければ近いものとして実行する()
            => Assert.Equal(BodyUpdateReason.Near, Decide(Body(hasCamera: false, anyRendererVisible: true)));

        [Fact]
        public void カメラが無いときは距離の値を見ない()
            => Assert.Equal(BodyUpdateReason.Near, Decide(Body(hasCamera: false, distanceSquared: FarSquared)));

        [Fact]
        public void MinDistance未満の体は見え方に依らず実行する()
        {
            var justInside = MinDistance - 0.01f;
            Assert.Equal(BodyUpdateReason.Near, Decide(Body(distanceSquared: justInside * justInside, anyRendererVisible: true)));
        }

        [Fact]
        public void ちょうどMinDistanceの体は間引きの対象になる()
            => Assert.Equal(BodyUpdateReason.Skip, Decide(Body(distanceSquared: MinDistance * MinDistance)));

        [Fact]
        public void MinDistanceが0ならカメラのそばの体も間引きの対象になる()
            => Assert.Equal(BodyUpdateReason.Skip, BodyUpdateRule.Decide(Body(distanceSquared: 0f), 0f, Interval));

        [Fact]
        public void 部品を集め終えていない遠くの体は順番でなくても実行する()
            => Assert.Equal(BodyUpdateReason.PartsUnknown, Decide(Body(partsKnown: false)));

        [Fact]
        public void 部品を集め終えていなくても近い体は近いものとして実行する()
            => Assert.Equal(BodyUpdateReason.Near, Decide(Body(partsKnown: false, distanceSquared: 0f)));

        [Fact]
        public void 見えている体は順番に依らず実行する()
        {
            Assert.Equal(BodyUpdateReason.Visible, Decide(Body(anyRendererVisible: true, frame: 1)));
            Assert.Equal(BodyUpdateReason.Visible, Decide(Body(anyRendererVisible: true, frame: Interval)));
        }

        [Theory]
        [InlineData(2)]
        [InlineData(8)]
        [InlineData(60)]
        public void 間引いた体はIntervalフレームの間にちょうど1回実行する(int interval)
        {
            for (var stagger = 0; stagger < interval * 2; stagger++)
            {
                for (var start = 0; start < interval * 3; start++)
                {
                    var turns = 0;
                    for (var frame = start; frame < start + interval; frame++)
                    {
                        if (BodyUpdateRule.Decide(Body(frame: frame, stagger: stagger), MinDistance, interval) == BodyUpdateReason.Turn)
                            turns++;
                    }
                    Assert.Equal(1, turns);
                }
            }
        }

        [Fact]
        public void ずらしが続き番号の体はIntervalまで同じフレームに順番が重ならない()
        {
            for (var frame = 0; frame < Interval * 4; frame++)
            {
                var turns = 0;
                for (var stagger = 0; stagger < Interval; stagger++)
                {
                    if (Decide(Body(frame: frame, stagger: stagger)) == BodyUpdateReason.Turn)
                        turns++;
                }
                Assert.Equal(1, turns);
            }
        }

        [Fact]
        public void フレーム番号が上限に近くても順番はIntervalフレームに1回来る()
        {
            var turns = 0;
            for (var offset = 0; offset < Interval; offset++)
            {
                if (Decide(Body(frame: int.MaxValue - offset, stagger: int.MaxValue)) == BodyUpdateReason.Turn)
                    turns++;
            }
            Assert.Equal(1, turns);
        }

        [Fact]
        public void ゲームが隠している遠くの体は部品や見え方に依らず順番でなければ飛ばす()
            => Assert.Equal(BodyUpdateReason.Skip, Decide(Body(isGameHidden: true, partsKnown: false, anyRendererVisible: true)));

        [Fact]
        public void ゲームが隠していても近い体は近いものとして実行する()
        {
            var justInside = MinDistance - 0.01f;
            Assert.Equal(BodyUpdateReason.Near, Decide(Body(isGameHidden: true, distanceSquared: justInside * justInside)));
        }

        [Fact]
        public void ゲームが隠していてもつながっている体は実行する()
            => Assert.Equal(BodyUpdateReason.Linked, Decide(Body(isLinked: true, isGameHidden: true)));

        [Theory]
        [InlineData(2)]
        [InlineData(8)]
        [InlineData(60)]
        public void ゲームが隠している体はIntervalの4倍のフレームの間にちょうど1回実行する(int interval)
        {
            for (var stagger = 0; stagger < interval * 4; stagger++)
            {
                var turns = 0;
                for (var frame = 100; frame < 100 + interval * 4; frame++)
                {
                    if (BodyUpdateRule.Decide(Body(isGameHidden: true, wasGameHidden: true, frame: frame, stagger: stagger), MinDistance, interval) == BodyUpdateReason.Turn)
                        turns++;
                }
                Assert.Equal(1, turns);
            }
        }

        [Fact]
        public void ゲームが表示に戻した直後の体は遠くて見えていなくても実行する()
            => Assert.Equal(BodyUpdateReason.Shown, Decide(Body(wasGameHidden: true)));

        [Fact]
        public void ゲームが表示に戻した直後でも読み込み前の体は読み込み前として実行する()
            => Assert.Equal(BodyUpdateReason.NotLoaded, Decide(Body(isLoaded: false, wasGameHidden: true)));

        [Fact]
        public void ゲームが隠していた体は表示に戻ったフレームにUpdateを飛ばしても後処理は実行する()
        {
            const int hiddenFrame = Interval * BodyUpdateRule.GameHiddenIntervalFactor * 3 + 1;
            var hidden = Decide(Body(isGameHidden: true, wasGameHidden: true, frame: hiddenFrame));
            Assert.Equal(BodyUpdateReason.Skip, hidden);
            Assert.True(BodyUpdateRule.SkipsUpdate(hidden, hiddenFrame, lastGameHidden: true, hiddenFrame + 1, stagger: 0, Interval));
            var shown = Decide(Body(wasGameHidden: true, frame: hiddenFrame + 1));
            Assert.Equal(BodyUpdateReason.Shown, shown);
            Assert.False(BodyUpdateRule.SkipsUpdate(shown, hiddenFrame + 1, lastGameHidden: false, hiddenFrame + 2, stagger: 0, Interval));
        }

        [Theory]
        [InlineData(BodyUpdateReason.Linked)]
        [InlineData(BodyUpdateReason.Near)]
        public void ゲームが隠していても前のフレームに間引きの対象でなかった体のUpdateは実行する(BodyUpdateReason lastReason)
            => Assert.False(BodyUpdateRule.SkipsUpdate(lastReason, lastDecidedFrame: Interval * 3, lastGameHidden: true, frame: Interval * 3 + 1, stagger: 0, interval: Interval));

        [Theory]
        [InlineData(2)]
        [InlineData(8)]
        [InlineData(60)]
        public void ゲームが隠し続けている体はUpdateを後処理の順番と同じフレームにだけ実行する(int interval)
        {
            for (var stagger = 0; stagger < interval * 2; stagger++)
            {
                var lastReason = BodyUpdateRule.Decide(Body(isGameHidden: true, frame: 0, stagger: stagger), MinDistance, interval);
                for (var frame = 1; frame < interval * 9; frame++)
                {
                    var runsUpdate = !BodyUpdateRule.SkipsUpdate(lastReason, frame - 1, lastGameHidden: true, frame, stagger, interval);
                    var reason = BodyUpdateRule.Decide(Body(isGameHidden: true, wasGameHidden: true, frame: frame, stagger: stagger), MinDistance, interval);
                    Assert.Equal(reason == BodyUpdateReason.Turn, runsUpdate);
                    lastReason = reason;
                }
            }
        }

        [Fact]
        public void 間引きの対象は順番が来た体と飛ばす体だけ()
        {
            var throttled = new List<BodyUpdateReason>();
            for (var reason = BodyUpdateReason.NotLoaded; reason <= BodyUpdateReason.Skip; reason++)
            {
                if (BodyUpdateRule.IsThrottled(reason))
                    throttled.Add(reason);
            }
            Assert.Equal(new[] { BodyUpdateReason.Turn, BodyUpdateReason.Skip }, throttled);
        }

        [Fact]
        public void ゲームが隠しているか部品を集め済みで見えていないとして間引きの対象にならなければ2つの値に依らず同じ結果になる()
        {
            var flags = new[] { false, true };
            foreach (var isLoaded in flags)
            foreach (var isLinked in flags)
            foreach (var isGameHidden in flags)
            foreach (var wasGameHidden in flags)
            foreach (var hasCamera in flags)
            foreach (var distanceSquared in new[] { 0f, MinDistance * MinDistance, FarSquared })
            foreach (var frame in new[] { 0, 1 })
            {
                var cheap = Decide(Body(isLoaded: isLoaded, isLinked: isLinked, isGameHidden: isGameHidden, wasGameHidden: wasGameHidden,
                    partsKnown: true, anyRendererVisible: false, hasCamera: hasCamera, distanceSquared: distanceSquared, frame: frame));
                if (BodyUpdateRule.IsThrottled(cheap) && !isGameHidden)
                    continue;
                foreach (var partsKnown in flags)
                foreach (var anyRendererVisible in flags)
                    Assert.Equal(cheap, Decide(Body(isLoaded: isLoaded, isLinked: isLinked, isGameHidden: isGameHidden, wasGameHidden: wasGameHidden,
                        partsKnown: partsKnown, anyRendererVisible: anyRendererVisible, hasCamera: hasCamera, distanceSquared: distanceSquared, frame: frame)));
            }
        }

        [Theory]
        [InlineData(BodyUpdateReason.Turn)]
        [InlineData(BodyUpdateReason.Skip)]
        public void 前のフレームに間引きの対象だった体のUpdateは順番でなければ飛ばす(BodyUpdateReason lastReason)
            => Assert.True(BodyUpdateRule.SkipsUpdate(lastReason, lastDecidedFrame: Interval * 3, lastGameHidden: false, frame: Interval * 3 + 1, stagger: 0, interval: Interval));

        [Fact]
        public void 前のフレームに間引きの対象だった体もUpdateの順番が来れば実行する()
            => Assert.False(BodyUpdateRule.SkipsUpdate(BodyUpdateReason.Skip, lastDecidedFrame: Interval * 3 - 1, lastGameHidden: false, frame: Interval * 3, stagger: 0, interval: Interval));

        [Theory]
        [InlineData(BodyUpdateReason.NotLoaded)]
        [InlineData(BodyUpdateReason.Linked)]
        [InlineData(BodyUpdateReason.Shown)]
        [InlineData(BodyUpdateReason.Near)]
        [InlineData(BodyUpdateReason.PartsUnknown)]
        [InlineData(BodyUpdateReason.Visible)]
        public void 前のフレームに間引きの対象でなかった体のUpdateは実行する(BodyUpdateReason lastReason)
            => Assert.False(BodyUpdateRule.SkipsUpdate(lastReason, lastDecidedFrame: Interval * 3, lastGameHidden: false, frame: Interval * 3 + 1, stagger: 0, interval: Interval));

        [Theory]
        [InlineData(0)]
        [InlineData(Interval * 3 - 1)]
        [InlineData(Interval * 3 + 1)]
        [InlineData(Interval * 3 + 2)]
        public void 後処理の判定が前のフレームのものでなければUpdateは実行する(int lastDecidedFrame)
            => Assert.False(BodyUpdateRule.SkipsUpdate(BodyUpdateReason.Skip, lastDecidedFrame, lastGameHidden: false, frame: Interval * 3 + 1, stagger: 0, interval: Interval));

        [Theory]
        [InlineData(2)]
        [InlineData(8)]
        [InlineData(60)]
        public void 間引き続けている体はUpdateを後処理の順番と同じフレームにだけ実行する(int interval)
        {
            for (var stagger = 0; stagger < interval * 2; stagger++)
            {
                var lastReason = BodyUpdateRule.Decide(Body(frame: 0, stagger: stagger), MinDistance, interval);
                for (var frame = 1; frame < interval * 3; frame++)
                {
                    var runsUpdate = !BodyUpdateRule.SkipsUpdate(lastReason, frame - 1, lastGameHidden: false, frame, stagger, interval);
                    var reason = BodyUpdateRule.Decide(Body(frame: frame, stagger: stagger), MinDistance, interval);
                    Assert.Equal(reason == BodyUpdateReason.Turn, runsUpdate);
                    lastReason = reason;
                }
            }
        }

        [Fact]
        public void 後処理を飛ばしたフレームはMagicaClothのコールバックも飛ばす()
            => Assert.True(BodyUpdateRule.SkipsMagicaCallbacks(BodyUpdateReason.Skip, lastDecidedFrame: 10, frame: 10));

        [Theory]
        [InlineData(BodyUpdateReason.NotLoaded)]
        [InlineData(BodyUpdateReason.Linked)]
        [InlineData(BodyUpdateReason.Near)]
        [InlineData(BodyUpdateReason.Shown)]
        [InlineData(BodyUpdateReason.PartsUnknown)]
        [InlineData(BodyUpdateReason.Visible)]
        [InlineData(BodyUpdateReason.Turn)]
        public void 後処理を実行したフレームはMagicaClothのコールバックも実行する(BodyUpdateReason reason)
            => Assert.False(BodyUpdateRule.SkipsMagicaCallbacks(reason, lastDecidedFrame: 10, frame: 10));

        [Theory]
        [InlineData(0)]
        [InlineData(9)]
        public void このフレームに後処理を判定していない体のMagicaClothのコールバックは実行する(int lastDecidedFrame)
            => Assert.False(BodyUpdateRule.SkipsMagicaCallbacks(BodyUpdateReason.Skip, lastDecidedFrame, frame: 10));

        [Fact]
        public void 間引き続けている体はMagicaClothのコールバックを後処理の順番のフレームにだけ実行する()
        {
            for (var stagger = 0; stagger < Interval * 2; stagger++)
            {
                for (var frame = 0; frame < Interval * 3; frame++)
                {
                    var reason = Decide(Body(frame: frame, stagger: stagger));
                    Assert.Equal(reason == BodyUpdateReason.Turn, !BodyUpdateRule.SkipsMagicaCallbacks(reason, frame, frame));
                }
            }
        }
    }
}
