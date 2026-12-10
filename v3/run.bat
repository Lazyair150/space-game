@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem v3 本地启动脚本：构建 -> 检查端口 -> 启动 Web -> 打开界面。
rem 用法：
rem   v3\run.bat                 构建并启动，打开浏览器
rem   v3\run.bat --no-build      跳过构建（没有输出时会自动补构建）
rem   v3\run.bat --no-open       不自动打开浏览器
rem   v3\run.bat --no-pause      错误时不等待键盘输入（CI/自动化）
rem   v3\run.bat --help          只显示帮助

set "SOLUTION=JarSystem.V3.slnx"
set "WEB_PROJECT=src\JarSystem.V3.Web\JarSystem.V3.Web.csproj"
set "WEB_DLL=src\JarSystem.V3.Web\bin\Release\net10.0\JarSystem.V3.Web.dll"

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
    echo [JarSystem v3] 未知参数：%~1
    goto usage_error
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [JarSystem v3] 找不到 dotnet，请先安装 .NET 10 SDK。
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

netstat -ano | findstr /R /C:":5080 .*LISTENING" >nul
if not errorlevel 1 (
    echo [JarSystem v3] 端口 5080 已被占用；请先关闭旧的 Web 进程。
    echo [JarSystem v3] 提示：netstat -ano ^| findstr :5080
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

if not defined NO_BUILD goto build
if not exist "%WEB_DLL%" (
    echo [JarSystem v3] 没有找到 Web DLL，自动构建一次...
    goto build
)
if not exist "src\JarSystem.V3.Web\bin\Release\net10.0\JarSystem.V3.Web.runtimeconfig.json" (
    echo [JarSystem v3] 缺少 runtimeconfig，自动构建一次...
    goto build
)
if not exist "src\JarSystem.V3.Web\bin\Release\net10.0\JarSystem.V3.Web.deps.json" (
    echo [JarSystem v3] 缺少 deps 文件，自动构建一次...
    goto build
)
echo [JarSystem v3] 跳过构建（--no-build），使用现有 Release 输出。
goto start_web

:build
echo [JarSystem v3] 构建 %SOLUTION% ...
dotnet build "%SOLUTION%" -c Release --nologo
if errorlevel 1 (
    echo [JarSystem v3] 构建失败。
    if defined PAUSE_ON_ERROR pause
    exit /b 1
)

:start_web
echo [JarSystem v3] 启动 Web：http://127.0.0.1:5080
echo [JarSystem v3] World Console：四区快照、Workbench 装配、订单规划、执行观察与资源供给。
echo [JarSystem v3] 区分 WorldVersion、SessionRevision、SchedulerTick、CommitId、ExecutionHandle 与执行局部 StepCount。
echo [JarSystem v3] 资源生产由 Host Supply Cycle 推进；Scheduler Tick 不生产资源。
echo [JarSystem v3] Preview 只读且不预留资源；RunUntilIdle 不推进资源生产。
echo [JarSystem v3] 浏览器顶部可启动/暂停持续世界运行：每周期先生产供给，再推进一个 Scheduler Tick。
start "JarSystem V3 Web" /D "%~dp0" dotnet run --project "%WEB_PROJECT%" -c Release --no-build

where curl >nul 2>nul
if not errorlevel 1 goto wait_with_curl

where powershell >nul 2>nul
if errorlevel 1 (
    echo [JarSystem v3] 未找到 curl 或 PowerShell，无法检查 Web 就绪状态。
    timeout /t 4 /nobreak >nul
    goto web_ready_unverified
)

:wait_with_powershell
echo [JarSystem v3] 使用 PowerShell 等待 Web 就绪...
for /l %%i in (1,1,15) do (
    powershell -NoProfile -Command "try { $r = Invoke-WebRequest -UseBasicParsing -Uri 'http://127.0.0.1:5080/api/meta' -TimeoutSec 1; if ($r.StatusCode -eq 200) { exit 0 } else { exit 1 } } catch { exit 1 }" >nul 2>nul
    if not errorlevel 1 goto web_ready
    timeout /t 1 /nobreak >nul
)
goto web_timeout

:wait_with_curl
echo [JarSystem v3] 等待 Web 就绪...
for /l %%i in (1,1,15) do (
    curl --fail --silent --max-time 1 -o nul http://127.0.0.1:5080/api/meta
    if not errorlevel 1 goto web_ready
    timeout /t 1 /nobreak >nul
)

:web_timeout
echo [JarSystem v3] Web 在 30 秒内没有就绪；请查看 Web 窗口里的错误。
if defined PAUSE_ON_ERROR pause
exit /b 1

:web_ready
if defined NO_OPEN (
    echo [JarSystem v3] Web 已就绪（--no-open）。关闭 Web 窗口即可停止服务。
    exit /b 0
)
goto open_browser

:web_ready_unverified
if defined NO_OPEN (
    echo [JarSystem v3] Web 已启动（--no-open），但当前环境无法检查服务是否就绪。
    exit /b 0
)
goto open_browser

:open_browser
start "" "http://127.0.0.1:5080/"
echo [JarSystem v3] 已打开界面。关闭 Web 窗口即可停止服务。
exit /b 0

:usage
echo.
echo JarSystem v3 本地启动
echo.
echo   run.bat                 构建并启动，打开浏览器
echo   run.bat --no-build      跳过构建（没有输出时自动补构建）
echo   run.bat --no-open       不自动打开浏览器
echo   run.bat --no-pause      错误时不等待键盘输入
echo   run.bat --help          显示本帮助
echo.
echo 端口：5080；Web 项目：%WEB_PROJECT%
echo.
exit /b 0

:usage_error
echo.
echo 用法：run.bat [--no-build] [--no-open] [--no-pause]
echo.
exit /b 2
