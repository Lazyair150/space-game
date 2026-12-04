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

test('application exposes deeply immutable read models and routes movement through Runtime', () => {
  const app = createApp();
  const result = app.dispatch({
    commandId: 'move-1',
    type: BATTLE_COMMAND.MOVE_SHIP,
    shipId: 'A-1',
    destination: { x: 1, y: 0 },
    segmentBTU: 1,
  });
  assert.equal(result.status, 'accepted');
  const initial = app.read();
  assert.deepEqual(initial.battle.ships[0].position, { x: 0, y: 0 });
  assert.equal(Object.isFrozen(initial), true);
  assert.equal(Object.isFrozen(initial.battle.ships[0].position), true);
  assert.throws(() => { initial.battle.ships[0].position.x = 99; }, TypeError);
  app.dispatch({ commandId: 'step-1', type: BATTLE_COMMAND.ADVANCE });
  assert.deepEqual(app.read().battle.ships[0].position, { x: 1, y: 0 });
});

test('team Read Model reports active interception without exposing hostile projectile identity', () => {
  const app = createBattleApplication({
    battleId: 'active-interception-team-log',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 6, y: 0 },
        weapon: { id: 'weapon-b', damage: 10, shieldDamage: 0, range: 8, projectileBTU: 4 } },
    ],
    interceptionProviders: [{
      providerId: 'pd-a', shipId: 'A-1', radius: 5, responseBTU: 1,
      requiresLineOfSight: false, charges: 1, capacityPerWindow: 1,
    }],
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON,
    commandId: 'incoming-shot',
    attackerId: 'B-1',
    targetId: 'A-1',
    btu: 1,
  }).status, 'accepted');
  for (const commandId of ['launch', 'advance-1', 'advance-2']) {
    app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId });
  }
  const friendlyLog = app.readForTeam('A').combatLog;
  const intercepted = friendlyLog.find((entry) => entry.kind === 'projectile.intercepted');
  assert.ok(intercepted);
  assert.equal(intercepted.shipId, 'A-1');
  assert.equal(Object.hasOwn(intercepted, 'projectileId'), false);
  assert.equal(JSON.stringify(friendlyLog).includes('B-1'), false);
  const hostileLog = app.readForTeam('B').combatLog;
  assert.equal(hostileLog.some((entry) => entry.kind === 'projectile.intercepted'), false);
  app.close();
});

test('team Read Model exposes homing lock loss only to the firing team without target identity', () => {
  const app = createBattleApplication({
    battleId: 'homing-lock-loss-team-projection',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 },
        weapon: { id: 'homing', damage: 10, shieldDamage: 0, range: 10,
          projectileBTU: 3, guidanceMode: 'homing', guidanceRange: 10 } },
      { id: 'A-2', team: 'A', hull: 30, position: { x: 0, y: 1 },
        weapon: { id: 'finisher', damage: 30, shieldDamage: 0, range: 10, projectileBTU: 0 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 6, y: 0 } },
    ],
    pulseTimes: [19],
    kMax: 0,
  });
  for (const [commandId, attackerId] of [['homing-shot', 'A-1'], ['finishing-shot', 'A-2']]) {
    assert.equal(app.dispatch({
      type: BATTLE_COMMAND.LAUNCH_WEAPON,
      commandId,
      attackerId,
      targetId: 'B-1',
      btu: 1,
    }).status, 'accepted');
  }
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: 'launch-batch' });
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: 'instant-impact' });
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: 'homing-advance' });
  const friendlyLog = app.readForTeam('A').combatLog;
  const lockLoss = friendlyLog.find((entry) => entry.kind === 'projectile.lock-lost');
  assert.ok(lockLoss);
  assert.equal(lockLoss.shipId, 'A-1');
  assert.equal(lockLoss.reason, 'target-destroyed');
  assert.equal(Object.hasOwn(lockLoss, 'targetId'), false);
  const hostileLog = app.readForTeam('B').combatLog;
  assert.equal(hostileLog.some((entry) => entry.kind === 'projectile.lock-lost'), false);
  app.close();
});

