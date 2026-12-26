@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem ATB Duel current playable launcher: build the next Host and open its two-player local hot-seat page.
rem The launcher enables full two-human hot-seat battle (preparation, per-turn handoff, plan preview,
rem order-stage facts/events and causal links). Keep this file pure ASCII.
rem The old frozen prototype launcher is run.bat (port 5180).
rem A stale process running this exact Host DLL is replaced automatically; unrelated listeners are never killed.
rem Usage:
rem   play.bat                 build and start, open browser
rem   play.bat --no-build      skip build (builds once when outputs are missing)
rem   play.bat --no-open       do not open the browser
rem   play.bat --no-pause      do not wait on errors (CI/automation)
rem   play.bat --help          show help only

set "HOST_PROJECT=%~dp0next\src\AtbDuel.Host\AtbDuel.Host.csproj"
set "HOST_DIR=%~dp0next\src\AtbDuel.Host"
set "HOST_DLL=%~dp0next\src\AtbDuel.Host\bin\Release\net10.0\AtbDuel.Host.dll"
set "PORT=5188"
set "URL=http://127.0.0.1:%PORT%/"
set "ATBDUEL_BUILD_ID=working-tree"
for /f %%i in ('git rev-parse --short=12 HEAD 2^>nul') do set "ATBDUEL_BUILD_ID=%%i"
rem Full two-human hot-seat battle: the page hands the device over between pending seats.
set "ATBDUEL_HOST_HOTSEAT=1"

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
    echo [ATB Duel] Unknown argument: %~1
    goto usage_error
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ATB Duel] dotnet not found; install the .NET 10 SDK first.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

