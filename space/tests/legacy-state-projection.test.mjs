import test from 'node:test';
import assert from 'node:assert/strict';
import { createLegacyScenarioDto } from '../src/battle/legacy-scenario.js';
import { createLegacyBattleApplication } from '../src/battle-application.js';
import { projectLegacyPresentationState } from '../src/presentation/legacy-state-projection.js';

function makeScenario() {
  const row = () => Array.from({ length: 6 }, () => ({ type: 'deck' }));
  return createLegacyScenarioDto({
    map: [row(), row(), row()],
    turn: 1,
    player: {
      id: 'player', kind: 'player', name: '母舰「曙光」',
      r: 1, c: 1, hp: 100, maxHp: 100, stab: 3, maxStab: 3,
      energy: { charge: 2, heat: 1 }, mov: 4, vision: 1,
      alive: true, mode: 'ship', loadout: [{ id: 'arc' }],
    },
    enemies: [
      {
        id: 'visible-enemy', kind: 'drone', name: '可见巡逻机',
        r: 1, c: 2, hp: 50, maxHp: 50, stab: 2, maxStab: 3,
        energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
        alive: true, skills: ['laser'],
      },
      {
        id: 'hidden-enemy', kind: 'elite', name: '隐藏守卫机',
        r: 0, c: 5, hp: 90, maxHp: 90, stab: 3, maxStab: 3,
        energy: { charge: 1, heat: 1 }, mov: 2, vision: 5,
        alive: true, skills: ['missile'],
      },
    ],
  });
}

test('legacy HUD projection consumes only the team Read Model and preserves authoritative visible state', () => {
  const scenario = makeScenario();
  const app = createLegacyBattleApplication(scenario, {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  const view = app.readForTeam('A');
  const projected = projectLegacyPresentationState({ scenario, readModel: view });

  assert.equal(projected.turn, 1);
  assert.equal(projected.phase, 'MOVE_PHASE');
  assert.deepEqual(projected.player && { r: projected.player.r, c: projected.player.c }, { r: 1, c: 1 });
  assert.equal(projected.player.energy.charge, 2);
  assert.equal(projected.player.loadout[0].id, 'arc');
  assert.equal(projected.enemies.length, 1);
  assert.equal(projected.enemies[0].name, '可见巡逻机');
  assert.equal(projected.enemies[0].stab, 2);
  assert.equal(projected.enemies[0].energy.charge, 1);
  assert.equal(Object.hasOwn(projected.enemies[0], 'mov'), false);
  assert.equal(Object.hasOwn(projected.enemies[0], 'vision'), false);
  assert.equal(Object.hasOwn(projected.enemies[0], 'skills'), false);
  assert.equal(projected.map[0][5].type, 'unknown');
  assert.equal(JSON.stringify(projected).includes('hidden-enemy'), false);
  assert.equal(JSON.stringify(projected).includes('隐藏守卫机'), false);

  app.close();
});

test('legacy HUD projection represents a lost contact as a stat-free ghost', () => {
  const scenario = makeScenario();
  const app = createLegacyBattleApplication(scenario, {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  const moved = app.dispatch({
    type: 'MoveShip',
    commandId: 'enemy-leaves-vision',
    shipId: 'visible-enemy',
    waypoints: [{ x: 2, y: 1 }, { x: 3, y: 1 }],
    segmentBTU: 1,
  });
  assert.equal(moved.status, 'accepted');
  assert.equal(app.dispatch({ type: 'AdvanceBattle', commandId: 'commit-enemy-move' }).status, 'accepted');

  const projected = projectLegacyPresentationState({
    scenario,
    readModel: app.readForTeam('A'),
  });
  const ghost = projected.enemies.find((enemy) => enemy.id === 'visible-enemy');
  assert.equal(ghost.ghostOnly, true);
  assert.equal(ghost.name, '未知信号');
  assert.equal(ghost.ghostTimer, 3);
  assert.equal(ghost.hp, 0);
  assert.equal(Object.hasOwn(ghost, 'skillIds'), false);
  assert.equal(projected.enemies.some((enemy) => enemy.id === 'hidden-enemy'), false);

  app.close();
});
