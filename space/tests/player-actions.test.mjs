import test from 'node:test';
import assert from 'node:assert/strict';
import { createLegacyScenarioDto } from '../src/battle/legacy-scenario.js';
import { createLegacyBattleApplication } from '../src/battle-application.js';

function scenario({ stability = 3, enemies = null } = {}) {
  return createLegacyScenarioDto({
    map: Array.from({ length: 3 }, () => Array.from({ length: 6 }, () => ({ type: 'deck' }))),
    player: {
      id: 'player', kind: 'player', r: 1, c: 1, hp: 100, maxHp: 100,
      stab: stability, maxStab: 3, energy: { charge: 2, heat: 1 }, mov: 4, vision: 5,
      alive: true, mode: 'ship', loadout: [{ id: 'arc' }],
    },
    enemies: enemies ?? [
      { id: 'adjacent', kind: 'drone', r: 1, c: 2, hp: 50, maxHp: 50, stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 4, alive: true, skills: ['laser'] },
      { id: 'nearby', kind: 'drone', r: 1, c: 4, hp: 50, maxHp: 50, stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 4, alive: true, skills: ['laser'] },
    ],
  });
}
function appFor(options = {}) {
  return createLegacyBattleApplication(scenario(options), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
}

test('TransformShip changes mode and movement allowance once per round', () => {
  const app = appFor();
  const transformed = app.dispatch({
    type: 'TransformShip', commandId: 'to-mecha', shipId: 'player', mode: 'mecha',
  });
  assert.equal(transformed.status, 'accepted');
  assert.equal(transformed.data.movement, 3);
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'player').mode, 'mecha');
  const secondSwitch = app.dispatch({
    type: 'TransformShip', commandId: 'to-ship-again', shipId: 'player', mode: 'ship',
  });
  assert.equal(secondSwitch.status, 'rejected');
  assert.equal(secondSwitch.code, 'ROUND_ACTION_SPENT');
  assert.equal(app.previewPlayerSkill({ playerId: 'player', skillId: 'arc', targetCell: { x: 2, y: 1 } }).status, 'unavailable');
  app.close();
});

test('MeleeAttack deals adjacent laser-blade damage, stability loss and alarms nearby enemies', () => {
  const app = appFor();
  app.dispatch({ type: 'TransformShip', commandId: 'mecha', shipId: 'player', mode: 'mecha' });
  const attack = app.dispatch({ type: 'MeleeAttack', commandId: 'blade', playerId: 'player', btu: 1 });
  assert.equal(attack.status, 'accepted');
  assert.equal(attack.data.targetId, 'adjacent');
  assert.equal(app.hasPendingMelee(), true);
  app.dispatch({ type: 'AdvanceBattle', commandId: 'blade-impact' });
  assert.equal(app.hasPendingMelee(), false);
  const view = app.read();
  const target = view.battle.ships.find((ship) => ship.id === 'adjacent');
  const nearby = view.battle.ships.find((ship) => ship.id === 'nearby');
  assert.equal(target.hull, 20);
  assert.equal(target.stability, 2);
  assert.equal(target.tacticalState.alerted, true);
  assert.deepEqual(target.tacticalState.lastKnown, { x: 1, y: 1 });
  assert.equal(nearby.tacticalState.alerted, true);
  assert.equal(view.battle.ships.find((ship) => ship.id === 'player').actionState.hasActed, true);
  app.close();
});

test('melee may follow planned movement and resolves from the projected adjacent position', () => {
  const scenarioDto = createLegacyScenarioDto({
    map: Array.from({ length: 3 }, () => Array.from({ length: 6 }, () => ({ type: 'deck' }))),
    player: {
      id: 'player', kind: 'player', r: 1, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 5,
      alive: true, mode: 'mecha', loadout: [],
    },
    enemies: [{
      id: 'target', kind: 'drone', r: 1, c: 4, hp: 50, maxHp: 50,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 4,
      alive: true, skills: ['laser'],
    }],
  });
  const app = createLegacyBattleApplication(scenarioDto, {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  assert.equal(app.dispatch({
    type: 'MoveShip', commandId: 'mecha-move', shipId: 'player',
    waypoints: [{ x: 0, y: 1 }, { x: 1, y: 1 }, { x: 2, y: 1 }, { x: 3, y: 1 }],
    segmentBTU: 1,
  }).status, 'accepted');

  const attack = app.dispatch({
    type: 'MeleeAttack', commandId: 'mecha-melee-after-move', playerId: 'player',
  });
  assert.equal(attack.status, 'accepted');
  assert.equal(attack.data.targetId, 'target');
  assert.equal(attack.data.btu, 3);
  app.dispatch({ type: 'CommitRound', commandId: 'commit-mecha-move-melee' });
  for (let i = 0; i < 4; i += 1) {
    assert.equal(app.dispatch({ type: 'AdvanceBattle', commandId: `advance-mecha-melee-${i}` }).status, 'accepted');
  }
  const view = app.read();
  assert.deepEqual(view.battle.ships.find((ship) => ship.id === 'player').position, { x: 3, y: 1 });
  assert.equal(view.battle.ships.find((ship) => ship.id === 'target').hull, 20);
  app.close();
});


test('GuardShip restores one stability and reduces incoming attack damage for this round', () => {
  const app = appFor({ stability: 2 });
  const result = app.dispatch({ type: 'GuardShip', commandId: 'guard', shipId: 'player' });
  assert.equal(result.status, 'accepted');
  const player = app.read().battle.ships.find((ship) => ship.id === 'player');
  assert.equal(player.stability, 3);
  assert.equal(player.tacticalState.guarding, true);
  assert.equal(player.actionState.hasActed, true);
  const secondAction = app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'after-guard', playerId: 'player',
    skillId: 'arc', targetCell: { x: 2, y: 1 }, btu: 1,
  });
  assert.equal(secondAction.status, 'rejected');
  assert.equal(secondAction.code, 'ROUND_ACTION_SPENT');
  app.close();
});

test('a cancelled uncommitted move releases the per-round movement slot', () => {
  const app = appFor();
  const move = {
    type: 'MoveShip', commandId: 'move-first', shipId: 'player',
    waypoints: [{ x: 1, y: 1 }, { x: 1, y: 2 }], segmentBTU: 2,
  };
  assert.equal(app.dispatch(move).status, 'accepted');
  assert.equal(app.dispatch({ type: 'CancelMove', commandId: 'cancel-first', shipId: 'player' }).status, 'accepted');
  assert.equal(app.dispatch({ ...move, commandId: 'move-second' }).status, 'accepted');
  app.close();
});
