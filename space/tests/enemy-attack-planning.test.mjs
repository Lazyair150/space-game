import test from 'node:test';
import assert from 'node:assert/strict';
import { createGrid } from '../src/battle/movement.js';
import { createTerrainBoard } from '../src/battle/terrain-domain.js';
import { planLegacyEnemyAttack } from '../src/battle/enemy-attack-planning.js';

function grid(blocker = false) {
  const cells = Array.from({ length: 3 }, () => Array.from({ length: 7 }, () => ({ kind: 'deck' })));
  if (blocker) cells[1][2] = { kind: 'wall' };
  return createGrid({
    id: 'attack-grid',
    width: 7,
    height: 3,
    terrainBoard: createTerrainBoard({ id: 'attack-terrain', cells }),
  });
}

function units() {
  return {
    enemy: {
      id: 'drone-1', position: { x: 0, y: 1 }, vision: 6, stability: 3,
      skillIds: ['laser'], resources: { charge: 1, heat: 0 },
    },
    player: {
      id: 'player', position: { x: 4, y: 1 }, mode: 'ship',
      tacticalState: { guarding: true },
    },
  };
}

test('enemy attack planner selects affordable skill and locks the visible target tile', () => {
  const { enemy, player } = units();
  const plan = planLegacyEnemyAttack({ enemy, player, grid: grid() });
  assert.equal(plan.skillId, 'laser');
  assert.equal(plan.targetId, 'player');
  assert.deepEqual(plan.lockedTargetPosition, { x: 4, y: 1 });
  assert.equal(plan.coveredTiles.some((tile) => tile.x === 4 && tile.y === 1), true);
  assert.equal(plan.damage, 7);
  assert.equal(Object.isFrozen(plan.coveredTiles), true);
  assert.equal(Object.isFrozen(plan.lockedTargetPosition), true);
});

test('enemy attack planner does not shoot through walls or outside vision', () => {
  const { enemy, player } = units();
  assert.equal(planLegacyEnemyAttack({ enemy, player, grid: grid(true) }), null);
  assert.equal(planLegacyEnemyAttack({
    enemy: { ...enemy, vision: 2 }, player, grid: grid(),
  }), null);
});

test('enemy attack planner respects skill affordability and target defensive mode', () => {
  const { enemy, player } = units();
  const unavailable = planLegacyEnemyAttack({
    enemy: { ...enemy, resources: { charge: 0, heat: 0 } },
    player,
    grid: grid(),
  });
  assert.equal(unavailable, null);
  const mecha = planLegacyEnemyAttack({
    enemy: { ...enemy, stability: 2 },
    player: { ...player, mode: 'mecha', tacticalState: { guarding: true } },
    grid: grid(),
  });
  assert.equal(mecha.damage, 4);
});