test('team Read Model exposes a sanitized immutable combat log for friendly actions', () => {
  const app = createApp();
  const guarded = app.dispatch({
    type: BATTLE_COMMAND.GUARD_SHIP,
    commandId: 'guard-log',
    shipId: 'A-1',
  });
  assert.equal(guarded.status, 'accepted');
  const view = app.readForTeam('A');
  assert.equal(view.combatLog.some((entry) => entry.kind === 'ship.guarding' && entry.shipId === 'A-1'), true);
  assert.equal(Object.isFrozen(view.combatLog), true);
  assert.equal(view.combatLog.every((entry) => !Object.hasOwn(entry, 'targetId')), true);
  assert.equal(JSON.stringify(view.combatLog).includes('B-1'), false);
  app.close();
});


test('damage impact position is projected only with event-time target visibility', () => {
  const resolveShot = (vision, battleId) => {
    const app = createBattleApplication({
      battleId,
      ships: [
        { id: 'A-1', team: 'A', hull: 30, vision, position: { x: 0, y: 0 },
          weapon: { id: 'weapon-a', damage: 10, shieldDamage: 0, range: 6, projectileBTU: 1 } },
        { id: 'B-1', team: 'B', hull: 8, vision: 0, position: { x: 3, y: 0 } },
      ],
      pulseTimes: [19],
      kMax: 0,
    });
    assert.equal(app.dispatch({
      type: BATTLE_COMMAND.LAUNCH_WEAPON,
      commandId: `${battleId}-launch`,
      attackerId: 'A-1',
      targetId: 'B-1',
      btu: 1,
    }).status, 'accepted');
    app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: `${battleId}-launch-step` });
    app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: `${battleId}-impact-step` });
    const log = app.readForTeam('A').combatLog;
    const dealt = log.find((entry) => entry.kind === 'damage.dealt');
    app.close();
    return { dealt, log };
  };

  const visible = resolveShot(4, 'impact-visible-target');
  assert.deepEqual(visible.dealt.position, { x: 3, y: 0 });
  assert.equal(Object.hasOwn(visible.dealt, 'targetId'), false);
  assert.equal(JSON.stringify(visible.log).includes('B-1'), false);

  const hidden = resolveShot(0, 'impact-hidden-target');
  assert.equal(Object.hasOwn(hidden.dealt, 'position'), false);
  assert.equal(Object.hasOwn(hidden.dealt, 'targetId'), false);
  assert.equal(JSON.stringify(hidden.log).includes('B-1'), false);
});

test('team combat log records friendly movement segments without exposing enemy movement', () => {
  const app = createApp();
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.MOVE_SHIP,
    commandId: 'friendly-move-log',
    shipId: 'A-1',
    destination: { x: 1, y: 0 },
    segmentBTU: 1,
  }).status, 'accepted');
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.MOVE_SHIP,
    commandId: 'enemy-move-log',
    shipId: 'B-1',
    destination: { x: 3, y: 1 },
    segmentBTU: 1,
  }).status, 'accepted');
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: 'movement-log-step' });
  const log = app.readForTeam('A').combatLog;
  const moved = log.find((entry) => entry.kind === 'ship.moved');
  assert.ok(moved);
  assert.equal(moved.shipId, 'A-1');
  assert.deepEqual(moved.from, { x: 0, y: 0 });
  assert.deepEqual(moved.to, { x: 1, y: 0 });
  assert.equal(JSON.stringify(log).includes('B-1'), false);
  app.close();
});

