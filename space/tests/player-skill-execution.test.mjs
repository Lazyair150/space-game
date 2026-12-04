import test from 'node:test';
import assert from 'node:assert/strict';
import { createLegacyScenarioDto } from '../src/battle/legacy-scenario.js';
import { createLegacyBattleApplication } from '../src/battle-application.js';

function createScenario({ charge = 2, heat = 0, loadout = ['arc'], enemyHull = 50, enemyTerrain = 'deck' } = {}) {
  const map = Array.from({ length: 2 }, () => Array.from({ length: 5 }, () => ({ type: 'deck' })));
  map[0][3] = { type: enemyTerrain };
  return createLegacyScenarioDto({
    map,
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge, heat }, mov: 4, vision: 7,
      alive: true, mode: 'ship', loadout: loadout.map((id) => ({ id })),
    },
    enemies: [{
      id: 'enemy', kind: 'drone', r: 0, c: 3, hp: enemyHull, maxHp: enemyHull,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'],
    }],
  }, { scenarioId: 'player-skill-execution' });
}

test('ReleasePlayerSkill commits legacy skill effects and resource cost through Application and Impact batch', () => {
  const app = createLegacyBattleApplication(createScenario(), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  const scheduled = app.dispatch({
    type: 'ReleasePlayerSkill',
    commandId: 'release-arc-1',
    playerId: 'player',
    skillId: 'arc',
    targetCell: { x: 3, y: 0 },
    btu: 1,
  });
  assert.equal(scheduled.status, 'accepted');
  assert.equal(scheduled.data.targetCount, 1);
  const duplicate = app.dispatch({
    type: 'ReleasePlayerSkill',
    commandId: 'release-arc-1',
    playerId: 'player',
    skillId: 'arc',
    targetCell: { x: 3, y: 0 },
    btu: 1,
  });
  assert.equal(duplicate, scheduled);

  const advanced = app.dispatch({ type: 'AdvanceBattle', commandId: 'advance-arc-impact' });
  assert.equal(advanced.status, 'accepted');
  const view = app.read();
  assert.equal(view.battle.ships.find((ship) => ship.id === 'enemy').hull, 26);
  assert.equal(view.battle.ships.find((ship) => ship.id === 'player').resources.charge, 1);
  assert.equal(view.battle.ships.find((ship) => ship.id === 'enemy').tacticalState.alerted, true);
  assert.deepEqual(view.battle.ships.find((ship) => ship.id === 'enemy').tacticalState.lastKnown, { x: 0, y: 0 });
  assert.equal(view.events.some((event) => event.kind === 'legacy.player-skill.released'
    && event.skillId === 'arc' && event.effectIds.length === 1), true);
  app.close();
});

test('player skill plans and resolves after a multi-segment movement plan', () => {
  const scenario = createLegacyScenarioDto({
    map: [Array.from({ length: 10 }, () => ({ type: 'deck' }))],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 10,
      alive: true, mode: 'ship', loadout: [{ id: 'arc' }],
    },
    enemies: [{
      id: 'enemy', kind: 'drone', r: 0, c: 9, hp: 50, maxHp: 50,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'],
    }],
  });
  const app = createLegacyBattleApplication(scenario, {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  const beforeMovePreview = app.previewPlayerSkill({
    playerId: 'player', skillId: 'arc', targetCell: { x: 9, y: 0 },
  });
  assert.equal(beforeMovePreview.status, 'unavailable');

  assert.equal(app.dispatch({
    type: 'MoveShip', commandId: 'plan-four-cell-move', shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }, { x: 3, y: 0 }, { x: 4, y: 0 }],
    segmentBTU: 1,
  }).status, 'accepted');
  const afterMovePreview = app.previewPlayerSkill({
    playerId: 'player', skillId: 'arc', targetCell: { x: 9, y: 0 },
  });
  assert.equal(afterMovePreview.status, 'available');
  assert.equal(afterMovePreview.plan.targetEffects.length, 1);

  const tooEarly = app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'skill-before-move-completes',
    playerId: 'player', skillId: 'arc', targetCell: { x: 9, y: 0 }, btu: 1,
  });
  assert.equal(tooEarly.status, 'rejected');
  assert.equal(tooEarly.code, 'ACTION_BEFORE_MOVEMENT');

  const scheduled = app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'skill-after-move',
    playerId: 'player', skillId: 'arc', targetCell: { x: 9, y: 0 },
  });
  assert.equal(scheduled.status, 'accepted');
  assert.equal(scheduled.data.scheduledBTU, 4);
  app.dispatch({ type: 'CommitRound', commandId: 'commit-move-and-skill' });
  for (let i = 0; i < 5; i += 1) {
    assert.equal(app.dispatch({ type: 'AdvanceBattle', commandId: `advance-move-skill-${i}` }).status, 'accepted');
  }
  const view = app.read();
  assert.deepEqual(view.battle.ships.find((ship) => ship.id === 'player').position, { x: 4, y: 0 });
  assert.equal(view.battle.ships.find((ship) => ship.id === 'enemy').hull, 26);
  assert.equal(view.battle.ships.find((ship) => ship.id === 'player').resources.charge, 1);
  app.close();
});


