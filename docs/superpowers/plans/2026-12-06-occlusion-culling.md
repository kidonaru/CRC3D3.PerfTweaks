# 背景の遮蔽カリング 実装計画

## 何を変えるか

他の物に完全に隠れている背景を描かないようにする。判定はメインカメラの深度バッファで、背景のレンダラー 1 件ずつに行う。

広場の夜景（位置 `(0, 0, -132)`、カメラ pitch 352.5 / yaw 349）で 60FPS に届かない原因は、隠れた背景の描画だった。実機で次を確かめてある。

- 描画中の背景のうち 4,122 件（視錐台内の 77%）が完全に隠れている。最大は 419m 先の `crc_Amusement1F Variant`（クレーンゲーム 32 台 × 60 レンダラー、カプセルトイ 152 台 × 8 レンダラー）。
- 隠れた分を `forceRenderingOff` にすると、深度バッファはノイズ範囲で不変のまま、フレーム中央値が 19.5〜21.9ms から 16.7〜16.9ms（60FPS 上限）になる。
- どの `OccludeeGroup` にも属さない背景も 1,022 件隠れている（島の夜間街灯 467 基、CRC 棟のプール周りなど）。

### 採らなかった案

| 案 | 採らない理由 |
|---|---|
| ゲームの `OccludeeGroup` を細かく分ける（`OcclusionCullingMgr.StartMeshCollection` に Prefix） | グループ ID は上限 1000 個で、static のカウンタが背景を読み直すたびに増え続ける。街灯だけで 467 個要る。上限を超えたグループは常時表示になり、素のゲームより悪くなる |
| 距離や画面上の大きさで消す | 夜の街灯のように、遠くても見えている物が消える |
| 判定をメインスレッドで毎回行う | REPL の試作で 1 回 4〜5ms かかり、削った描画時間を使い切った |

## データの形

処理は「深度の写し → 判定 → 表示状態 → 適用」の一方向に流す。ワーカーは状態を持たない。状態はすべてメインスレッドが持つ。

| 名前 | 中身 | 書く側 |
|---|---|---|
| `DepthSnapshot` | `float[] farDepth`（セルごとの最も遠い線形深度、320×180）、幅と高さ、ビュー射影行列の 16 要素、near、`MinDistance`、矩形を広げるセル数、撮った時刻、カットの通し番号 | メインスレッド（読み戻しのコールバック）。ワーカーに渡した後は、ワーカーが返すまで誰も書かない |
| `CandidateTable` | 世代番号、`min[]` / `max[]`（ワールド AABB）。レンダラーの参照は持たない | メインスレッドが作り、作った後は書かない |
| `ClassifyResult` | 世代番号、カットの通し番号、撮った時刻、候補ごとの判定結果 `byte[]` と最も近い頂点の深度 `float[]` | ワーカーが書き、メインスレッドに渡した後は書かない |
| `CandidateState[]` | 候補ごとの、隠れ始めた時刻、適用済みの状態（`Shown` / `HiddenMainOnly` / `HiddenFull`）、元の `shadowCastingMode`、レンダラーの参照 | メインスレッドだけ |

受け渡しの決まりは次のとおり。

- `DepthSnapshot` と `ClassifyResult` のバッファは、それぞれ 2 組を使い回す。割り当ては起動時と世代が進んだときだけ。
- ワーカーが処理中に次の読み戻しが届いたら、その読み戻しは捨てる。待ち行列は作らない。
- メインスレッドは、世代番号とカットの通し番号がどちらも現在の値と一致する `ClassifyResult` だけを使う。
- ワーカーは Unity の API を呼ばない。設定値と時刻は `DepthSnapshot` の値を使う。

## 判定の規則

`BoxOcclusionTest.Classify`（純粋関数、UnityEngine の型を使わない）は AABB の 8 頂点を `DepthSnapshot` の行列で射影して、次のどれかを返す。

