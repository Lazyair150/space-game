import test from 'node:test';
import assert from 'node:assert/strict';
import { BattleRuntime, createV3AdapterPort } from '../src/battle/runtime.js';
import { createTerrainBoard } from '../src/battle/terrain-domain.js';
import { createShipBlueprint, createComponentDefinition, assembleShip } from '../src/battle/ship-assembly.js';
import { MAX_RESOURCE } from '../src/config.js';
import { createV3Adapter, createV3WorldPulsePort } from '../src/battle/v3-adapter.js';
import { createEffect, resolveEffectBatch, createWeapon } from '../src/battle/combat.js';

const skill = { id: 'overload', name: '过载', damage: 10, shieldDamage: 2, range: 5 };

function makeRuntime({ withV3Port = false } = {}) {
  const port = withV3Port ? {
    isEligible: (shipId) => shipId === 'A-1',
    submit: (request) => ({
      status: 'accepted',
      payload: {
        worldId: 'world:A-1',
        worldVersion: 2,
        readyOrders: [{ orderRef: 'order:overload', executionId: 'exec:1', state: 'Ready' }],
        requestId: request.requestId,
      },
    }),
  } : null;
  return new BattleRuntime({
    battleId: 'r1',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 5, position: { x: 0, y: 0 }, weapon: { id: 'test-weapon', damage: 1, range: 5, projectileBTU: 1 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 5, position: { x: 2, y: 0 } },
    ],
    roundLength: 20,
    pulseTimes: [1],
    kMax: 1,
    skills: [skill],
    port,
  });
}

test('accepted V3 Tick commits its Inbox result without auto-releasing a tactical skill', () => {
  const runtime = makeRuntime({ withV3Port: true });
  const batch = runtime.step();
  assert.equal(batch.phase, 'Pulse');
  assert.equal(runtime.pulse.kRemaining('A-1'), 0);
  assert.equal(runtime.pulse.pendingRequestIds.length, 0);
  assert.equal(runtime.actions.size, 0);
  assert.equal(runtime.sim.projectiles.size, 0);
  assert.equal(runtime.snapshot().v3.inbox.length, 1);
  assert.equal(runtime.snapshot().v3.inbox[0].readyOrderCount, 1);
  assert.equal(runtime.trace.some((entry) => entry.kind === 'v3.tick.inbox-committed'), true);
  runtime.pulse.close();
});

test('rejected pulse does not consume K and does not schedule a skill', () => {
  const runtime = makeRuntime({ withV3Port: false });
  runtime.step();
  assert.equal(runtime.pulse.kRemaining('A-1'), 1);
  assert.equal(runtime.sim.timeline.pendingCount, 2);
});

test('runtime exposes one clock for pulse and combat', () => {
  const runtime = makeRuntime({ withV3Port: true });
  runtime.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1', btu: 2 });
  runtime.step();
  assert.equal(runtime.timeline.currentBTU, 1);
  runtime.step();
  assert.equal(runtime.timeline.currentBTU, 2);
});

function makeAssembly({ id, team, position }) {
  const blueprint = createShipBlueprint({
    id,
    driverLiquid: 'yang',
    slots: [{ slotId: 'core', kind: 'utility' }],
    baseCapabilities: [],
  });
  const core = createComponentDefinition({
    id: `${id}:core`,
    slotKind: 'utility',
    capabilities: [
      { capability: 'hull', parameters: { maxHp: 40 } },
      { capability: 'shield', parameters: { maxShield: 14 } },
      { capability: 'energy', parameters: { capacity: 3 } },
      { capability: 'weapon', parameters: { damage: 6, range: 4, projectileBTU: 1, guidanceMode: 'homing', guidanceRange: 6 } },
    ],
  });
  return assembleShip({
    blueprint,
    definitions: [core],
    installations: [{ instanceId: `${id}:core:1`, definitionId: `${id}:core`, slotId: 'core' }],
  });
}

test('assembled ships derive hull, shield, energy and weapon from capabilities', () => {
  const runtime = new BattleRuntime({
    battleId: 'assembly',
    assembly: [
      { assembly: makeAssembly({ id: 'A', team: 'A' }), team: 'A', position: { x: 1, y: 1 } },
      { assembly: makeAssembly({ id: 'B', team: 'B' }), team: 'B', position: { x: 6, y: 1 } },
    ],
    roundLength: 20,
    pulseTimes: [1],
    kMax: 1,
  });
  const a = runtime.sim.getShip('A-1');
  assert.equal(a.maxHull, 40);
  assert.equal(a.maxShield, 14);
  assert.equal(a.weapon.damage, 6);
  assert.equal(a.weapon.guidanceMode, 'homing');
  assert.equal(a.weapon.guidanceRange, 6);
  assert.equal(runtime.resources.available('energy:A-1'), 3);
  assert.equal(runtime.snapshot().portConnected, false);
});

test('runtime projectile snapshot preserves homing mode and current lock state', () => {
  const runtime = makeRuntime();
  runtime.sim.getShip('A-1').weapon = createWeapon({
    id: 'homing-snapshot', damage: 5, range: 5, projectileBTU: 3,
    guidanceMode: 'homing', guidanceRange: 4,
  });
  runtime.sim.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1', btu: 0 });
  runtime.sim.step();
  const projectile = runtime.snapshot().projectiles[0];
  assert.equal(projectile.guidanceMode, 'homing');
  assert.equal(projectile.guidanceState, 'locked');
  runtime.pulse.close();
});

