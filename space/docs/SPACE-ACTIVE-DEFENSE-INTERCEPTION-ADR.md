# Active Defense / Projectile Interception ADR

- Status: First deterministic domain/runtime slice implemented; manual response UI and optional provider resource costs remain deferred
- Scope: Space Domain / Battle Runtime only; do not modify `v3/`
- Related acceptance cases: T-018, T-019, T-020
- Related constraints: discrete BTU time, explicit response cost, non-recursive responses

## 1. Context

The current combat stack has three different defensive concepts which must not be conflated:

1. **Passive charged defense** (`ship.defense`): a flat reduction applied during Impact while charges remain.
2. **GuardShip** (`tacticalState.guarding`): a player-planned action which consumes the ship's action slot, restores stability, and reduces each incoming damage channel by 30% for the current round. It expires at RoundStart.
3. **Active projectile interception**: implemented as a deterministic provider-owned delayed reaction. It removes a selected projectile before Impact when the response completes in time; it is distinct from damage mitigation.

GuardShip is now mechanically effective and covered by Runtime/Combat tests. It is not a substitute for a point-defense or interception provider.

## 2. Recommended model

### 2.1 Provider-owned reaction

Interception belongs to an explicit provider (for example, a point-defense component), not to a generic ship-wide boolean. A provider definition should declare:

- stable `providerId` and owning `shipId`
- active/operational state
- interception radius and any line-of-sight requirement
- `responseBTU` (required, positive integer)
- `charges` and `capacityPerWindow`
- deterministic threat priority
- optional resource cost, declared by the provider rather than inferred

No provider is synthesized when a ship has none.

### 2.2 Trigger condition and cost

- Open a window only when at least one live hostile projectile enters the provider's eligible interception envelope and the provider is operational.
- No eligible projectile means no window, no BTU cost, no charge consumption, and no resource deduction.
- The response is scheduled as a distinct reaction event with explicit `responseBTU` cost. It consumes shared Battle time; it is not a free Impact modifier.
- If the response cannot complete before the projectile's Impact deadline, the projectile is not intercepted.
- Charge/resource costs are committed only after the provider and selected projectile are revalidated at the response event.

### 2.3 Multi-threat arbitration

All eligible threats for one provider/window are collected before any charge is consumed. Sort them by:

1. earliest `impactBTU`
2. highest declared threat score (initially `damage + shieldDamage`)
3. stable `projectileId` ascending

The provider may intercept at most `capacityPerWindow` threats and never more than its remaining charges. The same projectile cannot be intercepted twice. This avoids dependence on event insertion order.

If multiple providers overlap, resolve providers by declared priority descending, then stable `providerId`; each provider retains its own capacity and charges.

### 2.4 Failure and non-recursion

- A destroyed, disabled, missing, stale, or otherwise invalid provider fails closed. It does not silently become another provider or fall back to GuardShip/passive defense.
- A failed provider consumes no charge or optional resource cost.
- An interception response cannot trigger another interception response, counter-response, or recursive enemy response. It is a terminal leaf in the reaction chain.
- A successful interception removes the projectile before Impact and emits a stable `projectile.intercepted` fact containing the provider and projectile identities internally. Team Read Models must project only identities known to that team.

## 3. Alternatives considered

| Alternative | Decision | Reason |
|---|---|---|
| Treat GuardShip as projectile interception | Reject | GuardShip mitigates damage after a hit; it does not remove a projectile or express provider capacity |
| Automatically intercept every projectile in range | Reject | No explicit response cost, capacity arbitration, or provider-failure semantics |
| Resolve each projectile immediately in event insertion order | Reject | Multiple threats can consume charges nondeterministically relative to intended priority |
| Pause the browser and ask the player for a manual response | Defer | Requires a durable paused-window lifecycle, timeout policy, and UI response workflow; first slice should remain deterministic and host-independent |

## 4. First implementation slice

1. Add an explicit InterceptionProvider domain definition and validation.
2. Add a pre-Impact reaction collection point that batches all same-BTU projectile advances before choosing intercept candidates.
3. Schedule reaction completion at `currentBTU + responseBTU`; do not mutate projectile, charges, or resources before completion.
4. Revalidate provider state, projectile state, range, and line of sight at completion.
5. Apply deterministic arbitration and emit `projectile.intercepted` / `interception.unavailable` facts.
6. Project those facts through team-safe CombatLog and Read Model allowlists.
7. Add T-018 no-threat/no-cost, T-019 multi-threat/capacity, T-020 provider-failure/no-substitution, same-BTU order permutation, and non-recursion tests.

## 5. Explicit non-goals for this slice

- No random interception chance.
- No automatic substitution with another provider.
- No implicit energy/ammunition cost.
- No UI pause/manual reaction prompt.
- No changes to V3 authority or files under `v3/`.

## 6. Acceptance boundary

This ADR does not claim active interception is implemented. It freezes the recommended semantics for implementation planning. The first implementation remains deterministic under same-BTU command insertion-order permutation and preserves the existing rule that reaction chains do not recurse. Provider candidates are allocated in priority order; a projectile reserved by a provider that later fails is marked failed for this response attempt and is not silently reassigned to a lower-priority provider. Each provider may have one outstanding response window; additional threats can be collected in a later window. Only explicitly declared charges are consumed after completion-time revalidation; this slice declares no implicit energy/ammunition cost.


## 7. Implementation record — 2026-12-05

- Added `createInterceptionProvider` validation and the `BattleSim` `interceptionProviders` constructor option; `BattleRuntime` forwards explicit provider definitions. No ship receives a provider by default.
- After all same-BTU projectile advances, eligible hostile threats are collected using provider radius and optional line of sight. A distinct `interception.resolve` event is scheduled at `currentBTU + responseBTU`.
- Completion revalidates provider activation, owning ship operational state, remaining charges, projectile existence, hostile ownership, deadline, radius, and line of sight. Invalid providers fail closed and do not consume charges.
- Multi-provider allocation is priority-descending then provider ID; each provider reserves up to its per-window capacity/charges. A failed reservation is not silently substituted onto a lower-priority provider. Within a provider, candidates are ordered by earliest impact, descending total damage, then stable projectile ID.
- Team Read Models expose successful/failed interception only to the provider's owning team and omit hostile owner/projectile identities. Formal HUD narration is wired.
- No manual UI pause, random chance, or implicit resource cost was introduced. Domain and integration regression tests are authored; they have not yet been executed.
