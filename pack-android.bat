@echo off
chcp 65001 >nul
setlocal DisableDelayedExpansion
set "SCRIPT_DIR=%~dp0"

REM ============================================================================
REM  Shuangxi WMS (uni-app x) Android Local Offline APK Packager
REM  Keep this .bat strictly pure ASCII to avoid Windows cmd.exe chcp 65001
REM  UTF-8 file-offset parsing bugs; all Chinese UI lives in pack-android.ps1.
REM ============================================================================

set "WMS_BAT_DOUBLE_CLICKED=0"
setlocal EnableDelayedExpansion
set "_CL=!CMDCMDLINE!"
if /i "!_CL!" neq "!_CL:/c ""=!" (endlocal & set "WMS_BAT_DOUBLE_CLICKED=1") else (endlocal & set "WMS_BAT_DOUBLE_CLICKED=0")

set "WMS_NO_PAUSE=0"
for %%A in (%*) do (
    if /i "%%~A"=="--no-pause" set "WMS_NO_PAUSE=1"
    if /i "%%~A"=="-NoPause" set "WMS_NO_PAUSE=1"
)

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%pack-android.ps1" %*
set "FINAL_EXIT=%ERRORLEVEL%"

if "%WMS_NO_PAUSE%"=="0" if "%WMS_BAT_DOUBLE_CLICKED%"=="1" (
    echo.
    pause
)

endlocal & exit /b %FINAL_EXIT%
