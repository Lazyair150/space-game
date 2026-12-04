@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem Space 本地启动：构建 -> 启动静态服务器 -> 等待就绪 -> 打开战斗页。
rem 用法：run.bat [--no-build] [--no-open] [--help]

set "NO_BUILD="
set "NO_OPEN="
set "PORT=5180"

:parse_args
if /I "%~1"=="--no-build" ( set "NO_BUILD=1" & shift & goto parse_args )
if /I "%~1"=="--no-open"  ( set "NO_OPEN=1"  & shift & goto parse_args )
if /I "%~1"=="--help"     goto usage
if /I "%~1"=="/?"         goto usage
if not "%~1"=="" (
  echo [SPACE] 未知参数：%~1
  goto usage_error
)

where node >nul 2>nul
if errorlevel 1 (
  echo [SPACE] 找不到 node，请安装 Node.js 22+ 并加入 PATH。
  pause
  exit /b 1
)

netstat -ano | findstr /R /C:":%PORT% .*LISTENING" >nul
if not errorlevel 1 (
  echo [SPACE] 端口 %PORT% 已被占用；请先关闭旧的 Space 进程。
  echo [SPACE] 提示：netstat -ano ^| findstr :%PORT%
  pause
  exit /b 1
)

if defined NO_BUILD goto start_server
echo [SPACE] 构建...
call node build.mjs
if errorlevel 1 (
  echo [SPACE] 构建失败。
  pause
  exit /b 1
)

:start_server
echo [SPACE] 启动服务器：http://127.0.0.1:%PORT%/battle.html
start "SPACE TACTICS Server" /D "%~dp0" cmd /k node server.mjs %PORT%

if defined NO_OPEN (
  echo [SPACE] 已启动（--no-open）。关闭 Server 窗口即可停止服务。
  exit /b 0
)

where curl >nul 2>nul
if errorlevel 1 (
  timeout /t 3 /nobreak >nul
  goto open_browser
)

echo [SPACE] 等待服务器就绪...
for /l %%i in (1,1,30) do (
  curl -s -o nul "http://127.0.0.1:%PORT%/battle.html"
  if not errorlevel 1 goto open_browser
  timeout /t 1 /nobreak >nul
)
echo [SPACE] 服务器在 30 秒内没有就绪；请查看 Server 窗口。
pause
exit /b 1

:open_browser
start "" "http://127.0.0.1:%PORT%/battle.html"
echo [SPACE] 已打开战斗页。关闭 Server 窗口即可停止服务。
exit /b 0

:usage
echo.
echo Space TACTICS 本地启动
echo   run.bat                 构建并启动，打开 battle.html
echo   run.bat --no-build      跳过构建
echo   run.bat --no-open       只启动，不打开浏览器
echo   run.bat --help          显示帮助
echo.
echo 端口：%PORT%
exit /b 0

:usage_error
echo 用法：run.bat [--no-build] [--no-open]
exit /b 2