test('a connected port participates in the pulse decision without scheduling a skill', () => {
  const runtime = makeRuntime({ withV3Port: true });
  runtime.step();
  assert.equal(runtime.pulse.kRemaining('A-1'), 0);
  assert.equal(runtime.actions.size, 0);
  assert.equal(runtime.snapshot().portConnected, true);
  assert.equal(runtime.snapshot().v3.inbox[0].readyOrderCount, 1);
  runtime.pulse.close();
});

test('movement commits at its scheduled BTU and updates the ship position', () => {
  const runtime = makeRuntime({ withV3Port: false });
  const plan = runtime.scheduleMove({
    shipId: 'A-1',
    destination: { x: 1, y: 0 },
    segmentBTU: 2,
  });
  assert.equal(plan.state, 'ready');
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 0, y: 0 });
  runtime.step();
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 0, y: 0 });
  runtime.step();
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 1, y: 0 });
  assert.equal(runtime.snapshot().movement.length, 0);
});

test('per-round action state initializes, rolls back uncommitted movement, and resets at RoundStart', () => {
  const runtime = new BattleRuntime({
    battleId: 'round-action-state',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 4, y: 0 } },
    ],
    roundLength: 20,
    pulseTimes: [1],
    kMax: 0,
  });

  const initial = runtime.snapshot().ships.find((ship) => ship.id === 'A-1').actionState;
  assert.deepEqual(initial, { hasMoved: false, hasActed: false, hasModeSwitched: false });

  runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }],
    segmentBTU: 2,
  });
  assert.equal(runtime.snapshot().ships.find((ship) => ship.id === 'A-1').actionState.hasMoved, true);
  assert.equal(runtime.cancelMove({ shipId: 'A-1' }), true);
  assert.equal(runtime.snapshot().ships.find((ship) => ship.id === 'A-1').actionState.hasMoved, false);

  runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }],
    segmentBTU: 2,
  });
  runtime.step(); // Pulse at BTU 1 schedules the next RoundStart.
  runtime.step(); // Movement commits at BTU 2.
  assert.equal(runtime.snapshot().ships.find((ship) => ship.id === 'A-1').actionState.hasMoved, true);
  assert.throws(() => runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 1, y: 0 }, { x: 2, y: 0 }],
    segmentBTU: 1,
  }), { code: 'ROUND_ACTION_SPENT' });

  runtime.step(); // RoundStart at BTU 20 resets per-round slots.
  assert.deepEqual(
    runtime.snapshot().ships.find((ship) => ship.id === 'A-1').actionState,
    { hasMoved: false, hasActed: false, hasModeSwitched: false },
  );
  runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 1, y: 0 }, { x: 2, y: 0 }],
    segmentBTU: 1,
  });
});


test('invalid assembly is rejected before the battle starts', () => {
  assert.throws(
    () => new BattleRuntime({
      battleId: 'bad',
      assembly: [{ nope: true }, { nope: true }],
    }),
    /assembly/i,
  );
});

test('V3 adapter decisions are pre-resolved and consumed by the sync port', async () => {
  const adapter = {
    async submit(request) {
      return { status: 'accepted', payload: { worldId: 'world:A-1', readyOrders: [{ orderRef: 'order:overload', state: 'Ready' }], requestId: request.requestId } };
    },
  };
  const port = createV3AdapterPort(adapter);
  assert.equal(port.submit({ requestId: 'r1' }).status, 'unknown');
  await port.resolve({ requestId: 'r1' });
  const decision = port.submit({ requestId: 'r1' });
  assert.equal(decision.status, 'accepted');
  assert.equal(decision.payload.readyOrders[0].orderRef, 'order:overload');
  assert.equal(port.pending(), 0);
});


test('a multi-segment route commits one segment per segment BTU', () => {
  const runtime = makeRuntime({ withV3Port: false });
  const plan = runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 0, y: 1 }, { x: 0, y: 2 }],
    segmentBTU: 2,
  });
  assert.equal(plan.totalSegments, 2);
  runtime.step();
  runtime.step();
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 0, y: 1 });
  runtime.step();
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 0, y: 2 });
});


test('same-BTU contested destinations block every mover using one occupancy snapshot', () => {
  const runtime = new BattleRuntime({
    battleId: 'contested',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 2, y: 0 } },
    ],
    pulseTimes: [10],
    grid: undefined,
  });
  runtime.scheduleMove({ shipId: 'A-1', waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }], segmentBTU: 1 });
  runtime.scheduleMove({ shipId: 'B-1', waypoints: [{ x: 2, y: 0 }, { x: 1, y: 0 }], segmentBTU: 1 });
  runtime.step();
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 0, y: 0 });
  assert.deepEqual(runtime.sim.getShip('B-1').position, { x: 2, y: 0 });
  assert.equal(runtime.snapshot().movement.length, 0);
});

test('runtime uses TerrainBoard for movement and rejects ships spawned in blocked cells', () => {
  const terrainBoard = createTerrainBoard({
    id: 'map',
    cells: [[{ kind: 'deck' }, { kind: 'crate' }, { kind: 'deck' }]],
  });
  const runtime = new BattleRuntime({
    battleId: 'terrain-runtime',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 2, y: 0 } },
    ],
    terrainBoard,
    pulseTimes: [10],
  });
  assert.throws(() => runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }],
    segmentBTU: 1,
  }), /不可通行格/);
  assert.throws(() => new BattleRuntime({
    battleId: 'bad-spawn',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 1, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 2, y: 0 } },
    ],
    terrainBoard,
  }), /初始位置无效/);
});


