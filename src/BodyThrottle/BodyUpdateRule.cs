namespace CRC3D3.PerfTweaks
{
    /// <summary>体の後処理（TBody.LateUpdate）を実行する理由。Skip のときだけ飛ばす</summary>
    public enum BodyUpdateReason
    {
        /// <summary>体を読み込み終えていない（元の処理がすぐ戻る）</summary>
        NotLoaded,
        /// <summary>他の体の IK やゲームの処理が、この体の後処理を待っている</summary>
        Linked,
        /// <summary>カメラが無いか、カメラから MinDistance 未満</summary>
        Near,
        /// <summary>ゲームが隠していた体を表示に戻した直後</summary>
        Shown,
        /// <summary>配下の部品をまだ集め終えていない（見えているかを調べられないので実行する）</summary>
        PartsUnknown,
        /// <summary>レンダラーのどれかが描かれている</summary>
        Visible,
        /// <summary>間引きの対象で、順番が来た</summary>
        Turn,
        /// <summary>間引きの対象で、順番が来ていない</summary>
        Skip,
    }

    /// <summary>1 体・1 フレームの判定に使う値</summary>
    public readonly struct BodyUpdateInputs
    {
        public readonly bool IsLoaded;
        public readonly bool IsLinked;

        /// <summary>ゲームが遮蔽か距離の理由だけで体を隠している。true のとき、見え方の値は使わない</summary>
        public readonly bool IsGameHidden;

        public readonly bool WasGameHidden;

        /// <summary>配下のレンダラーを集め終えている。false のとき AnyRendererVisible は使わない</summary>
        public readonly bool PartsKnown;

        public readonly bool AnyRendererVisible;
        public readonly bool HasCamera;

        /// <summary>カメラからの距離の 2 乗（m²）。HasCamera が false のときは使わない</summary>
        public readonly float DistanceSquared;

        public readonly int Frame;

        /// <summary>体ごとに違う値。順番が同じフレームに重ならないようにする</summary>
        public readonly int Stagger;

        public BodyUpdateInputs(bool isLoaded, bool isLinked, bool isGameHidden, bool wasGameHidden, bool partsKnown, bool anyRendererVisible,
            bool hasCamera, float distanceSquared, int frame, int stagger)
        {
            IsLoaded = isLoaded;
            IsLinked = isLinked;
            IsGameHidden = isGameHidden;
            WasGameHidden = wasGameHidden;
            PartsKnown = partsKnown;
            AnyRendererVisible = anyRendererVisible;
            HasCamera = hasCamera;
            DistanceSquared = distanceSquared;
            Frame = frame;
            Stagger = stagger;
        }
    }

    /// <summary>見えていない体の Update と後処理を、数フレームに 1 回へ間引くかを決める</summary>
    public static class BodyUpdateRule
    {
        /// <summary>BodyUpdateReason の値の数。理由ごとの集計の配列の長さに使う</summary>
        public const int ReasonCount = (int)BodyUpdateReason.Skip + 1;

        /// <summary>ゲームが隠している体の間隔は、見えていないだけの体の間隔のこの倍</summary>
        public const int GameHiddenIntervalFactor = 4;

        /// <summary>
        /// 後処理を実行する理由を返す。Skip のときだけ飛ばす。interval は 1 以上であること。ゲームが隠している遠くの体は interval の GameHiddenIntervalFactor 倍の間隔で順番が来る。
        /// IsGameHidden が true のとき、または PartsKnown を true・AnyRendererVisible を false にした結果が Turn・Skip 以外のとき、結果はその 2 つの値に依らない
        /// </summary>
        public static BodyUpdateReason Decide(in BodyUpdateInputs inputs, float minDistance, int interval)
        {
            if (!inputs.IsLoaded)
                return BodyUpdateReason.NotLoaded;
            if (inputs.IsLinked)
                return BodyUpdateReason.Linked;
            // 隠れている体を近さより先に判定する形は採らない。頭と目の追従は後処理の回数で進むので、物陰から出た近いキャラの振り向きが遅れる
            if (!inputs.HasCamera || inputs.DistanceSquared < minDistance * minDistance)
                return BodyUpdateReason.Near;
            // 隠れている体にも見え方の条件を当てる形は採らない。ゲームが隠さないイベント地点の印が描かれているだけで、毎フレーム実行することになる
            if (inputs.IsGameHidden)
                return IsTurn(inputs.Frame, inputs.Stagger, interval * GameHiddenIntervalFactor) ? BodyUpdateReason.Turn : BodyUpdateReason.Skip;
            // 表示に戻った体をレンダラーが描かれるまで待つ形は採らない。描かれたかは描いた後にしか分からず、最初に描かれるフレームの後処理が抜ける
            if (inputs.WasGameHidden)
                return BodyUpdateReason.Shown;
            if (!inputs.PartsKnown)
                return BodyUpdateReason.PartsUnknown;
            if (inputs.AnyRendererVisible)
                return BodyUpdateReason.Visible;
            return IsTurn(inputs.Frame, inputs.Stagger, interval) ? BodyUpdateReason.Turn : BodyUpdateReason.Skip;
        }

        /// <summary>
        /// 前のフレームに判定した後処理の理由が間引きの対象で、このフレームが順番でなければ、体の Update を飛ばすとして true を返す。
        /// lastDecidedFrame は lastReason を判定したフレーム、lastGameHidden はそのときの IsGameHidden、interval は 1 以上であること
        /// </summary>
        public static bool SkipsUpdate(BodyUpdateReason lastReason, int lastDecidedFrame, bool lastGameHidden, int frame, int stagger, int interval)
            => IsThrottled(lastReason) && lastDecidedFrame == frame - 1
                && !IsTurn(frame, stagger, lastGameHidden ? interval * GameHiddenIntervalFactor : interval);

        /// <summary>
        /// このフレームに体の後処理を飛ばしたなら、その体の Magica Cloth のコールバックも飛ばすとして true を返す。
        /// lastDecidedFrame は lastReason を判定したフレームで、このフレームに判定していない体は実行する
        /// </summary>
        public static bool SkipsMagicaCallbacks(BodyUpdateReason lastReason, int lastDecidedFrame, int frame)
            => lastReason == BodyUpdateReason.Skip && lastDecidedFrame == frame;

        /// <summary>間引きの対象（順番が来れば実行、来なければ飛ばす体）なら true</summary>
        public static bool IsThrottled(BodyUpdateReason reason)
            => reason == BodyUpdateReason.Turn || reason == BodyUpdateReason.Skip;

        private static bool IsTurn(int frame, int stagger, int interval)
        {
            // int のまま足す形は採らない。フレーム番号とずらしの和があふれると、順番の間隔が崩れる
            return ((long)frame + stagger) % interval == 0;
        }
    }
}
