using BepInEx.Configuration;
using COM3D2.MotionTimelineEditor;

namespace CRC3D3.PerfTweaks
{
    internal sealed class Settings
    {
        public const string DefaultToggleKey = "Alt+O";
        public const float OcclusionMinDistanceDefault = 30f;
        public const float OcclusionMinDistanceMin = 10f;
        public const float OcclusionMinDistanceMax = 200f;
        public const float OcclusionHideDelayDefault = 1f;
        public const float OcclusionHideDelayMin = 0.2f;
        public const float OcclusionHideDelayMax = 5f;
        /// <summary>広場から見た 419m 先の屋内は影ごと消し、近くの物は影を残す距離</summary>
        public const float OcclusionShadowKeepDistanceDefault = 150f;
        public const float OcclusionShadowKeepDistanceMax = 700f;
        public const float BodyThrottleMinDistanceDefault = 30f;
        public const float BodyThrottleMinDistanceMax = 200f;
        public const int BodyThrottleIntervalDefault = 8;
        public const int BodyThrottleIntervalMin = 2;
        public const int BodyThrottleIntervalMax = 60;

        public readonly ConfigEntry<bool> MasterEnabled;
        public readonly ConfigEntry<string> ToggleKey;
        public readonly ConfigEntry<float> UIScale;
        public readonly ConfigEntry<int> WindowX;
        public readonly ConfigEntry<int> WindowY;
        public readonly ConfigEntry<int> WindowWidth;
        public readonly ConfigEntry<int> WindowHeight;
        public readonly ConfigEntry<bool> OcclusionEnabled;
        public readonly ConfigEntry<float> OcclusionMinDistance;
        public readonly ConfigEntry<float> OcclusionHideDelay;
        public readonly ConfigEntry<float> OcclusionShadowKeepDistance;
        public readonly ConfigEntry<bool> TinyPropCullingEnabled;
        public readonly ConfigEntry<bool> BodyThrottleEnabled;
        public readonly ConfigEntry<float> BodyThrottleMinDistance;
        public readonly ConfigEntry<int> BodyThrottleInterval;
        public readonly ConfigEntry<bool> AquariumLodGateEnabled;
        public readonly ConfigEntry<bool> EventIconGateEnabled;
        public readonly ConfigEntry<bool> UpkeepThrottleEnabled;

        private readonly ConfigFile _config;