| 結果 | 条件 | 扱い |
|---|---|---|
| `Near` | 頂点が near より手前にある、または最も近い頂点が `MinDistance` 未満 | 表示 |
| `OutsideView` | 画面の矩形と重ならない | 表示 |
| `Visible` | 矩形（上下左右に指定のセル数だけ広げる）のどこかのセルで `farDepth >= 最も近い頂点の深度 × 0.995 − 0.05` | 表示 |
| `Occluded` | 上のどれでもない | 隠す候補 |

矩形を広げるセル数は、前フレームからのカメラの移動が 2cm 未満なら 1、それ以上なら 3 にする。読み戻しの遅れの間に、手前の物の縁がずれる分を見込む。

`HideHysteresis.Next`（純粋関数）は、候補 1 件の状態と判定結果から次の状態を返す。

- `Occluded` が `HideDelay` 秒続いたら隠す。`Occluded` 以外が 1 回でも出たら、その場で表示に戻す。
- 隠し方は距離で決める。影を落とす物で、かつ最も近い頂点が `ShadowKeepDistance` 未満なら `HiddenMainOnly`。それ以外は `HiddenFull`。

`CameraCutRule.IsCut`（純粋関数）は、前フレームからカメラが 3m 以上動くか 25° 以上回ったら true を返す。true のフレームに、メインスレッドは全件を表示に戻し、全件の隠れ始めた時刻を消し、カットの通し番号を進める。

### 状態ごとに書くプロパティ

| 遷移 | `shadowCastingMode` | `forceRenderingOff` |
|---|---|---|
| `Shown` → `HiddenMainOnly` | `ShadowsOnly` にする | 書かない |
| `Shown` → `HiddenFull` | 書かない | true にする |
| `HiddenMainOnly` → `HiddenFull` | 元の値に戻す | true にする |
| `HiddenFull` → `HiddenMainOnly` | `ShadowsOnly` にする | ゲームの値に戻す |
| `HiddenMainOnly` → `Shown` | 元の値に戻す | 書かない |
| `HiddenFull` → `Shown` | 書かない | ゲームの値に戻す |

「ゲームの値」は、`BgRenderGate` の static な `s_slots` にあるそのレンダラーの `hideCount > 0`。スロットが無ければ false。祖先のゲートの `IsHidden` は使わない。ゲートは後から作られ、集め直されるので、控えた祖先の一覧は古くなる。

## ゲーム側との取り決め

逆コンパイル済みソースの調査で、次が分かっている。実装者は C3 の最初に、同じ検索で変わりが無いことだけを確かめる。

- 背景の `forceRenderingOff` を書くのは `BgRenderGate.ApplyHidden` だけ。`hideCount` の真偽が変わったときだけ書く。
- `DistanceCullingHandler_Lod` は、LOD の帯のオブジェクト自身にゲートを付けて隠す。隠れている帯も `activeInHierarchy` かつ `enabled` なので候補に入る。「ゲームの値」に従えば、表示に戻すときに誤って出すことは無い。
- `ClawMachineNeighborDither` は、隣のクレーンゲームを一時的に `enabled = false` にする。`CrcRendering.FloorShadowRenderGate` は、カメラごとに `shadowCastingMode` と `enabled` を書き、描画が終わると戻す。対象は `FloorShadowActor` の配下で、`Update` の時点では元の値に戻っている。`FloorShadowActor` の配下は候補から外す。
- `OcclusionCullingMgr` の収集は、`enabled` で `ShadowsOnly` でない `MeshRenderer` をネイティブ側に登録する。こちらが `ShadowsOnly` にした物を収集されると、ゲームの遮蔽判定から漏れる。

このため、次を守る。