test('runtime rejects movement routes with stale origins and duplicate active plans', () => {
  const runtime = makeRuntime({ withV3Port: false });
  assert.throws(() => runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 1, y: 0 }, { x: 2, y: 0 }],
    segmentBTU: 1,
  }), { code: 'INVALID_ROUTE_ORIGIN' });
  runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }],
    segmentBTU: 2,
  });
  assert.throws(() => runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 0, y: 1 }],
    segmentBTU: 2,
  }), { code: 'MOVEMENT_ALREADY_SCHEDULED' });
});


test('runtime cancels all uncommitted movement segments without changing position', () => {
  const runtime = makeRuntime({ withV3Port: false });
  const before = runtime.timeline.pendingCount;
  runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 0, y: 1 }, { x: 0, y: 2 }],
    segmentBTU: 2,
  });
  assert.equal(runtime.timeline.pendingCount, before + 2);
  assert.equal(runtime.cancelMove({ shipId: 'A-1' }), true);
  assert.equal(runtime.timeline.pendingCount, before);
  assert.equal(runtime.cancelMove({ shipId: 'A-1' }), false);
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 0, y: 0 });
  assert.equal(runtime.snapshot().movement.length, 0);
});


test('player skill resolves locked coverage after same-BTU enemy movement', () => {
  const terrainBoard = createTerrainBoard({
    id: 'skill-lock',
    cells: [
      [{ kind: 'deck' }, { kind: 'deck' }, { kind: 'deck' }, { kind: 'deck' }],
      [{ kind: 'deck' }, { kind: 'deck' }, { kind: 'deck' }, { kind: 'deck' }],
    ],
  });
  const runtime = new BattleRuntime({
    battleId: 'skill-lock',
    ships: [
      {
        id: 'player', team: 'A', hull: 100, shield: 0, position: { x: 0, y: 0 },
        vision: 5, stability: 3, skillIds: ['arc'], resources: { charge: 2, heat: 0 },
      },
      { id: 'enemy', team: 'B', hull: 50, shield: 0, position: { x: 2, y: 0 }, movement: 2, vision: 5 },
    ],
    terrainBoard,
    pulseTimes: [10],
  });
  runtime.schedulePlayerSkill({ playerId: 'player', skillId: 'arc', targetCell: { x: 2, y: 0 }, btu: 1 });
  runtime.scheduleMove({
    shipId: 'enemy',
    waypoints: [{ x: 2, y: 0 }, { x: 2, y: 1 }],
    segmentBTU: 1,
  });
  runtime.step();
  assert.deepEqual(runtime.sim.getShip('enemy').position, { x: 2, y: 1 });
  let resolutionSteps = 0;
  while (runtime.hasPendingPlayerSkills() && resolutionSteps < 20) {
    runtime.step();
    resolutionSteps += 1;
  }
  assert.equal(runtime.hasPendingPlayerSkills(), false);
  assert.equal(runtime.sim.getShip('enemy').hull, 50);
  assert.equal(runtime.trace.some((event) => event.kind === 'legacy.player-skill.released' && event.missedTargets.includes('enemy')), true);
});


test('runtime commits RoundStart, reapplies terrain regeneration and schedules recurring pulses', () => {
  const terrainBoard = createTerrainBoard({
    id: 'round-regeneration',
    cells: [[{ kind: 'coolant' }, { kind: 'deck' }]],
  });
  const runtime = new BattleRuntime({
    battleId: 'round-regeneration',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 }, resources: { charge: 3, heat: 3 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 1, y: 0 }, resources: { charge: 4, heat: 4 } },
    ],
    terrainBoard,
    roundLength: 20,
    pulseTimes: [5, 10, 15],
    kMax: 0,
  });

  assert.deepEqual(runtime.sim.getShip('A-1').resources, { charge: 3, heat: 3 });
  assert.deepEqual(runtime.sim.getShip('B-1').resources, { charge: 4, heat: 4 });
  runtime.step();
  runtime.step();
  runtime.step();
  assert.equal(runtime.timeline.currentBTU, 15);
  assert.equal(runtime.timeline.pendingCount, 4);
  const boundary = runtime.step();
  assert.equal(boundary.phase, 'RoundStart');
  assert.equal(boundary.btu, 20);
  assert.equal(runtime.pulse.roundIndex, 1);
  assert.deepEqual(runtime.sim.getShip('A-1').resources, { charge: 4, heat: 2 });
  assert.deepEqual(runtime.sim.getShip('B-1').resources, { charge: 5, heat: 5 });
  assert.equal(runtime.trace.some((entry) => entry.kind === 'round.started' && entry.roundIndex === 1), true);
  runtime.step();
  assert.equal(runtime.timeline.currentBTU, 25);
  runtime.pulse.close();
});


