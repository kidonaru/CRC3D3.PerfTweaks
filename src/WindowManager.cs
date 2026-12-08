using COM3D2.MotionTimelineEditor;
using CrcMove;
using CrcMove.Controller;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// ウィンドウを動かし、表示中にゲーム側の入力がウィンドウの裏へ抜けないようにする。
    /// ウィンドウを閉じる（OnPluginDisable）と、自分が止めた入力を戻し、自分が外したカーソルのロックは移動モードが続いている場合に掛け直す
    /// </summary>
    internal sealed class WindowManager : WindowManagerBase
    {
        private readonly Settings _settings;
        private readonly MainWindow _mainWindow;

        private CameraMain _inputDisabledCamera;
        private EventSystem _disabledEventSystem;
        private bool _isCameraPressInProgress;
        private bool _isCameraDragFromOutside;
        private CameraMain _cursorUnlockedCamera;
        private bool _clickToRotateBeforeUnlock;

        public WindowManager(Settings settings, MainWindow mainWindow)
        {
            _settings = settings;
            _mainWindow = mainWindow;
        }

        public override void Init()
        {
            base.Init();
            // 倍率を最初の Update まで入れない形は採らない。窓は Init で最小の大きさを決めるので、倍率 1 の大きさで作られる
            GUIScale.scale = UIScaleClient.Resolve(_settings.UIScale.Value);
            AddWindow(_mainWindow);
        }

        public override void Update()
        {
            // 窓の Update の後に入れる形は採らない。窓は Update で倍率の変化を拾ってビューを組み直すので、同じフレームの描画に間に合わなくなる
            GUIScale.scale = UIScaleClient.Resolve(_settings.UIScale.Value);

            base.Update();
        }

        protected override void OnAfterUpdate()
        {
            UpdateInputBlock();
            UpdateFieldCursor(_mainWindow.isShowWnd);
        }

        protected override void OnBeforeCloseWindows()
        {
            RestoreInputBlock();
            UpdateFieldCursor(false);
        }

        public override void OnChangedSceneLevel(Scene scene, LoadSceneMode sceneMode)
        {
            RestoreInputBlock();

            base.OnChangedSceneLevel(scene, sceneMode);
        }

        /// <summary>
        /// フィールドの移動中はゲームがカーソルをロックして隠すので、ウィンドウの表示中だけ外して操作できるようにする。
        /// 外し方と掛け直し方は、ゲームの F1 キー（カーソルのロックの切り替え）と同じ
        /// </summary>
        private void UpdateFieldCursor(bool isWindowShown)
        {
            var isUnlockedByPlugin = _cursorUnlockedCamera != null;
            var action = FieldCursorRule.Decide(
                isWindowShown, Cursor.lockState == CursorLockMode.Locked, IsFieldMoveMode(), isUnlockedByPlugin);

            if (action == FieldCursorRule.Action.Unlock)
            {
                var mainCamera = GameMain.MainCamera;
                if (mainCamera == null)
                    return;
                // 外すたびに今の値を覚え直す形は採らない。表示中にゲームがロックし直して 2 回目に外すとき、自分が書いた true を元の値として覚えてしまう
                if (mainCamera != _cursorUnlockedCamera)
                {
                    if (isUnlockedByPlugin)
                        _cursorUnlockedCamera.clickToRotate = _clickToRotateBeforeUnlock;
                    _clickToRotateBeforeUnlock = mainCamera.clickToRotate;
                }
                Cursor.lockState = CursorLockMode.None;
                mainCamera.clickToRotate = true;
                _cursorUnlockedCamera = mainCamera;
                return;
            }

            if (isWindowShown)
                return;

            if (action == FieldCursorRule.Action.Relock)
                Cursor.lockState = CursorLockMode.Locked;
            // カーソルを掛け直すときだけ戻す形は採らない。表示中にゲームが移動を止めた場合に、書き換えたカメラの設定が残る
            if (isUnlockedByPlugin)
                _cursorUnlockedCamera.clickToRotate = _clickToRotateBeforeUnlock;
            _cursorUnlockedCamera = null;
        }

        private static bool IsFieldMoveMode()
        {
            var controller = PlayerMoveController.Instance;
            return controller != null
                && controller.playerInput != null
                && controller.playerInput.currentMode == PlayerInput.Mode.Move;
        }

        /// <summary>
        /// ウィンドウ上にカーソルがある間はゲーム側のマウス入力を止める。
        /// 止めないと右クリックや左ドラッグでカメラが動き、ウィンドウの裏に隠れたゲーム UI のボタンまで押される
        /// </summary>
        private void UpdateInputBlock()
        {
            var isMouseOverWindow = IsMouseOverAnyWindow();

            UpdateCameraDragFromOutside(isMouseOverWindow);

            // ゲーム UI の入力もドラッグ中は通す形は採らない。ウィンドウの上でボタンを離したときに、裏のゲーム UI が押される
            UpdateCameraControl(isMouseOverWindow && !_isCameraDragFromOutside);
            UpdateUIInput(isMouseOverWindow);
        }

        private bool IsMouseOverAnyWindow()
        {
            // メインのウィンドウだけを見る形は採らない。色の編集ウィンドウの上の操作でカメラが動き、裏のゲーム UI が押される
            foreach (var window in windows)
            {
                if (window.isShowWnd && MTEUtils.IsMouseOverWindowRect(window.windowRect))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// ウィンドウ外で押し始めたドラッグは、途中でカーソルがウィンドウ内へ入ってもカメラ操作を続けさせる。
        /// 判定は押下フレームのカーソル位置だけで行い、以降はボタンをすべて離すまで維持する
        /// </summary>
        private void UpdateCameraDragFromOutside(bool isMouseOverWindow)
        {
            if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2))
            {
                _isCameraPressInProgress = false;
                _isCameraDragFromOutside = false;
                return;
            }

            if (_isCameraPressInProgress)
                return;
            _isCameraPressInProgress = true;
            _isCameraDragFromOutside = !isMouseOverWindow;
        }

        private void UpdateCameraControl(bool shouldBlock)
        {
            if (!shouldBlock)
            {
                RestoreCameraControl();
                return;
            }

            var mainCamera = GameMain.MainCamera;
            if (mainCamera == _inputDisabledCamera)
            {
                // 一度止めたら放っておく形は採らない。ゲームが途中で有効に戻すと、ウィンドウの上の操作でカメラが動く
                if (mainCamera != null)
                    mainCamera.inputEnabled = false;
                return;
            }

            RestoreCameraControl();
            // すでに無効なカメラまで覚える形は採らない。ゲームが止めているものを、閉じるときに勝手に有効へ戻してしまう
            if (mainCamera != null && mainCamera.inputEnabled)
            {
                mainCamera.inputEnabled = false;
                _inputDisabledCamera = mainCamera;
            }
        }

        private void RestoreCameraControl()
        {
            // 今のメインカメラを有効にする形は採らない。表示中にカメラが入れ替わっていると、自分が止めていないカメラを有効にしてしまう
            if (_inputDisabledCamera != null)
                _inputDisabledCamera.inputEnabled = true;
            _inputDisabledCamera = null;
        }

        /// <summary>
        /// ゲーム UI（uGUI）のイベント処理を止める。EventSystem はゲーム本体も入力の遮断に使いうるので、自分が止めたものだけを戻す
        /// </summary>
        private void UpdateUIInput(bool shouldBlock)
        {
            if (!shouldBlock)
            {
                RestoreUIInput();
                return;
            }

            if (_disabledEventSystem != null)
                return;

            var eventSystem = EventSystem.current;
            if (eventSystem != null && eventSystem.enabled)
            {
                eventSystem.enabled = false;
                _disabledEventSystem = eventSystem;
            }
        }

        private void RestoreUIInput()
        {
            if (_disabledEventSystem != null)
                _disabledEventSystem.enabled = true;
            _disabledEventSystem = null;
        }

        private void RestoreInputBlock()
        {
            RestoreCameraControl();
            RestoreUIInput();
            _isCameraPressInProgress = false;
            _isCameraDragFromOutside = false;
        }
    }
}
