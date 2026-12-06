# Repository audit and cleanup record

- Date: 2026-12-06
- Audited branch: v3/final-delivery
- Audit starting commit: bc0705a06fd9ec26e0c3fd555596cf368a454cfe
- Latest verified V3 CI: run 47642419533 (368/368 tests, Release 0 warnings/errors, HostSample Delivered=1/1)
- Latest verified SPACE TACTICS CI: run 47642419613 (23/23 self-tests, bundle rebuild produced no diff, 24 modules / 131.2 KB, syntax check passed)
- Latest verified FPS World CI: run 47642419544 (Release build, integration self-test, JavaScript syntax and HTTP smoke test passed)
- Scope: repository inventory and cross-project boundary review; deep review focused on V3 delivery, plus entrypoint/tooling checks for SPACE TACTICS and FPS World.

## Repository map

| Project | Responsibility | Current integration boundary |
|---|---|---|
| v3 | Rules world, Core, Contracts, Runtime, Web inspector, .NET HostSample | Contracts/Runtime are the intended public host API; Web still references Core directly |
| fps-world | Real-time combat integration prototype | Currently references V3 Core directly; it is not yet a Contracts/Runtime consumer |
| space | Standalone turn-based spaceship tactics prototype | Independent JavaScript project; does not depend on V3 |

## Verified V3 state

- Audit starting HEAD: bc0705a06fd9ec26e0c3fd555596cf368a454cfe. Latest fully verified validation baseline: da9c95b9837cfb891e391a6a8c8d1b2b385118a5.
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
9. Fixed SPACE TACTICS mode-toggle return-contract bug and added skill/melee phase gates with three new tests.
10. Normalized source line endings in the SPACE bundle builder, removed blank-line trailing whitespace from the committed bundle, and made CI assert the bundle is reproducible.
9. Upgraded checkout/setup-dotnet/setup-node actions to major versions v7/v6/v7 with Node 24 support; all three workflows passed on the same validation baseline.
10. Fixed SPACE TACTICS mode-switch UI return-contract handling, enforced skill/melee phase gates, restricted writable window.__pt to ?debug=1, normalized bundle build line endings, and made CI assert committed bundle reproducibility.

Historical reports and old audit notes are retained as evidence; they are not current status sources.

## Branch hygiene

- PR #1 remains Draft/Open: `v3/event-model-contract` → `main`.
- PR #2 remains Draft/Open: `v3/final-delivery` → `v3/workbench-instance-evolution`.
- `discussion/v3-event-model` is 10 commits behind `v3/event-model-contract` and has no open PR; it is a stale-branch deletion candidate, but was not deleted.
- `feature/space-battle-integration` is retained because its unique commit and ongoing use have not been fully resolved.
- No remote branches were deleted in this cleanup.

## Remaining cleanup / verification

- V3, SPACE TACTICS and FPS World workflows all passed on validation baseline 5edf8af07e32405d6cf70e581f5d1a9faca50fee (runs 47642255747, 47642255703 and 47642255728). The Edge-based SPACE TACTICS end-to-end smoke test remains environment-specific and was not run in CI.
- Decide whether fps-world remains an intentional direct-Core prototype or should migrate to Contracts/Runtime.
- Implement GODOT-001 in the actual Godot .NET game repository before claiming game-host integration.
- Complete CORE-AUDIT-001: this round reviewed critical World/Zone/Workbench/Execution/Scheduler/Model/Monitor/OrderDemand paths, but did not claim every Core write entry/callsite has been exhaustively audited.
- SPACE TACTICS still has architecture debt: AI planning side effects and UI/render writes into shared state remain; writable window.__pt is now limited to explicit ?debug=1. See space/docs/ARCHITECTURE-AUDIT-01.md §13.
- Implement WEB-001 only when P2 projection work is scheduled.
- Do not delete historical branches or reports while their purpose and PR dependencies remain unresolved.