- `GameGateState`（新しいクラス）が、リフレクションで `BgRenderGate.s_slots` と `Slot.hideCount` を読む。型や名前が変わって読めないときは、ログを 1 回出して機能全体を止める。
- `BgRenderGate.ApplyHidden` に Harmony の Postfix を当てる。ゲームが false を書いたレンダラーをこちらが `HiddenFull` にしているなら、その場で true に書き直す。
- 背景のルート（`OcclusionCullingMgr.Instance` の GameObject）が現れてから、ゲームの収集が終わる（`m_collectCompleted` が true）までは、候補を集めず、何も隠さない。読めないときは機能全体を止める。
- `OcclusionMovingObject.BeginCollect` は呼ばない。ゲームが数フレームに分けて行う収集の途中で、参照の一覧を消してしまう。

## 構成

新しいファイルはすべて `src/Occlusion/` に置く。

| ファイル | 役割 |
|---|---|
| `BoxOcclusionTest.cs` | 判定。テスト対象 |
| `HideHysteresis.cs` | 遅延と隠し方の決定、上の遷移表。テスト対象 |
| `CameraCutRule.cs` | カット判定と、矩形を広げるセル数。テスト対象 |
| `CandidateCarryOver.cs` | 集め直しのときの状態の引き継ぎ（純粋関数）。テスト対象 |
| `OcclusionDepthPass.cs` | URP のパス。`ConfigureInput(Depth)`、`RenderPassEvent.BeforeRenderingTransparents`。`OcclusionDepth` シェーダーで `_CameraDepthTexture` を 320×180 の `RFloat` へ縮小し、`AsyncGPUReadback.Request` する |
| `OcclusionWorker.cs` | 常駐のワーカースレッド 1 本（背景スレッド）。状態を持たない |
| `CandidateCollector.cs` | 背景のルートから候補を集める |
| `GameGateState.cs` | 上の「ゲームの値」の読み取りと Postfix |
| `OcclusionApplier.cs` | メインスレッドでレンダラーへ適用する |
| `OcclusionCullingFeature.cs` | 上をつなぐ。`IDisposable`。`Plugin` から `Tick()` を毎フレーム呼ぶ |
| `unity/Assets/Shaders/OcclusionDepth.shader` | 出力 1 画素に対応する元画像のブロックを読み、最も遠い線形深度を返す |

既存ファイルの変更は `Plugin.cs`（生成・`Tick`・破棄）、`Settings.cs`、`MainWindow.cs`、`ShaderBundle.cs` の機能名、テストの `.csproj`（リンク 4 件）、`README.md` に限る。

### 深度の写し

- パスを積むのは `camera == Camera.main` のときだけ。鏡、肖像の撮影、サムネイルのカメラでは積まない。
- 元画像の大きさが 320×180 で割り切れないときは、ブロックの範囲を切り上げて隣と重ねる。読む画素が多い側に倒す。
- 要求は、前の読み戻しが終わっていて、ワーカーが空いているときだけ出す。

### 候補

- 対象は背景のルート配下の `MeshRenderer` で、`enabled`、`activeInHierarchy`、`OcclusionMovingObject.IsUnderMovingRoot` が false、ルートまでの祖先に `Animator` と `FloorShadowActor` が無い物。
- 元の `shadowCastingMode` が `ShadowsOnly` の物は外す。すでに管理しているレンダラーは、今の値ではなく `CandidateState` に控えた元の値で判定する。
- AABB は集めたときに 1 回だけ取る。前回の集め直しから AABB が変わった物は、動く物として以後の候補から外す。
- 集め直しは、ルートのインスタンスが変わったときと 15 秒ごと。周期で集め直すのは、昼夜で切り替わる物（`crc_Island_StreetLight_Night` など）を拾うため。
- 走査は Transform のスタックで自前に行い、1 フレーム 1ms の予算で分ける。`GetComponentsInChildren` は使わない。動くルートの判定結果は Transform ごとに控える。
- 集め終えたら世代を進める。`CandidateCarryOver` が、レンダラーの `GetInstanceID` を鍵に、隠れ始めた時刻・適用済みの状態・元の `shadowCastingMode` を新しい表へ移す。新しい表に無いレンダラーは表示に戻す。
- 候補になっていない物は、これまでどおり描かれる。

### 適用