rem Replace a stale Host from this exact project build; never kill an unrelated listener.
where powershell >nul 2>nul
if errorlevel 1 (
    echo [ATB Duel] PowerShell is required to identify and safely replace a stale Host.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0stop-stale-host.ps1" -HostDll "%HOST_DLL%" -Port %PORT%
if errorlevel 1 (
    echo [ATB Duel] Could not safely clear port %PORT%. No unrelated process was terminated.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

if not defined NO_BUILD goto build
if not exist "%HOST_DLL%" (
    echo [ATB Duel] Host DLL not found; building once...
    goto build
)
if not exist "%~dp0next\src\AtbDuel.Host\bin\Release\net10.0\AtbDuel.Host.runtimeconfig.json" goto build
if not exist "%~dp0next\src\AtbDuel.Host\bin\Release\net10.0\AtbDuel.Host.deps.json" goto build
echo [ATB Duel] Skipping build --no-build, using existing Release outputs.
goto start_host

:build
echo [ATB Duel] Building %HOST_PROJECT% ...
dotnet build "%HOST_PROJECT%" -c Release --nologo -m:1
if errorlevel 1 (
    echo [ATB Duel] Build failed.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)
if not exist "%HOST_DLL%" (
    echo [ATB Duel] Build finished but the expected Release DLL is missing:
    echo %HOST_DLL%
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

:start_host
echo [ATB Duel] Starting next Host: %URL%
echo [ATB Duel] Prepare P0, hand over, prepare P1, reveal, then play the full hot-seat battle.
echo [ATB Duel] Battle mode: ATBDUEL_HOST_HOTSEAT=1 (hand device over whenever the pending seat changes).
echo [ATB Duel] The old prototype is run.bat on port 5180; this launcher uses the next Host on 5188.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start-host.ps1" -HostDll "%HOST_DLL%" -HostDirectory "%HOST_DIR%"
if errorlevel 1 (
    echo [ATB Duel] Could not start the Host process.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

where curl >nul 2>nul
if errorlevel 1 goto wait_with_powershell

for /l %%i in (1,1,30) do (
    curl --fail --silent --max-time 1 -o nul "%URL%api/meta" >nul 2>nul
    if not errorlevel 1 goto verify_page_curl
    powershell -NoProfile -Command "Start-Sleep -Seconds 1" >nul 2>nul
)
goto web_timeout

:wait_with_powershell
where powershell >nul 2>nul
if errorlevel 1 (
    echo [ATB Duel] Neither curl nor PowerShell is available; cannot verify readiness.
    powershell -NoProfile -Command "Start-Sleep -Seconds 4" >nul 2>nul
    goto web_ready_unverified
)
for /l %%i in (1,1,30) do (
    powershell -NoProfile -Command "try { $r = Invoke-WebRequest -UseBasicParsing -Uri '%URL%api/meta' -TimeoutSec 1; if ($r.StatusCode -eq 200) { exit 0 } else { exit 1 } } catch { exit 1 }" >nul 2>nul
    if not errorlevel 1 goto verify_page_powershell
    powershell -NoProfile -Command "Start-Sleep -Seconds 1" >nul 2>nul
)
goto web_timeout

:verify_page_curl
curl --fail --silent --max-time 2 -o nul "%URL%" >nul 2>nul
if errorlevel 1 goto page_missing
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0verify-host.ps1" -Url "%URL%" -HostDll "%HOST_DLL%"
if errorlevel 1 goto page_missing
goto web_ready

:verify_page_powershell
powershell -NoProfile -Command "try { $a = Invoke-WebRequest -UseBasicParsing -Uri '%URL%' -TimeoutSec 2; $b = Invoke-WebRequest -UseBasicParsing -Uri '%URL%app.js' -TimeoutSec 2; if ($a.StatusCode -eq 200 -and $b.StatusCode -eq 200) { exit 0 } else { exit 1 } } catch { exit 1 }" >nul 2>nul
if errorlevel 1 goto page_missing
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0verify-host.ps1" -Url "%URL%" -HostDll "%HOST_DLL%"
if errorlevel 1 goto page_missing
goto web_ready

:page_missing
echo [ATB Duel] Host readiness or runtime identity verification failed.
echo [ATB Duel] Close the Host window and start again with play.bat.
if defined PAUSE_ON_ERROR pause
exit /b 1

:web_timeout
echo [ATB Duel] Host did not become ready in time; check the AtbDuel Host window.
if defined PAUSE_ON_ERROR pause
exit /b 1

:web_ready_unverified
if defined NO_OPEN (
    echo [ATB Duel] Host started --no-open, but readiness could not be verified here.
    exit /b 0
)
goto open_browser

:web_ready
if defined NO_OPEN (
    echo [ATB Duel] Host is ready --no-open. Close the AtbDuel Host window to stop it.
    exit /b 0
)
goto open_browser

:open_browser
start "" "%URL%"
echo [ATB Duel] Browser opened. The displayed Build ID and asset hash identify the actual running Host.
echo [ATB Duel] Close the AtbDuel Host window to stop the Host.
exit /b 0

:usage
echo.
echo ATB Duel next Host two-player local hot-seat preparation launcher
echo.
echo   play.bat                 build and start the next Host, open the preparation page
echo   play.bat --no-build      skip build, auto-build when outputs are missing
echo   play.bat --no-open       do not open the browser
echo   play.bat --no-pause      do not wait on errors
echo   play.bat --help          show this help
echo.
echo Flow: P0 prepares and locks, hand over, P1 prepares and locks, reveal, then begin the real battle.
echo Hot-seat: both seats are human; the page hides private state and asks to hand the device over
echo whenever the pending actor belongs to the other seat. Includes plan preview, order-stage
echo progress, state facts/registry, domain events and causal links in the event log.
echo.
echo Port: %PORT%; Host project: %HOST_PROJECT%
echo The frozen M0-M5 prototype launcher remains run.bat ^(port 5180^).
echo.
exit /b 0

:usage_error
echo.
echo Usage: play.bat [--no-build] [--no-open] [--no-pause]
echo.
exit /b 2
