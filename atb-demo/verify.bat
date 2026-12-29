@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem Current quality gate: ATB Next only.
rem The frozen prototype under src/ is intentionally excluded from default build and tests.
rem xUnit v3 test projects are executables; run their DLLs directly instead of dotnet test.
rem Usage:
rem   verify.bat            build and run the Next test matrix in Debug and Release
rem   verify.bat --no-pause do not wait on failure (CI/automation)
rem Keep this file pure ASCII.

set "NEXT_DIR=next"
set "NEXT_SOLUTION=%NEXT_DIR%\AtbDuel.Next.slnx"
set "PAUSE_ON_ERROR=1"

:parse_args
if /I "%~1"=="--no-pause" (
    set "PAUSE_ON_ERROR="
    shift
    goto parse_args
)
if /I "%~1"=="--help" goto usage
if not "%~1"=="" (
    echo [verify] Unknown argument: %~1
    goto usage_error
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [verify] dotnet not found; install the .NET 10 SDK first.
    goto fail
)

echo [verify] 1/4 ATB Next: build Debug and Release
dotnet build "%NEXT_SOLUTION%" -c Debug --nologo
if errorlevel 1 goto fail
dotnet build "%NEXT_SOLUTION%" -c Release --nologo
if errorlevel 1 goto fail

echo [verify] 2/4 ATB Next: content pack validation
dotnet "%NEXT_DIR%\tools\AtbDuel.ContentTool\bin\Debug\net10.0\AtbDuel.ContentTool.dll" validate "%NEXT_DIR%\content\base.v2.json"
if errorlevel 1 goto fail
dotnet "%NEXT_DIR%\tools\AtbDuel.ContentTool\bin\Release\net10.0\AtbDuel.ContentTool.dll" validate "%NEXT_DIR%\content\base.v2.json"
if errorlevel 1 goto fail

echo [verify] 3/4 ATB Next: Debug test matrix
call :run_debug_tests
if errorlevel 1 goto fail

echo [verify] 4/4 ATB Next: Release test matrix
call :run_release_tests
if errorlevel 1 goto fail

echo [verify] OK - ATB Next only
exit /b 0

:run_debug_tests
for %%T in (
    AtbDuel.Architecture.Tests
    AtbDuel.Contracts.Tests
    AtbDuel.Kernel.Tests
    AtbDuel.Characters.Tests
    AtbDuel.Integration.Tests
    AtbDuel.Authority.Tests
    AtbDuel.ResourceWorld.Tests
    AtbDuel.Host.Tests
    AtbDuel.Scale.Tests
    AtbDuel.V3Compatibility.Tests
) do (
    echo [verify] Debug %%T
    dotnet "%NEXT_DIR%\tests\%%T\bin\Debug\net10.0\%%T.dll"
    if errorlevel 1 exit /b 1
)
exit /b 0

:run_release_tests
for %%T in (
    AtbDuel.Architecture.Tests
    AtbDuel.Contracts.Tests
    AtbDuel.Kernel.Tests
    AtbDuel.Characters.Tests
    AtbDuel.Integration.Tests
    AtbDuel.Authority.Tests
    AtbDuel.ResourceWorld.Tests
    AtbDuel.Host.Tests
    AtbDuel.Scale.Tests
    AtbDuel.V3Compatibility.Tests
) do (
    echo [verify] Release %%T
    dotnet "%NEXT_DIR%\tests\%%T\bin\Release\net10.0\%%T.dll"
    if errorlevel 1 exit /b 1
)
exit /b 0

:usage
echo.
echo ATB Next quality gate
echo   verify.bat            build and run the Next test matrix in Debug and Release
echo   verify.bat --no-pause do not wait on failure
echo.
echo The frozen prototype under atb-demo\src is excluded.
echo Current launcher: play.bat
echo.
exit /b 0

:usage_error
echo Usage: verify.bat [--no-pause]
exit /b 2

:fail
echo [verify] FAILED
if defined PAUSE_ON_ERROR pause
exit /b 1