test('team read model hides unexplored terrain and keeps expiring last-known enemy ghosts', () => {
  const runtime = new BattleRuntime({
    battleId: 'intel-projection',
    ships: [
      { id: 'player', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 }, vision: 2 },
      { id: 'enemy', team: 'B', hull: 30, shield: 0, position: { x: 4, y: 0 }, vision: 2 },
    ],
    roundLength: 20,
    pulseTimes: [5, 10, 15],
    kMax: 0,
    grid: undefined,
  });
  let view = runtime.snapshotForTeam('A');
  assert.equal(view.ships.some((ship) => ship.id === 'enemy'), false);
  assert.equal(view.board.cells[0][4].kind, 'unknown');
  assert.equal(view.intel.visibleCells[0][0], true);
  assert.equal(view.intel.visibleCells[0][4], false);

  runtime.scheduleMove({
    shipId: 'enemy',
    waypoints: [{ x: 4, y: 0 }, { x: 3, y: 0 }, { x: 2, y: 0 }],
    segmentBTU: 1,
  });
  while (runtime.hasPendingMovement()) runtime.step();
  view = runtime.snapshotForTeam('A');
  assert.equal(view.ships.some((ship) => ship.id === 'enemy'), true);

  // The same ship may move again only after the next authoritative RoundStart.
  while (runtime.timeline.currentBTU < 20) runtime.step();
  assert.equal(runtime.snapshot().ships.find((ship) => ship.id === 'enemy').actionState.hasMoved, false);

  runtime.scheduleMove({
    shipId: 'enemy',
    waypoints: [{ x: 2, y: 0 }, { x: 3, y: 0 }, { x: 4, y: 0 }],
    segmentBTU: 1,
  });
  while (runtime.hasPendingMovement()) runtime.step();
  view = runtime.snapshotForTeam('A');
  assert.equal(view.ships.some((ship) => ship.id === 'enemy'), false);
  assert.equal(view.intel.knownContacts.length, 1);
  assert.deepEqual(view.intel.ghosts[0].position, { x: 2, y: 0 });
  assert.equal(view.intel.ghosts[0].ghostTurns, 3);

  runtime.step();
  runtime.step();
  runtime.step();
  const roundStart = runtime.step();
  assert.equal(roundStart.phase, 'RoundStart');
  view = runtime.snapshotForTeam('A');
  assert.equal(view.intel.ghosts[0].ghostTurns, 2);
  runtime.pulse.close();
});


test('objective progress is derived from authoritative ship destruction state', () => {
  const runtime = new BattleRuntime({
    battleId: 'objective-progress',
    ships: [
      { id: 'player', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 },
        weapon: { id: 'finisher', damage: 10, shieldDamage: 0, range: 5, projectileBTU: 0 } },
      { id: 'enemy', team: 'B', hull: 5, shield: 0, position: { x: 1, y: 0 } },
    ],
    roundLength: 20, pulseTimes: [5], kMax: 0,
    objectives: [{ id: 'clear-hostiles', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1, title: '清除敌方单位' }],
  });
  assert.equal(runtime.snapshot().objectives[0].state, 'active');
  runtime.scheduleWeapon({ attackerId: 'player', targetId: 'enemy', btu: 1 });
  runtime.step();
  runtime.step();
  const objective = runtime.snapshot().objectives[0];
  assert.equal(objective.progress, 1);
  assert.equal(objective.remaining, 0);
  assert.equal(objective.state, 'completed');
  runtime.pulse.close();
});


test('legacy player overheat damages hull after terrain regeneration at RoundStart', () => {
  const terrainBoard = createTerrainBoard({
    id: 'overheat-deck',
    cells: [[{ kind: 'deck' }, { kind: 'deck' }]],
  });
  const runtime = new BattleRuntime({
    battleId: 'overheat-round-start',
    ships: [
      { id: 'player', team: 'A', legacyKind: 'player', hull: 30, shield: 0,
        position: { x: 0, y: 0 }, resources: { charge: 2, heat: MAX_RESOURCE - 1 } },
      { id: 'enemy', team: 'B', hull: 30, shield: 0, position: { x: 1, y: 0 } },
    ],
    terrainBoard,
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  assert.equal(runtime.sim.getShip('player').hull, 30);
  runtime.step();
  runtime.step();
  runtime.step();
  const boundary = runtime.step();
  assert.equal(boundary.phase, 'RoundStart');
  const player = runtime.sim.getShip('player');
  assert.equal(player.resources.heat, MAX_RESOURCE);
  assert.equal(player.hull, 24);
  assert.equal(runtime.snapshot().stats.overheat, 1);
  assert.equal(runtime.trace.some((entry) => entry.kind === 'legacy.overheat'), true);
  runtime.pulse.close();
});


test('mecha melee is a pending Impact action and revalidates adjacency at resolution', () => {
  const runtime = new BattleRuntime({
    battleId: 'melee-pending',
    ships: [
      { id: 'player', team: 'A', mode: 'mecha', hull: 30, shield: 0, stability: 3,
        position: { x: 0, y: 0 } },
      { id: 'enemy', team: 'B', hull: 50, shield: 0, stability: 3,
        position: { x: 1, y: 0 } },
    ],
    roundLength: 20, pulseTimes: [5], kMax: 0,
  });
  const planned = runtime.scheduleMeleeAttack({ playerId: 'player', btu: 1 });
  assert.equal(planned.targetId, 'enemy');
  assert.equal(runtime.hasPendingMelee(), true);
  runtime.step();
  assert.equal(runtime.hasPendingMelee(), false);
  assert.equal(runtime.sim.getShip('enemy').hull, 20);
  assert.equal(runtime.sim.getShip('enemy').stability, 2);
  assert.equal(runtime.trace.some((entry) => entry.kind === 'legacy.player-melee.hit'), true);
  runtime.pulse.close();
});


test('movement admission enforces legacy stability-adjusted allowance', () => {
  const runtime = new BattleRuntime({
    battleId: 'movement-stability-limit',
    ships: [
      { id: 'player', team: 'A', legacyKind: 'player', movement: 4, stability: 2,
        hull: 30, shield: 0, position: { x: 0, y: 0 } },
      { id: 'enemy', team: 'B', movement: 2, stability: 3,
        hull: 30, shield: 0, position: { x: 7, y: 4 } },
    ],
    pulseTimes: [10], kMax: 0,
  });
  const allowed = runtime.scheduleMove({
    shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }, { x: 3, y: 0 }],
    segmentBTU: 1,
  });
  assert.equal(allowed.totalSegments, 3);
  runtime.cancelMove({ shipId: 'player' });
  assert.throws(() => runtime.scheduleMove({
    shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }, { x: 3, y: 0 }, { x: 4, y: 0 }],
    segmentBTU: 1,
  }), { code: 'MOVEMENT_LIMIT_EXCEEDED' });
  runtime.pulse.close();

  const disabled = new BattleRuntime({
    battleId: 'movement-stability-disabled',
    ships: [
      { id: 'player', team: 'A', legacyKind: 'player', movement: 4, stability: 1,
        hull: 30, shield: 0, position: { x: 0, y: 0 } },
      { id: 'enemy', team: 'B', hull: 30, shield: 0, position: { x: 7, y: 4 } },
    ],
    pulseTimes: [10], kMax: 0,
  });
  assert.throws(() => disabled.scheduleMove({
    shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }],
    segmentBTU: 1,
  }), { code: 'MOVEMENT_LIMIT_EXCEEDED' });
  disabled.pulse.close();
});


