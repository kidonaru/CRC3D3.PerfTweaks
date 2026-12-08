<#
.SYNOPSIS
    unity/ のシェーダーを crcperftweaks バンドルにビルドし、assets/Shaders/ へコピーする。

.DESCRIPTION
    Unity 2022.3.62f2 (ゲームと同じ版) をバッチモードで起動する。
    Unity の場所を変えるときは環境変数 UNITY2022_EXE に Unity.exe のパスを入れる。
    手で行う場合: Unity Hub で unity/ を 2022.3.62f2 で開き、メニュー CRC3D3 > Build Shader Bundles を実行して、
    unity/AssetBundles/crcperftweaks を assets/Shaders/ へコピーする。
#>
$ErrorActionPreference = 'Stop'

$repoDir = Split-Path $PSScriptRoot -Parent
$projectDir = Join-Path $repoDir 'unity'
$bundleSrc = Join-Path $projectDir 'AssetBundles\crcperftweaks'
$bundleDstDir = Join-Path $repoDir 'assets\Shaders'
$logFile = Join-Path $projectDir 'build.log'

$unityExe = $env:UNITY2022_EXE
if ([string]::IsNullOrEmpty($unityExe)) {
    $unityExe = 'C:\Program Files\Unity\Hub\Editor\2022.3.62f2\Editor\Unity.exe'
}
if (-not (Test-Path $unityExe)) {
    Write-Error "Unity 2022.3.62f2 が見つかりません: $unityExe (環境変数 UNITY2022_EXE で指定できます)"
}

if (Test-Path $bundleSrc) { Remove-Item $bundleSrc -Force }

Write-Host '=== crcperftweaks をビルド中 (Unity 2022.3.62f2 batchmode) ==='
$unityArgs = @(
    '-quit', '-batchmode', '-nographics',
    '-projectPath', "`"$projectDir`"",
    '-executeMethod', 'BuildBundles.Build',
    '-logFile', "`"$logFile`""
)
$proc = Start-Process -FilePath $unityExe -ArgumentList $unityArgs -Wait -PassThru -NoNewWindow
if ($proc.ExitCode -ne 0) {
    Write-Error "ビルドに失敗しました (終了コード $($proc.ExitCode)、詳細: $logFile)"
}

# Unity はシェーダーのコンパイルエラーがあっても終了コード 0 で抜けるため、ログも見る
$shaderErrors = Select-String -Path $logFile -Pattern '^Shader error in ' | ForEach-Object { $_.Line }
if ($shaderErrors) {
    $shaderErrors | ForEach-Object { Write-Host $_ }
    Write-Error "シェーダーのコンパイルエラーがあります (詳細: $logFile)"
}
if (-not (Test-Path $bundleSrc)) {
    Write-Error "バンドルができていません: $bundleSrc (詳細: $logFile)"
}

New-Item -ItemType Directory -Path $bundleDstDir -Force | Out-Null
Copy-Item $bundleSrc $bundleDstDir -Force
Write-Host "配置しました: $(Join-Path $bundleDstDir 'crcperftweaks')"
