# CRC3D3.PerfTweaks

CRC 3D 3 の描画とメインスレッドを軽くする BepInEx プラグインです。見た目はできるだけ変えずに、見えていない物の処理を減らします。

## 導入と使い方

導入方法・使い方・設定は、ドキュメントサイトにまとめています。

- [PerfTweaks のページ](https://kidonaru.github.io/CRC3D3.Docs/plugins/perf-tweaks)
- [BepInEx の導入](https://kidonaru.github.io/CRC3D3.Docs/guide/bepinex)（はじめて MOD を入れるときはここから）

## 規約

### MOD規約

※MODはKISSサポート対象外です。
※MODを利用するに当たり、問題が発生してもKISSは一切の責任を負いかねます。
※「カスタムメイド3D2」か「カスタムオーダーメイド3D2」か「CR EditSystem」（KCES以降を含む）か「カスタムロマンスシティ3D3」を購入されている方のみが利用できます。
※「カスタムメイド3D2」か「カスタムオーダーメイド3D2」か「CR EditSystem」（KCES以降を含む）か「カスタムロマンスシティ3D3」上で表示する目的以外の利用は禁止します。
※これらの事項は https://kisskiss.tv/kiss/diary.php?no=558 を優先します。

## 開発

- 取得: UI 基盤の [MTEUtils](https://github.com/kidonaru/COM3D2.MTEUtils) をサブモジュールにしているので、`git clone --recursive` で取るか、取った後に `git submodule update --init` を実行する。CRC 用に差し替えているファイルは `src/MTEUtilsCrc/README.md` を参照
- ビルド: `dotnet build -p:GameDir="D:\CRC 3D 3"`（ゲーム本体の DLL を参照するので、`GameDir` か環境変数 `GAME_DIR` が要る）
- テスト: `dotnet test tests/CRC3D3.PerfTweaks.Tests`
- 配備: `dotnet build -p:GameDir="D:\CRC 3D 3" -p:Deploy=true`（DLL・`assets\Shaders\*` を `BepInEx\plugins\CRC3D3.PerfTweaks\` へコピーする。ゲームの起動中は DLL がロックされていて失敗する）
- シェーダーのビルド: `powershell -File tools/build-shaders.ps1`。Unity 2022.3.62f2（ゲームと同じ版）をバッチモードで起動して、`unity/` の隠れた背景の判定に使う深度の縮小（`Hidden/CRC3D3/PerfTweaks/OcclusionDepth`）のシェーダーをバンドル `crcperftweaks` にし、`assets/Shaders/` へ置く。Unity の場所は環境変数 `UNITY2022_EXE` で変えられる

## リリース

ゲームフォルダは環境変数 `GAME_DIR` か、リポジトリ直下の `.env` に `GAME_DIR=D:\CRC 3D 3` と書いて渡す。

1. `bump-version.bat <major|minor|patch>` でバージョンを上げる。下の変更履歴に `TODO` の見出しが入るので、内容を書いてコミットし、push する
2. `release.bat` でテスト・Release ビルドを行い、`output\` に配布用 zip を作る（中身の確認用。公開時は deploy.bat が作り直す）。zip はゲームフォルダ直下へそのまま展開できる形（`BepInEx\plugins\CRC3D3.PerfTweaks\…`）になる
3. `deploy.bat -DryRun` で公開前チェックと Release Note を確かめ、`deploy.bat` で GitHub Releases に公開する

## 変更履歴

### 2026/12/19 v0.1.1
- カメラを見回している間は、隠れた背景の描画を早めに止めるようにしました
  - 隠れている間にカメラが合計10度以上回った背景は、隠れてから0.2秒で描画を止めます
- ゲームが隠したキャラのうち、自分の体だけを参照するIKを使っているキャラも、体の更新を間引くようになりました

### v0.1.0
- 初回リリース
