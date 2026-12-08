using System;
using COM3D2.MotionTimelineEditor;
using CRC;
using HarmonyLib;
using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// ウィンドウを開閉するキー (既定 Alt+O) が押されている間、同じキーに割り当てられたゲームの操作を
    /// CRC.InputManager の GetKey / GetKeyDown / GetKeyUp で止める
    /// </summary>
    internal static class GameHotkeyGuard
    {
        private static readonly string[] PatchedMethods = { "GetKey", "GetKeyDown", "GetKeyUp" };

        private static Harmony _harmony;
        private static Func<KeyBind> _getToggleKey;
        private static bool _disabledAfterFailure;

        /// <summary>
        /// パッチを当てる。getToggleKey は今のキー設定を返す (設定の変更に追従するため毎回呼ぶ)。
        /// 2 回目以降は何もしない。メソッドが見つからなければ警告を出して、そのメソッドは素通しにする。
        /// パッチに失敗したら当てた分も外してエラーを出し、例外は投げない (遮断なしで動く)
        /// </summary>
        public static void Install(Func<KeyBind> getToggleKey)
        {
            if (_harmony != null)
                return;

            var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".hotkeyguard");
            try
            {
                _getToggleKey = getToggleKey;
                var prefix = new HarmonyMethod(typeof(GameHotkeyGuard), nameof(Prefix));
                foreach (var name in PatchedMethods)
                {
                    var method = AccessTools.Method(typeof(InputManager), name, new[] { typeof(VirtualKeyCode) });
                    if (method == null)
                    {
                        Plugin.Log.LogWarning($"キー入力の遮断: InputManager.{name} が見つかりません。ウィンドウを開閉するキーがゲームにも届くことがあります");
                        continue;
                    }
                    harmony.Patch(method, prefix: prefix);
                }
                _harmony = harmony;
            }
            catch (Exception e)
            {
                // 例外を Awake へ投げ返す形は採らない。Awake が途中で止まり、ほかの軽量化まで動かなくなる
                harmony.UnpatchSelf();
                _getToggleKey = null;
                Plugin.Log.LogError($"キー入力の遮断を初期化できなかったため、遮断なしで動かします: {e}");
            }
        }

        public static void Uninstall()
        {
            if (_harmony == null)
                return;
            _harmony.UnpatchSelf();
            _harmony = null;
            _getToggleKey = null;
        }

        private static bool Prefix(VirtualKeyCode virtualKeyCode, ref bool __result)
        {
            try
            {
                if (!IsReserved(virtualKeyCode))
                    return true;
                __result = false;
                return false;
            }
            catch (Exception e)
            {
                // 例外をゲームへ投げ返す形は採らない。ゲームの入力処理が毎フレーム止まる
                if (!_disabledAfterFailure)
                {
                    _disabledAfterFailure = true;
                    Plugin.Log.LogError($"キー入力の遮断: 判定に失敗しました。以後はゲームへ素通しします。{e}");
                }
                return true;
            }
        }

        private static bool IsReserved(VirtualKeyCode virtualKeyCode)
        {
            var bind = _getToggleKey?.Invoke();
            // 先に修飾キーを読む形は採らない。ゲームは毎フレーム全キーを問い合わせるので、無関係なキーでも Input を何度も読む
            if (_disabledAfterFailure || bind == null ||
                !InputManager.KeyCodeTable.TryGetValue(virtualKeyCode, out var gameKey) || gameKey != bind.keyCode)
                return false;

            var pressed = HotkeyInputRule.ToModifiers(
                Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl),
                Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
                Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt));
            var bindModifiers = HotkeyInputRule.ToModifiers(bind.ctrl, bind.shift, bind.alt);
            return HotkeyInputRule.IsReserved(bind.keyCode, bindModifiers, gameKey, pressed);
        }
    }
}