test('enemy movement plan may still lock a Telegraph before unified Movement and Impact resolution', () => {
  const runtime = new BattleRuntime({
    battleId: 'enemy-move-and-attack',
    ships: [
      { id: 'player', team: 'A', hull: 100, shield: 0, position: { x: 0, y: 0 }, vision: 7 },
      { id: 'enemy', team: 'B', hull: 60, shield: 0, position: { x: 2, y: 0 }, vision: 5,
        movement: 3, stability: 3, skillIds: ['laser'], resources: { charge: 1, heat: 0 } },
    ],
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  runtime.scheduleMove({
    shipId: 'enemy',
    waypoints: [{ x: 2, y: 0 }, { x: 3, y: 0 }, { x: 4, y: 0 }],
    segmentBTU: 1,
  });
  const plans = runtime.lockEnemyTelegraphs({ playerId: 'player' });
  assert.equal(plans.length, 1);
  assert.deepEqual(plans[0].lockedOriginPosition, { x: 4, y: 0 });
  assert.equal(runtime.snapshot().ships.find((ship) => ship.id === 'enemy').actionState.hasMoved, true);
  assert.equal(runtime.snapshot().ships.find((ship) => ship.id === 'enemy').actionState.hasActed, true);
  const lockedRound = runtime.commitRound();
  assert.equal(lockedRound.roundPhase, 'Locked');
  assert.equal(runtime.hasPendingRoundResolution(), true);
  const pending = runtime.resolveEnemyTelegraphs();
  assert.equal(pending[0].impactBTU, 2);
  runtime.step(); // First movement segment; the Telegraph must not fire early.
  assert.deepEqual(runtime.sim.getShip('enemy').position, { x: 3, y: 0 });
  assert.equal(runtime.sim.getShip('player').hull, 100);
  runtime.step(); // Final Movement segment commits at BTU 2.
  assert.deepEqual(runtime.sim.getShip('enemy').position, { x: 4, y: 0 });
  assert.equal(runtime.sim.getShip('player').hull, 100);
  runtime.step(); // Impact follows Movement in the same BTU batch sequence.
  assert.equal(runtime.sim.getShip('player').hull, 90);
  runtime.pulse.close();
});

test('stunned units skip the next round and cannot plan movement or attacks', () => {
  const runtime = new BattleRuntime({
    battleId: 'stunned-round',
    ships: [
      { id: 'player', team: 'A', hull: 100, shield: 0, position: { x: 0, y: 0 }, vision: 7 },
      { id: 'enemy', team: 'B', hull: 60, shield: 0, position: { x: 2, y: 0 }, vision: 5,
        movement: 3, stability: 3, skillIds: ['laser'], resources: { charge: 1, heat: 0 },
        tacticalState: { stunned: true } },
    ],
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  runtime.step();
  runtime.step();
  runtime.step();
  assert.equal(runtime.step().phase, 'RoundStart');
  const enemy = runtime.snapshot().ships.find((ship) => ship.id === 'enemy');
  assert.equal(enemy.stability, 1);
  assert.equal(enemy.tacticalState.stunned, false);
  assert.deepEqual(enemy.actionState, { hasMoved: true, hasActed: true, hasModeSwitched: false });
  assert.deepEqual(runtime.planEnemyMoves({ playerId: 'player' }), []);
  assert.deepEqual(runtime.lockEnemyTelegraphs({ playerId: 'player' }), []);
  runtime.pulse.close();
});


test('enemy Telegraph is cancelled when its planned movement fails to reach its locked origin', () => {
  const runtime = new BattleRuntime({
    battleId: 'enemy-telegraph-source-displaced',
    ships: [
      { id: 'player', team: 'A', hull: 100, shield: 0, position: { x: 0, y: 0 }, vision: 7 },
      { id: 'ally', team: 'A', hull: 100, shield: 0, position: { x: 3, y: 0 }, vision: 7 },
      { id: 'enemy', team: 'B', hull: 60, shield: 0, position: { x: 2, y: 0 }, vision: 5,
        movement: 3, stability: 3, skillIds: ['laser'], resources: { charge: 1, heat: 0 } },
    ],
    roundLength: 20, pulseTimes: [5], kMax: 0,
  });
  runtime.scheduleMove({
    shipId: 'enemy',
    waypoints: [{ x: 2, y: 0 }, { x: 3, y: 0 }],
    segmentBTU: 1,
  });
  const plans = runtime.lockEnemyTelegraphs({ playerId: 'player' });
  assert.equal(plans.length, 1);
  runtime.commitRound();
  runtime.resolveEnemyTelegraphs();
  runtime.step();
  assert.deepEqual(runtime.sim.getShip('enemy').position, { x: 2, y: 0 });
  runtime.step();
  assert.equal(runtime.sim.getShip('player').hull, 100);
  assert.equal(runtime.sim.getShip('enemy').resources.charge, 1);
  assert.equal(runtime.trace.some((entry) => entry.kind === 'enemy.telegraph.cancelled'
    && entry.reason === 'source-displaced'), true);
  runtime.pulse.close();
});


test('hidden enemy can lock a Telegraph using its own vision without leaking its live ship view', () => {
  const runtime = new BattleRuntime({
    battleId: 'hidden-enemy-telegraph',
    ships: [
      { id: 'player', team: 'A', hull: 100, shield: 0, position: { x: 0, y: 0 }, vision: 1 },
      { id: 'enemy', team: 'B', hull: 60, shield: 0, position: { x: 3, y: 0 }, vision: 5,
        movement: 2, stability: 3, skillIds: ['laser'], resources: { charge: 1, heat: 0 } },
    ],
    roundLength: 20, pulseTimes: [5], kMax: 0,
  });
  assert.equal(runtime.snapshotForTeam('A').ships.some((ship) => ship.id === 'enemy'), false);
  const plans = runtime.lockEnemyTelegraphs({ playerId: 'player' });
  assert.equal(plans.length, 1);
  assert.equal(runtime.hasLockedEnemyTelegraphs(), true);
  assert.equal(runtime.snapshotForTeam('A').ships.some((ship) => ship.id === 'enemy'), false);
  runtime.commitRound();
  runtime.resolveEnemyTelegraphs();
  runtime.step();
  assert.equal(runtime.sim.getShip('player').hull, 90);
  runtime.pulse.close();
});


test('visible enemy moving into fog does not disclose its planned Telegraph', () => {
  const runtime = new BattleRuntime({
    battleId: 'telegraph-origin-fog',
    ships: [
      { id: 'player', team: 'A', hull: 100, shield: 0, position: { x: 0, y: 0 }, vision: 1 },
      { id: 'enemy', team: 'B', hull: 60, shield: 0, position: { x: 1, y: 0 }, vision: 5,
        movement: 3, stability: 3, skillIds: ['laser'], resources: { charge: 1, heat: 0 } },
    ],
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  runtime.scheduleMove({
    shipId: 'enemy',
    waypoints: [{ x: 1, y: 0 }, { x: 2, y: 0 }, { x: 3, y: 0 }],
    segmentBTU: 1,
  });
  assert.ok(runtime.snapshotForTeam('A').ships.some((ship) => ship.id === 'enemy'));
  const plans = runtime.lockEnemyTelegraphs({ playerId: 'player' });
  assert.equal(plans.length, 1);
  const visibleEnemy = runtime.snapshotForTeam('A').ships.find((ship) => ship.id === 'enemy');
  assert.equal(visibleEnemy.tacticalState.telegraph, undefined);
  runtime.commitRound();
  runtime.resolveEnemyTelegraphs();
  runtime.step();
  runtime.step();
  runtime.step();
  assert.equal(runtime.sim.getShip('player').hull, 90);
  runtime.pulse.close();
});


test('Unknown V3 Tick is reconciled with the original RequestId and committed to Inbox', async () => {
  const calls = [];
  const adapter = {
    async submit(request) {
      calls.push(request.requestId);
      return {
        status: 'accepted',
        payload: {
          worldId: 'world:A-1',
          worldVersion: 3,
          readyOrders: [{ orderRef: 'order:overload', executionId: 'exec:7', state: 'Ready' }],
        },
      };
    },
  };
  const port = createV3AdapterPort(adapter, { isEligible: (shipId) => shipId === 'A-1' });
  const runtime = new BattleRuntime({
    battleId: 'unknown-tick-reconcile',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 2, y: 0 } },
    ],
    roundLength: 20, pulseTimes: [1], kMax: 1, port,
  });
  runtime.step();
  const request = runtime.pulse.snapshot().requests[0];
  assert.equal(request.status, 'unknown');
  assert.deepEqual(runtime.pulse.unknownRequestIds, [request.requestId]);
  await runtime.resolveUnknownTick(request.requestId);
  assert.deepEqual(calls, [request.requestId]);
  assert.equal(runtime.pulse.unknownRequestIds.length, 0);
  assert.equal(runtime.pulse.pendingRequestIds.length, 0);
  assert.equal(runtime.pulse.kRemaining('A-1'), 0);
  assert.equal(runtime.snapshot().v3.inbox[0].worldVersion, 3);
  assert.equal(runtime.actions.size, 0);
  runtime.step();
  runtime.pulse.close();
});


test('concurrent Runtime reconciliation calls for one Unknown Tick share one Inbox commit', async () => {
  const calls = [];
  let complete;
  const adapter = {
    submit(request) {
      calls.push(request.requestId);
      return new Promise((resolve) => {
        complete = () => resolve({
          status: 'accepted',
          payload: { worldId: 'world:A-1', worldVersion: 4, readyOrders: [] },
        });
      });
    },
  };
  const port = createV3AdapterPort(adapter, { isEligible: (shipId) => shipId === 'A-1' });
  const runtime = new BattleRuntime({
    battleId: 'concurrent-unknown-tick',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 2, y: 0 } },
    ],
    roundLength: 20, pulseTimes: [1], kMax: 1, port,
  });
  runtime.step();
  const request = runtime.pulse.snapshot().requests[0];
  const first = runtime.resolveUnknownTick(request.requestId);
  const second = runtime.resolveUnknownTick(request.requestId);
  await Promise.resolve();
  complete();
  const [a, b] = await Promise.all([first, second]);
  assert.deepEqual(a, b);
  assert.equal(a.status, 'accepted');
  assert.deepEqual(calls, [request.requestId]);
  assert.equal(runtime.snapshot().v3.inbox.length, 1);
  assert.equal(runtime.pulse.pendingRequestIds.length, 0);
  runtime.pulse.close();
});

