using System;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using COM3D2.MotionTimelineEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CRC3D3.PerfTweaks
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        private const string TitleSceneName = "SceneTitle";
        private const string ShaderFolderName = "Shaders";
        private const string ShaderBundleName = "crcperftweaks";

        private sealed class GUIOption : GUIOptionBase
        {
            public override Color accentColor => Color.cyan;
        }

        internal static ManualLogSource Log;

        private Settings _settings;
        private ShaderBundle _shaderBundle;
        private GameGateState _bgRenderGate;
        private OcclusionCullingFeature _occlusionCulling;
        private TinyPropCullingFeature _tinyPropCulling;
        private BodyThrottleFeature _bodyThrottle;
        private AquariumLodGateFeature _aquariumLodGate;
        private EventIconGateFeature _eventIconGate;
        private UpkeepThrottleFeature _upkeepThrottle;
        private WindowManager _windowManager;
        private KeyBind _toggleKey;
        private bool _isWindowShown;

        internal bool IsWindowShown
        {
            get => _isWindowShown;
            set
            {
                if (_isWindowShown == value || _windowManager == null)
                    return;
                _isWindowShown = value;

                if (value)
                {
                    _windowManager.OnLoad();
                    _windowManager.OnPluginEnable();
                }
                else
                {
                    _windowManager.OnPluginDisable();
                }
            }
        }

        private void Awake()
        {
            Log = Logger;
            MTEUtils.logOutput = WriteMteLog;
            _settings = new Settings(Config);
            _toggleKey = ParseToggleKey(_settings.ToggleKey.Value);
            _settings.ToggleKey.SettingChanged += OnToggleKeyChanged;
            GameHotkeyGuard.Install(() => _toggleKey);
            SceneManager.sceneLoaded += OnSceneLoaded;
            _shaderBundle = ShaderBundle.Load(Path.Combine(Path.GetDirectoryName(Info.Location), ShaderFolderName, ShaderBundleName));
            _bgRenderGate = GameGateState.TryCreate();
            _occlusionCulling = CreateOcclusionCulling();
            _tinyPropCulling = CreateTinyPropCulling();
            _bodyThrottle = CreateBodyThrottle();
            _aquariumLodGate = CreateAquariumLodGate();
            _eventIconGate = CreateEventIconGate();
            _upkeepThrottle = CreateUpkeepThrottle();
            Log.LogInfo($"{MyPluginInfo.PLUGIN_NAME} {MyPluginInfo.PLUGIN_VERSION} を読み込みました");
        }

        private void Start()
        {
            try
            {
                GUIView.option = new GUIOption();
                var windowManager = new WindowManager(_settings, new MainWindow(this, _settings));
                windowManager.Init();
                _windowManager = windowManager;
            }
            catch (Exception e)
            {
                // 例外をそのまま投げる形は採らない。ウィンドウを作れなくても、軽量化は動かせる
                Log.LogError($"ウィンドウを初期化できなかったため、ウィンドウなしで動かします: {e}");
            }
        }

        private void Update()
        {
            try
            {
                _occlusionCulling?.Tick();
            }
            catch (Exception e)
            {
                Log.LogError($"背景の遮蔽カリングで例外が出たため、遮蔽カリングを止めます: {e}");
                DisposeOcclusionCulling();
            }

            try
            {
                _tinyPropCulling?.Tick();
            }
            catch (Exception e)
            {
                Log.LogError($"小さく映る小物を描かない機能で例外が出たため、この機能を止めます: {e}");
                DisposeTinyPropCulling();
            }

            try
            {
                _bodyThrottle?.Tick();
            }
            catch (Exception e)
            {
                Log.LogError($"見えていないキャラの更新の間引きで例外が出たため、間引きを止めます: {e}");
                DisposeBodyThrottle();
            }

            try
            {
                _aquariumLodGate?.Tick();
            }
            catch (Exception e)
            {
                Log.LogError($"隠れた水族館の魚のアニメーション制御を止める機能で例外が出たため、この機能を止めます: {e}");
                DisposeAquariumLodGate();
            }

            try
            {
                _eventIconGate?.Tick();
            }
            catch (Exception e)
            {
                Log.LogError($"見えていないイベント地点の目印の更新を止める機能で例外が出たため、この機能を止めます: {e}");
                DisposeEventIconGate();
            }

            try
            {
                _upkeepThrottle?.Tick();
            }
            catch (Exception e)
            {
                Log.LogError($"毎フレームでなくてよい処理を減らす機能で例外が出たため、この機能を止めます: {e}");
                DisposeUpkeepThrottle();
            }

            try
            {
                if (_toggleKey.GetKeyDown())
                    IsWindowShown = !IsWindowShown;
                if (IsWindowShown)
                    _windowManager.Update();
            }
            catch (Exception e)
            {
                CloseWindowOnError(e);
            }
        }

        private void OnGUI()
        {
            if (!IsWindowShown)
                return;
            try
            {
                _windowManager.OnGUI();
            }
            catch (Exception e)
            {
                CloseWindowOnError(e);
            }
        }

        private void OnDestroy()
        {
            try
            {
                if (_settings != null)
                    _settings.ToggleKey.SettingChanged -= OnToggleKeyChanged;
            }
            catch (Exception e)
            {
                Log.LogError($"開閉キーの設定の購読を解除できませんでした: {e}");
            }
            try
            {
                GameHotkeyGuard.Uninstall();
            }
            catch (Exception e)
            {
                Log.LogError($"ゲームの入力の保護を解除できませんでした: {e}");
            }
            try
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }
            catch (Exception e)
            {
                Log.LogError($"シーン読み込みの購読を解除できませんでした: {e}");
            }
            try
            {
                IsWindowShown = false;
            }
            catch (Exception e)
            {
                Log.LogError($"ウィンドウを閉じられませんでした: {e}");
            }
            DisposeOcclusionCulling();
            DisposeTinyPropCulling();
            try
            {
                _bgRenderGate?.Dispose();
            }
            catch (Exception e)
            {
                Log.LogError($"ゲームの背景の表示の仕組みへのパッチを外せませんでした: {e}");
            }
            _bgRenderGate = null;
            DisposeBodyThrottle();
            DisposeAquariumLodGate();
            DisposeEventIconGate();
            DisposeUpkeepThrottle();
            try
            {
                _shaderBundle?.Dispose();
            }
            catch (Exception e)
            {
                Log.LogError($"シェーダーバンドルを解放できませんでした: {e}");
            }
            _shaderBundle = null;
        }

        private Shader FindShaderOrLog(string shaderName, string featureLabel)
        {
            var shader = _shaderBundle.Find(shaderName);
            if (_shaderBundle.IsLoaded && shader == null)
                Log.LogError($"{featureLabel}のシェーダー {shaderName} が無いか使えないため、{featureLabel}を止めます");
            return shader;
        }

        private OcclusionCullingFeature CreateOcclusionCulling()
        {
            try
            {
                return new OcclusionCullingFeature(_settings, _bgRenderGate, FindShaderOrLog(OcclusionCullingFeature.ShaderName, "背景の遮蔽カリング"));
            }
            catch (Exception e)
            {
                // 例外をそのまま投げる形は採らない。Awake が途中で止まり、ほかの軽量化まで動かなくなる
                Log.LogError($"背景の遮蔽カリングを初期化できなかったため、遮蔽カリングなしで動かします: {e}");
                return null;
            }
        }

        private TinyPropCullingFeature CreateTinyPropCulling()
        {
            if (_bgRenderGate == null)
                return null;
            try
            {
                return new TinyPropCullingFeature(_settings, _bgRenderGate);
            }
            catch (Exception e)
            {
                Log.LogError($"小さく映る小物を描かない機能を初期化できなかったため、この機能なしで動かします: {e}");
                return null;
            }
        }

        private BodyThrottleFeature CreateBodyThrottle()
        {
            try
            {
                return new BodyThrottleFeature(_settings);
            }
            catch (Exception e)
            {
                Log.LogError($"見えていないキャラの更新の間引きを初期化できなかったため、間引きなしで動かします: {e}");
                return null;
            }
        }

        private AquariumLodGateFeature CreateAquariumLodGate()
        {
            try
            {
                return new AquariumLodGateFeature(_settings);
            }
            catch (Exception e)
            {
                Log.LogError($"隠れた水族館の魚のアニメーション制御を止める機能を初期化できなかったため、この機能なしで動かします: {e}");
                return null;
            }
        }

        private EventIconGateFeature CreateEventIconGate()
        {
            try
            {
                return new EventIconGateFeature(_settings);
            }
            catch (Exception e)
            {
                Log.LogError($"見えていないイベント地点の目印の更新を止める機能を初期化できなかったため、この機能なしで動かします: {e}");
                return null;
            }
        }

        private UpkeepThrottleFeature CreateUpkeepThrottle()
        {
            try
            {
                return new UpkeepThrottleFeature(_settings);
            }
            catch (Exception e)
            {
                Log.LogError($"毎フレームでなくてよい処理を減らす機能を初期化できなかったため、この機能なしで動かします: {e}");
                return null;
            }
        }

        private void DisposeOcclusionCulling()
        {
            try
            {
                _occlusionCulling?.Dispose();
            }
            catch (Exception e)
            {
                Log.LogError($"背景の遮蔽カリングを解放できませんでした: {e}");
            }
            _occlusionCulling = null;
        }

        private void DisposeTinyPropCulling()
        {
            try
            {
                _tinyPropCulling?.Dispose();
            }
            catch (Exception e)
            {
                Log.LogError($"小さく映る小物を描かない機能を解放できませんでした: {e}");
            }
            _tinyPropCulling = null;
        }

        private void DisposeBodyThrottle()
        {
            try
            {
                _bodyThrottle?.Dispose();
            }
            catch (Exception e)
            {
                Log.LogError($"見えていないキャラの更新の間引きを解放できませんでした: {e}");
            }
            _bodyThrottle = null;
        }

        private void DisposeAquariumLodGate()
        {
            try
            {
                _aquariumLodGate?.Dispose();
            }
            catch (Exception e)
            {
                Log.LogError($"隠れた水族館の魚のアニメーション制御を止める機能を解放できませんでした: {e}");
            }
            _aquariumLodGate = null;
        }

        private void DisposeEventIconGate()
        {
            try
            {
                _eventIconGate?.Dispose();
            }
            catch (Exception e)
            {
                Log.LogError($"見えていないイベント地点の目印の更新を止める機能を解放できませんでした: {e}");
            }
            _eventIconGate = null;
        }

        private void DisposeUpkeepThrottle()
        {
            try
            {
                _upkeepThrottle?.Dispose();
            }
            catch (Exception e)
            {
                Log.LogError($"毎フレームでなくてよい処理を減らす機能を解放できませんでした: {e}");
            }
            _upkeepThrottle = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                if (scene.name == TitleSceneName)
                    IsWindowShown = false;
                _windowManager?.OnChangedSceneLevel(scene, mode);
            }
            catch (Exception e)
            {
                CloseWindowOnError(e);
            }
        }

        private void OnToggleKeyChanged(object sender, EventArgs e)
        {
            _toggleKey = ParseToggleKey(_settings.ToggleKey.Value);
        }

        private static KeyBind ParseToggleKey(string text)
        {
            var keyBind = new KeyBind(text ?? "");
            if (IsUsableToggleKeyCode(keyBind.keyCode))
                return keyBind;

            Log.LogWarning($"ウィンドウを開閉するキーの設定を読めないため、{Settings.DefaultToggleKey} を使います: \"{text}\"");
            return new KeyBind(Settings.DefaultToggleKey);
        }

        private static bool IsUsableToggleKeyCode(KeyCode keyCode)
        {
            switch (keyCode)
            {
                // 修飾キーだけの指定は通さない。KeyBind は、通常キーが無いと押している間ずっと「押された」と答え、修飾キーを通常キーにすると自分自身の修飾の判定に弾かれて押せない
                case KeyCode.None:
                case KeyCode.LeftAlt:
                case KeyCode.RightAlt:
                case KeyCode.AltGr:
                case KeyCode.LeftControl:
                case KeyCode.RightControl:
                case KeyCode.LeftShift:
                case KeyCode.RightShift:
                case KeyCode.LeftCommand:
                case KeyCode.RightCommand:
                case KeyCode.LeftWindows:
                case KeyCode.RightWindows:
                    return false;
                default:
                    return Enum.IsDefined(typeof(KeyCode), keyCode);
            }
        }

        private void CloseWindowOnError(Exception error)
        {
            Log.LogError($"ウィンドウの処理で例外が出たため、ウィンドウを閉じます: {error}");
            try
            {
                // 開いたままにする形は採らない。同じ例外が毎フレーム出続け、止めたゲーム側の入力も戻らない
                IsWindowShown = false;
            }
            catch (Exception e)
            {
                Log.LogError(e);
            }
        }

        private static void WriteMteLog(MTEUtils.LogLevel level, string message, Exception e)
        {
            switch (level)
            {
                case MTEUtils.LogLevel.Exception:
                    Log.LogError(e);
                    break;
                case MTEUtils.LogLevel.Error:
                    Log.LogError(message);
                    break;
                case MTEUtils.LogLevel.Warning:
                    Log.LogWarning(message);
                    break;
                default:
                    Log.LogInfo(message);
                    break;
            }
        }
    }
}
