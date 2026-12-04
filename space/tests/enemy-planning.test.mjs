import test from 'node:test';
import assert from 'node:assert/strict';
import { createGrid } from '../src/battle/movement.js';
import { createTerrainBoard } from '../src/battle/terrain-domain.js';
import { legacyMovementAllowance, planLegacyEnemyMovement } from '../src/battle/enemy-planning.js';

function board() {
  return createGrid({
    id: 'ai-board',
    width: 5,
    height: 3,
    terrainBoard: createTerrainBoard({
      id: 'ai-terrain',
      cells: Array.from({ length: 3 }, () => Array.from({ length: 5 }, () => ({ kind: 'deck' }))),
    }),
  });
}

test('legacy movement allowance preserves mode and stability reductions', () => {
  assert.equal(legacyMovementAllowance({ legacyKind: 'player', stability: 3 }), 4);
  assert.equal(legacyMovementAllowance({ legacyKind: 'player', stability: 2 }), 3);
  assert.equal(legacyMovementAllowance({ legacyKind: 'drone', movement: 3, stability: 2 }), 2);
  assert.equal(legacyMovementAllowance({ legacyKind: 'drone', movement: 3, stability: 1 }), 0);
  assert.equal(legacyMovementAllowance({ legacyKind: 'player', mode: 'mecha', stability: 3 }), 3);
});

test('enemy planner emits a visible-player hunt path without mutating entities', () => {
  const enemy = {
    id: 'drone', position: { x: 0, y: 1 }, vision: 5, stability: 3, movement: 2,
    legacyKind: 'drone', tacticalState: { role: 'patrol', patrol: [{ r: 1, c: 0 }] },
  };
  const player = { id: 'player', position: { x: 4, y: 1 } };
  const result = planLegacyEnemyMovement({ enemy, player, grid: board(), otherUnits: [enemy, player] });
  assert.equal(result.intent, 'hunt');
  assert.deepEqual(result.path, [{ x: 0, y: 1 }, { x: 1, y: 1 }, { x: 2, y: 1 }]);
  assert.deepEqual(result.tacticalState.lastKnown, { x: 4, y: 1 });
  assert.equal(enemy.tacticalState.alerted, undefined);
  assert.equal(Object.isFrozen(result.path), true);
  assert.equal(Object.isFrozen(result.tacticalState.lastKnown), true);
});

test('enemy planner converts legacy patrol/anchor/last-known coordinates', () => {
  const grid = board();
  const patrolEnemy = {
    id: 'patrol', position: { x: 0, y: 0 }, vision: 0, stability: 3, movement: 2,
    legacyKind: 'drone',
    tacticalState: { patrol: [{ r: 0, c: 3 }], patrolIndex: 0, role: 'patrol' },
  };
  const patrol = planLegacyEnemyMovement({ enemy: patrolEnemy, grid });
  assert.equal(patrol.intent, 'patrol');
  assert.deepEqual(patrol.path.at(-1), { x: 2, y: 0 });

  const guard = {
    id: 'guard', position: { x: 0, y: 2 }, vision: 0, stability: 3, movement: 2,
    legacyKind: 'elite',
    tacticalState: { role: 'guard', anchor: { r: 2, c: 4 } },
  };
  const returning = planLegacyEnemyMovement({ enemy: guard, grid });
  assert.equal(returning.intent, 'guard-return');
  assert.deepEqual(returning.path.at(-1), { x: 2, y: 2 });

  const searching = {
    id: 'search', position: { x: 0, y: 1 }, vision: 0, stability: 3, movement: 2,
    legacyKind: 'drone',
    tacticalState: { alerted: true, lastKnown: { r: 1, c: 4 } },
  };
  const search = planLegacyEnemyMovement({ enemy: searching, grid });
  assert.equal(search.intent, 'search');
  assert.deepEqual(search.path.at(-1), { x: 2, y: 1 });
});

test('enemy planner returns immutable no-op when stability prevents movement', () => {
  const enemy = {
    id: 'disabled', position: { x: 0, y: 0 }, vision: 0, stability: 1, movement: 3,
    legacyKind: 'drone', tacticalState: { patrol: [{ r: 0, c: 4 }] },
  };
  const result = planLegacyEnemyMovement({ enemy, grid: board() });
  assert.equal(result.intent, 'patrol');
  assert.deepEqual(result.path, []);
});