test('BattleRuntime reconciles independent per-World Tick requests in one shared pulse', async () => {
  const transport = {
    capabilities: {
      multiWorld: true,
      durableRequestIdempotency: true,
      requestReconciliation: true,
      persistentInbox: true,
      worldCheckpoint: true,
    },
    calls: [],
    async submit(request) {
      this.calls.push(request);
      return {
        status: 'accepted',
        body: {
          worldId: request.payload.worldId,
          worldVersion: 1,
          readyOrders: [],
        },
      };
    },
    async reconcile(requestIds) {
      return requestIds.map((requestId) => ({ requestId, status: 'unknown' }));
    },
  };
  const adapter = createV3Adapter({ battleId: 'multi-world-runtime', transport });
  const port = createV3WorldPulsePort(adapter, {
    worldIdForShip: (shipId) => `world:${shipId}`,
    isEligible: (shipId) => shipId === 'A-1' || shipId === 'A-2',
  });
  const runtime = new BattleRuntime({
    battleId: 'multi-world-runtime',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 } },
      { id: 'A-2', team: 'A', hull: 30, shield: 0, position: { x: 1, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 4, y: 0 } },
    ],
    roundLength: 20,
    pulseTimes: [1],
    kMax: 1,
    port,
  });

  runtime.step();
  const requestIds = [...runtime.pulse.unknownRequestIds];
  assert.equal(requestIds.length, 2);
  const results = await Promise.all(requestIds.map((requestId) => runtime.resolveUnknownTick(requestId)));
  assert.equal(results.every((result) => result.status === 'accepted'), true);
  assert.equal(transport.calls.length, 2);
  assert.deepEqual(
    transport.calls.map((call) => call.payload.worldId).sort(),
    ['world:A-1', 'world:A-2'],
  );
  assert.equal(runtime.snapshot().v3.inbox.length, 2);
  assert.equal(runtime.pulse.unknownRequestIds.length, 0);
  assert.equal(runtime.pulse.pendingRequestIds.length, 0);
  assert.equal(runtime.pulse.kRemaining('A-1'), 0);
  assert.equal(runtime.pulse.kRemaining('A-2'), 0);
  runtime.pulse.close();
});

