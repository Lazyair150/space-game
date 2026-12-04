import test from 'node:test';
import assert from 'node:assert/strict';
import { createGrid } from '../src/battle/movement.js';
import { createTerrainBoard } from '../src/battle/terrain-domain.js';
import { planLegacyPlayerSkill } from '../src/battle/player-skill-planning.js';

function makeGrid({ coolant = false, crate = false } = {}) {
  const cells = Array.from({ length: 5 }, () => Array.from({ length: 7 }, () => ({ kind: 'deck' })));
  if (coolant) cells[2][4] = { kind: 'coolant' };
  if (crate) cells[2][2] = { kind: 'crate' };
  return createGrid({
    id: 'player-skill-grid', width: 7, height: 5,
    terrainBoard: createTerrainBoard({ id: 'player-skill-terrain', cells }),
  });
}
function player(skillIds = ['arc', 'blink', 'emp', 'storm', 'flame', 'incendiary', 'core', 'vent']) {
  return {
    id: 'player', position: { x: 0, y: 2 }, skillIds,
    resources: { charge: 5, heat: 5 }, stability: 3, mode: 'ship',
  };
}

test('Arc planner applies coolant bonus using the same covered-tile geometry', () => {
  const plan = planLegacyPlayerSkill({
    player: player(), skillId: 'arc', targetCell: { x: 4, y: 2 },
    enemies: [{ id: 'enemy', position: { x: 4, y: 2 }, status: 'operational' }],
    grid: makeGrid({ coolant: true }),
  });
  assert.equal(plan.targetEffects[0].damage, 36);
  assert.equal(plan.coveredTiles.some((tile) => tile.x === 4 && tile.y === 2), true);
});

test('Flame and incendiary planners expose scorch cells without mutating terrain', () => {
  const grid = makeGrid();
  const flame = planLegacyPlayerSkill({
    player: player(), skillId: 'flame', targetCell: { x: 4, y: 2 },
    enemies: [], grid,
  });
  assert.ok(flame.scorchTiles.length > 0);
  assert.equal(grid.terrainAt({ x: 2, y: 2 }).kind, 'deck');
  const incendiary = planLegacyPlayerSkill({
    player: player(), skillId: 'incendiary', targetCell: { x: 4, y: 2 },
    enemies: [], grid,
  });
  assert.ok(incendiary.scorchTiles.length > 0);
});

test('EMP plans stability loss and Core plans knockback', () => {
  const enemies = [{ id: 'enemy', position: { x: 3, y: 2 }, status: 'operational' }];
  const emp = planLegacyPlayerSkill({
    player: player(), skillId: 'emp', targetCell: { x: 3, y: 2 }, enemies, grid: makeGrid(),
  });
  assert.equal(emp.targetEffects[0].stabilityLoss, 1);
  const core = planLegacyPlayerSkill({
    player: player(), skillId: 'core', targetCell: { x: 3, y: 2 }, enemies, grid: makeGrid(),
  });
  assert.equal(core.targetEffects[0].knockback, 2);
});

test('Blink landing stops before occupied or blocked cells; vent is self-centered', () => {
  const blink = planLegacyPlayerSkill({
    player: player(), skillId: 'blink', targetCell: { x: 4, y: 2 },
    enemies: [{ id: 'enemy', position: { x: 4, y: 2 }, status: 'operational' }],
    grid: makeGrid(),
  });
  assert.deepEqual(blink.dashLanding, { x: 3, y: 2 });
  const vent = planLegacyPlayerSkill({
    player: player(), skillId: 'vent',
    enemies: [{ id: 'near', position: { x: 1, y: 2 }, status: 'operational' }],
    grid: makeGrid(),
  });
  assert.equal(vent.heatRelief, 2);
  assert.equal(vent.targetEffects.length, 1);
});

test('Player skill planner rejects missing loadout, insufficient resources and invalid target', () => {
  assert.equal(planLegacyPlayerSkill({
    player: player(['arc']), skillId: 'flame', targetCell: { x: 1, y: 1 }, enemies: [], grid: makeGrid(),
  }), null);
  assert.equal(planLegacyPlayerSkill({
    player: { ...player(), resources: { charge: 0, heat: 0 } },
    skillId: 'arc', targetCell: { x: 1, y: 1 }, enemies: [], grid: makeGrid(),
  }), null);
  assert.equal(planLegacyPlayerSkill({
    player: player(), skillId: 'arc', targetCell: { x: 99, y: 99 }, enemies: [], grid: makeGrid(),
  }), null);
});
