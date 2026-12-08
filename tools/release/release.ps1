<#
.SYNOPSIS
    テスト・Release ビルドを行い、配布用の zip を output\ に作る。release.bat と deploy.ps1 から呼ばれる。

.DESCRIPTION
    zip はゲームフォルダ直下へそのまま展開できる形にする。
      <PluginName>-v<version>.zip
      ├── README.md など ($RootFiles)
      └── BepInEx/plugins/<PluginName>/ (csproj の Deploy ターゲットが配備するもの一式)
    output\ は毎回作り直す。
#>

. (Join-Path $PSScriptRoot 'common.ps1')

$version = Get-PluginVersion
$gameDir = Resolve-GameDir
$zipName = Get-ReleaseZipName $version
Write-Host "リリース zip を作成: $zipName"

$outputDir = Get-RepoPath 'output'
$stageDir = Join-Path $outputDir 'stage'
$pluginStageDir = Join-Path $stageDir "BepInEx\plugins\$PluginName"
$zipPath = Join-Path $outputDir $zipName
$partialPath = "$zipPath.partial"

if (Test-Path $outputDir) { Remove-Item $outputDir -Recurse -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

if ($TestProject) {
    Write-Host '=== テスト ==='
    Invoke-NativeLive 'dotnet' @('test', (Get-RepoPath $TestProject), '-c', 'Release', "-p:GameDir=$gameDir") 'テストに失敗しました'
}

# 配布物の一覧を二重に持たないよう、csproj の Deploy ターゲットに staging へ配備させる
Write-Host '=== ビルド ==='
Invoke-NativeLive 'dotnet' @('build', (Get-RepoPath $ProjectFile), '-c', 'Release', "-p:GameDir=$gameDir", '-p:Deploy=true', "-p:DeployDir=$pluginStageDir") 'ビルドに失敗しました'

$required = @("$PluginName.dll") + $RequiredPaths
$missing = @($required | Where-Object { -not (Test-Path (Join-Path $pluginStageDir $_) -PathType Leaf) })
if ($missing) {
    throw "配布物に必要なファイルがありません (BepInEx\plugins\$PluginName\ 以下):`n  $($missing -join "`n  ")"
}

foreach ($file in $RootFiles) {
    $source = Get-RepoPath $file
    if (-not (Test-Path $source -PathType Leaf)) { throw "zip に入れる文書が見つかりません: $file" }
    Copy-Item $source (Join-Path $stageDir $file)
}

# Compress-Archive は採らない。PowerShell 5.1 ではエントリの区切りが \ になり、Windows 標準以外の展開ツールでフォルダ構造が崩れる
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$files = @(Get-ChildItem $stageDir -Recurse -File -Force)
$stagePrefixLength = (Resolve-Path $stageDir).ProviderPath.TrimEnd('\').Length + 1
try {
    $stream = [System.IO.File]::Open($partialPath, [System.IO.FileMode]::CreateNew)
    try {
        $archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $files) {
                $entryName = $file.FullName.Substring($stagePrefixLength).Replace('\', '/')
                [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
            }
        }
        finally { $archive.Dispose() }
    }
    finally { $stream.Dispose() }

    $check = [System.IO.Compression.ZipFile]::OpenRead($partialPath)
    try {
        $entries = @($check.Entries | ForEach-Object { $_.FullName })
    }
    finally { $check.Dispose() }
    if ($entries.Count -ne $files.Count) {
        throw "zip のエントリ数 ($($entries.Count)) が配布物のファイル数 ($($files.Count)) と合いません"
    }

    Move-Item $partialPath $zipPath
}
catch {
    Remove-Item $partialPath -Force -ErrorAction SilentlyContinue
    throw
}

Remove-Item $stageDir -Recurse -Force

Write-Host ''
Write-Host "zip を作成しました ($($entries.Count) ファイル):"
$entries | ForEach-Object { Write-Host "  $_" }
Write-Host $zipPath
