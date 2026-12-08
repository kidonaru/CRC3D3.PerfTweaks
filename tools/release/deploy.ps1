<#
.SYNOPSIS
    リリース用 zip を作成して GitHub Releases に公開する。deploy.bat から呼ばれる。

.DESCRIPTION
    以下を順に実行する。
      - 公開前チェック (作業ツリーが綺麗か / origin に push 済みか / タグが HEAD を指すか / 同じバージョンの Release が無いか)
      - README.md の変更履歴から Release Note を組み立てる
      - release.ps1 でテスト・ビルド・zip 作成
      - gh release create でアップロード
    -DryRun ではビルドとアップロードをせず、チェックの結果と Release Note を表示して終わる。
#>
param(
    # チェックと Release Note の表示だけ行い、ビルドとアップロードはしない。作業ツリーの汚れ等は警告にとどめる
    [switch]$DryRun
)

. (Join-Path $PSScriptRoot 'common.ps1')

$version = Get-PluginVersion
$tag = "v$version"
$zipName = Get-ReleaseZipName $version
$zipPath = Get-RepoPath "output\$zipName"

Write-Host "リリース対象: $tag"

# 公開してから間違いに気付くのを避けるため、ビルド前にまとめて検証する
$blockers = @()

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
    throw "gh コマンドが見つかりません。GitHub CLI をインストールしてください"
}
Invoke-Native 'gh' @('auth', 'status') 'gh の認証が済んでいません。gh auth login を実行してください' | Out-Null

# gh に公開先を選ばせる案は採らない。GH_REPO や gh repo set-default が origin と違うと、検証したのと別のリポジトリへ公開する
$originUrl = (Invoke-Native 'git' @('remote', 'get-url', 'origin') 'origin の URL の取得に失敗しました') -join ''
$repoMatch = [regex]::Match($originUrl, 'github\.com[:/]([^/]+)/([^/]+?)(?:\.git)?/?$')
if (-not $repoMatch.Success) {
    throw "origin が GitHub のリポジトリではありません: $originUrl"
}
$repo = "$($repoMatch.Groups[1].Value)/$($repoMatch.Groups[2].Value)"
Write-Host "公開先: $repo"

