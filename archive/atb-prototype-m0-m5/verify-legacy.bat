@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem Frozen M0-M5 ATB prototype quality gate (read-only historical project).
rem Usage:
rem   verify-legacy.bat            build Debug/Release and run prototype tests
rem   verify-legacy.bat --no-pause do not wait on failure (CI/automation)
rem Keep this file pure ASCII.

set "SOLUTION=AtbDuel.slnx"
set "TESTS_DEBUG=tests\AtbDuel.Tests\bin\Debug\net10.0\AtbDuel.Tests.dll"
set "TESTS_RELEASE=tests\AtbDuel.Tests\bin\Release\net10.0\AtbDuel.Tests.dll"
set "PAUSE_ON_ERROR=1"

:parse_args
if /I "%~1"=="--no-pause" (
    set "PAUSE_ON_ERROR="
    shift
    goto parse_args
)
if /I "%~1"=="--help" goto usage
if not "%~1"=="" (
    echo [verify-legacy] Unknown argument: %~1
    goto usage_error
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [verify-legacy] dotnet not found; install the .NET 10 SDK first.
    goto fail
)

echo [verify-legacy] 1/2 build Debug and Release
dotnet build "%SOLUTION%" -c Debug --nologo
if errorlevel 1 goto fail
dotnet build "%SOLUTION%" -c Release --nologo
if errorlevel 1 goto fail

echo [verify-legacy] 2/2 run prototype tests Debug and Release
rem xunit v3 test project is an Exe; .NET 10 SDK no longer supports dotnet test (VSTest).
dotnet "%TESTS_DEBUG%"
if errorlevel 1 goto fail
dotnet "%TESTS_RELEASE%"
if errorlevel 1 goto fail

echo [verify-legacy] OK
exit /b 0

:usage
echo.
echo frozen ATB prototype quality gate
echo   verify-legacy.bat            build Debug/Release and run tests
echo   verify-legacy.bat --no-pause do not wait on failure
echo.
exit /b 0

:usage_error
echo Usage: verify-legacy.bat [--no-pause]
exit /b 2

:fail
echo [verify-legacy] FAILED
if defined PAUSE_ON_ERROR pause
exit /b 1
