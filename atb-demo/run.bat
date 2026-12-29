@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem FROZEN historical prototype launcher (port 5180). Current ATB Next launcher is play.bat (port 5188).
rem Usage:
rem   run.bat                 build and start, open browser
rem   run.bat --no-build      skip build (builds once when outputs are missing)
rem   run.bat --no-open       do not open the browser
rem   run.bat --no-pause      do not wait on errors (CI/automation)
rem   run.bat --help          show help only
rem Keep this file pure ASCII.

set "SOLUTION=AtbDuel.slnx"
set "WEB_PROJECT=src\AtbDuel.Web\AtbDuel.Web.csproj"
set "WEB_DLL=%~dp0src\AtbDuel.Web\bin\Release\net10.0\AtbDuel.Web.dll"
set "WEB_DIR=%~dp0src\AtbDuel.Web"
set "PORT=5180"
set "URL=http://127.0.0.1:%PORT%/"

echo [AtbDuel] WARNING: this launches the frozen historical prototype, not ATB Next.
echo [AtbDuel] Use play.bat for the current game.

set "NO_BUILD="
set "NO_OPEN="
set "PAUSE_ON_ERROR=1"

:parse_args
if /I "%~1"=="--no-build" (
    set "NO_BUILD=1"
    shift
    goto parse_args
)
if /I "%~1"=="--no-open" (
    set "NO_OPEN=1"
    shift
    goto parse_args
)
if /I "%~1"=="--no-pause" (
    set "PAUSE_ON_ERROR="
    shift
    goto parse_args
)
if /I "%~1"=="--help" goto usage
if /I "%~1"=="/?" goto usage
if not "%~1"=="" (
    echo [AtbDuel] Unknown argument: %~1
    goto usage_error
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [AtbDuel] dotnet not found; install the .NET 10 SDK first.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

netstat -ano | findstr /R /C:":%PORT% .*LISTENING" >nul
if not errorlevel 1 (
    echo [AtbDuel] Port %PORT% is already in use; stop the old Web process first.
    netstat -ano | findstr /R /C:":%PORT% .*LISTENING"
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

if not defined NO_BUILD goto build
if not exist "%WEB_DLL%" (
    echo [AtbDuel] Web DLL not found; building once...
    goto build
)
if not exist "src\AtbDuel.Web\bin\Release\net10.0\AtbDuel.Web.runtimeconfig.json" goto build
if not exist "src\AtbDuel.Web\bin\Release\net10.0\AtbDuel.Web.deps.json" goto build
echo [AtbDuel] Skipping build --no-build, using existing Release outputs.
goto start_web

:build
echo [AtbDuel] Building %SOLUTION% ...
dotnet build "%SOLUTION%" -c Release --nologo
if errorlevel 1 (
    echo [AtbDuel] Build failed.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

:start_web
echo [AtbDuel] Starting Web: http://127.0.0.1:%PORT%
echo [AtbDuel] Console routes: /api/meta /api/snapshot /api/setup /api/battle/start /api/tick /api/plan/preview /api/plan /api/events /api/replay
start "AtbDuel Web" /D "%WEB_DIR%" dotnet "%WEB_DLL%"

where curl >nul 2>nul
if errorlevel 1 (
    timeout /t 4 /nobreak >nul
    goto web_ready_unverified
)

for /l %%i in (1,1,20) do (
    curl --fail --silent --max-time 1 -o nul http://127.0.0.1:%PORT%/api/meta >nul 2>nul
    if not errorlevel 1 goto verify_page
    timeout /t 1 /nobreak >nul
)
echo [AtbDuel] Web did not become ready in time.
if defined PAUSE_ON_ERROR pause
exit /b 1

:verify_page
curl --fail --silent --max-time 2 -o nul http://127.0.0.1:%PORT%/
if errorlevel 1 (
    echo [AtbDuel] API answered but page is missing; check Web content root / wwwroot.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)
curl --fail --silent --max-time 2 -o nul http://127.0.0.1:%PORT%/app.js
if errorlevel 1 (
    echo [AtbDuel] API answered but app.js is missing; check Web content root / wwwroot.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

:web_ready
if defined NO_OPEN (
    echo [AtbDuel] Web is ready --no-open. Close the Web window to stop the service.
    exit /b 0
)
goto open_browser

:web_ready_unverified
if defined NO_OPEN (
    echo [AtbDuel] Web started --no-open, but readiness could not be verified here.
    exit /b 0
)
goto open_browser

:open_browser
start "" "%URL%"
echo [AtbDuel] Browser opened. Close the Web window to stop the service.
exit /b 0

:usage
echo.
echo FROZEN ATB Duel historical prototype launcher
echo.
echo   run.bat                 build and start, open browser
echo   run.bat --no-build      skip build, auto-build when outputs are missing
echo   run.bat --no-open       do not open the browser
echo   run.bat --no-pause      do not wait on errors
echo   run.bat --help          show this help
echo.
echo Port: %PORT%; Web project: %WEB_PROJECT%
echo Current ATB Next launcher: play.bat
echo.
exit /b 0

:usage_error
echo.
echo Usage: run.bat [--no-build] [--no-open] [--no-pause]
echo.
exit /b 2
