# Repository audit and cleanup record

- Date: 2026-12-06
- Audited branch: v3/final-delivery
- Audit starting commit: bc0705a06fd9ec26e0c3fd555596cf368a454cfe
- Latest verified V3 CI at audit start: run 47639780581 (368/368 tests, Release 0 warnings/errors, HostSample Delivered=1/1)
- Scope: repository inventory and cross-project boundary review; deep review focused on V3 delivery, plus entrypoint/tooling checks for SPACE TACTICS and FPS World.

## Repository map

| Project | Responsibility | Current integration boundary |
|---|---|---|
| v3 | Rules world, Core, Contracts, Runtime, Web inspector, .NET HostSample | Contracts/Runtime are the intended public host API; Web still references Core directly |
| fps-world | Real-time combat integration prototype | Currently references V3 Core directly; it is not yet a Contracts/Runtime consumer |
| space | Standalone turn-based spaceship tactics prototype | Independent JavaScript project; does not depend on V3 |

## Verified V3 state

- Current branch HEAD at audit start: bc0705a06fd9ec26e0c3fd555596cf368a454cfe.
- PR #2 remains Draft/Open, targeting v3/workbench-instance-evolution.
- Latest completed V3 CI at audit start: run 47639780581; its workflow checked out PR merge commit 9d5999a4a86e4d8917fdab12e5dc9f1f0aee50c6.
- Release build succeeded with 0 warnings and 0 errors.
- Tests: 368 passed, 0 failed, 0 skipped.
- HostSample executed successfully, delivered 1/1, and printed HostIdentityRegistry mappings.
- Public API version remains 1.0.0-preview.2.
- GODOT-001 is P1 and not implemented. WEB-001 is P2, decided but not implemented. The formal 1.0.0 release gate is not met.

## Cleanup applied

1. Added this repository-level README entrypoint and project map.
2. Updated V3 README and delivery plan to the current CI evidence and accurately state the remaining Godot/Web/release work.
3. Corrected docs/00 index numbering and labelled the 2026-12-05 acceptance report as historical.
4. Rewrote docs/45 as a delivery-candidate report; removed the false implication that F5/F6 and formal release are complete.
5. Refreshed docs/33, docs/35, docs/36 and docs/37 to distinguish current evidence from older snapshots.
6. Removed SPACE TACTICS npm scripts that pointed to absent tools/arch-check.mjs and tools/content-check.mjs.
7. Changed SPACE TACTICS browser smoke default URL to resolve index.html relative to the test file, rather than a developer-specific D: drive path.
8. Updated SPACE.md to identify missing planned documents and scripts as absent, not as current build/test dependencies.

Historical reports and old audit notes are retained as evidence; they are not current status sources.

## Remaining cleanup / verification

- Wait for the CI run triggered by the cleanup commits; do not treat earlier 368/368 CI as validation of these later documentation and SPACE changes.
- Add or verify a lightweight SPACE TACTICS CI workflow for Node self-tests and build.
- Run SPACE TACTICS self-tests and build on CI; the Edge-based smoke test remains environment-specific.
- Decide whether fps-world remains an intentional direct-Core prototype or should migrate to Contracts/Runtime.
- Implement GODOT-001 in the actual Godot .NET game repository before claiming game-host integration.
- Implement WEB-001 only when P2 projection work is scheduled.
- Do not delete historical branches or reports while their purpose and PR dependencies remain unresolved.
