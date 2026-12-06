# space-game

This repository contains three related but independently runnable projects. The V3 rules engine is shared by the V3 Web inspector and the FPS integration prototype, while SPACE TACTICS is a separate JavaScript tactics prototype.

## Projects

| Directory | Purpose | Main technology | Entry point |
|---|---|---|---|
| [v3/](v3/README.md) | V3 rules world, public Contracts/Runtime API, Web inspector and host sample | .NET 10 / C# | [V3 guide](v3/README.md) |
| [fps-world/](fps-world/README.md) | Real-time combat integration prototype driven directly by V3 Core/Scheduler | .NET 10 / C# + browser JS | [FPS World guide](fps-world/README.md) |
| [space/](space/SPACE.md) | Standalone turn-based spaceship tactics prototype; independent of V3 | JavaScript / HTML / CSS | [SPACE TACTICS guide](space/SPACE.md) |

## Quick start

### V3
```powershell
dotnet build v3/JarSystem.V3.slnx -c Release
dotnet test v3/JarSystem.V3.slnx -c Release
dotnet run --project v3/samples/JarSystem.V3.HostSample/JarSystem.V3.HostSample.csproj -c Release
```

The current V3 public API is preview (1.0.0-preview.2). The Console HostSample demonstrates Contracts/Runtime integration; it is not a Godot adapter. See [V3 task status](v3/docs/33-V3未完成工作总清单.md) and [delivery candidate report](v3/docs/45-V3最终交付验收报告.md).

### FPS World
```powershell
dotnet run --project fps-world/FpsWorld.csproj -c Release
```

Open http://127.0.0.1:5090. This prototype currently references V3 Core directly; it is not yet a consumer of the Contracts/Runtime public API.

### SPACE TACTICS
```powershell
cd space
npm test
npm run build
```

Open space/index.html directly or use npm start to launch the local server.

## Audit record

See [REPOSITORY-AUDIT.md](REPOSITORY-AUDIT.md) for the current project map, verified V3 state, cleanup decisions and remaining cross-project work.

## CI

- .github/workflows/v3-ci.yml: V3 solution build, tests and standalone HostSample execution.
- .github/workflows/fps-world-ci.yml: FPS World build, V3 integration self-test, JavaScript syntax and HTTP smoke test.
- .github/workflows/space-ci.yml: SPACE TACTICS Node self-tests, bundle build and syntax check.

SPACE TACTICS CI runs Node self-tests, builds the browser bundle and checks bundle syntax. The Edge-based end-to-end smoke test remains an optional local check.

## Boundaries

- V3 Core owns its domain rules and world state.
- Contracts/Runtime are the intended public .NET host boundary.
- FPS World is an integration prototype and currently uses Core directly.
- SPACE TACTICS is a separate game prototype and does not depend on V3.
