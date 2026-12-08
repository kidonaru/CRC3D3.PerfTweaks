using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// ゲーム側の背景の表示の決まりを読む。BgRenderGate が背景のレンダラーに書く forceRenderingOff の値（「ゲームの値」）と、
    /// OcclusionCullingMgr の背景のルート・収集の完了をリフレクションで読み、BgRenderGate.ApplyHidden に Postfix を当てる。
    /// 背景のレンダラーの forceRenderingOff を書く機能が共有し、Plugin が持つ
    /// </summary>
    internal sealed class GameGateState : IDisposable
    {
        private static GameGateState s_active;

        private readonly IDictionary _slots;
        private readonly AccessTools.FieldRef<object, int> _hideCount;
        private readonly AccessTools.FieldRef<object, Renderer> _slotRenderer;
        private readonly AccessTools.FieldRef<OcclusionCullingMgr, bool> _collectCompleted;
        private readonly AccessTools.FieldRef<OcclusionCullingMgr, GameObject> _originalRoot;
        private Harmony _harmony;
        private Exception _postfixError;

        /// <summary>
        /// ゲームが背景のレンダラーの forceRenderingOff に false を書いた直後に呼ぶ。メインスレッドから呼ばれる。
        /// 例外を投げると、以後の ThrowIfFailed が例外を投げる
        /// </summary>
        public event Action<Renderer> GameWroteShown;

        private GameGateState(IDictionary slots, Type slotType)
        {
            _slots = slots;
            _hideCount = AccessTools.FieldRefAccess<int>(slotType, "hideCount");
            _slotRenderer = AccessTools.FieldRefAccess<Renderer>(slotType, "renderer");
            _collectCompleted = AccessTools.FieldRefAccess<OcclusionCullingMgr, bool>("m_collectCompleted");
            _originalRoot = AccessTools.FieldRefAccess<OcclusionCullingMgr, GameObject>("m_originalRoot");
        }

        /// <summary>
        /// ゲームの型を読み、Postfix を当てて返す。型や名前が変わって読めないか、パッチを当てられなければ、ログを 1 回出して null を返す
        /// </summary>
        public static GameGateState TryCreate()
        {
            GameGateState state = null;
            try
            {
                var slotsField = AccessTools.Field(typeof(BgRenderGate), "s_slots");
                if (slotsField == null || !slotsField.IsStatic)
                    throw new MissingFieldException("BgRenderGate.s_slots が見つかりません");
                var slotsType = slotsField.FieldType;
                if (!slotsType.IsGenericType || slotsType.GetGenericTypeDefinition() != typeof(Dictionary<,>)
                    || slotsType.GetGenericArguments()[0] != typeof(Renderer))
                    throw new MissingFieldException($"BgRenderGate.s_slots の型が想定と違います: {slotsType}");
                var slotType = slotsType.GetGenericArguments()[1];
                if (!(slotsField.GetValue(null) is IDictionary slots))
                    throw new MissingFieldException("BgRenderGate.s_slots が null です");

                var applyHidden = AccessTools.Method(typeof(BgRenderGate), "ApplyHidden");
                var parameters = applyHidden?.GetParameters();
                if (applyHidden == null || !applyHidden.IsStatic || parameters.Length != 1
                    || parameters[0].ParameterType != slotType || parameters[0].Name != "slot")
                    throw new MissingMethodException("BgRenderGate.ApplyHidden(Slot slot) が見つかりません");

                state = new GameGateState(slots, slotType);
                state.Patch(applyHidden);
                return state;
            }
            catch (Exception e)
            {
                state?.Dispose();
                Plugin.Log.LogError($"ゲームの背景の表示の仕組みを読めなかったため、背景の遮蔽カリングと、小さく映る小物を描かない機能を止めます: {e}");
                return null;
            }
        }

        /// <summary>
        /// 背景のルートを返す。背景が無ければ null。collectCompleted には、ゲームの遮蔽カリングの収集が終わっているかを返す
        /// </summary>
        public GameObject FindRoot(out bool collectCompleted)
        {
            var manager = OcclusionCullingMgr.Instance;
            if (manager == null)
            {
                collectCompleted = false;
                return null;
            }
            collectCompleted = _collectCompleted(manager);
            var root = _originalRoot(manager);
            // OcclusionCullingMgr の GameObject を常にルートとする形は採らない。ゲームの収集は m_originalRoot から辿るので、設定されていればそちらが背景の範囲
            return root != null ? root : manager.gameObject;
        }

        /// <summary>BgRenderGate がそのレンダラーを隠していれば true（hideCount &gt; 0）。スロットが無ければ false。renderer は破棄されていないこと</summary>
        public bool GameValue(Renderer renderer)
        {
            var slot = _slots[renderer];
            return slot != null && _hideCount(slot) > 0;
        }

        /// <summary>Postfix の中で出た例外があれば投げる</summary>
        public void ThrowIfFailed()
        {
            if (_postfixError != null)
                throw new InvalidOperationException("BgRenderGate.ApplyHidden の Postfix で例外が出ました", _postfixError);
        }

        /// <summary>Postfix を外す。複数回呼び出してよい</summary>
        public void Dispose()
        {
            if (s_active == this)
                s_active = null;
            GameWroteShown = null;
            if (_harmony == null)
                return;
            _harmony.UnpatchSelf();
            _harmony = null;
        }

        private void Patch(MethodBase applyHidden)
        {
            var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".bgrendergate");
            _harmony = harmony;
            harmony.Patch(applyHidden, postfix: new HarmonyMethod(typeof(GameGateState), nameof(ApplyHiddenPostfix)));
            s_active = this;
        }

        // 引数の型を BgRenderGate.Slot にする形は採らない。private の入れ子の型で、ゲームの更新で変わるとこのクラスの読み込みごと失敗する
        private static void ApplyHiddenPostfix(object slot)
        {
            var self = s_active;
            if (self == null || self._postfixError != null)
                return;
            try
            {
                if (self._hideCount(slot) > 0)
                    return;
                var renderer = self._slotRenderer(slot);
                if (renderer != null)
                    self.GameWroteShown?.Invoke(renderer);
            }
            catch (Exception e)
            {
                // 例外をゲームへ投げ返す形は採らない。背景の表示の切り替えが途中で止まる
                self._postfixError = e;
            }
        }
    }
}