test('ReleasePlayerSkill rejects unavailable skills without scheduling or spending resources', () => {
  const app = createLegacyBattleApplication(createScenario({ charge: 0 }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  const result = app.dispatch({
    type: 'ReleasePlayerSkill',
    commandId: 'release-arc-no-charge',
    playerId: 'player',
    skillId: 'arc',
    targetCell: { x: 3, y: 0 },
    btu: 1,
  });
  assert.equal(result.status, 'rejected');
  assert.equal(result.code, 'SKILL_UNAVAILABLE');
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'player').resources.charge, 0);
  assert.equal(app.read().battle.pendingEvents, 3);
  app.close();
});


test('pending player skill reserves the round action and commits its resource cost at Impact', () => {
  const app = createLegacyBattleApplication(createScenario({ charge: 2 }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  const command = (commandId, btu) => ({
    type: 'ReleasePlayerSkill', commandId, playerId: 'player',
    skillId: 'arc', targetCell: { x: 3, y: 0 }, btu,
  });
  assert.equal(app.dispatch(command('reserve-arc-1', 1)).status, 'accepted');
  const beforeImpact = app.read();
  assert.equal(beforeImpact.battle.ships.find((ship) => ship.id === 'player').resources.charge, 2);
  assert.equal(beforeImpact.battle.ships.find((ship) => ship.id === 'player').actionState.hasActed, true);

  const sameSlot = app.dispatch(command('reserve-arc-same-slot', 1));
  assert.equal(sameSlot.status, 'rejected');
  assert.equal(sameSlot.code, 'SKILL_SLOT_RESERVED');
  const laterSlot = app.dispatch(command('reserve-arc-later-slot', 2));
  assert.equal(laterSlot.status, 'rejected');
  assert.equal(laterSlot.code, 'ROUND_ACTION_SPENT');

  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-reserved-arc-1' });
  const afterImpact = app.read();
  assert.equal(afterImpact.battle.ships.find((ship) => ship.id === 'player').resources.charge, 1);
  assert.equal(afterImpact.battle.ships.find((ship) => ship.id === 'player').actionState.hasActed, true);
  app.close();
});


test('Flame skill commits scorch terrain as a new board snapshot at Impact', () => {
  const app = createLegacyBattleApplication(createScenario({ heat: 1, loadout: ['flame'] }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  const result = app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'release-flame', playerId: 'player',
    skillId: 'flame', targetCell: { x: 3, y: 0 }, btu: 1,
  });
  assert.equal(result.status, 'accepted');
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-flame' });
  const view = app.read();
  assert.equal(view.battle.board.cells[0][1].kind, 'scorched');
  assert.equal(view.battle.board.cells[0][1].blocksMovement, false);
  assert.equal(view.battle.ships.find((ship) => ship.id === 'player').resources.heat, 0);
  assert.equal(view.events.some((event) => event.kind === 'terrain.scorched'), true);
  app.close();
});

test('Blink displacement commits in Movement phase before skill Impact', () => {
  const app = createLegacyBattleApplication(createScenario({ charge: 1, loadout: ['blink'] }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'release-blink', playerId: 'player',
    skillId: 'blink', targetCell: { x: 3, y: 0 }, btu: 1,
  });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-blink-movement' });
  const afterMovement = app.read();
  assert.deepEqual(afterMovement.battle.ships.find((ship) => ship.id === 'player').position, { x: 2, y: 0 });
  assert.equal(afterMovement.battle.ships.find((ship) => ship.id === 'enemy').hull, 50);
  assert.equal(afterMovement.events.some((event) => event.kind === 'ship.dashed'), true);
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-blink-impact' });
  const view = app.read();
  assert.equal(view.battle.ships.find((ship) => ship.id === 'enemy').hull, 32);
  app.close();
});

test('Core skill knockback commits only legal destination cells', () => {
  const app = createLegacyBattleApplication(createScenario({ heat: 4, loadout: ['core'], enemyHull: 100 }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'release-core', playerId: 'player',
    skillId: 'core', targetCell: { x: 3, y: 0 }, btu: 1,
  });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-core' });
  const view = app.read();
  assert.deepEqual(view.battle.ships.find((ship) => ship.id === 'enemy').position, { x: 4, y: 0 });
  assert.equal(view.events.some((event) => event.kind === 'ship.knockback'), true);
  app.close();
});


test('player skill is cancelled when its planned movement origin does not commit', () => {
  const scenario = createLegacyScenarioDto({
    map: [Array.from({ length: 5 }, () => ({ type: 'deck' }))],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 5,
      alive: true, mode: 'ship', loadout: [{ id: 'arc' }],
    },
    enemies: [
      { id: 'blocker', kind: 'drone', r: 0, c: 1, hp: 50, maxHp: 50,
        stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
        alive: true, skills: ['laser'] },
      { id: 'target', kind: 'drone', r: 0, c: 3, hp: 50, maxHp: 50,
        stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
        alive: true, skills: ['laser'] },
    ],
  });
  const app = createLegacyBattleApplication(scenario, {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  assert.equal(app.dispatch({
    type: 'MoveShip', commandId: 'blocked-player-move', shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }], segmentBTU: 1,
  }).status, 'accepted');
  const skill = app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'skill-after-blocked-move',
    playerId: 'player', skillId: 'arc', targetCell: { x: 3, y: 0 },
  });
  assert.equal(skill.status, 'accepted');
  app.dispatch({ type: 'CommitRound', commandId: 'commit-blocked-origin' });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-blocked-movement' });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-displaced-skill' });
  const view = app.read();
  assert.deepEqual(view.battle.ships.find((ship) => ship.id === 'player').position, { x: 0, y: 0 });
  assert.equal(view.battle.ships.find((ship) => ship.id === 'blocker').hull, 50);
  assert.equal(view.battle.ships.find((ship) => ship.id === 'target').hull, 50);
  assert.equal(view.battle.ships.find((ship) => ship.id === 'player').resources.charge, 2);
  assert.equal(view.events.some((event) => event.kind === 'legacy.player-skill.cancelled'
    && event.reason === 'source-displaced'), true);
  app.close();
});


