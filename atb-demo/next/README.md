# ATB Next

This directory is the active ATB Duel implementation. The frozen historical prototype is outside this solution and is not part of the default build or verification path.

## Entry points

From `atb-demo/`:

- `play.bat` builds and starts the current Host on port 5188.
- `verify.bat` builds and runs the ATB Next test matrix in Debug and Release.

## Build

Run from this directory:

```powershell
dotnet restore AtbDuel.Next.slnx
dotnet build AtbDuel.Next.slnx --configuration Debug
dotnet build AtbDuel.Next.slnx --configuration Release
```

The project targets .NET 10. The repository-level CI workflow is `.github/workflows/atb-next-ci.yml`; it additionally checks content validation, browser scripts, Host browser E2E, architecture invariants, cross-layer integration, Windows launcher behavior and the scale budget.

## Main project boundaries

- `AtbDuel.Contracts`: public command, state and event contracts.
- `AtbDuel.Kernel`: deterministic battle state, targeting, action execution and damage settlement.
- `AtbDuel.Characters`: content definitions, character instances, equipment and character-domain rules.
- `AtbDuel.ResourceWorld.*`: resource-world contracts, deterministic core and runtime implementation.
- `AtbDuel.Authority`: authoritative session, command validation, state transitions and replay digest.
- `AtbDuel.Transport`: transport-facing adapters.
- `AtbDuel.Host`: local HTTP host, web UI, session coordination and player collection persistence.

## Test execution

The test projects use xUnit v3 executable output. Do not assume `dotnet test` is sufficient: the CI workflow launches each built test DLL directly. To run one suite after building Release:

```powershell
dotnet tests/AtbDuel.Host.Tests/bin/Release/net10.0/AtbDuel.Host.Tests.dll
```

Use the CI workflow as the authoritative full test matrix. A successful build alone is not a test pass.

## Current project documentation

- [ATB Next repair and cleanup ledger](../../../docs/ATB%20Next%20项目修复与清理总台账.md)
- [Host transcript and replay responsibility matrix](../../../docs/ATB%20Next%20Host%20转录与回放责任矩阵.md)
- [Architecture review snapshot](../../../docs/ATB当前架构总览与查漏补缺.md)
