using COM3D2.MotionTimelineEditor;
using CrcMove;
using CrcMove.Controller;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace CRC3D3.PerfTweaks
{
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
            GUIScale.scale = UIScaleClient.Resolve(_settings.UIScale.Value);
            AddWindow(_mainWindow);
        }

        public override void Update()
        {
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

        private void UpdateInputBlock()
        {
            var isMouseOverWindow = IsMouseOverAnyWindow();

            UpdateCameraDragFromOutside(isMouseOverWindow);

            UpdateCameraControl(isMouseOverWindow && !_isCameraDragFromOutside);
            UpdateUIInput(isMouseOverWindow);
        }

        private bool IsMouseOverAnyWindow()
        {
            foreach (var window in windows)
            {
                if (window.isShowWnd && MTEUtils.IsMouseOverWindowRect(window.windowRect))
                    return true;
            }
            return false;
        }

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
                if (mainCamera != null)
                    mainCamera.inputEnabled = false;
                return;
            }

            RestoreCameraControl();
            if (mainCamera != null && mainCamera.inputEnabled)
            {
                mainCamera.inputEnabled = false;
                _inputDisabledCamera = mainCamera;
            }
        }

        private void RestoreCameraControl()
        {
            if (_inputDisabledCamera != null)
                _inputDisabledCamera.inputEnabled = true;
            _inputDisabledCamera = null;
        }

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
