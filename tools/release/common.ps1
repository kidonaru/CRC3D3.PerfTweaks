<#
.SYNOPSIS
    リリース用スクリプトの共通処理。bump-version.ps1 / release.ps1 / deploy.ps1 が dot-source する。

.DESCRIPTION
    読み込むと次を行う。
      - $ErrorActionPreference を Stop にする
      - $RepoDir (リポジトリ直下) を決め、config.ps1 を読み込む
      - カレントディレクトリを $RepoDir へ移す (git / gh / dotnet がカレント基準で動くため)
#>

$ErrorActionPreference = 'Stop'

$RepoDir = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $PSScriptRoot 'config.ps1')
Set-Location $RepoDir

$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$Utf8Bom = New-Object System.Text.UTF8Encoding($true)

<# リポジトリ直下からの相対パスを絶対パスにする。 #>
function Get-RepoPath([string]$relativePath) {
    return Join-Path $RepoDir $relativePath
}

<# UTF-8 のテキストを読む。BOM は取り除かれる。ファイルが無ければ throw。 #>
function Read-TextFile([string]$path) {
    if (-not (Test-Path $path -PathType Leaf)) { throw "ファイルが見つかりません: $path" }
    return [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
}

<# バイト列が UTF-8 の BOM で始まるかを返す。 #>
function Test-Utf8Bom([byte[]]$bytes) {
    return $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
}

<# テキストを UTF-8 で書く。$bom で BOM の有無を指定する。 #>
function Write-TextFile([string]$path, [string]$text, [bool]$bom = $false) {
    $encoding = if ($bom) { $Utf8Bom } else { $Utf8NoBom }
    [System.IO.File]::WriteAllText($path, $text, $encoding)
}

<# native コマンドを実行し、出力 (stderr を含む) と終了コードを返す。失敗しても throw しない。 #>
function Invoke-NativeRaw([string]$exe, [string[]]$exeArgs) {
    # ErrorActionPreference を Stop のまま呼ぶ案は採らない。PowerShell 5.1 では stderr への出力だけで停止する
    $backup = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $exe @exeArgs 2>&1 | ForEach-Object { "$_" }
    }
    finally {
        $ErrorActionPreference = $backup
    }
    return [PSCustomObject]@{ Output = @($output); ExitCode = $LASTEXITCODE }
}

<# native コマンドを実行して出力を返す。終了コードが 0 以外なら $errorMessage と出力を付けて throw。 #>
function Invoke-Native([string]$exe, [string[]]$exeArgs, [string]$errorMessage) {
    $result = Invoke-NativeRaw $exe $exeArgs
    if ($result.ExitCode -ne 0) {
        throw "$errorMessage`n$($result.Output -join "`n")"
    }
    return $result.Output
}

<# native コマンドの出力をそのまま画面に流しながら実行する。終了コードが 0 以外なら throw。 #>
function Invoke-NativeLive([string]$exe, [string[]]$exeArgs, [string]$errorMessage) {
    & $exe @exeArgs | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "$errorMessage (終了コード $LASTEXITCODE)"
    }
}

<#
    $VersionFiles の全ファイルからバージョンを読んで返す。
    どれかで読み取れない、またはファイル間で値が食い違うときは throw。
#>
function Get-PluginVersion {
    $found = @()
    foreach ($file in $VersionFiles) {
        $text = Read-TextFile (Get-RepoPath $file.Path)
        $match = [regex]::Match($text, $file.Pattern)
        if (-not $match.Success) {
            throw "$($file.Path) からバージョンを読み取れませんでした (パターン: $($file.Pattern))"
        }
        $found += [PSCustomObject]@{ Path = $file.Path; Version = $match.Value }
    }
    $distinct = @($found | Select-Object -ExpandProperty Version -Unique)
    if ($distinct.Count -ne 1) {
        $detail = ($found | ForEach-Object { "  $($_.Path): $($_.Version)" }) -join "`n"
        throw "バージョンがファイル間で食い違っています`n$detail"
    }
    return $distinct[0]
}

<# 指定バージョンのリリース zip のファイル名を返す。 #>
function Get-ReleaseZipName([string]$version) {
    return "$PluginName-v$version.zip"
}

<#
    CRC 3D 3 のインストール先を返す。環境変数 GAME_DIR、無ければリポジトリ直下 .env の GAME_DIR= を使う。
    見つからない・インストール先でないときは throw。
#>
function Resolve-GameDir {
    $gameDir = $env:GAME_DIR
    $source = '環境変数 GAME_DIR'
    if ([string]::IsNullOrWhiteSpace($gameDir)) {
        $envPath = Get-RepoPath '.env'
        if (Test-Path $envPath -PathType Leaf) {
            $line = Get-Content $envPath -Encoding UTF8 | Where-Object { $_ -match '^\s*GAME_DIR\s*=' } | Select-Object -First 1
            if ($line) {
                $gameDir = ($line -replace '^\s*GAME_DIR\s*=\s*', '').Trim().Trim('"')
                $source = '.env の GAME_DIR'
            }
        }
    }
    if ([string]::IsNullOrWhiteSpace($gameDir)) {
        throw "ゲームフォルダが分かりません。環境変数 GAME_DIR を設定するか、リポジトリ直下に .env を作って GAME_DIR=<インストール先> を書いてください"
    }
    if (-not (Test-Path (Join-Path $gameDir 'CRC 3D 3_Data\Managed\Assembly-CSharp.dll') -PathType Leaf)) {
        throw "$source が CRC 3D 3 のインストール先ではありません: $gameDir"
    }
    return $gameDir
}

<# README の「## 変更履歴」見出しの Match を返す。無ければ throw。 #>
function Get-ChangelogSection([string]$readme) {
    $match = [regex]::Match($readme, '(?m)^## 変更履歴[ \t]*\r?$')
    if (-not $match.Success) {
        throw "README.md に変更履歴の見出し (## 変更履歴) が見つかりませんでした"
    }
    return $match
}

<#
    変更履歴のエントリ見出し (### v1.0.0 / ### 2026/11/30 v1.0.0) を探して Match を返す。
    $version を省くと、どのバージョンでも最初の 1 件を返す。見つからなければ $null。
    「## 変更履歴」から次の #・## 見出しまでの範囲だけを探す。Match の Index は $readme 全体での位置。
#>
function Find-ChangelogEntry([string]$readme, [string]$version = '') {
    $section = Get-ChangelogSection $readme
    $start = $section.Index + $section.Length
    $next = (New-Object regex '(?m)^#{1,2} ').Match($readme, $start)
    $end = if ($next.Success) { $next.Index } else { $readme.Length }
    $versionPattern = if ($version) { [regex]::Escape($version) } else { '[\d.]+' }
    $regex = New-Object regex "(?m)^### (?:\d{4}/\d{2}/\d{2} )?v$versionPattern[ \t]*\r?$"
    $match = $regex.Match($readme, $start, $end - $start)
    if ($match.Success) { return $match }
    return $null
}

<# 変更履歴の指定バージョンの本文 (次の見出しの手前まで) を前後の空白を除いて返す。エントリが無ければ $null。 #>
function Get-ChangelogBody([string]$readme, [string]$version) {
    $entry = Find-ChangelogEntry $readme $version
    if (-not $entry) { return $null }
    $rest = $readme.Substring($entry.Index + $entry.Length)
    $next = [regex]::Match($rest, '(?m)^#{1,3} ')
    $body = if ($next.Success) { $rest.Substring(0, $next.Index) } else { $rest }
    return $body.Trim()
}
