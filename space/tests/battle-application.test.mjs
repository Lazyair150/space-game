import test from 'node:test';
import assert from 'node:assert/strict';
import { createBattleApplication, BATTLE_COMMAND } from '../src/battle-application.js';

function createApp() {
  return createBattleApplication({
    battleId: 'application-test',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 }, weapon: { id: 'weapon-a', damage: 8, range: 5, projectileBTU: 1 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 3, y: 0 } },
    ],
    pulseTimes: [19],
    kMax: 0,
  });
}

test('application exposes immutable read models and routes movement through Runtime', () => {
  const app = createApp();
  const result = app.dispatch({
    type: BATTLE_COMMAND.MOVE_SHIP,
    shipId: 'A-1',
    destination: { x: 1, y: 0 },
    segmentBTU: 1,
  });
  assert.equal(result.status, 'accepted');
  assert.deepEqual(app.read().battle.ships[0].position, { x: 0, y: 0 });
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE });
  assert.deepEqual(app.read().battle.ships[0].position, { x: 1, y: 0 });
  assert.equal(Object.isFrozen(app.read()), true);
  assert.equal(Object.isFrozen(app.read().battle.ships), true);
});

test('application schedules weapon launch and returns Runtime event facts', () => {
  const app = createApp();
  const result = app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON,
    attackerId: 'A-1',
    targetId: 'B-1',
  });
  assert.equal(result.status, 'accepted');
  assert.equal(result.data.scheduledBTU, 1);
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE });
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE });
  assert.equal(app.read().events.some((event) => event.kind === 'projectile.launched'), true);
});

test('application rejects invalid commands and commands after close', () => {
  const app = createApp();
  assert.equal(app.dispatch({ type: 'NoSuchCommand' }).code, 'UNKNOWN_COMMAND');
  assert.equal(app.close(), true);
  assert.equal(app.dispatch({ type: BATTLE_COMMAND.ADVANCE }).code, 'SESSION_CLOSED');
  assert.equal(app.close(), false);
});
