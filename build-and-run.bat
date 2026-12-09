@echo off
setlocal EnableExtensions
REM ============================================================
REM  SpotifyMcp: build, sign in (first time only), self-test.
REM  Everything is logged to .\logs so Claude can read it.
REM ============================================================

set "ROOT=%~dp0"
set "PROJ=%ROOT%SpotifyMcp\SpotifyMcp.csproj"
set "OUT=%ROOT%publish"
set "LOGS=%ROOT%logs"
set "EXE=%OUT%\SpotifyMcp.exe"
set "CFG=%APPDATA%\SpotifyMcp\config.json"
set "TOKEN=%APPDATA%\SpotifyMcp\token.json"

if not exist "%LOGS%" mkdir "%LOGS%"

echo [0/4] Getting latest code from GitHub...
if exist "%ROOT%.git" (
    git -C "%ROOT%." pull --ff-only > "%LOGS%\git.log" 2>&1
    if errorlevel 1 (
        echo       git pull failed - see logs\git.log. Continuing with local code.
    ) else (
        echo       Up to date.
    )
) else (
    echo       Not a git clone, skipping.
)

echo [1/4] Stopping running SpotifyMcp (Claude Desktop may be using it)...
taskkill /im SpotifyMcp.exe /f >nul 2>&1

echo [2/4] Building...
dotnet publish "%PROJ%" -c Release -o "%OUT%" > "%LOGS%\build.log" 2>&1
if errorlevel 1 (
    echo.
    echo BUILD FAILED. Full output: logs\build.log
    findstr /i /c:" error " "%LOGS%\build.log"
    echo.
    echo Tell Claude: "build failed, check the log"
    pause
    exit /b 1
)
echo       Build OK.

echo [3/4] Spotify sign-in...
if exist "%TOKEN%" (
    echo       Already signed in. Delete "%TOKEN%" to sign in again.
) else (
    "%EXE%" auth
    if not exist "%TOKEN%" (
        echo.
        echo Not signed in yet. Opening config.json - paste your Spotify Client ID
        echo ^(and optional GetSongBPM key^), save, then run this script again.
        if exist "%CFG%" start "" notepad "%CFG%"
        pause
        exit /b 1
    )
)

echo [4/4] Self-test...
"%EXE%" check
if errorlevel 1 (
    echo.
    echo SELF-TEST FAILED. Tell Claude: "check failed, check the log"
    pause
    exit /b 1
)

echo.
echo ============================================================
echo  All good. Claude Desktop config command:
echo    %EXE%
echo  Restart Claude Desktop ^(quit from tray^) to load this build.
echo ============================================================
pause
