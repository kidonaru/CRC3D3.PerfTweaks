<#
.SYNOPSIS
    プラグインのバージョンを上げる。bump-version.bat から呼ばれる。

.DESCRIPTION
    以下を一括で書き換える。
      - config.ps1 の $VersionFiles に挙げた全ファイルのバージョン
      - README.md の変更履歴に、新バージョンの見出しと TODO を挿入する (内容は後から手で書く)
    どれかの書き込みに失敗したら、書き換えた全ファイルを元のバイト列に戻す。
#>
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet('major', 'minor', 'patch', 'build')]
    [string]$Part
)

. (Join-Path $PSScriptRoot 'common.ps1')

$oldVersion = Get-PluginVersion
$parts = @($oldVersion.Split('.') | ForEach-Object { [int]$_ })
$index = switch ($Part) { 'major' { 0 } 'minor' { 1 } 'patch' { 2 } 'build' { 3 } }
if ($index -ge $parts.Count) {
    throw "バージョン $oldVersion は $($parts.Count) 桁なので $Part は上げられません"
}
$parts[$index]++
for ($i = $index + 1; $i -lt $parts.Count; $i++) { $parts[$i] = 0 }
$newVersion = $parts -join '.'

$date = Get-Date -Format 'yyyy/MM/dd'
Write-Host "バージョン: $oldVersion -> $newVersion ($date)"

# 一部だけ書き換わった状態を残さないよう、全ファイルの検証が通ってから書き込む
$edits = @()
foreach ($file in $VersionFiles) {
    $path = Get-RepoPath $file.Path
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $text = Read-TextFile $path
    $newText = (New-Object regex $file.Pattern).Replace($text, $newVersion, 1)
    $edits += [PSCustomObject]@{ Label = $file.Path; Path = $path; Bytes = $bytes; Text = $newText; Bom = (Test-Utf8Bom $bytes) }
}

$readmePath = Get-RepoPath 'README.md'
$readmeBytes = [System.IO.File]::ReadAllBytes($readmePath)
$readme = Read-TextFile $readmePath
$nl = if ($readme -match "`r`n") { "`r`n" } else { "`n" }

if (Find-ChangelogEntry $readme $newVersion) {
    throw "README.md の変更履歴に v$newVersion が既にあります。二重実行の可能性があるため中止します"
}
$entryBody = "### $date v$newVersion$nl- TODO: 変更内容を記載"
$firstEntry = Find-ChangelogEntry $readme
if ($firstEntry) {
    $readme = $readme.Insert($firstEntry.Index, "$entryBody$nl$nl")
}
else {
    $section = Get-ChangelogSection $readme
    $readme = $readme.Insert($section.Index + $section.Length, "$nl$nl$entryBody")
}
$edits += [PSCustomObject]@{ Label = 'README.md'; Path = $readmePath; Bytes = $readmeBytes; Text = $readme; Bom = (Test-Utf8Bom $readmeBytes) }

$written = @()
try {
    foreach ($edit in $edits) {
        # 書き込み途中で失敗したファイルも壊れている可能性があるので、書く前に復元対象へ入れる
        $written += $edit
        Write-TextFile $edit.Path $edit.Text $edit.Bom
        Write-Host "  更新: $($edit.Label)"
    }
}
catch {
    $restoreFailed = @()
    foreach ($edit in $written) {
        try { [System.IO.File]::WriteAllBytes($edit.Path, $edit.Bytes) }
        catch { $restoreFailed += $edit.Label }
    }
    if ($restoreFailed) {
        throw "書き込みに失敗し、次のファイルを元に戻せませんでした: $($restoreFailed -join ', ')`n$_"
    }
    throw "書き込みに失敗したため、全ファイルを元に戻しました`n$_"
}

Write-Host ''
Write-Host "README.md の変更履歴に『TODO: 変更内容を記載』を挿入しました。内容を書いてから deploy.bat を実行してください"