test('team Read Model exposes in-flight projectiles without leaking hidden launch or target identity', () => {
  const runtime = new BattleRuntime({
    battleId: 'projectile-team-projection',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, shield: 0, position: { x: 0, y: 0 }, vision: 0,
        weapon: { id: 'railgun', damage: 8, shieldDamage: 0, range: 5, projectileBTU: 2 } },
      { id: 'B-1', team: 'B', hull: 30, shield: 0, position: { x: 3, y: 0 }, vision: 0 },
    ],
    roundLength: 20,
    pulseTimes: [19],
    kMax: 0,
  });
  runtime.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1', btu: 1 });
  runtime.commitRound();
  runtime.step(); // Launch at BTU 1.
  runtime.step(); // Advance projectile at BTU 2.

  const viewA = runtime.snapshotForTeam('A');
  const viewB = runtime.snapshotForTeam('B');
  assert.equal(viewA.projectiles.length, 1);
  assert.equal(viewB.projectiles.length, 1);
  assert.equal(viewA.projectiles[0].ownerId, 'A-1');
  assert.equal(Object.hasOwn(viewA.projectiles[0], 'targetId'), false);
  assert.deepEqual(viewA.projectiles[0].originPosition, { x: 0, y: 0 });
  assert.equal(Object.hasOwn(viewA.projectiles[0], 'targetPosition'), false);
  assert.equal(viewB.projectiles[0].incoming, true);
  assert.equal(viewB.projectiles[0].targetId, 'B-1');
  assert.equal(Object.hasOwn(viewB.projectiles[0], 'ownerId'), false);
  assert.equal(Object.hasOwn(viewB.projectiles[0], 'originPosition'), false);
  assert.deepEqual(viewB.projectiles[0].targetPosition, { x: 3, y: 0 });
  assert.equal(JSON.stringify(viewA.projectiles).includes('visibleToTeams'), false);
  assert.equal(JSON.stringify(viewB.projectiles).includes('visibleToTeams'), false);
  assert.equal(JSON.stringify(viewB.projectiles).includes('A-1'), false);
  runtime.pulse.close();
});

