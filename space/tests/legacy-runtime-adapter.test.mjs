import test from 'node:test';
import assert from 'node:assert/strict';
import { createLegacyRuntimeOptions } from '../src/battle/legacy-runtime-adapter.js';
import { createLegacyBattleApplication } from '../src/battle-application.js';
import { createLegacyScenarioDto } from '../src/battle/legacy-scenario.js';
import { BattleRuntime } from '../src/battle/runtime.js';

function scenario() {
  return createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'crate' }, { type: 'coolant' }], [{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 120, maxHp: 150,
      stab: 2, maxStab: 3, energy: { charge: 4, heat: 2 }, mov: 3, vision: 7,
      alive: true, mode: 'ship', loadout: [{ id: 'arc' }],
    },
    enemies: [{
      id: 'enemy-1', kind: 'drone', r: 0, c: 2, hp: 50, maxHp: 60,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 3 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'], patrol: [{ r: 1, c: 2 }], patrolIdx: 0, role: 'patrol', anchor: { r: 0, c: 2 },
    }],
  }, { scenarioId: 'legacy-fixture' });
}

test('legacy adapter creates Space entities and terrain without inventing weapons or V3 liquid mappings', () => {
  const options = createLegacyRuntimeOptions(scenario(), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  const runtime = new BattleRuntime(options);
  const view = runtime.snapshot();
  const player = view.ships.find((ship) => ship.id === 'player');
  assert.equal(player.team, 'A');
  assert.equal(player.hull, 120);
  assert.equal(player.stability, 2);
  assert.deepEqual(player.resources, { charge: 4, heat: 2 });
  assert.equal(player.weapon, null);
  assert.deepEqual(player.skillIds, ['arc']);
  assert.equal(runtime.grid.isBlocked({ x: 1, y: 0 }), true);
  const enemy = view.ships.find((ship) => ship.id === 'enemy-1');
  assert.equal(enemy.tacticalState.role, 'patrol');
  assert.deepEqual(enemy.tacticalState.patrol, [{ r: 1, c: 2 }]);
  assert.equal(runtime.grid.terrainAt({ x: 2, y: 0 }).resourceEffects.heat, -1);
});

test('legacy adapter requires explicit time policy and both living factions', () => {
  assert.throws(() => createLegacyRuntimeOptions(scenario()), /explicit/);
  const oneSide = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }]],
    player: { id: 'p', kind: 'player', r: 0, c: 0, hp: 10, maxHp: 10, alive: true },
    enemies: [],
  });
  assert.throws(() => createLegacyRuntimeOptions(oneSide, {
    roundLength: 20, pulseTimes: [5], kMax: 1,
  }), /living player unit and one living enemy/);
});


test('legacy scenario movement is dispatched through BattleApplication and read-only projection', () => {
  const app = createLegacyBattleApplication(scenario(), {
    roundLength: 20, pulseTimes: [10, 15], kMax: 1,
  });
  const accepted = app.dispatch({
    type: 'MoveShip',
    commandId: 'legacy-move-1',
    shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 0, y: 1 }],
    segmentBTU: 1,
  });
  assert.equal(accepted.status, 'accepted');
  const advanced = app.dispatch({ type: 'AdvanceBattle', commandId: 'advance-1' });
  assert.equal(advanced.status, 'accepted');
  const view = app.read();
  assert.deepEqual(view.battle.ships.find((ship) => ship.id === 'player').position, { x: 0, y: 1 });
  assert.equal(Object.isFrozen(view.battle.ships[0].position), true);
  app.close();
});


test('Application plans legacy enemy patrol movement and Runtime commits its position', () => {
  const app = createLegacyBattleApplication(scenario(), {
    roundLength: 20, pulseTimes: [10, 15], kMax: 1,
  });
  const planned = app.dispatch({
    type: 'PlanEnemyMoves',
    commandId: 'enemy-plan-1',
    playerId: 'player',
    segmentBTU: 1,
  });
  assert.equal(planned.status, 'accepted');
  assert.equal(planned.data.plans[0].intent, 'patrol');
  assert.deepEqual(planned.data.plans[0].path.at(-1), { x: 2, y: 1 });
  const duplicatePlan = app.dispatch({
    type: 'PlanEnemyMoves', commandId: 'enemy-plan-2', playerId: 'player', segmentBTU: 1,
  });
  assert.equal(duplicatePlan.status, 'rejected');
  assert.equal(duplicatePlan.code, 'MOVEMENT_ALREADY_SCHEDULED');
  app.dispatch({ type: 'AdvanceBattle', commandId: 'enemy-move-1' });
  assert.deepEqual(app.read().battle.ships.find((ship) => ship.id === 'enemy-1').position, { x: 2, y: 1 });
  app.close();
});