test('friendly projectile miss is narrated without revealing the opposing target ID', () => {
  const app = createBattleApplication({
    battleId: 'projectile-miss-log',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 },
        weapon: { id: 'slow-rail', damage: 8, shieldDamage: 0, range: 6, projectileBTU: 3 } },
      { id: 'A-2', team: 'A', hull: 30, position: { x: 0, y: 1 },
        weapon: { id: 'fast-rail', damage: 10, shieldDamage: 0, range: 6, projectileBTU: 1 } },
      { id: 'B-1', team: 'B', hull: 5, position: { x: 3, y: 0 } },
    ],
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON,
    commandId: 'slow-rail-launch',
    attackerId: 'A-1',
    targetId: 'B-1',
  }).status, 'accepted');
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON,
    commandId: 'fast-rail-launch',
    attackerId: 'A-2',
    targetId: 'B-1',
  }).status, 'accepted');
  app.dispatch({ type: BATTLE_COMMAND.COMMIT_ROUND, commandId: 'projectile-miss-commit' });
  let steps = 0;
  while (app.hasPendingRoundResolution() && steps < 30) {
    app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: `projectile-miss-step-${steps}` });
    steps += 1;
  }
  const log = app.readForTeam('A').combatLog;
  const missed = log.find((entry) => entry.kind === 'projectile.missed');
  assert.ok(missed);
  assert.equal(missed.shipId, 'A-1');
  assert.equal(missed.reason, 'target-destroyed');
  assert.equal(Object.hasOwn(missed, 'targetId'), false);
  assert.equal(JSON.stringify(log).includes('B-1'), false);
  app.close();
});

test('enemy Telegraph narration uses visibility captured when the Telegraph is locked', () => {
  const makeIntelApp = (playerVision) => createBattleApplication({
    battleId: `telegraph-visibility-${playerVision}`,
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 }, vision: playerVision },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 2, y: 0 }, vision: 5,
        skillIds: ['laser'], resources: { charge: 1 } },
    ],
    pulseTimes: [19],
    kMax: 0,
  });
  const visibleApp = makeIntelApp(5);
  assert.equal(visibleApp.dispatch({
    commandId: 'visible-telegraph-lock', type: BATTLE_COMMAND.LOCK_ENEMY_TELEGRAPHS, playerId: 'A-1',
  }).status, 'accepted');
  const visibleLog = visibleApp.readForTeam('A').combatLog;
  const spotted = visibleLog.find((entry) => entry.kind === 'enemy.telegraph.spotted');
  assert.ok(spotted);
  assert.equal(spotted.enemyId, 'B-1');
  assert.equal(spotted.skillId, 'laser');
  assert.deepEqual(spotted.enemyPosition, { x: 2, y: 0 });
  assert.equal(JSON.stringify(visibleLog).includes('visibleToTeams'), false);
  visibleApp.close();

  const reverseApp = createBattleApplication({
    battleId: 'telegraph-visibility-reverse',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 }, vision: 5,
        skillIds: ['laser'], resources: { charge: 1 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 2, y: 0 }, vision: 5 },
    ],
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(reverseApp.dispatch({
    commandId: 'reverse-telegraph-lock', type: BATTLE_COMMAND.LOCK_ENEMY_TELEGRAPHS, playerId: 'B-1',
  }).status, 'accepted');
  assert.equal(reverseApp.readForTeam('B').combatLog.some((entry) =>
    entry.kind === 'enemy.telegraph.spotted' && entry.enemyId === 'A-1'), true);
  assert.equal(reverseApp.readForTeam('A').combatLog.some((entry) =>
    entry.kind === 'enemy.telegraph.spotted'), false);
  reverseApp.close();

  const hiddenApp = makeIntelApp(1);
  assert.equal(hiddenApp.dispatch({
    commandId: 'hidden-telegraph-lock', type: BATTLE_COMMAND.LOCK_ENEMY_TELEGRAPHS, playerId: 'A-1',
  }).status, 'accepted');
  const hiddenLog = hiddenApp.readForTeam('A').combatLog;
  assert.equal(hiddenLog.some((entry) => entry.kind === 'enemy.telegraph.spotted'), false);
  assert.equal(hiddenApp.dispatch({
    commandId: 'reveal-after-telegraph', type: BATTLE_COMMAND.MOVE_SHIP,
    shipId: 'A-1', destination: { x: 1, y: 0 }, segmentBTU: 1,
  }).status, 'accepted');
  hiddenApp.dispatch({ commandId: 'advance-after-reveal', type: BATTLE_COMMAND.ADVANCE });
  assert.equal(hiddenApp.readForTeam('A').battle.intel.visibleEnemyIds.includes('B-1'), true);
  assert.equal(hiddenApp.readForTeam('A').combatLog.some((entry) => entry.kind === 'enemy.telegraph.spotted'), false);
  hiddenApp.close();
});