        public Settings(ConfigFile config)
        {
            MasterEnabled = config.Bind("General", "MasterEnabled", true,
                "すべての機能をまとめて有効にします。無効にすると、各機能の設定を残したまま、すべてゲームの元の状態へ戻します。ウィンドウ下部のデバッグ用の項目には効きません。");
            ToggleKey = config.Bind("Window", "ToggleKey", DefaultToggleKey,
                "ウィンドウを開閉するキー。Ctrl・Shift・Alt と Unity の KeyCode 名を + でつなぎます（例: Alt+O、Ctrl+Shift+F5）。読めない値や修飾キーだけの値は既定のキーになります。");
            UIScale = config.Bind("Window", "UIScale", 1f,
                new ConfigDescription("ウィンドウの表示倍率。", new AcceptableValueRange<float>(GUIScale.MinScale, GUIScale.MaxScale)));
            WindowX = config.Bind("Window", "X", -1, "ウィンドウの位置（左）。負の値なら画面の右寄せで開きます。");
            WindowY = config.Bind("Window", "Y", -1, "ウィンドウの位置（上）。負の値なら画面の右寄せで開きます。");
            WindowWidth = config.Bind("Window", "Width", 345, "ウィンドウの幅。");
            WindowHeight = config.Bind("Window", "Height", 400, "ウィンドウの高さ。");
            OcclusionEnabled = config.Bind("Occlusion", "Enabled", true,
                "他の物に完全に隠れている背景を描かないようにして、描画を軽くします。");
            OcclusionMinDistance = config.Bind("Occlusion", "MinDistance", OcclusionMinDistanceDefault,
                new ConfigDescription("カメラからこの距離（m）より近い背景は、隠れていても描きます。",
                    new AcceptableValueRange<float>(OcclusionMinDistanceMin, OcclusionMinDistanceMax)));
            OcclusionHideDelay = config.Bind("Occlusion", "HideDelay", OcclusionHideDelayDefault,
                new ConfigDescription("隠れてからこの秒数たったら描くのをやめます。見えたらすぐに描き直します。",
                    new AcceptableValueRange<float>(OcclusionHideDelayMin, OcclusionHideDelayMax)));
            OcclusionShadowKeepDistance = config.Bind("Occlusion", "ShadowKeepDistance", OcclusionShadowKeepDistanceDefault,
                new ConfigDescription("隠した背景のうち、この距離（m）より近い物は影だけ残します。0 で隠した物の影はすべて消え、700 ですべて残ります。",
                    new AcceptableValueRange<float>(0f, OcclusionShadowKeepDistanceMax)));
            TinyPropCullingEnabled = config.Bind("TinyPropCulling", "Enabled", true,
                "アニメーションで動く背景の小物（遠くのカプセルトイのハンドルなど）のうち、画面に 2 ピクセルより小さく映る物を描かないようにして、描画とアニメーションを軽くします。");
            BodyThrottleEnabled = config.Bind("BodyThrottle", "Enabled", true,
                "描かれていない遠くのキャラの体の更新（表情・まばたき・口パク）と後処理（揺れ物の物理の前後の処理を含む）を、数フレームに 1 回へ間引いて、処理を軽くします。");
            BodyThrottleMinDistance = config.Bind("BodyThrottle", "MinDistance", BodyThrottleMinDistanceDefault,
                new ConfigDescription("カメラからこの距離（m）より近いキャラは間引きません。",
                    new AcceptableValueRange<float>(0f, BodyThrottleMinDistanceMax)));
            BodyThrottleInterval = config.Bind("BodyThrottle", "Interval", BodyThrottleIntervalDefault,
                new ConfigDescription("間引いたキャラの体の更新と後処理を、何フレームに 1 回実行するか。",
                    new AcceptableValueRange<int>(BodyThrottleIntervalMin, BodyThrottleIntervalMax)));
            AquariumLodGateEnabled = config.Bind("AquariumLodGate", "Enabled", true,
                "水族館の魚がすべて隠れている間（カメラが地上にあるときや、水族館が物陰に隠れているとき）、魚のアニメーションを間引くゲームの処理を止めて、処理を軽くします。");
            EventIconGateEnabled = config.Bind("EventIconGate", "Enabled", true,
                "画面に映っていないイベント地点の円とアイコンのアニメーションと、画面に映っていないかカメラから 50 m より遠い表示をカメラへ向ける処理を止め、画面に映っていない表示の描画の準備を省いて、処理を軽くします。");
            UpkeepThrottleEnabled = config.Bind("UpkeepThrottle", "Enabled", true,
                "毎フレーム実行しなくてよいキャラまわりの処理を減らして、処理を軽くします。NPC の頭と足の位置を遮蔽の判定へ渡す処理を 3 フレームに 1 回、キャラのライトボリュームの照明の更新を 4 フレームに 1 回、ライトボリュームが動いたかの見回りを 8 フレームに 1 回にし、隠れているキャラの切り抜き除外の印の付け直しと、何もしないドアの Update を止めます。");
            _config = config;
        }

        /// <summary>全体の有効と、機能ごとの有効がどちらも ON か</summary>
        public bool IsEnabled(ConfigEntry<bool> featureEnabled) => MasterEnabled.Value && featureEnabled.Value;

        /// <summary>
        /// ウィンドウの位置と大きさを、設定ファイルへ 1 回の書き出しで保存する
        /// </summary>
        public void SaveWindowPlacement(int x, int y, int width, int height)
        {
            var saveOnConfigSet = _config.SaveOnConfigSet;
            _config.SaveOnConfigSet = false;
            try
            {
                WindowX.Value = x;
                WindowY.Value = y;
                WindowWidth.Value = width;
                WindowHeight.Value = height;
            }
            finally
            {
                _config.SaveOnConfigSet = saveOnConfigSet;
            }
            _config.Save();
        }
    }
}