test('GuardShip action activates the damage reduction used by Impact resolution', () => {
  const runtime = makeRuntime();
  runtime.guardShip({ shipId: 'A-1' });
  assert.equal(runtime.sim.getShip('A-1').tacticalState.guarding, true);
  assert.throws(
    () => runtime.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1' }),
    (error) => error.code === 'ROUND_ACTION_SPENT',
  );
  const result = resolveEffectBatch({
    ships: runtime.sim.ships,
    effects: [createEffect({
      id: 'guarded-impact',
      sourceId: 'B-1',
      targetId: 'A-1',
      damage: 10,
      shieldDamage: 0,
    })],
  });
  assert.equal(runtime.sim.getShip('A-1').hull, 23);
  assert.equal(result.applied[0].guardUsed, true);
  runtime.commitRound();
  let roundStart = null;
  for (let index = 0; index < 20 && !roundStart; index += 1) {
    const batch = runtime.step();
    if (batch.phase === 'RoundStart') roundStart = batch;
  }
  assert.ok(roundStart);
  assert.equal(runtime.sim.getShip('A-1').tacticalState.guarding, false);
  runtime.pulse.close();
});

test('mecha can plan movement and melee from its projected destination in one round', () => {
  const runtime = new BattleRuntime({
    battleId: 'mecha-move-melee',
    ships: [
      { id: 'player', team: 'A', mode: 'mecha', hull: 30, shield: 0, stability: 3,
        position: { x: 0, y: 0 }, movement: 3 },
      { id: 'enemy', team: 'B', hull: 50, shield: 0, position: { x: 3, y: 0 }, movement: 2 },
    ],
    roundLength: 20, pulseTimes: [1], kMax: 0,
  });
  runtime.scheduleMove({
    shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }],
    segmentBTU: 1,
  });
  const melee = runtime.scheduleMeleeAttack({ playerId: 'player' });
  assert.equal(melee.targetId, 'enemy');
  assert.equal(melee.btu, 2);
  runtime.step(); // Pulse
  runtime.step(); // Movement segment 1
  runtime.step(); // Movement segment 2
  runtime.step(); // Melee Impact
  assert.deepEqual(runtime.sim.getShip('player').position, { x: 2, y: 0 });
  assert.ok(runtime.sim.getShip('enemy').hull < 50);
  assert.equal(runtime.trace.some((entry) => entry.kind === 'legacy.player-melee.hit'), true);
  runtime.pulse.close();
});

test('weapon action consumes the ship action slot and cannot be scheduled twice', () => {
  const runtime = makeRuntime();
  runtime.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1' });
  assert.throws(
    () => runtime.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1' }),
    (error) => error.code === 'ROUND_ACTION_SPENT',
  );
});

test('weapon launch waits for planned movement and validates range from the projected positions', () => {
  const runtime = new BattleRuntime({
    battleId: 'weapon-after-movement',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 },
        weapon: { id: 'short-range', damage: 5, shieldDamage: 0, range: 2, projectileBTU: 1 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 4, y: 0 } },
    ],
    roundLength: 20,
    pulseTimes: [19],
    kMax: 0,
  });
  runtime.scheduleMove({
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }],
    segmentBTU: 2,
  });
  assert.throws(
    () => runtime.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1', btu: 1 }),
    (error) => error.code === 'ACTION_BEFORE_MOVEMENT',
  );
  const scheduled = runtime.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1' });
  assert.equal(scheduled.scheduledBTU, 4);
  runtime.commitRound();
  assert.equal(runtime.step().phase, 'Movement');
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 1, y: 0 });
  assert.equal(runtime.step().phase, 'Movement');
  assert.deepEqual(runtime.sim.getShip('A-1').position, { x: 2, y: 0 });
  assert.equal(runtime.step().phase, 'Launch');
  assert.equal(runtime.trace.some((event) => event.kind === 'projectile.launched'), true);
});


test('weapon scheduling rejects a target behind blocking terrain', () => {
  const terrainBoard = createTerrainBoard({
    id: 'weapon-los',
    cells: [[{ kind: 'deck' }, { kind: 'crate' }, { kind: 'deck' }]],
  });
  const runtime = new BattleRuntime({
    battleId: 'weapon-los-runtime',
    terrainBoard,
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 },
        weapon: { id: 'railgun', damage: 8, range: 3, projectileBTU: 1 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 2, y: 0 } },
    ],
    pulseTimes: [10],
  });
  assert.throws(
    () => runtime.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1' }),
    (error) => error.code === 'WEAPON_BLOCKED',
  );
});
