using COM3D2.MotionTimelineEditor;
using UnityEngine;

namespace CRC3D3.PerfTweaks
{
    /// <summary>
    /// 軽量化の機能ごとの有効・無効と設定を切り替え、今の効き具合を表示するウィンドウ
    /// </summary>
    internal sealed class MainWindow : DockableWindowBase
    {
        private const int WindowId = 815381;
        private const int MinContentWidth = 345;
        private const int MinContentHeight = 360;
        /// <summary>既定の位置で開いた FieldTweaks の窓（右端から 30、幅 345）の左に並べる</summary>
        private const int InitialRightMargin = 385;
        private const int InitialTop = 100;

        private const float RowHeight = 20f;
        private const float OcclusionLabelWidth = 90f;
        private const float OcclusionDistanceStep = 5f;
        private const float OcclusionHideDelayStep = 0.1f;
        private const float OcclusionShadowKeepDistanceStep = 10f;
        private const float BodyThrottleLabelWidth = 90f;
        private const float BodyThrottleDistanceStep = 5f;
        private const float BodyThrottleIntervalStep = 1f;
        private const int FooterRows = 1;
        private const float FooterLineHeight = 1f;
        private const float SectionSpace = 6f;
        private const float HeaderSpace = 5f;
        private static readonly Color SectionColor = Color.white;
        private static GUIStyle _sectionStyle;

        private readonly Plugin _plugin;
        private readonly Settings _settings;
        private readonly GUIView _rootView = new GUIView();
        private readonly GUIView _contentView = new GUIView();
        private RectInt? _unsavedPlacement;

        public MainWindow(Plugin plugin, Settings settings)
        {
            _plugin = plugin;
            _settings = settings;
        }

        protected override int windowId => WindowId;
        protected override string windowTitle => "PerfTweaks " + MyPluginInfo.PLUGIN_VERSION;
        // 倍率に関係なく同じ値にする形は採らない。窓の中身は倍率で割った大きさで描かれるので、倍率を上げるとボタンが窓からはみ出す
        protected override int minWidth => Mathf.CeilToInt(MinContentWidth * GUIScale.scale);
        protected override int minHeight => Mathf.CeilToInt(MinContentHeight * GUIScale.scale);

        public override void Init()
        {
            base.Init();
            InitView();
        }

        public override void Update()
        {
            base.Update();
            // リサイズのときの下限だけに任せる形は採らない。設定で倍率を上げたときに、窓が下限より小さいまま残る
            var rect = windowRect;
            if (rect.width < minWidth || rect.height < minHeight)
            {
                rect.width = Mathf.Max(rect.width, minWidth);
                rect.height = Mathf.Max(rect.height, minHeight);
                // 左上を動かさずに広げる形は採らない。画面の右寄せで開いた窓が、広がった分だけ画面の外へ出る
                rect.x = Mathf.Max(Mathf.Min(rect.x, Screen.width - rect.width), 0f);
                rect.y = Mathf.Max(Mathf.Min(rect.y, Screen.height - rect.height), 0f);
                windowRect = rect;
            }
            if (!Input.GetMouseButton(0))
                SavePlacement();
        }

        public override void OnLoad()
        {
            isShowWnd = true;
            base.OnLoad();
        }

        public override void OnScreenSizeChanged()
        {
            // 位置だけを画面内へ寄せる形は採らない。画面が窓より小さくなったときに、窓の端が画面の外に残る
            var rect = windowRect;
            rect.width = Mathf.Max(Mathf.Min(rect.width, Screen.width), minWidth);
            rect.height = Mathf.Max(Mathf.Min(rect.height, Screen.height), minHeight);
            windowRect = rect;

            base.OnScreenSizeChanged();
        }

        public override void Close()
        {
            base.Close();
            SavePlacement();

            // 無条件に false を入れる形は採らない。プラグインが閉じる途中でここへ来たときに、閉じる処理へもう一度入る
            if (_plugin.IsWindowShown)
                _plugin.IsWindowShown = false;
        }

