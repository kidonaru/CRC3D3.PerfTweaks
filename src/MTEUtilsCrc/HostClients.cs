using System;
using UnityEngine;

namespace COM3D2.MotionTimelineEditor
{
    /// <summary>SceneEditor のドッキングへの連携口。常に独立ウィンドウとして振る舞わせる</summary>
    public static class DockingClient
    {
        public static bool isAvailable => false;
        public static bool isConnectAvailable => false;
        public static bool isTabBarAvailable => false;
        public static bool isActivateTabAvailable => false;
        public static bool isActivateTabIndexAvailable => false;

        internal static Type FindHostType(string typeName) => null;

        /// <summary>登録できないので常に null を返す。以降のメソッドは null ハンドルを受けて何もしない</summary>
        public static object Register(
            int windowId, string title,
            Func<Rect> getRect, Action<Rect> setRect,
            Func<bool> isVisible, Action<bool> setTabVisible)
        {
            return null;
        }

        public static void Unregister(object handle) { }
        public static void NotifyHeaderMouseDown(object handle) { }
        public static void EnableConnect(object handle) { }
        public static void NotifyDragMouseDown(object handle) { }
        public static bool IsSnapDragging(object handle) => false;
        public static bool HasAdjacent(object handle) => false;
        public static bool IsConnected(object handle) => false;
        public static void ToggleConnect(object handle) { }
        public static Rect SnapResize(object handle, Rect rect, int edges) => rect;
        public static void EnableTabBar(object handle, Action<string[], int> onTabBarChanged) { }
        public static void EnableGuiScale(object handle, Func<float> getScale) { }
        public static void NotifyTabMouseDown(object handle, int tabIndex, float x, float y) { }
        public static void ActivateTab(object handle) { }
        public static float GetTabScrollX(object handle, float fallback) => fallback;
        public static void SetTabScrollX(object handle, float scrollX) { }
        public static void ActivateTabIndex(object handle, int tabIndex) { }
    }

    /// <summary>InputRemapper への連携口。mousePositionGetter を差し替えない</summary>
    public static class InputRemapperClient
    {
        public static void Update() { }
    }

    /// <summary>SceneEditor の自動編集モードへの連携口</summary>
    public static class AutoEditModeClient
    {
        public static bool isAvailable => false;
        public static void Enter(string layerName) { }
    }

    /// <summary>SceneEditor の編集状態への連携口。接続できないので購読者へ通知は届かない</summary>
    public static class EditorStateClient
    {
        public static bool isAvailable => false;
        public static bool isEditorEnabled => false;
        public static bool isLinkEnabled => false;
        public static void Subscribe(Action<bool> onChanged) { }
        public static void Unsubscribe(Action<bool> onChanged) { }
    }

    /// <summary>SceneEditor の履歴 (Undo/Redo) への連携口</summary>
    public static class HistoryClient
    {
        public static bool isAvailable => false;
        public static bool canBeforeEdit => false;
        public static bool canUndo => false;
        public static bool canRedo => false;

        public static void Register(
            string description, Action undo, Action redo, Func<bool> canApply = null) { }

        public static void BeforeEdit(
            string description, string targetKey,
            Func<string> capture, Action<string> apply, Func<bool> canApply = null) { }

        public static void Undo() { }
        public static void Redo() { }
        public static void Subscribe(Action onChanged) { }
        public static void Unsubscribe(Action onChanged) { }
    }

    /// <summary>MotionTimelineEditor のタイムラインレイヤーへの連携口</summary>
    public static class TimelineLayerGateClient
    {
        public const int StateNoTimeline = 0;
        public const int StateMaidNotFound = 1;
        public const int StateMissing = 2;
        public const int StateReady = 3;

        public static bool isAvailable => false;
        public static int GetState(string layerName) => StateNoTimeline;
        public static string GetNoticeText(string layerName) => "";
        public static string GetAddButtonText(string layerName) => "";
        public static void AddLayer(string layerName) { }
    }

    /// <summary>SceneEditor の UI 倍率への連携口。共有先が無いので常に自前の設定を使う</summary>
    public static class UIScaleClient
    {
        public const string FollowingHostEditableMessage =
            "SceneEditor の UI 倍率と共通です (変えると SceneEditor の設定も変わります)";
        public const string FollowingHostReadOnlyMessage =
            "SceneEditor の UI 倍率に従っています (SceneEditor の設定ウィンドウ「表示」タブで変更)";

        /// <summary>実際に使う倍率を決める。参照元と同じく、ホストの倍率が無ければ ownScale を GUIScale の許容範囲へ収めて返す</summary>
        public static float ResolveScale(float hostScale, float ownScale)
        {
            if (hostScale > 0f && !float.IsInfinity(hostScale))
            {
                return GUIScale.ClampScale(hostScale);
            }
            return GUIScale.ClampScale(ownScale);
        }

        public static float hostScale => 0f;
        public static bool isFollowingHost => false;

        public static bool IsScaleEditable(bool followingHost, bool canSetHostScale)
        {
            return !followingHost || canSetHostScale;
        }

        public static bool canSetHostScale => false;
        public static bool isScaleEditable => true;
        public static string followingHostMessage => FollowingHostReadOnlyMessage;
        public static bool TrySetHostScale(float scale) => false;
        public static float Resolve(float ownScale) => ResolveScale(0f, ownScale);
    }
}
