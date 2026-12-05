@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
  echo [FPS World] 找不到 dotnet。请安装 .NET 10 SDK。
  pause
  exit /b 1
)

echo [FPS World] 构建并启动 V3 驱动的战斗世界...
dotnet run --project FpsWorld.csproj -c Release
if errorlevel 1 (
  echo [FPS World] 启动失败。
  pause
  exit /b 1
)