        protected override void LoadPlacement(out int x, out int y, out int width, out int height)
        {
            width = Mathf.Min(_settings.WindowWidth.Value, Screen.width);
            height = Mathf.Min(_settings.WindowHeight.Value, Screen.height);
            x = _settings.WindowX.Value;
            y = _settings.WindowY.Value;

            // 基底に任せて中央へ出す形は採らない。開いた直後に、見たい景色がウィンドウで隠れる
            if (x < 0 || y < 0)
            {
                x = Mathf.Max(Screen.width - width - InitialRightMargin, 0);
                y = InitialTop;
            }
        }

        protected override void StorePlacement(int x, int y, int width, int height)
        {
            // ここで設定へ書く形は採らない。ドラッグ中は毎フレーム呼ばれ、そのたびに設定ファイルを書き出すことになる
            _unsavedPlacement = new RectInt(x, y, width, height);
        }

        protected override void OnSizeChanged(int width, int height)
        {
            InitView();
        }

        protected override void DrawContent()
        {
            _rootView.ResetLayout();
            var view = _contentView;
            view.ResetLayout();

            var masterEnabled = _settings.MasterEnabled.Value;
            view.DrawToggle("有効", masterEnabled, -1, RowHeight,
                value => _settings.MasterEnabled.Value = value,
                "すべての機能をまとめて ON/OFF します。各機能の設定は残ります。下部のデバッグ用の項目には効きません");
            view.DrawHorizontalLine(Color.gray);
            view.AddSpace(HeaderSpace);

            // 中身ごとにスクロールさせない形（窓の高さに収める形）は採らない。窓を小さくしたときに下の行が押せなくなる
            var footerHeight = FooterLineHeight + view.margin + (RowHeight + view.margin) * FooterRows;
            var scrollHeight = view.viewRect.height - view.currentPos.y - view.padding.y * 2 - footerHeight;
            view.BeginScrollView(-1, scrollHeight, GUIView.AutoScrollViewRect, false, true);
            view.forceDisabled = !masterEnabled;
            DrawFeatures(view);

            // 無効のまま次のフレームへ持ち越す形は採らない。スクロールバーまで操作できなくなる
            view.forceDisabled = false;
            view.SetEnabled(true);
            view.EndScrollView();

            // EndScrollView の後の位置から続けて描く形は採らない。ビューの原点が二重に足され、フッターが窓の下へはみ出す
            view.currentPos = new Vector2(0f, view.viewRect.height - view.padding.y * 2 - footerHeight);
            view.DrawHorizontalLine(Color.gray);
            DrawFrameRateDebug(view);
        }

        private void DrawFeatures(GUIView view)
        {
            DrawOcclusionSection(view);
            DrawSection(view, "小さく映る小物");
            view.DrawToggle("2 ピクセルより小さく映る小物を描かない", _settings.TinyPropCullingEnabled.Value, -1, RowHeight,
                value => _settings.TinyPropCullingEnabled.Value = value,
                "アニメーションで動く背景の小物（遠くのカプセルトイのハンドルなど）のうち、画面に 2 ピクセルより小さく映る物を描かないようにします");
            DrawBodyThrottleSection(view);
            DrawSection(view, "水族館");
            view.DrawToggle("隠れた魚のアニメーション制御を止める", _settings.AquariumLodGateEnabled.Value, -1, RowHeight,
                value => _settings.AquariumLodGateEnabled.Value = value,
                "水族館の魚がすべて隠れている間（カメラが地上にあるときや、水族館が物陰に隠れているとき）、魚のアニメーションを間引くゲームの処理を止めます");
            DrawSection(view, "イベント地点の目印");
            view.DrawToggle("見えていない目印の更新を止める", _settings.EventIconGateEnabled.Value, -1, RowHeight,
                value => _settings.EventIconGateEnabled.Value = value,
                "画面に映っていないイベント地点の円とアイコンのアニメーションと、画面に映っていないかカメラから 50 m より遠い表示をカメラへ向ける処理を止め、画面に映っていない表示の描画の準備を省きます");
            DrawSection(view, "キャラまわりの処理");
            view.DrawToggle("毎フレームでなくてよい処理を減らす", _settings.UpkeepThrottleEnabled.Value, -1, RowHeight,
                value => _settings.UpkeepThrottleEnabled.Value = value,
                "NPC の頭と足の位置を遮蔽の判定へ渡す処理を 3 フレームに 1 回、キャラのライトボリュームの照明の更新を 4 フレームに 1 回、ライトボリュームが動いたかの見回りを 8 フレームに 1 回にし、隠れているキャラの切り抜き除外の印の付け直しと、何もしないドアの Update を止めます");
        }

