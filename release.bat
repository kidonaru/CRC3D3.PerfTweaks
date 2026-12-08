@echo off
chcp 65001 >nul
setlocal

rem テスト・Release ビルドを行い、output\ に配布用 zip を作る (実体は tools\release\release.ps1)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\release\release.ps1"
if %ERRORLEVEL% neq 0 (
    echo zip の作成に失敗しました
    exit /b 1
)

exit /b 0