- 状態が変わったレンダラーだけ書く。1 フレームの上限は 1,500 件。
- 書く前に、レンダラーが破棄されていないかを確かめる。
- 設定で無効にしたとき、`Dispose`、背景のルートが消えたときは、全件を表示に戻す。
- `Dispose` は、パスの購読を外し、Postfix を外し、全件を表示に戻し、ワーカーを止めて `Join` する。その後に届いた読み戻しのコールバックは何もしない。

### 設定

| キー | 既定 | 範囲 |
|---|---|---|
| `Occlusion.Enabled` | true | |
| `Occlusion.MinDistance` | 30 | 10〜200 m |
| `Occlusion.HideDelay` | 1.0 | 0.2〜5 秒 |
| `Occlusion.ShadowKeepDistance` | 150 | 0〜700 m |

`ShadowKeepDistance` の 150m は、広場から見た 419m 先の屋内を影ごと消し、近くの物は影を残すための値。URP の影の距離（700m）より遠くても影は落ちるので、0 にすれば隠した物の影はすべて消え、700 にすればすべて残る。

`MainWindow` に節を 1 つ足し、上の 4 項目と、候補数・隠している数（方式別）を表示する。

### 実機確認用の値

`OcclusionCullingFeature` に `internal static` で置く。

- 候補数、`HiddenMainOnly` と `HiddenFull` の数
- 読み戻しの遅れ（フレーム）、ワーカーの 1 回の時間
- `Tick` の直近 600 フレームの平均と最大
- 最新の `DepthSnapshot` の `farDepth`（読むだけ）
- 視錐台内で隠した状態から表示に戻った回数。そのうち「戻した時点で、矩形のセルの半分以上が見えていて、画面上 64px 以上」だった回数

## 進め方の確認（throughput checkpoint）

- **先に済ませること**: C1 の純粋関数とテスト。C2 以降はこれに依存する。
- **並行できる作業**: n/a。C2 と C3 は `OcclusionCullingFeature.cs` と `Plugin.cs` を共有する。
- **共有する可変状態**: 実機のゲームは 1 つだけ。配備と実機確認は親セッションだけが行う。実装者はゲームと `crc3d3-devbridge` に触らない。
- **最小の分割**: 実装者 1 人。コミットは下の 4 つ。

## コミット

順に積む。どれも前のコミットに依存する。

### C1 判定の純粋関数

- [ ] 編集: `src/Occlusion/BoxOcclusionTest.cs`、`HideHysteresis.cs`、`CameraCutRule.cs`、`CandidateCarryOver.cs`、テスト 4 ファイル、テストの `.csproj`
- [ ] 単体: 既存の件数 + 新規がすべて通る。少なくとも次を含む
  - 手前に壁がある箱は `Occluded`、壁の端から広げたセルの内側にはみ出す箱は `Visible`、near をまたぐ箱は `Near`、画面外は `OutsideView`、`MinDistance` 未満は `Near`
  - 遷移表の 6 行それぞれ
  - `HiddenMainOnly` のまま集め直しても、状態と元の `shadowCastingMode` が移る
  - 集め直しで消えたレンダラーは、表示に戻す一覧に入る
- [ ] 実機: n/a（まだ配線しない）
- [ ] 性能: n/a

### C2 深度の写し

- [ ] 編集: `OcclusionDepth.shader`、バンドルの再ビルド（`tools/build-shaders.ps1`）、`OcclusionDepthPass.cs`、`OcclusionCullingFeature.cs`（読み戻しまで）、`Plugin.cs`、`ShaderBundle.cs`
- [ ] 単体: 既存と C1 のテストが通る
- [ ] 実機: 広場の視点で、最新の `farDepth` を、REPL で全解像度の深度から作ったセルごとの最も遠い深度と比べる。比べる点は画面を 3×3 に分けた各領域の中央 9 点。合格は 9 点すべてで差 5% 以内（上下や左右が逆なら合わない）。空のセルの割合の差は 0.02 以内
- [ ] 性能: 読み戻しの遅れが平均 4 フレーム以下