test('Arc receives its coolant terrain damage bonus', () => {
  const app = createLegacyBattleApplication(createScenario({ enemyTerrain: 'coolant' }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'arc-coolant-bonus',
    playerId: 'player', skillId: 'arc', targetCell: { x: 3, y: 0 },
  });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-arc-coolant' });
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'enemy').hull, 14);
  app.close();
});

test('EMP applies area damage and stability loss', () => {
  const app = createLegacyBattleApplication(createScenario({ charge: 2, loadout: ['emp'] }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'release-emp',
    playerId: 'player', skillId: 'emp', targetCell: { x: 3, y: 0 },
  });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-emp' });
  const enemy = app.read().battle.ships.find((ship) => ship.id === 'enemy');
  assert.equal(enemy.hull, 36);
  assert.equal(enemy.stability, 2);
  app.close();
});

test('Storm applies its high-cost area damage', () => {
  const app = createLegacyBattleApplication(createScenario({ charge: 3, loadout: ['storm'] }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'release-storm',
    playerId: 'player', skillId: 'storm', targetCell: { x: 3, y: 0 },
  });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-storm' });
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'enemy').hull, 6);
  app.close();
});

test('Incendiary applies area damage and scorches covered terrain', () => {
  const app = createLegacyBattleApplication(createScenario({ heat: 2, loadout: ['incendiary'] }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'release-incendiary',
    playerId: 'player', skillId: 'incendiary', targetCell: { x: 3, y: 0 },
  });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-incendiary' });
  const view = app.read().battle;
  assert.equal(view.ships.find((ship) => ship.id === 'enemy').hull, 26);
  assert.equal(view.board.cells[0][3].kind, 'scorched');
  app.close();
});

test('Vent reduces heat without requiring a target cell', () => {
  const app = createLegacyBattleApplication(createScenario({ heat: 3, loadout: ['vent'] }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 0,
  });
  app.dispatch({
    type: 'ReleasePlayerSkill', commandId: 'release-vent',
    playerId: 'player', skillId: 'vent',
  });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'resolve-vent' });
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'player').resources.heat, 1);
  app.close();
});