# サブモジュール内の未コミット変更も拾うため --ignore-submodules=none を付ける
$status = Invoke-Native 'git' @('status', '--porcelain', '--ignore-submodules=none') 'git status に失敗しました'
if ($status) {
    $blockers += "コミットされていない変更があります。コミットしてから実行してください`n$($status -join "`n")"
}

# 追跡参照が古いまま push 済みと判定しないよう、先に取り込む
Invoke-Native 'git' @('fetch', 'origin') 'git fetch origin に失敗しました' | Out-Null
$upstreamRef = Invoke-NativeRaw 'git' @('rev-parse', '--abbrev-ref', '--symbolic-full-name', '@{u}')
$upstreamName = $upstreamRef.Output -join ''
$upstream = Invoke-NativeRaw 'git' @('rev-list', '@{u}..HEAD')
if ($upstreamRef.ExitCode -ne 0 -or $upstream.ExitCode -ne 0) {
    $blockers += 'upstream が設定されていません。git push -u origin <branch> を実行してください'
}
elseif (-not $upstreamName.StartsWith('origin/')) {
    $blockers += "upstream が origin ではありません ($upstreamName)。origin への push 状態を確かめられません"
}
elseif ($upstream.Output) {
    $blockers += "origin に push されていないコミットがあります ($($upstream.Output.Count) 件)。push してから実行してください"
}

$headSha = (Invoke-Native 'git' @('rev-parse', 'HEAD') 'HEAD の取得に失敗しました') -join ''

# gh release create の --target はタグを新しく作るときにしか効かないため、既存タグは参照先を自分で確かめる
$remoteTag = Invoke-Native 'git' @('ls-remote', '--tags', 'origin', "refs/tags/$tag", "refs/tags/$tag^{}") 'origin のタグの取得に失敗しました'
$tagExists = [bool]$remoteTag
if ($tagExists) {
    # annotated tag は ^{} の行がコミットを指す。lightweight tag はその行が無い
    $peeled = $remoteTag | Where-Object { $_ -match '\^\{\}$' } | Select-Object -First 1
    $tagLine = if ($peeled) { $peeled } else { $remoteTag | Select-Object -First 1 }
    $tagSha = ($tagLine -split '\s+')[0]
    if ($tagSha -ne $headSha) {
        $blockers += "origin のタグ $tag が HEAD と別のコミットを指しています (タグ: $tagSha / HEAD: $headSha)"
    }
}

# 通信や権限の失敗を「Release が無い」と取り違えないよう、not found のときだけ無いとみなす
$release = Invoke-NativeRaw 'gh' @('release', 'view', $tag, '--repo', $repo, '--json', 'tagName')
if ($release.ExitCode -eq 0) {
    throw "$tag のリリースが既に存在します。bump-version.bat でバージョンを上げてください"
}
if (-not (($release.Output -join "`n") -match 'release not found')) {
    throw "リリースの確認に失敗しました`n$($release.Output -join "`n")"
}

$readme = Read-TextFile (Get-RepoPath 'README.md')
if (-not (Find-ChangelogEntry $readme $version)) {
    throw "README.md の変更履歴に $tag のエントリが見つかりませんでした。bump-version.bat を実行しましたか?"
}
$changes = Get-ChangelogBody $readme $version
if (-not $changes) {
    throw "README.md の $tag の変更履歴が空です"
}
if ($changes -match 'TODO') {
    throw "README.md の $tag の変更履歴に TODO が残っています。内容を記載してから実行してください"
}

$downloadUrl = "https://github.com/$repo/releases/download/$tag/$zipName"

$notes = @"
### ダウンロード
[$zipName]($downloadUrl)

zip の中身をゲームフォルダ（``CRC 3D 3.exe`` のあるフォルダ）へそのまま展開してください。
BepInEx 5 と、``BepInEx\config\BepInEx.cfg`` の ``[Chainloader] HideManagerGameObject = true`` が必要です。

### 導入と使い方
導入方法・使い方・設定は、ドキュメントサイトにまとめています。
- [$PluginName のページ]($DocsUrl)
- [BepInEx の導入](https://kidonaru.github.io/CRC3D3.Docs/guide/bepinex)

### 変更点
$changes
"@

if ($DryRun) {
    Write-Host ''
    Write-Host '--- Release Note (dry run) ---'
    Write-Host $notes
    Write-Host '--- ここまで ---'
    if ($blockers) {
        Write-Host ''
        Write-Host '本番の実行では次の理由で中止されます:'
        $blockers | ForEach-Object { Write-Host "  - $_" }
    }
    Write-Host 'dry run のため、ビルドとアップロードは行いません'
    exit 0
}

if ($blockers) {
    throw ($blockers -join "`n")
}

# 古い zip や作業中の変更で作った zip を公開しないよう、毎回作り直す
& (Join-Path $PSScriptRoot 'release.ps1')
if (-not (Test-Path $zipPath -PathType Leaf)) {
    throw "zip が見つかりません: $zipPath"
}

# gh は改行を含む --notes を扱いづらいのでファイル渡しにする。BOM があると Release Note の先頭に余分な文字が出る
$notesPath = Join-Path ([System.IO.Path]::GetTempPath()) "$PluginName-$tag-notes.md"
Write-TextFile $notesPath $notes $false
$createArgs = @('release', 'create', $tag, $zipPath, '--repo', $repo, '--title', $tag, '--notes-file', $notesPath)
if (-not $tagExists) {
    $createArgs += @('--target', $headSha)
}
try {
    Invoke-Native 'gh' $createArgs 'リリースの作成に失敗しました' | Write-Host
}
finally {
    Remove-Item $notesPath -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host "$tag をリリースしました"
