using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;

namespace COM3D2.MotionTimelineEditor
{
    public static partial class MTEUtils
    {
        private static string _pluginName = null;
        public static string PluginName
        {
            get
            {
                if (_pluginName == null)
                {
                    var name = typeof(MTEUtils).Assembly.GetName().Name;
                    _pluginName = name.Replace("CRC3D3.", "").Replace(".Plugin", "");
                }
                return _pluginName;
            }
        }

        /// <summary>ログの種別</summary>
        public enum LogLevel
        {
            Info,
            Warning,
            Error,
            Exception,
        }

        /// <summary>
        /// ログの出力先。既定は何もしない。
        /// プラグイン本体が起動時に BepInEx のロガーへ差し替える。
        /// 単体テストへ直リンクしたときに BepInEx への依存を持ち込まないための口
        /// </summary>
        public static Action<LogLevel, string, Exception> logOutput = (level, message, e) => { };

        [Conditional("DEBUG")]
        public static void LogDebug(string format, params object[] args)
        {
            logOutput(LogLevel.Info, "[Debug] " + PluginName + ": " + string.Format(format, args), null);
        }

        public static void Log(string format, params object[] args)
        {
            logOutput(LogLevel.Info, PluginName + ": " + string.Format(format, args), null);
        }

        public static void LogWarning(string format, params object[] args)
        {
            logOutput(LogLevel.Warning, PluginName + ": " + string.Format(format, args), null);
        }

        public static void LogError(string format, params object[] args)
        {
            string message = PluginName + ": " + string.Format(format, args);
#if DEBUG
            message += "\n" + Environment.StackTrace;
#endif
            logOutput(LogLevel.Error, message, null);
        }

        public static void LogException(Exception e)
        {
            logOutput(LogLevel.Exception, e != null ? e.ToString() : "", e);
        }

        public static string CombinePaths(params string[] parts)
        {
            return parts.Aggregate(Path.Combine);
        }

        /// <summary>
        /// スクリーン座標系のマウス位置の取得処理。
        /// Input.mousePosition が変換済み座標を返す環境（RT への描画等）では
        /// プラグイン側で生座標を返す関数に差し替える
        /// </summary>
        public static Func<Vector3> mousePositionGetter = () => Input.mousePosition;

        public static Vector3 mousePosition => mousePositionGetter();

        /// <summary>マウス位置を GUI 座標系 (左上原点) で返す</summary>
        public static Vector2 rawGuiPosition => new Vector2(mousePosition.x, Screen.height - mousePosition.y);

        /// <summary>
        /// 指定ウィンドウ以外の IMGUI ウィンドウがその座標を覆っているかの判定フック。
        /// 既定は常に false (トラッカーを持たない環境では従来どおり自窓だけで判定する)
        /// </summary>
        public static Func<int, Vector2, bool> isOverOtherWindowChecker = (windowId, guiPos) => false;

        /// <summary>
        /// マウスカーソルが GUI 座標系のウィンドウ矩形上にあるか（OnGUI 外からも呼べる）。
        /// 描画中の要素に対する判定は GUIView.IsMouseOverRect を使うこと
        /// </summary>
        public static bool IsMouseOverWindowRect(Rect windowRect)
        {
            var mousePosition = MTEUtils.mousePosition;
            var guiY = Screen.height - mousePosition.y;
            return mousePosition.x > windowRect.x &&
                mousePosition.x < windowRect.x + windowRect.width &&
                guiY > windowRect.y &&
                guiY < windowRect.y + windowRect.height;
        }

        public static void ResetInputOnScroll(Rect windowRect)
        {
            if (IsMouseOverWindowRect(windowRect) && Input.GetAxis("Mouse ScrollWheel") != 0f)
            {
                Input.ResetInputAxes();
            }
        }

        public static List<T> GetEnumValues<T>() where T : Enum
        {
            return Enum.GetValues(typeof(T)).Cast<T>().ToList();
        }

    }
}