### C3 判定と適用

- [ ] 編集: `OcclusionWorker.cs`、`CandidateCollector.cs`、`GameGateState.cs`、`OcclusionApplier.cs`、`OcclusionCullingFeature.cs`、`Settings.cs`、`MainWindow.cs`、`Plugin.cs`
- [ ] 先に確かめる: 「ゲーム側との取り決め」の書き手の一覧が今の逆コンパイル済みソース（`D:\CRC 3D 3\work\Assembly-CSharp\`、読むだけ）と合うこと
- [ ] 単体: 既存と C1 のテストが通る
- [ ] 実機（絵・深度）: 広場の視点で、有効と無効の深度バッファの差が、無効同士の差 + 0.1 ポイント以内
- [ ] 実機（絵・色）: 広場の夜と、太陽の低い夕方の視点で、有効と無効のスクリーンショットを比べる。合格は、差のある画素の割合が無効同士の差 + 0.2 ポイント以内。時刻を進められなければ、夕方は未確認として報告する
- [ ] 実機（復元）: 無効にした直後、ドローコールが有効にする前の ±2% に戻る。全候補で `forceRenderingOff` が `s_slots` の `hideCount > 0` と一致する。`shadowCastingMode` は全件が元の値
- [ ] 実機（集め直し）: 有効のまま 60 秒置く。ドローコールの最大と最小の差が 5% 以内（15 秒ごとに跳ねない）
- [ ] 実機（移動）: プレイヤーを 0.1 秒ごとに 1m ずつ 60m 動かす。続けて、その場でカメラを 6 秒で 1 周させる。合格は「戻した時点で、矩形のセルの半分以上が見えていて、画面上 64px 以上」が 0 件。表示に戻った回数の合計も報告する
- [ ] 性能: 親セッションが測る。指標はメインスレッドのフレーム時間の中央値で、有効と無効を 240 フレームずつ 6 往復で交互に測る。基準は無効時の 19.5〜21.9ms（実測済み）。不合格は次のどれか
  - 短縮が 2ms 未満
  - `Tick` の平均が 0.3ms 超、または最大が 1.5ms 超
  - 有効時のフレーム時間の p99 が、無効時の p99 より 2ms 以上長い
  - ドローコールが 7,000 を超える（無効時は 14,800 前後）

### C4 文書

- [ ] 編集: `README.md` の機能の説明と設定の表、分かっている制限
- [ ] 確認: README の設定名と既定値が `Settings.cs` と一致する

## 分かっている制限

- 判定はメインカメラだけで行う。`forceRenderingOff` はすべてのカメラに効くので、鏡やサブカメラからだけ見える物は、30m（`MinDistance`）より遠いと消えることがある。
- 物陰から出てくる物は、最大で「読み戻しの遅れ + ワーカー 1 回」（4〜6 フレーム）遅れて現れる。
- `HiddenFull` にした物は影も落とさない。ゲームの遮蔽カリングも同じ動きをする。

## まだ確かめていないこと

- 屋内の場面と、広場以外の場所での効果。
- ゲーム本体を更新したときの `BgRenderGate`、`OcclusionCullingMgr`、`OcclusionMovingObject` の互換性。読めないときは機能を止める作りにする。
- `Animator` で動く背景が広場にあるか。

## レビュー却下メモ

- 既定を `Enabled = false` にする — 方針の判断。公開するかどうかはリリースの時点でユーザーが決めるので、開発中は true のままにし、報告で未決事項として挙げる
- 毎フレーム全解像度の深度で「見えているのに隠している面積」を測る — 隠した物は深度に写らず、外接箱でしか見積もれない。代わりに、表示に戻した時点の「見えているセルの割合」で、正しく現れた物と誤って隠していた物を分ける
- 三人称カメラでプレイヤーの周りを回る試験 — フィールドは一人称（`CrcMove.FPSCamera`）。その場での 1 周に置き換えた
