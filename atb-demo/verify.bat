@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem ATB Next quality gate (the only current ATB development entry).
rem The frozen M0-M5 prototype is isolated under ..\archive\atb-prototype-m0-m5
rem and verified separately with verify-legacy.bat.
rem Usage:
rem   verify.bat            build and test ATB Next (Debug and Release)
rem   verify.bat --no-pause do not wait on failure (CI/automation)
rem Keep this file pure ASCII.

set "NEXT_DIR=next"
set "NEXT_SOLUTION=%NEXT_DIR%\AtbDuel.Next.slnx"
set "NEXT_TESTS_DEBUG=%NEXT_DIR%\tests\AtbDuel.Architecture.Tests\bin\Debug\net10.0\AtbDuel.Architecture.Tests.dll"
set "NEXT_TESTS_RELEASE=%NEXT_DIR%\tests\AtbDuel.Architecture.Tests\bin\Release\net10.0\AtbDuel.Architecture.Tests.dll"
set "NEXT_CONTRACTS_DEBUG=%NEXT_DIR%\tests\AtbDuel.Contracts.Tests\bin\Debug\net10.0\AtbDuel.Contracts.Tests.dll"
set "NEXT_CONTRACTS_RELEASE=%NEXT_DIR%\tests\AtbDuel.Contracts.Tests\bin\Release\net10.0\AtbDuel.Contracts.Tests.dll"
set "NEXT_KERNEL_DEBUG=%NEXT_DIR%\tests\AtbDuel.Kernel.Tests\bin\Debug\net10.0\AtbDuel.Kernel.Tests.dll"
set "NEXT_KERNEL_RELEASE=%NEXT_DIR%\tests\AtbDuel.Kernel.Tests\bin\Release\net10.0\AtbDuel.Kernel.Tests.dll"
set "NEXT_CHARACTERS_DEBUG=%NEXT_DIR%\tests\AtbDuel.Characters.Tests\bin\Debug\net10.0\AtbDuel.Characters.Tests.dll"
set "NEXT_CHARACTERS_RELEASE=%NEXT_DIR%\tests\AtbDuel.Characters.Tests\bin\Release\net10.0\AtbDuel.Characters.Tests.dll"
set "NEXT_INTEGRATION_DEBUG=%NEXT_DIR%\tests\AtbDuel.Integration.Tests\bin\Debug\net10.0\AtbDuel.Integration.Tests.dll"
set "NEXT_INTEGRATION_RELEASE=%NEXT_DIR%\tests\AtbDuel.Integration.Tests\bin\Release\net10.0\AtbDuel.Integration.Tests.dll"
set "NEXT_AUTHORITY_DEBUG=%NEXT_DIR%\tests\AtbDuel.Authority.Tests\bin\Debug\net10.0\AtbDuel.Authority.Tests.dll"
set "NEXT_AUTHORITY_RELEASE=%NEXT_DIR%\tests\AtbDuel.Authority.Tests\bin\Release\net10.0\AtbDuel.Authority.Tests.dll"
set "NEXT_SCALE_DEBUG=%NEXT_DIR%\tests\AtbDuel.Scale.Tests\bin\Debug\net10.0\AtbDuel.Scale.Tests.dll"
set "NEXT_SCALE_RELEASE=%NEXT_DIR%\tests\AtbDuel.Scale.Tests\bin\Release\net10.0\AtbDuel.Scale.Tests.dll"
set "NEXT_V3_COMPAT_DEBUG=%NEXT_DIR%\tests\AtbDuel.V3Compatibility.Tests\bin\Debug\net10.0\AtbDuel.V3Compatibility.Tests.dll"
set "NEXT_V3_COMPAT_RELEASE=%NEXT_DIR%\tests\AtbDuel.V3Compatibility.Tests\bin\Release\net10.0\AtbDuel.V3Compatibility.Tests.dll"
set "NEXT_RESOURCE_WORLD_TESTS_DEBUG=%NEXT_DIR%\tests\AtbDuel.ResourceWorld.Tests\bin\Debug\net10.0\AtbDuel.ResourceWorld.Tests.dll"
set "NEXT_RESOURCE_WORLD_TESTS_RELEASE=%NEXT_DIR%\tests\AtbDuel.ResourceWorld.Tests\bin\Release\net10.0\AtbDuel.ResourceWorld.Tests.dll"
set "NEXT_HOST_TESTS_DEBUG=%NEXT_DIR%\tests\AtbDuel.Host.Tests\bin\Debug\net10.0\AtbDuel.Host.Tests.dll"
set "NEXT_HOST_TESTS_RELEASE=%NEXT_DIR%\tests\AtbDuel.Host.Tests\bin\Release\net10.0\AtbDuel.Host.Tests.dll"
set "NEXT_CONTENT_TOOL_DEBUG=%NEXT_DIR%\tools\AtbDuel.ContentTool\bin\Debug\net10.0\AtbDuel.ContentTool.dll"
set "NEXT_CONTENT_PACK=%NEXT_DIR%\content\base.v2.json"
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

echo [verify] 1/3 next solution: build Debug and Release
dotnet build "%NEXT_SOLUTION%" -c Debug --nologo
if errorlevel 1 goto fail
dotnet build "%NEXT_SOLUTION%" -c Release --nologo
if errorlevel 1 goto fail

echo [verify] 2/3 next solution: content tool smoke
dotnet "%NEXT_CONTENT_TOOL_DEBUG%" validate "%NEXT_CONTENT_PACK%"
if errorlevel 1 goto fail

echo [verify] 3/3 next solution: all xunit v3 test executables (Debug and Release)
dotnet "%NEXT_TESTS_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_TESTS_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_CONTRACTS_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_CONTRACTS_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_KERNEL_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_KERNEL_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_CHARACTERS_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_CHARACTERS_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_INTEGRATION_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_INTEGRATION_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_AUTHORITY_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_AUTHORITY_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_SCALE_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_SCALE_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_V3_COMPAT_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_V3_COMPAT_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_RESOURCE_WORLD_TESTS_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_RESOURCE_WORLD_TESTS_RELEASE%"
if errorlevel 1 goto fail
dotnet "%NEXT_HOST_TESTS_DEBUG%"
if errorlevel 1 goto fail
dotnet "%NEXT_HOST_TESTS_RELEASE%"
if errorlevel 1 goto fail

echo [verify] OK
exit /b 0

:usage
echo.
echo ATB Next quality gate
echo   verify.bat            build and test ATB Next (Debug and Release)
echo   verify.bat --no-pause do not wait on failure
echo   Frozen prototype: ..\archive\atb-prototype-m0-m5\verify-legacy.bat
echo.
exit /b 0

:usage_error
echo Usage: verify.bat [--no-pause]
exit /b 2

:fail
echo [verify] FAILED
if defined PAUSE_ON_ERROR pause
exit /b 1