test('hostile movement narration reveals only the portions visible at movement time', () => {
  const observeMove = ({ vision, fromX, toX }) => {
    const app = createBattleApplication({
      battleId: `enemy-move-${vision}-${fromX}-${toX}`,
      ships: [
        { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 }, vision },
        { id: 'B-1', team: 'B', hull: 30, position: { x: fromX, y: 0 }, vision: 0 },
      ],
      pulseTimes: [19],
      kMax: 0,
    });
    assert.equal(app.dispatch({
      commandId: 'enemy-visible-move',
      type: BATTLE_COMMAND.MOVE_SHIP,
      shipId: 'B-1',
      destination: { x: toX, y: 0 },
      segmentBTU: 1,
    }).status, 'accepted');
    app.dispatch({ commandId: 'lock-enemy-move-round', type: BATTLE_COMMAND.COMMIT_ROUND });
    app.dispatch({ commandId: 'resolve-enemy-move', type: BATTLE_COMMAND.ADVANCE });
    const log = app.readForTeam('A').combatLog;
    app.close();
    return log;
  };

  const entered = observeMove({ vision: 1, fromX: 2, toX: 1 });
  const enteredFact = entered.find((entry) => entry.kind === 'enemy.entered.vision');
  assert.ok(enteredFact);
  assert.equal(enteredFact.enemyId, 'B-1');
  assert.deepEqual(enteredFact.position, { x: 1, y: 0 });
  assert.equal(Object.hasOwn(enteredFact, 'from'), false);

  const lost = observeMove({ vision: 1, fromX: 1, toX: 2 });
  const lostFact = lost.find((entry) => entry.kind === 'enemy.moved.lost');
  assert.ok(lostFact);
  assert.deepEqual(lostFact.lastVisiblePosition, { x: 1, y: 0 });
  assert.equal(Object.hasOwn(lostFact, 'to'), false);

  const tracked = observeMove({ vision: 5, fromX: 2, toX: 3 });
  const trackedFact = tracked.find((entry) => entry.kind === 'enemy.moved.spotted');
  assert.ok(trackedFact);
  assert.deepEqual(trackedFact.from, { x: 2, y: 0 });
  assert.deepEqual(trackedFact.to, { x: 3, y: 0 });

  const hidden = observeMove({ vision: 1, fromX: 3, toX: 4 });
  assert.equal(hidden.some((entry) => entry.kind.startsWith('enemy.')), false);
  assert.equal(JSON.stringify(hidden).includes('B-1'), false);
});

test('visible hostile weapon launches are narrated only to teams that saw the shooter at launch', () => {
  const app = createBattleApplication({
    battleId: 'visible-hostile-launch',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 }, vision: 5 },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 2, y: 0 }, vision: 5,
        weapon: { id: 'hidden-weapon-name', damage: 7, shieldDamage: 0, range: 5, projectileBTU: 1 } },
    ],
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(app.dispatch({
    commandId: 'visible-enemy-launch',
    type: BATTLE_COMMAND.LAUNCH_WEAPON,
    attackerId: 'B-1',
    targetId: 'A-1',
  }).status, 'accepted');
  app.dispatch({ commandId: 'visible-enemy-launch-step', type: BATTLE_COMMAND.ADVANCE });
  app.dispatch({ commandId: 'visible-enemy-impact-step', type: BATTLE_COMMAND.ADVANCE });
  const playerLog = app.readForTeam('A').combatLog;
  const launched = playerLog.find((entry) => entry.kind === 'enemy.weapon.launched');
  assert.ok(launched);
  assert.equal(launched.enemyId, 'B-1');
  assert.deepEqual(launched.position, { x: 2, y: 0 });
  assert.equal(launched.targetId, 'A-1');
  assert.equal(Object.hasOwn(launched, 'projectileId'), false);
  const received = playerLog.find((entry) => entry.kind === 'damage.received');
  assert.ok(received);
  assert.deepEqual(received.visibleSources, [{ id: 'B-1', position: { x: 2, y: 0 } }]);
  assert.equal(JSON.stringify(playerLog).includes('visibleToTeams'), false);
  assert.equal(JSON.stringify(playerLog).includes('hidden-weapon-name'), false);

  const shooterLog = app.readForTeam('B').combatLog;
  assert.equal(shooterLog.some((entry) => entry.kind === 'weapon.launched' && entry.shipId === 'B-1'), true);
  app.close();
});

