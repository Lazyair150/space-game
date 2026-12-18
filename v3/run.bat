@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem v3 local launcher: build -> check port -> start Web -> open browser.
rem Usage:
rem   v3\run.bat                 build and start, open browser
rem   v3\run.bat --no-build      skip build (auto-builds when outputs are missing)
rem   v3\run.bat --no-open       do not open the browser
rem   v3\run.bat --no-pause      do not wait on errors (CI/automation)
rem   v3\run.bat --help          show help only
rem
rem NOTE: keep this file pure ASCII. CMD parses .bat bytes with the system ANSI
rem code page; non-ASCII text breaks under a GBK (936) code page even with
rem "chcp 65001". ASCII keeps the launcher correct on both GBK and UTF-8 hosts.

set "SOLUTION=JarSystem.V3.slnx"
set "WEB_PROJECT=src\JarSystem.V3.Web\JarSystem.V3.Web.csproj"
rem Absolute paths: the Web process is started with the Web project directory as
rem its working directory (see :start_web), so relative paths would not resolve.
set "WEB_DLL=%~dp0src\JarSystem.V3.Web\bin\Release\net10.0\JarSystem.V3.Web.dll"
set "WEB_DIR=%~dp0src\JarSystem.V3.Web"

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
    echo [JarSystem v3] Unknown argument: %~1
    goto usage_error
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [JarSystem v3] dotnet not found; install the .NET 10 SDK first.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

netstat -ano | findstr /R /C:":5080 .*LISTENING" >nul
if not errorlevel 1 (
    echo [JarSystem v3] Port 5080 is already in use; stop the old Web process first.
    echo [JarSystem v3] Owning process:
    netstat -ano | findstr /R /C:":5080 .*LISTENING"
    echo [JarSystem v3] Stop it with: taskkill /PID ^<pid^> /F   ^(close the Web window also works^)
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

if not defined NO_BUILD goto build
if not exist "%WEB_DLL%" (
    echo [JarSystem v3] Web DLL not found; building once...
    goto build
)
if not exist "src\JarSystem.V3.Web\bin\Release\net10.0\JarSystem.V3.Web.runtimeconfig.json" (
    echo [JarSystem v3] Missing runtimeconfig; building once...
    goto build
)
if not exist "src\JarSystem.V3.Web\bin\Release\net10.0\JarSystem.V3.Web.deps.json" (
    echo [JarSystem v3] Missing deps file; building once...
    goto build
)
echo [JarSystem v3] Skipping build --no-build, using existing Release outputs.
goto start_web

:build
echo [JarSystem v3] Building %SOLUTION% ...
dotnet build "%SOLUTION%" -c Release --nologo
if errorlevel 1 (
    echo [JarSystem v3] Build failed.
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

:start_web
echo [JarSystem v3] Starting Web: http://127.0.0.1:5080
echo [JarSystem v3] World Console: four-zone snapshot, Workbench setup, order planning, execution observation, resource supply.
echo [JarSystem v3] WorldVersion / SessionRevision / SchedulerTick / CommitId / ExecutionHandle / per-execution StepCount are distinct.
echo [JarSystem v3] Resource production is driven by the host Supply Cycle; Scheduler Tick does not produce resources.
echo [JarSystem v3] Preview is read-only and reserves nothing; RunUntilIdle does not advance supply.
echo [JarSystem v3] The browser toolbar can start/pause continuous world runs: supply first, then one Scheduler Tick.
rem Launch the built DLL directly: it avoids "dotnet run" variability and makes
rem --no-build mean "use these exact outputs".
rem The working directory MUST be the Web project directory, not the V3 root:
rem ASP.NET Core resolves the content root from the working directory, and
rem wwwroot lives under the project directory. Starting from the V3 root serves
rem every /api route but returns 404 for the page and its assets.
start "JarSystem V3 Web" /D "%WEB_DIR%" dotnet "%WEB_DLL%"

where curl >nul 2>nul
if not errorlevel 1 goto wait_with_curl

where powershell >nul 2>nul
if errorlevel 1 (
    echo [JarSystem v3] Neither curl nor PowerShell is available; cannot verify readiness.
    timeout /t 4 /nobreak >nul
    goto web_ready_unverified
)

:wait_with_powershell
echo [JarSystem v3] Waiting for Web readiness via PowerShell...
for /l %%i in (1,1,15) do (
    powershell -NoProfile -Command "try { $r = Invoke-WebRequest -UseBasicParsing -Uri 'http://127.0.0.1:5080/api/meta' -TimeoutSec 1; if ($r.StatusCode -eq 200) { exit 0 } else { exit 1 } } catch { exit 1 }" >nul 2>nul
    if not errorlevel 1 goto verify_page_powershell
    timeout /t 1 /nobreak >nul
)
goto web_timeout

:wait_with_curl
echo [JarSystem v3] Waiting for Web readiness...
for /l %%i in (1,1,15) do (
    curl --fail --silent --max-time 1 -o nul http://127.0.0.1:5080/api/meta
    if not errorlevel 1 goto verify_page_curl
    timeout /t 1 /nobreak >nul
)
goto web_timeout

rem The API can answer while the page itself 404s, which happens when the content
rem root is wrong. Verify the page and its script before declaring success.
:verify_page_powershell
powershell -NoProfile -Command "try { $a = Invoke-WebRequest -UseBasicParsing -Uri 'http://127.0.0.1:5080/' -TimeoutSec 2; $b = Invoke-WebRequest -UseBasicParsing -Uri 'http://127.0.0.1:5080/app.js' -TimeoutSec 2; if ($a.StatusCode -eq 200 -and $b.StatusCode -eq 200) { exit 0 } else { exit 1 } } catch { exit 1 }" >nul 2>nul
if not errorlevel 1 goto web_ready
goto page_missing

:verify_page_curl
curl --fail --silent --max-time 2 -o nul http://127.0.0.1:5080/
if errorlevel 1 goto page_missing
curl --fail --silent --max-time 2 -o nul http://127.0.0.1:5080/app.js
if errorlevel 1 goto page_missing
goto web_ready

:page_missing
echo [JarSystem v3] The API answered but the page or app.js returned a non-200 status.
echo [JarSystem v3] The Web process is running with the wrong content root; static files are not served.
echo [JarSystem v3] Stop the Web window and start it from the Web project directory.
if defined PAUSE_ON_ERROR pause
exit /b 1

:web_timeout
echo [JarSystem v3] Web did not become ready within 30 seconds; check the Web window for errors.
if defined PAUSE_ON_ERROR pause
exit /b 1

:web_ready
if defined NO_OPEN (
    echo [JarSystem v3] Web is ready --no-open. Close the Web window to stop the service.
    exit /b 0
)
goto open_browser

:web_ready_unverified
if defined NO_OPEN (
    echo [JarSystem v3] Web started --no-open, but readiness could not be verified here.
    exit /b 0
)
goto open_browser

:open_browser
start "" "http://127.0.0.1:5080/"
echo [JarSystem v3] Browser opened. Close the Web window to stop the service.
exit /b 0

:usage
echo.
echo JarSystem v3 local launcher
echo.
echo   run.bat                 build and start, open browser
echo   run.bat --no-build      skip build, auto-build when outputs are missing
echo   run.bat --no-open       do not open the browser
echo   run.bat --no-pause      do not wait on errors
echo   run.bat --help          show this help
echo.
echo Port: 5080; Web project: %WEB_PROJECT%
echo.
exit /b 0

:usage_error
echo.
echo Usage: run.bat [--no-build] [--no-open] [--no-pause]
echo.
exit /b 2
