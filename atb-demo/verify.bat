@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"

rem atb-demo quality gate:
rem   1. governance checks (docs/ADR/ledger/README/frozen baseline hashes)
rem   2. prototype (frozen, M0-M5): Debug/Release build + tests
rem   3. next solution: Debug/Release build + architecture/contracts/kernel/characters/integration/authority/scale/v3-compat/host tests + content tool smoke
rem Usage:
rem   verify.bat            run all checks
rem   verify.bat --docs     governance checks only
rem   verify.bat --no-pause do not wait on failure (CI/automation)
rem Keep this file pure ASCII.

set "PROTO_SOLUTION=AtbDuel.slnx"
set "PROTO_TESTS_DEBUG=tests\AtbDuel.Tests\bin\Debug\net10.0\AtbDuel.Tests.dll"
set "PROTO_TESTS_RELEASE=tests\AtbDuel.Tests\bin\Release\net10.0\AtbDuel.Tests.dll"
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
set "DOCS_ONLY="

:parse_args
if /I "%~1"=="--docs" (
    set "DOCS_ONLY=1"
    shift
    goto parse_args
)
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

where python >nul 2>nul
if errorlevel 1 (
    echo [verify] python not found; governance checks need Python 3.
    goto fail
)

echo [verify] 1/5 governance checks
python scripts\check-governance.py
if errorlevel 1 goto fail
if defined DOCS_ONLY (
    echo [verify] OK ^(docs only^)
    exit /b 0
)

echo [verify] 2/5 prototype: build Debug and Release
dotnet build "%PROTO_SOLUTION%" -c Debug --nologo
if errorlevel 1 goto fail
dotnet build "%PROTO_SOLUTION%" -c Release --nologo
if errorlevel 1 goto fail

echo [verify] 3/5 prototype: run tests Debug and Release
rem xunit v3 test project is an Exe; .NET 10 SDK no longer supports dotnet test (VSTest).
dotnet "%PROTO_TESTS_DEBUG%"
if errorlevel 1 goto fail
dotnet "%PROTO_TESTS_RELEASE%"
if errorlevel 1 goto fail

echo [verify] 4/5 next solution: build Debug and Release
dotnet build "%NEXT_SOLUTION%" -c Debug --nologo
if errorlevel 1 goto fail
dotnet build "%NEXT_SOLUTION%" -c Release --nologo
if errorlevel 1 goto fail

echo [verify] 5/5 next solution: content tool smoke + architecture, contracts, kernel, characters, integration, authority, scale, v3 compatibility and host tests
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
dotnet "%NEXT_CONTENT_TOOL_DEBUG%" validate "%NEXT_CONTENT_PACK%"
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
echo atb-demo quality gate
echo   verify.bat            governance + prototype build/tests + next solution build/tests
echo   verify.bat --docs     governance checks only
echo   verify.bat --no-pause do not wait on failure
echo.
exit /b 0

:usage_error
echo Usage: verify.bat [--docs] [--no-pause]
exit /b 2

:fail
echo [verify] FAILED
if defined PAUSE_ON_ERROR pause
exit /b 1