test('team combat log reports incoming damage without disclosing a hidden attacker', () => {
  const app = createBattleApplication({
    battleId: 'combat-log-redaction',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 2, y: 0 },
        weapon: { id: 'secret-weapon-b', damage: 7, shieldDamage: 0, range: 5, projectileBTU: 1 } },
    ],
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON,
    commandId: 'hidden-enemy-fire',
    attackerId: 'B-1',
    targetId: 'A-1',
  }).status, 'accepted');
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: 'launch-step' });
  app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: 'impact-step' });

  const playerLog = app.readForTeam('A').combatLog;
  assert.equal(playerLog.some((entry) => entry.kind === 'enemy.weapon.launched'), false);
  const received = playerLog.find((entry) => entry.kind === 'damage.received');
  assert.ok(received);
  assert.equal(received.targetId, 'A-1');
  assert.equal(received.damage, 7);
  assert.equal(Object.hasOwn(received, 'sourceId'), false);
  assert.equal(Object.hasOwn(received, 'visibleSources'), false);
  assert.equal(JSON.stringify(playerLog).includes('B-1'), false);
  assert.equal(JSON.stringify(playerLog).includes('secret-weapon-b'), false);

  const enemyLog = app.readForTeam('B').combatLog;
  const dealt = enemyLog.find((entry) => entry.kind === 'damage.dealt');
  assert.ok(dealt, JSON.stringify(app.read().events));
  assert.equal(dealt.sourceId, 'B-1');
  assert.equal(Object.hasOwn(dealt, 'targetId'), false);
  assert.equal(JSON.stringify(enemyLog).includes('A-1'), false);
  app.close();
});

test('same CommandId and payload is idempotent; a different payload is rejected', () => {
  const app = createApp();
  const command = {
    commandId: 'move-idempotent',
    type: BATTLE_COMMAND.MOVE_SHIP,
    shipId: 'A-1',
    destination: { x: 1, y: 0 },
    segmentBTU: 1,
  };
  const first = app.dispatch(command);
  const duplicate = app.dispatch(command);
  assert.equal(duplicate, first);
  assert.equal(app.read().battle.movement.length, 1);
  const conflict = app.dispatch({ ...command, destination: { x: 2, y: 0 } });
  assert.equal(conflict.code, 'COMMAND_ID_REUSED');
  assert.equal(app.read().battle.movement.length, 1);
});

test('application publishes committed revisions and prevents reentrant commands', () => {
  const app = createApp();
  const revisions = [];
  let reentrant;
  app.subscribe((view) => {
    revisions.push(view.revision);
    reentrant = app.dispatch({ type: BATTLE_COMMAND.ADVANCE });
  });
  app.dispatch({
    commandId: 'move-publish',
    type: BATTLE_COMMAND.MOVE_SHIP,
    shipId: 'A-1',
    destination: { x: 1, y: 0 },
    segmentBTU: 1,
  });
  assert.deepEqual(revisions, [1]);
  assert.equal(reentrant.code, 'REENTRANT_COMMAND');
});

test('weapon scheduling is validated by Runtime boundary and produces event facts', () => {
  const app = createApp();
  const result = app.dispatch({
    commandId: 'fire-1',
    type: BATTLE_COMMAND.LAUNCH_WEAPON,
    attackerId: 'A-1',
    targetId: 'B-1',
  });
  assert.equal(result.status, 'accepted');
  assert.equal(result.data.scheduledBTU, 1);
  app.dispatch({ commandId: 'step-a', type: BATTLE_COMMAND.ADVANCE });
  app.dispatch({ commandId: 'step-b', type: BATTLE_COMMAND.ADVANCE });
  assert.equal(app.read().events.some((event) => event.kind === 'projectile.launched'), true);
});

