using System;
using System.Collections.Generic;
using Bg.OcclusionCulling;
using CrcMove;
using HarmonyLib;
using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 毎フレーム実行しなくてよい処理を減らす。NPC の頭と足の位置の受け渡し（NPCOcclusionTarget.ManagedUpdate）を 3 フレームに 1 回、
    /// キャラのライトボリュームの照明の更新（CharacterBakeryVolumeReceiver.LateUpdate）を 4 フレームに 1 回、
    /// ライトボリュームが動いたかの見回り（LightVolumeRegistry.PollMovedVolumes）を 8 フレームに 1 回にし、
    /// 隠れているキャラの CharacterOcclusionCutExcluder と、Update が空の MoveBGDoorCollider を Behaviour.enabled を下ろして止める
    /// </summary>
    internal sealed class UpkeepThrottleFeature : IDisposable
    {
        /// <summary>NPC の頭と足の位置を遮蔽の判定へ渡す間隔（フレーム）</summary>
        private const int NpcPoseInterval = 3;

        /// <summary>キャラのライトボリュームの照明を更新する間隔（フレーム）</summary>
        private const int LightVolumeInterval = 4;

        /// <summary>ライトボリュームが動いたか・設定が変わったかを見回る間隔（フレーム）</summary>
        private const int VolumePollInterval = 8;

        /// <summary>止める物を調べる周期（フレーム）。1 フレームに全体のこの数分の 1 ずつ調べる</summary>
        private const int GateSlices = 8;

        /// <summary>無効の間に、破棄された物の記録を捨てる間隔（フレーム）</summary>
        private const int StalePruneFrames = 256;

        private static readonly BehaviourGateTally Tally = new BehaviourGateTally();
        private static UpkeepThrottleFeature s_active;

        /// <summary>Tick を呼んだ回数。間引く処理の順番に使う</summary>
        private static int s_frame;

        /// <summary>設定が有効で、間引く処理を順番のフレームにだけ通す</summary>
        private static bool s_throttling;

        /// <summary>実機確認用。登録した CharacterOcclusionCutExcluder の数</summary>
        internal static int ExcluderCount;

        /// <summary>実機確認用。登録した MoveBGDoorCollider の数</summary>
        internal static int DoorCount;

        /// <summary>実機確認用。この機能が今止めている Behaviour の数（CharacterOcclusionCutExcluder と MoveBGDoorCollider の合計）</summary>
        internal static int DisabledCount => Tally.DisabledCount;

        private readonly Settings _settings;
        private readonly List<ExcluderEntry> _excluders = new List<ExcluderEntry>();
        private readonly List<BehaviourGate> _doors = new List<BehaviourGate>();
        private Harmony _harmony;
        private int _slice;

        /// <summary>
        /// NPCOcclusionTarget.ManagedUpdate・CharacterBakeryVolumeReceiver.LateUpdate・LightVolumeRegistry.PollMovedVolumes に prefix を、
        /// CharacterOcclusionCutExcluder.Awake と MoveBGDoorCollider.Setup に postfix を当てる。
        /// ゲームの仕組みを読めないかパッチを当てられなければ、当てた分を外して例外を投げる
        /// </summary>
        public UpkeepThrottleFeature(Settings settings)
        {
            _settings = settings;
            try
            {
                var npcPoseUpdate = DeclaredMethod.Find(typeof(NPCOcclusionTarget), "ManagedUpdate", typeof(GPUOnlyRenderer));
                var lightVolumeLateUpdate = DeclaredMethod.Find(typeof(CharacterBakeryVolumeReceiver), "LateUpdate");
                var volumePoll = AccessTools.DeclaredMethod(typeof(LightVolumeRegistry), "PollMovedVolumes", Type.EmptyTypes);
                if (volumePoll == null || !volumePoll.IsStatic || volumePoll.ReturnType != typeof(void))
                    throw new MissingMethodException("LightVolumeRegistry.PollMovedVolumes() が見つかりません");
                var excluderAwake = DeclaredMethod.Find(typeof(CharacterOcclusionCutExcluder), "Awake");
                var doorSetup = DeclaredMethod.Find(typeof(MoveBGDoorCollider), "Setup", typeof(MoveBGDoor), typeof(MoveBGDoor.DoorOrientation));
                _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".upkeepthrottle");
                _harmony.Patch(npcPoseUpdate, prefix: new HarmonyMethod(typeof(UpkeepThrottleFeature), nameof(NpcPoseUpdatePrefix)));
                _harmony.Patch(lightVolumeLateUpdate, prefix: new HarmonyMethod(typeof(UpkeepThrottleFeature), nameof(LightVolumeLateUpdatePrefix)));
                _harmony.Patch(volumePoll, prefix: new HarmonyMethod(typeof(UpkeepThrottleFeature), nameof(VolumePollPrefix)));
                _harmony.Patch(excluderAwake, postfix: new HarmonyMethod(typeof(UpkeepThrottleFeature), nameof(ExcluderAwakePostfix)));
                _harmony.Patch(doorSetup, postfix: new HarmonyMethod(typeof(UpkeepThrottleFeature), nameof(DoorSetupPostfix)));
                s_active = this;
            }
            catch
            {
                // 途中まで作ったまま投げる形は採らない。呼び出し側は null を受け取るので、当てたパッチが残る
                Dispose();
                throw;
            }
        }

        /// <summary>毎フレーム Update から呼ぶ。無効のときは、止めた物をすべて戻し、間引いていた処理を次のフレームから毎フレーム通す</summary>
        public void Tick()
        {
            s_frame++;
            s_throttling = _settings.IsEnabled(_settings.UpkeepThrottleEnabled);
            if (s_throttling)
            {
                _slice = (_slice + 1) % GateSlices;
                UpdateExcluders();
                UpdateDoors();
            }
            else if (DisabledCount > 0 || s_frame % StalePruneFrames == 0)
            {
                RestoreAll();
            }
            ExcluderCount = _excluders.Count;
            DoorCount = _doors.Count;
        }

        /// <summary>パッチを外し、止めた物をすべて戻して記録を捨てる。複数回呼び出してよい</summary>
        public void Dispose()
        {
            // prefix を外す前に間引きを止めない形は採らない。外しきれずに残った prefix が、進まなくなった順番を待って処理を止め続ける
            s_throttling = false;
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
                _excluders.Clear();
                _doors.Clear();
                ExcluderCount = 0;
                DoorCount = 0;
            }
        }

        /// <summary>CharacterOcclusionCutExcluder を 8 つおきに調べ、キャラが隠れている物を止め、それ以外の物を戻す</summary>
        private void UpdateExcluders()
        {
            for (var i = _slice; i < _excluders.Count; i += GateSlices)
            {
                var entry = _excluders[i];
                if (entry.Gate.Target == null)
                {
                    entry.Gate.Restore();
                    _excluders.RemoveAt(i);
                    continue;
                }
                if (entry.RenderGate == null && entry.Gate.Target.TryGetComponent<CharacterRenderGate>(out var renderGate))
                    entry.RenderGate = renderGate;
                if (entry.RenderGate != null && entry.RenderGate.IsHiddenApplied)
                    entry.Gate.Disable();
                else
                    entry.Gate.Restore();
            }
        }

        /// <summary>MoveBGDoorCollider を 8 つおきに止め、破棄された物の記録を捨てる</summary>
        private void UpdateDoors()
        {
            for (var i = _slice; i < _doors.Count; i += GateSlices)
            {
                var door = _doors[i];
                if (door.Target == null)
                {
                    door.Restore();
                    _doors.RemoveAt(i);
                }
                else
                {
                    door.Disable();
                }
            }
        }

        /// <summary>止めた物をすべて戻し、破棄された物の記録を捨てる</summary>
        private void RestoreAll()
        {
            for (var i = _excluders.Count - 1; i >= 0; i--)
            {
                var gate = _excluders[i].Gate;
                gate.Restore();
                if (gate.Target == null)
                    _excluders.RemoveAt(i);
            }
            for (var i = _doors.Count - 1; i >= 0; i--)
            {
                var door = _doors[i];
                door.Restore();
                if (door.Target == null)
                    _doors.RemoveAt(i);
            }
        }

        private static bool NpcPoseUpdatePrefix(NPCOcclusionTarget __instance)
            => !s_throttling || FrameStagger.IsTurn(s_frame, __instance.GetInstanceID(), NpcPoseInterval);

        private static bool LightVolumeLateUpdatePrefix(CharacterBakeryVolumeReceiver __instance)
            => !s_throttling || FrameStagger.IsTurn(s_frame, __instance.GetInstanceID(), LightVolumeInterval);

        // 体ごとの順番で通す形は採らない。見回りはそのフレームで最初に照明を更新する体が 1 回だけ全ボリュームを調べるので、体ごとにずらすと毎フレーム走る
        private static bool VolumePollPrefix()
            => !s_throttling || s_frame % VolumePollInterval == 0;

        private static void ExcluderAwakePostfix(CharacterOcclusionCutExcluder __instance)
            => s_active?._excluders.Add(new ExcluderEntry(new BehaviourGate(__instance, Tally)));

        private static void DoorSetupPostfix(MoveBGDoorCollider __instance)
            => s_active?._doors.Add(new BehaviourGate(__instance, Tally));

        /// <summary>CharacterOcclusionCutExcluder 1 つと、同じ GameObject の CharacterRenderGate</summary>
        private sealed class ExcluderEntry
        {
            public readonly BehaviourGate Gate;

            /// <summary>まだ見つけていなければ null</summary>
            public CharacterRenderGate RenderGate;

            public ExcluderEntry(BehaviourGate gate)
            {
                Gate = gate;
            }
        }
    }
}
