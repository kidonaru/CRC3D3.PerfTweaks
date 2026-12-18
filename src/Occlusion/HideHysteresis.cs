using System;

namespace CRC3D3.PerfTweaks
{
    /// <summary>候補 1 件の表示状態</summary>
    public enum HideState : byte
    {
        /// <summary>ゲームのとおりに描く</summary>
        Shown,
        /// <summary>メインの描画からは消し、影だけ落とす（shadowCastingMode = ShadowsOnly）</summary>
        HiddenMainOnly,
        /// <summary>影も含めて描かない（forceRenderingOff = true）</summary>
        HiddenFull,
    }

    /// <summary>shadowCastingMode に書く値</summary>
    public enum ShadowModeWrite : byte
    {
        /// <summary>書かない</summary>
        Keep,
        /// <summary>ShadowsOnly にする</summary>
        ShadowsOnly,
        /// <summary>控えた元の値に戻す</summary>
        Original,
    }

    /// <summary>forceRenderingOff に書く値</summary>
    public enum ForceOffWrite : byte
    {
        /// <summary>書かない</summary>
        Keep,
        /// <summary>true にする</summary>
        On,
        /// <summary>ゲームの値（BgRenderGate の hideCount &gt; 0）に戻す</summary>
        GameValue,
    }

    /// <summary>表示状態を移すときに、レンダラーの 2 つのプロパティへ書く値</summary>
    public readonly struct RendererWrites
    {
        public readonly ShadowModeWrite Shadow;
        public readonly ForceOffWrite ForceOff;

        public RendererWrites(ShadowModeWrite shadow, ForceOffWrite forceOff)
        {
            Shadow = shadow;
            ForceOff = forceOff;
        }

        public bool IsEmpty => Shadow == ShadowModeWrite.Keep && ForceOff == ForceOffWrite.Keep;
    }

    /// <summary>候補 1 件の、隠すまでの経過と適用済みの状態</summary>
    public struct HideRecord
    {
        /// <summary>直近の判定まで Occluded が続いているか</summary>
        public bool Occluding;

        /// <summary>Occluded が続き始めた時刻（秒）。Occluding が false のときは意味を持たない</summary>
        public float OccludedSince;
        public float RotationAtOcclusion;

        /// <summary>レンダラーへ書き込み済みの表示状態</summary>
        public HideState Applied;

        /// <summary>集めたときの shadowCastingMode が Off 以外か</summary>
        public bool CastsShadows;

        /// <summary>集めたときの shadowCastingMode の値。適用側だけが解釈する</summary>
        public int OriginalShadowMode;
    }

    /// <summary>隠すまでの遅延と、影を残す距離</summary>
    public readonly struct HideRule
    {
        public const float MinHideDelay = 0.2f;
        public readonly float TotalRotationDegrees;

        /// <summary>Occluded がこの秒数続いたら隠す</summary>
        public readonly float HideDelay;

        /// <summary>影を落とす物で、最も近い頂点がこの距離（m）未満なら影を残す</summary>
        public readonly float ShadowKeepDistance;

        public HideRule(float hideDelay, float shadowKeepDistance, float totalRotationDegrees = 0f)
        {
            TotalRotationDegrees = totalRotationDegrees;
            HideDelay = hideDelay;
            ShadowKeepDistance = shadowKeepDistance;
        }
    }

    /// <summary>
    /// 判定結果の続き方から候補の表示状態を決め、状態を移すときにレンダラーへ書く値を返す
    /// </summary>
    public static class HideHysteresis
    {
        private const float FastHideAngleDegrees = 10f;

        /// <summary>
        /// 今回の判定を経過に足した record を返し、target にこの時点で目指す表示状態を返す。Applied は変えない
        /// </summary>
        public static HideRecord Next(HideRecord record, OcclusionVerdict verdict, float nearestDepth, float now, in HideRule rule, out HideState target)
        {
            if (verdict != OcclusionVerdict.Occluded)
            {
                record.Occluding = false;
                target = HideState.Shown;
                return record;
            }
            if (!record.Occluding)
            {
                record.Occluding = true;
                record.OccludedSince = now;
                record.RotationAtOcclusion = rule.TotalRotationDegrees;
            }
            var rotated = rule.TotalRotationDegrees - record.RotationAtOcclusion >= FastHideAngleDegrees;
            var delay = rotated ? HideRule.MinHideDelay : rule.HideDelay;
            if (now - record.OccludedSince < delay)
            {
                target = HideState.Shown;
                return record;
            }
            target = record.CastsShadows && nearestDepth < rule.ShadowKeepDistance ? HideState.HiddenMainOnly : HideState.HiddenFull;
            return record;
        }

        /// <summary>from から to へ移すときに、レンダラーへ書く値を返す</summary>
        public static RendererWrites Transition(HideState from, HideState to) => (from, to) switch
        {
            (HideState.Shown, HideState.HiddenMainOnly) => new RendererWrites(ShadowModeWrite.ShadowsOnly, ForceOffWrite.Keep),
            (HideState.Shown, HideState.HiddenFull) => new RendererWrites(ShadowModeWrite.Keep, ForceOffWrite.On),
            (HideState.HiddenMainOnly, HideState.HiddenFull) => new RendererWrites(ShadowModeWrite.Original, ForceOffWrite.On),
            (HideState.HiddenFull, HideState.HiddenMainOnly) => new RendererWrites(ShadowModeWrite.ShadowsOnly, ForceOffWrite.GameValue),
            (HideState.HiddenMainOnly, HideState.Shown) => new RendererWrites(ShadowModeWrite.Original, ForceOffWrite.Keep),
            (HideState.HiddenFull, HideState.Shown) => new RendererWrites(ShadowModeWrite.Keep, ForceOffWrite.GameValue),
            _ when from == to => default,
            _ => throw new ArgumentOutOfRangeException(nameof(to), $"表示状態の遷移が不正です: {from} → {to}"),
        };
    }
}
