@echo off
chcp 65001 >nul
setlocal DisableDelayedExpansion
set "SCRIPT_DIR=%~dp0"

REM ============================================================================
REM  双喜 WMS (uni-app x) Android 纯本地离线编译打包入口
REM  支持：自动生成本地签名证书 / 使用本地已有证书 + 本地离线资源导出与 Gradle 编译
REM  核心逻辑位于同目录 pack-android.ps1（兼容 Windows PowerShell 5.1+）
REM ============================================================================

set "WMS_BAT_DOUBLE_CLICKED=0"
setlocal EnableDelayedExpansion
set "_CL=!CMDCMDLINE!"
if /i "!_CL!" neq "!_CL:/c ""=!" (endlocal & set "WMS_BAT_DOUBLE_CLICKED=1") else (endlocal & set "WMS_BAT_DOUBLE_CLICKED=0")

set "WMS_NO_PAUSE=0"
for %%A in (%*) do (
    if /i "%%~A"=="--no-pause" set "WMS_NO_PAUSE=1"
)

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%pack-android.ps1" %*
set "FINAL_EXIT=%ERRORLEVEL%"

if "%WMS_NO_PAUSE%"=="0" if "%WMS_BAT_DOUBLE_CLICKED%"=="1" (
    echo.
    pause
)

endlocal & exit /b %FINAL_EXIT%