test('invalid commands and commands after close are rejected', () => {
  const app = createApp();
  assert.equal(app.dispatch({ type: 'NoSuchCommand' }).code, 'UNKNOWN_COMMAND');
  assert.equal(app.close(), true);
  assert.equal(app.dispatch({ type: BATTLE_COMMAND.ADVANCE }).code, 'SESSION_CLOSED');
  assert.throws(() => app.subscribe(() => {}), /closed/);
  assert.equal(app.close(), false);
});


test('closed application reports no pending battle work', () => {
  const app = createApp();
  app.close();
  assert.equal(app.hasPendingMovement(), false);
  assert.equal(app.hasPendingPlayerSkills(), false);
  assert.equal(app.hasPendingTelegraphs(), false);
  assert.equal(app.hasPendingMelee(), false);
});


test('commands with stale ExpectedRevision are rejected without changing the session', () => {
  const app = createApp();
  const first = app.dispatch({
    type: 'MoveShip', commandId: 'rev-move-1', shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }], segmentBTU: 2, expectedRevision: 0,
  });
  assert.equal(first.status, 'accepted');
  const stale = app.dispatch({
    type: 'MoveShip', commandId: 'rev-move-2', shipId: 'B-1',
    waypoints: [{ x: 2, y: 0 }, { x: 3, y: 0 }], segmentBTU: 2, expectedRevision: 0,
  });
  assert.equal(stale.status, 'rejected');
  assert.equal(stale.code, 'STALE_REVISION');
  assert.equal(app.read().revision, 1);
  app.close();
});


test('CancelMove is an application command and publishes the cancellation fact', () => {
  const app = createApp();
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.MOVE_SHIP,
    commandId: 'cancel-move-plan',
    shipId: 'A-1',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }],
    segmentBTU: 2,
  }).status, 'accepted');
  const result = app.dispatch({
    type: BATTLE_COMMAND.CANCEL_MOVE,
    commandId: 'cancel-move-command',
    shipId: 'A-1',
  });
  assert.equal(result.status, 'accepted');
  assert.equal(app.read().battle.movement.length, 0);
  assert.equal(app.read().events.some((event) => event.kind === 'movement.cancelled'), true);
  app.close();
});


test('movement preview is a read-only application query', () => {
  const app = createApp();
  const before = app.read().revision;
  const preview = app.previewMove({ shipId: 'A-1', destination: { x: 1, y: 1 } });
  assert.equal(preview.status, 'available');
  assert.deepEqual(preview.path[0], { x: 0, y: 0 });
  assert.deepEqual(preview.path.at(-1), { x: 1, y: 1 });
  assert.equal(Object.isFrozen(preview.path), true);
  assert.equal(app.read().revision, before);
  const unreachable = app.previewMove({ shipId: 'A-1', destination: { x: 99, y: 99 } });
  assert.equal(unreachable.status, 'unreachable');
  app.close();
});


test('round lock rejects new actions and resolves through RoundStart', () => {
  const app = createApp();
  const locked = app.dispatch({ commandId: 'lock-round-1', type: BATTLE_COMMAND.COMMIT_ROUND });
  assert.equal(locked.status, 'accepted');
  assert.equal(app.hasPendingRoundResolution(), true);
  const lateMove = app.dispatch({
    commandId: 'late-move',
    type: BATTLE_COMMAND.MOVE_SHIP,
    shipId: 'A-1',
    destination: { x: 1, y: 0 },
    segmentBTU: 1,
  });
  assert.equal(lateMove.status, 'rejected');
  assert.equal(lateMove.code, 'ROUND_NOT_PLANNING');

  let steps = 0;
  while (app.hasPendingRoundResolution() && steps < 20) {
    assert.equal(app.dispatch({
      commandId: `round-step-${steps}`, type: BATTLE_COMMAND.ADVANCE,
    }).status, 'accepted');
    steps += 1;
  }
  assert.equal(app.hasPendingRoundResolution(), false);
  assert.equal(app.read().battle.roundIndex, 1);
  assert.equal(app.read().battle.roundPhase, 'Planning');
  app.close();
});