        private void DrawOcclusionSection(GUIView view)
        {
            DrawSection(view, "隠れた背景");
            view.DrawToggle("隠れた背景を描かない", _settings.OcclusionEnabled.Value, -1, RowHeight,
                value => _settings.OcclusionEnabled.Value = value);
            view.SetEnabled(_settings.OcclusionEnabled.Value);
            view.DrawSliderValue(new GUIView.SliderOption
            {
                label = "描き続ける距離",
                labelWidth = OcclusionLabelWidth,
                width = -1,
                fieldType = FloatFieldType.Int,
                min = Settings.OcclusionMinDistanceMin,
                max = Settings.OcclusionMinDistanceMax,
                snapStep = OcclusionDistanceStep,
                defaultValue = Settings.OcclusionMinDistanceDefault,
                value = _settings.OcclusionMinDistance.Value,
                onChanged = value => _settings.OcclusionMinDistance.Value = value,
                tooltip = "カメラからこの距離（m）より近い背景は、隠れていても描きます",
            });
            view.DrawSliderValue(new GUIView.SliderOption
            {
                label = "隠すまでの秒数",
                labelWidth = OcclusionLabelWidth,
                width = -1,
                fieldType = FloatFieldType.F3,
                min = Settings.OcclusionHideDelayMin,
                max = Settings.OcclusionHideDelayMax,
                snapStep = OcclusionHideDelayStep,
                defaultValue = Settings.OcclusionHideDelayDefault,
                value = _settings.OcclusionHideDelay.Value,
                onChanged = value => _settings.OcclusionHideDelay.Value = value,
                tooltip = "隠れてからこの秒数たったら描くのをやめます。見えたらすぐに描き直します",
            });
            view.DrawSliderValue(new GUIView.SliderOption
            {
                label = "影を残す距離",
                labelWidth = OcclusionLabelWidth,
                width = -1,
                fieldType = FloatFieldType.Int,
                min = 0f,
                max = Settings.OcclusionShadowKeepDistanceMax,
                snapStep = OcclusionShadowKeepDistanceStep,
                defaultValue = Settings.OcclusionShadowKeepDistanceDefault,
                value = _settings.OcclusionShadowKeepDistance.Value,
                onChanged = value => _settings.OcclusionShadowKeepDistance.Value = value,
                tooltip = "隠した背景のうち、この距離（m）より近い物は影だけ残します。0 で影もすべて消え、700 ですべて残ります",
            });
            // 件数を有効のときだけ出す形は採らない。無効にした直後に、隠した物が戻りきったかを確かめられない
            view.SetEnabled(true);
            view.DrawLabel($"候補 {OcclusionCullingFeature.CandidateCount} 件（{OcclusionCullingFeature.Status}）", -1, RowHeight);
            view.DrawLabel($"影を残して隠す {OcclusionCullingFeature.HiddenMainOnlyCount} 件 / 影ごと隠す {OcclusionCullingFeature.HiddenFullCount} 件",
                -1, RowHeight);
        }

