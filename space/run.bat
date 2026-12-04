@echo off
setlocal
cd /d "%~dp0"
where node >nul 2>nul
if errorlevel 1 (
  echo [SPACE] Node.js 22 or newer is required.
  pause
  exit /b 1
)
node "%~dp0run.mjs" %*
if errorlevel 1 (
  echo [SPACE] Startup failed. See the message above.
  pause
  exit /b 1
)
exit /b 0