test('team Read Model projects anonymous hostile destruction facts for replayable objectives', () => {
  const app = createBattleApplication({
    battleId: 'objective-projection',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 },
        weapon: { id: 'weapon-a', damage: 8, shieldDamage: 0, range: 5, projectileBTU: 1 } },
      { id: 'B-1', team: 'B', hull: 8, position: { x: 3, y: 0 } },
    ],
    objectives: [{ id: 'clear-hostiles', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1, title: '清除敌方单位' }],
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON, commandId: 'objective-shot',
    attackerId: 'A-1', targetId: 'B-1',
  }).status, 'accepted');
  for (let step = 0; step < 8 && app.read().battle.ships.find((ship) => ship.id === 'B-1')?.status !== 'destroyed'; step += 1) {
    app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: `objective-step-${step}` });
  }
  const view = app.readForTeam('A');
  const fact = view.combatLog.find((entry) => entry.kind === 'enemy.destroyed');
  assert.deepEqual(fact && { kind: fact.kind, count: fact.count }, { kind: 'enemy.destroyed', count: 1 });
  assert.equal(Object.hasOwn(fact, 'ids'), false);
  assert.equal(JSON.stringify(view.combatLog).includes('B-1'), false);
  assert.deepEqual(view.objectives.map(({ id, progress, remaining, state }) => ({ id, progress, remaining, state })), [
    { id: 'clear-hostiles', progress: 1, remaining: 0, state: 'completed' },
  ]);
  assert.deepEqual(view.battle.objectives, view.objectives, 'team battle snapshot must not retain Runtime recount progress');
  app.close();
});


test('team Read Model evaluates mission success from projected objective facts', () => {
  const app = createBattleApplication({
    battleId: 'mission-outcome-success',
    ships: [
      { id: 'A-1', team: 'A', hull: 30, position: { x: 0, y: 0 },
        weapon: { id: 'weapon-a', damage: 8, shieldDamage: 0, range: 5, projectileBTU: 1 } },
      { id: 'B-1', team: 'B', hull: 8, position: { x: 3, y: 0 } },
    ],
    objectives: [{ id: 'clear-hostiles', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1, title: '清除敌方单位' }],
    missionOutcomePolicy: {
      success: { mode: 'all', objectiveIds: ['clear-hostiles'] },
    },
    missionRewards: [
      { id: 'credit-cache', kind: 'currency', targetId: 'credits', quantity: 120 },
      { id: 'unlock-arc', kind: 'unlock', targetId: 'skill:arc' },
    ],
    scenarioMetadata: { missionId: 'mission-07', scenarioId: 'scenario-variant-a' },
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON, commandId: 'mission-outcome-shot',
    attackerId: 'A-1', targetId: 'B-1',
  }).status, 'accepted');
  for (let step = 0; step < 8 && app.read().battle.ships.find((ship) => ship.id === 'B-1')?.status !== 'destroyed'; step += 1) {
    app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: `mission-outcome-step-${step}` });
  }
  const view = app.readForTeam('A');
  assert.equal(view.missionOutcome.state, 'success');
  assert.equal(Object.hasOwn(view.battle, 'missionOutcomePolicy'), false, 'raw policy must not be copied into team Read Model');
  assert.deepEqual(view.missionOutcome.objectiveIds, ['clear-hostiles']);
  assert.equal(view.missionRewards.state, 'ready');
  assert.equal(Object.hasOwn(view.battle, 'missionRewards'), false, 'raw reward definitions must stay outside the team Battle snapshot');
  assert.deepEqual(view.missionRewards.claims.map((claim) => claim.claimId), [
    'mission-07:credit-cache', 'mission-07:unlock-arc',
  ]);
  assert.notEqual(app.sessionId, 'mission-07', 'claim identity must not depend on a battle-session identifier');
  assert.equal(JSON.stringify(view.missionOutcome).includes('B-1'), false);
  const opposingView = app.readForTeam('B');
  assert.equal(opposingView.missionOutcome.state, 'unsupported');
  assert.equal(opposingView.missionOutcome.reason, 'not-mission-owner');
  assert.equal(opposingView.missionRewards.state, 'unsupported');
  assert.deepEqual(opposingView.missionRewards.claims, []);
  app.close();
});

