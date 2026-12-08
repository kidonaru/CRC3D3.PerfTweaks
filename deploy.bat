@echo off
chcp 65001 >nul
setlocal

rem GitHub Releases に公開する (実体は tools\release\deploy.ps1)
rem 引数はそのまま渡す。-DryRun でチェックと Release Note の表示だけ行う
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\release\deploy.ps1" %*
if %ERRORLEVEL% neq 0 (
    echo デプロイに失敗しました
    exit /b 1
)

exit /b 0