        private void DrawBodyThrottleSection(GUIView view)
        {
            DrawSection(view, "見えていないキャラ");
            view.DrawToggle("見えていないキャラの更新を間引く", _settings.BodyThrottleEnabled.Value, -1, RowHeight,
                value => _settings.BodyThrottleEnabled.Value = value);
            view.SetEnabled(_settings.BodyThrottleEnabled.Value);
            view.DrawSliderValue(new GUIView.SliderOption
            {
                label = "間引かない距離",
                labelWidth = BodyThrottleLabelWidth,
                width = -1,
                fieldType = FloatFieldType.Int,
                min = 0f,
                max = Settings.BodyThrottleMinDistanceMax,
                snapStep = BodyThrottleDistanceStep,
                defaultValue = Settings.BodyThrottleMinDistanceDefault,
                value = _settings.BodyThrottleMinDistance.Value,
                onChanged = value => _settings.BodyThrottleMinDistance.Value = value,
                tooltip = "カメラからこの距離（m）より近いキャラは間引きません",
            });
            view.DrawSliderValue(new GUIView.SliderOption
            {
                label = "実行の間隔",
                labelWidth = BodyThrottleLabelWidth,
                width = -1,
                fieldType = FloatFieldType.Int,
                min = Settings.BodyThrottleIntervalMin,
                max = Settings.BodyThrottleIntervalMax,
                snapStep = BodyThrottleIntervalStep,
                defaultValue = Settings.BodyThrottleIntervalDefault,
                value = _settings.BodyThrottleInterval.Value,
                onChanged = value => _settings.BodyThrottleInterval.Value = Mathf.RoundToInt(value),
                tooltip = "間引いたキャラの体の更新と後処理を、何フレームに 1 回実行するか",
            });
            // 数を有効のときだけ出す形は採らない。無効にした直後に、間引きが止まったかを確かめられない
            view.SetEnabled(true);
            view.DrawLabel($"間引きの対象 {BodyThrottleFeature.ThrottledCount} 体 / 全 {BodyThrottleFeature.BodyCount} 体（{BodyThrottleFeature.Status}）",
                -1, RowHeight);
        }

        private static GUIStyle SectionStyle
        {
            get
            {
                if (_sectionStyle == null)
                    _sectionStyle = new GUIStyle(GUIView.gsLabel) { fontStyle = FontStyle.Bold };
                return _sectionStyle;
            }
        }

        private static void DrawSection(GUIView view, string title)
        {
            // 見出しの前で有効に戻さない形は採らない。直前の機能が無効のとき、次の機能のトグルまで押せなくなる
            view.SetEnabled(true);
            view.AddSpace(SectionSpace);
            view.DrawLabel(title, -1, RowHeight, SectionColor, SectionStyle);
            view.DrawHorizontalLine(SectionColor);
        }

        private static void DrawFrameRateDebug(GUIView view)
        {
            var config = GameMain.ConfigManager;
            if (config == null)
                return;

            // ゲームの設定の system.targetFrameRate へ書く形は採らない。上限なしがゲームの設定に保存され、次に起動しても 60 に戻らない
            view.DrawToggle("FPS の上限を外す", Application.targetFrameRate == -1, -1, RowHeight,
                value => Application.targetFrameRate = value ? -1 : config.system.targetFrameRate,
                "ゲームの上限（60 FPS）を外します。ゲームの設定で垂直同期が ON のときは、モニタのリフレッシュレートが上限として残ります。保存しないので、次に起動したときは元に戻ります");
        }

        private void InitView()
        {
            _rootView.Init(localWindowRect);
            _contentView.parent = _rootView;
            _contentView.Init(contentRect);
        }

        private void SavePlacement()
        {
            if (!_unsavedPlacement.HasValue)
                return;
            var placement = _unsavedPlacement.Value;
            _unsavedPlacement = null;
            _settings.SaveWindowPlacement(placement.x, placement.y, placement.width, placement.height);
        }
    }
}