test('explicit mission owner team B receives its own mission outcome and reward claims', () => {
  const app = createBattleApplication({
    battleId: 'mission-owner-b-attempt',
    missionOwnerTeam: 'B',
    scenarioMetadata: { missionId: 'mission-owner-b' },
    ships: [
      { id: 'A-1', team: 'A', hull: 8, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 3, y: 0 },
        weapon: { id: 'weapon-b', damage: 8, shieldDamage: 0, range: 5, projectileBTU: 1 } },
    ],
    objectives: [{ id: 'clear-hostiles', kind: 'eliminate-faction', faction: 'enemy', requiredCount: 1, title: '清除敌方单位' }],
    missionOutcomePolicy: { success: { mode: 'all', objectiveIds: ['clear-hostiles'] } },
    missionRewards: [{ id: 'credit-cache', kind: 'currency', targetId: 'credits', quantity: 25 }],
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON,
    commandId: 'owner-b-shot',
    attackerId: 'B-1',
    targetId: 'A-1',
  }).status, 'accepted');
  for (let step = 0; step < 8 && app.read().battle.ships.find((ship) => ship.id === 'A-1')?.status !== 'destroyed'; step += 1) {
    app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: `owner-b-step-${step}` });
  }
  const ownerView = app.readForTeam('B');
  assert.equal(ownerView.missionOutcome.state, 'success');
  assert.equal(ownerView.missionRewards.claims[0].claimId, 'mission-owner-b:credit-cache');
  const opposingView = app.readForTeam('A');
  assert.equal(opposingView.missionOutcome.reason, 'not-mission-owner');
  assert.deepEqual(opposingView.missionRewards.claims, []);
  app.close();
});

test('team Read Model keeps mission outcome unsupported when no policy is authored', () => {
  const app = createApp();
  const outcome = app.readForTeam('A').missionOutcome;
  assert.equal(outcome.state, 'unsupported');
  assert.equal(outcome.reason, 'policy-missing');
  app.close();
});


test('team Read Model evaluates player-loss failure from friendly destruction facts', () => {
  const app = createBattleApplication({
    battleId: 'mission-outcome-failure',
    ships: [
      { id: 'A-1', team: 'A', hull: 8, position: { x: 0, y: 0 } },
      { id: 'B-1', team: 'B', hull: 30, position: { x: 3, y: 0 },
        weapon: { id: 'weapon-b', damage: 8, shieldDamage: 0, range: 5, projectileBTU: 1 } },
    ],
    objectives: [{ id: 'protect-player', kind: 'eliminate-faction', faction: 'player', requiredCount: 1, title: '保护曙光号' }],
    missionOutcomePolicy: {
      success: { mode: 'all', objectiveIds: ['protect-player'] },
      failure: { objectiveIds: ['protect-player'] },
    },
    missionRewards: [{ id: 'failure-cache', kind: 'currency', targetId: 'credits', quantity: 999 }],
    pulseTimes: [19],
    kMax: 0,
  });
  assert.equal(app.dispatch({
    type: BATTLE_COMMAND.LAUNCH_WEAPON, commandId: 'mission-outcome-failure-shot',
    attackerId: 'B-1', targetId: 'A-1',
  }).status, 'accepted');
  for (let step = 0; step < 8 && app.read().battle.ships.find((ship) => ship.id === 'A-1')?.status !== 'destroyed'; step += 1) {
    app.dispatch({ type: BATTLE_COMMAND.ADVANCE, commandId: `mission-outcome-failure-step-${step}` });
  }
  const view = app.readForTeam('A');
  assert.equal(view.objectives[0].state, 'completed');
  assert.equal(view.missionOutcome.state, 'failure', 'failure wins even if the same objective is also in the success rule');
  assert.deepEqual(view.missionOutcome.objectiveIds, ['protect-player']);
  assert.equal(view.missionRewards.state, 'none');
  assert.equal(view.missionRewards.reason, 'mission-failed');
  assert.equal(JSON.stringify(view.missionOutcome).includes('A-1'), false);
  app.close();
});
