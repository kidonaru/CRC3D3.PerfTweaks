using System;
using HarmonyLib;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 水族館のゾーンがすべて隠れている間、魚の Animator を間引くゲームの処理（AquariumAnimatorLOD.Tick）を止める
    /// </summary>
    internal sealed class AquariumLodGateFeature : IDisposable
    {
        private static AquariumLodGateFeature s_active;

        private readonly Settings _settings;
        private Harmony _harmony;
        private Exception _prefixError;

        /// <summary>AquariumAnimatorLOD.Tick に prefix を当てる。パッチを当てられなければ、当てた分を外して例外を投げる</summary>
        public AquariumLodGateFeature(Settings settings)
        {
            _settings = settings;
            try
            {
                var tick = AccessTools.Method(typeof(AquariumAnimatorLOD), "Tick", Type.EmptyTypes);
                if (tick == null || tick.IsStatic || tick.ReturnType != typeof(void))
                    throw new MissingMethodException("AquariumAnimatorLOD.Tick() が見つかりません");
                _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".aquariumlod");
                _harmony.Patch(tick, prefix: new HarmonyMethod(typeof(AquariumLodGateFeature), nameof(TickPrefix)));
                s_active = this;
            }
            catch
            {
                // 途中まで作ったまま投げる形は採らない。呼び出し側は null を受け取るので、当てた prefix が残る
                Dispose();
                throw;
            }
        }

        /// <summary>毎フレーム Update から呼ぶ。prefix で例外が出ていれば例外を投げるので、呼び出し側は Dispose して機能を止めること</summary>
        public void Tick()
        {
            if (_prefixError != null)
                throw new InvalidOperationException("AquariumAnimatorLOD.Tick のパッチの中で例外が出ました", _prefixError);
        }

        /// <summary>prefix を外す。複数回呼び出してよい</summary>
        public void Dispose()
        {
            if (s_active == this)
                s_active = null;
            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }

        private static bool TickPrefix(AquariumAnimatorLOD __instance)
        {
            var self = s_active;
            if (self == null || self._prefixError != null || !self._settings.IsEnabled(self._settings.AquariumLodGateEnabled))
                return true;
            try
            {
                return !IsAquariumForcedOff(__instance);
            }
            catch (Exception e)
            {
                // 例外をゲームへ投げ返す形は採らない。BGGroupDistanceDriver.Update の残りが止まり、同じ例外が毎フレーム出る
                // prefix の中でパッチを外す形は採らない。実行中のメソッドのパッチを外すことになる
                self._prefixError = e;
                return true;
            }
        }

        /// <summary>同じ GameObject の BGGroupDistanceDriver が、全ゾーンを隠している（ForcedOffReason がある）なら true</summary>
        private static bool IsAquariumForcedOff(AquariumAnimatorLOD lod)
            => lod.TryGetComponent<BGGroupDistanceDriver>(out var driver) && driver.ForcedOffReason != null;
    }
}
