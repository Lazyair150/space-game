import test from 'node:test';
import assert from 'node:assert/strict';
import { createLegacyRuntimeOptions } from '../src/battle/legacy-runtime-adapter.js';
import { createLegacyBattleApplication } from '../src/battle-application.js';
import { createLegacyScenarioDto } from '../src/battle/legacy-scenario.js';
import { BattleRuntime } from '../src/battle/runtime.js';

function scenario({ playerWeapon = null, missionOutcomePolicy = null, missionId = undefined, missionOwnerTeam = 'A' } = {}) {
  return createLegacyScenarioDto({
    missionId,
    missionOwnerTeam,
    map: [[{ type: 'deck' }, { type: 'crate' }, { type: 'coolant' }], [{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 120, maxHp: 150,
      stab: 2, maxStab: 3, energy: { charge: 4, heat: 2 }, mov: 3, vision: 7,
      alive: true, mode: 'ship', loadout: [{ id: 'arc' }], weapon: playerWeapon,
    },
    missionOutcomePolicy,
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
  assert.deepEqual(options.ships.find((ship) => ship.id === 'player').resources, { charge: 4, heat: 2 });
  const runtime = new BattleRuntime(options);
  assert.equal(options.scenarioMetadata.missionId, 'legacy-fixture');
  assert.equal(runtime.getMissionId(), 'legacy-fixture');
  assert.equal(options.missionOwnerTeam, 'A');
  assert.equal(runtime.getMissionOwnerTeam(), 'A');
  const explicitOptions = createLegacyRuntimeOptions(scenario({
    missionId: 'campaign-mission-07', missionOwnerTeam: 'B',
  }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  assert.equal(explicitOptions.scenarioMetadata.missionId, 'campaign-mission-07');
  assert.equal(explicitOptions.missionOwnerTeam, 'B');
  const view = runtime.snapshot();
  const player = view.ships.find((ship) => ship.id === 'player');
  assert.equal(player.team, 'A');
  assert.equal(player.hull, 120);
  assert.equal(player.stability, 2);
  assert.deepEqual(player.resources, { charge: 4, heat: 2 });
  assert.equal(player.weapon, null);
  assert.equal(view.scenario.scenarioId, 'legacy-fixture');
  assert.equal(view.objectives[0].id, 'clear-hostiles');
  assert.equal(view.objectives[0].state, 'active');
  assert.equal(view.objectives[0].progress, 0);
  assert.equal(view.objectives[0].remaining, 1);
  assert.deepEqual(player.skillIds, ['arc']);
  assert.equal(runtime.grid.isBlocked({ x: 1, y: 0 }), true);
  const enemy = view.ships.find((ship) => ship.id === 'enemy-1');
  assert.equal(enemy.tacticalState.role, 'patrol');
  assert.deepEqual(enemy.tacticalState.patrol, [{ r: 1, c: 2 }]);
  assert.equal(runtime.grid.terrainAt({ x: 2, y: 0 }).resourceEffects.heat, -1);
});

test('legacy adapter preserves authored weapon fields while Runtime applies guidance defaults', () => {
  const dto = scenario({
    playerWeapon: { id: 'starter-railgun', damage: 12, shieldDamage: 8, range: 6, projectileBTU: 2 },
  });
  const options = createLegacyRuntimeOptions(dto, {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  assert.deepEqual(options.ships.find((ship) => ship.id === 'player').weapon, {
    id: 'starter-railgun', damage: 12, shieldDamage: 8, range: 6, projectileBTU: 2,
  });
  assert.equal(options.ships.find((ship) => ship.id === 'enemy-1').weapon, null);
  const runtime = new BattleRuntime(options);
  assert.deepEqual(runtime.snapshot().ships.find((ship) => ship.id === 'player').weapon, {
    id: 'starter-railgun', damage: 12, shieldDamage: 8, range: 6, projectileBTU: 2,
    guidanceMode: 'direct', guidanceRange: 6,
  });
});

test('Application launches an explicitly authored weapon and commits its projectile impact', () => {
  const dto = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 120, maxHp: 150,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 3, vision: 7,
      alive: true, mode: 'ship',
      weapon: { id: 'starter-railgun', damage: 12, shieldDamage: 0, range: 6, projectileBTU: 2 },
    },
    enemies: [{
      id: 'enemy-1', kind: 'drone', r: 0, c: 2, hp: 50, maxHp: 60,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: [], patrol: [], role: 'guard',
    }],
  });
  const app = createLegacyBattleApplication(dto, {
    roundLength: 20, pulseTimes: [10, 15], kMax: 1,
  });
  const launch = app.dispatch({
    type: 'LaunchWeapon',
    commandId: 'authored-weapon-launch',
    attackerId: 'player',
    targetId: 'enemy-1',
    btu: 1,
  });
  assert.equal(launch.status, 'accepted');
  app.dispatch({ type: 'CommitRound', commandId: 'authored-weapon-commit' });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'authored-weapon-launch-step' });
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'enemy-1').hull, 50);
  app.dispatch({ type: 'AdvanceBattle', commandId: 'authored-weapon-flight-step' });
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'enemy-1').hull, 50);
  app.dispatch({ type: 'AdvanceBattle', commandId: 'authored-weapon-impact-step' });
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'enemy-1').hull, 38);
  const combatLog = app.readForTeam('A').combatLog;
  assert.equal(combatLog.some((event) => event.kind === 'weapon.launched' && event.impactBTU === 3), true);
  assert.equal(combatLog.some((event) => event.kind === 'damage.dealt' && event.damage === 12), true);
  assert.equal(JSON.stringify(combatLog).includes('enemy-1'), false);
  app.close();
});

test('Application defers default weapon launch until after the planned movement segment', () => {
  const dto = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 3, vision: 7,
      alive: true, mode: 'ship',
      weapon: { id: 'short-rail', damage: 8, shieldDamage: 4, range: 3, projectileBTU: 1 },
    },
    enemies: [{
      id: 'enemy', kind: 'drone', r: 0, c: 2, hp: 40, maxHp: 40,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: [], patrol: [], role: 'guard',
    }],
  });
  const app = createLegacyBattleApplication(dto, {
    roundLength: 20, pulseTimes: [10, 15], kMax: 0,
  });
  app.dispatch({
    type: 'MoveShip',
    commandId: 'weapon-after-move-plan',
    shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 1, y: 0 }],
    segmentBTU: 2,
  });
  const launch = app.dispatch({
    type: 'LaunchWeapon',
    commandId: 'weapon-after-move-plan-fire',
    attackerId: 'player',
    targetId: 'enemy',
  });
  assert.equal(launch.status, 'accepted');
  assert.equal(launch.data.scheduledBTU, 2);
  app.dispatch({ type: 'CommitRound', commandId: 'weapon-after-move-commit' });
  assert.equal(app.dispatch({ type: 'AdvanceBattle', commandId: 'weapon-after-move-step' }).status, 'accepted');
  assert.deepEqual(app.read().battle.ships.find((ship) => ship.id === 'player').position, { x: 1, y: 0 });
  app.close();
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
  assert.equal(app.hasPendingMovement(), true);
  assert.equal(app.read().battle.movement.some((plan) => plan.actorId === 'enemy-1'), true);
  const duplicatePlan = app.dispatch({
    type: 'PlanEnemyMoves', commandId: 'enemy-plan-2', playerId: 'player', segmentBTU: 1,
  });
  assert.equal(duplicatePlan.status, 'rejected');
  assert.equal(duplicatePlan.code, 'MOVEMENT_ALREADY_SCHEDULED');
  app.dispatch({ type: 'AdvanceBattle', commandId: 'enemy-move-1' });
  assert.deepEqual(app.read().battle.ships.find((ship) => ship.id === 'enemy-1').position, { x: 2, y: 1 });
  assert.equal(app.hasPendingMovement(), false);
  app.close();
});


test('Application locks enemy Telegraph against the planned player origin before same-round movement', () => {
  const scenarioDto = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }],
      [{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 7,
      alive: true, mode: 'ship', loadout: [],
    },
    enemies: [{
      id: 'enemy', kind: 'drone', r: 0, c: 4, hp: 50, maxHp: 50,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'], patrol: [], role: 'guard',
    }],
  }, { scenarioId: 'telegraph-fixture' });
  const app = createLegacyBattleApplication(scenarioDto, {
    roundLength: 20, pulseTimes: [10, 15], kMax: 1,
  });

  // Player and enemy plans are both submitted before the round is committed.
  const scheduled = app.dispatch({
    type: 'MoveShip',
    commandId: 'player-plan-move',
    shipId: 'player',
    waypoints: [{ x: 0, y: 0 }, { x: 0, y: 1 }],
    segmentBTU: 1,
  });
  assert.equal(scheduled.status, 'accepted');

  const locked = app.dispatch({
    type: 'LockEnemyTelegraphs',
    commandId: 'telegraph-lock-1',
    playerId: 'player',
  });
  assert.equal(locked.status, 'accepted');
  assert.equal(locked.data.locked, true);
  const visibleEnemy = app.readForTeam('A').battle.ships.find((ship) => ship.id === 'enemy');
  assert.ok(visibleEnemy.tacticalState.telegraph);
  assert.ok(visibleEnemy.tacticalState.telegraph.coveredTiles.some((tile) => tile.x === 0 && tile.y === 0));

  const committed = app.dispatch({ type: 'CommitRound', commandId: 'commit-telegraph-round' });
  assert.equal(committed.status, 'accepted');
  const resolution = app.dispatch({
    type: 'ResolveEnemyTelegraphs', commandId: 'telegraph-resolve-1',
  });
  assert.equal(resolution.status, 'accepted');
  assert.equal(resolution.data.scheduled, true);

  app.dispatch({ type: 'AdvanceBattle', commandId: 'telegraph-move-phase' });
  app.dispatch({ type: 'AdvanceBattle', commandId: 'telegraph-impact-phase' });
  const enemy = app.read().battle.ships.find((ship) => ship.id === 'enemy');
  assert.equal(enemy.tacticalState.telegraph, null);
  assert.equal(app.read().events.some((event) => event.kind === 'enemy.telegraph.missed'), true);
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'player').hull, 100);
  app.close();
});



test('enemy AI uses its own vision while hidden Telegraphs stay out of the player read model', () => {
  const scenarioDto = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }],
      [{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 1,
      alive: true, mode: 'ship', loadout: [],
    },
    enemies: [{
      id: 'enemy', kind: 'drone', r: 0, c: 4, hp: 50, maxHp: 50,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'], patrol: [], role: 'guard',
    }],
  });
  const app = createLegacyBattleApplication(scenarioDto, {
    roundLength: 20, pulseTimes: [10, 15], kMax: 1,
  });
  const result = app.dispatch({
    type: 'LockEnemyTelegraphs', commandId: 'hidden-telegraph', playerId: 'player',
  });
  assert.equal(result.status, 'accepted');
  assert.equal(result.data.locked, true);
  assert.equal(app.hasLockedEnemyTelegraphs(), true);
  assert.equal(app.read().battle.ships.find((ship) => ship.id === 'enemy').tacticalState.telegraph.skillId, 'laser');

  const playerRead = app.readForTeam('A');
  const playerView = playerRead.battle;
  assert.equal(playerView.ships.some((ship) => ship.id === 'enemy'), false);
  assert.equal(playerView.intel.visibleEnemyIds.includes('enemy'), false);
  assert.equal(JSON.stringify(playerView).includes('enemy.telegraph'), false);
  assert.equal(JSON.stringify(playerRead.combatLog).includes('enemy'), false);
  assert.equal(JSON.stringify(playerRead.combatLog).includes('laser'), false);
  app.close();
});


test('locked enemy Telegraph hits the original tile when the player does not move', () => {
  const scenarioDto = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }],
      [{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 7,
      alive: true, mode: 'ship', loadout: [],
    },
    enemies: [{
      id: 'enemy', kind: 'drone', r: 0, c: 4, hp: 50, maxHp: 50,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'], patrol: [], role: 'guard',
    }],
  });
  const app = createLegacyBattleApplication(scenarioDto, {
    roundLength: 20, pulseTimes: [10, 15], kMax: 1,
  });
  const enemyChargeBefore = app.read().battle.ships.find((ship) => ship.id === 'enemy').resources.charge;
  app.dispatch({ type: 'LockEnemyTelegraphs', commandId: 'hit-lock', playerId: 'player' });
  const scheduled = app.dispatch({ type: 'ResolveEnemyTelegraphs', commandId: 'hit-resolve' });
  assert.equal(scheduled.data.scheduled, true);
  app.dispatch({ type: 'AdvanceBattle', commandId: 'hit-impact' });
  const view = app.read();
  assert.equal(view.battle.ships.find((ship) => ship.id === 'player').hull, 90);
  const playerRead = app.readForTeam('A');
  const incoming = playerRead.combatLog.find((event) => event.kind === 'damage.received');
  assert.equal(incoming.targetId, 'player');
  assert.equal(incoming.damage, 10);
  assert.deepEqual(incoming.visibleSources, [{ id: 'enemy', position: { x: 4, y: 0 } }]);
  const hit = view.events.find((event) => event.kind === 'enemy.telegraph.hit');
  assert.equal(hit.resourceAfter, enemyChargeBefore - 1);
  assert.equal(view.battle.ships.find((ship) => ship.id === 'enemy').resources.charge, enemyChargeBefore - 1);
  app.close();
});


test('player skill preview is available through Application without consuming resources or revision', () => {
  const scenarioDto = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }, { type: 'coolant' }],
      [{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 7,
      alive: true, mode: 'ship', loadout: [{ id: 'arc' }],
    },
    enemies: [{
      id: 'enemy', kind: 'drone', r: 0, c: 2, hp: 50, maxHp: 50,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'],
    }],
  });
  const app = createLegacyBattleApplication(scenarioDto, {
    roundLength: 20, pulseTimes: [10, 15], kMax: 1,
  });
  const before = app.read();
  const initialCharge = before.battle.ships.find((ship) => ship.id === 'player').resources.charge;
  const preview = app.previewPlayerSkill({
    playerId: 'player', skillId: 'arc', targetCell: { x: 2, y: 0 },
  });
  assert.equal(preview.status, 'available');
  assert.equal(preview.plan.targetEffects[0].damage, 36);
  const after = app.read();
  assert.equal(after.revision, before.revision);
  assert.equal(after.battle.ships.find((ship) => ship.id === 'player').resources.charge, initialCharge);
  app.close();
});


test('team Read Model hides enemies outside vision and strips enemy AI internals', () => {
  const scenarioDto = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }],
      [{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 1,
      alive: true, mode: 'ship', loadout: [{ id: 'arc' }],
    },
    enemies: [{
      id: 'hidden', kind: 'drone', r: 0, c: 4, hp: 50, maxHp: 50,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'], patrol: [{ r: 1, c: 4 }], role: 'patrol',
    }],
  });
  const app = createLegacyBattleApplication(scenarioDto, {
    roundLength: 20, pulseTimes: [10], kMax: 1,
  });
  const playerView = app.readForTeam('A');
  assert.equal(playerView.battle.ships.some((ship) => ship.id === 'hidden'), false);
  assert.deepEqual(playerView.battle.intel.visibleEnemyIds, []);
  assert.equal(app.read().battle.ships.some((ship) => ship.id === 'hidden'), true);
  const hiddenPreview = app.previewPlayerSkill({ playerId: 'player', skillId: 'arc', targetCell: { x: 4, y: 0 } });
  assert.equal(hiddenPreview.status, 'available');
  assert.equal(hiddenPreview.plan.targetEffects.length, 0);
  app.close();

  const visibleDto = createLegacyScenarioDto({
    map: [[{ type: 'deck' }, { type: 'deck' }, { type: 'deck' }]],
    player: {
      id: 'player', kind: 'player', r: 0, c: 0, hp: 100, maxHp: 100,
      stab: 3, maxStab: 3, energy: { charge: 2, heat: 0 }, mov: 4, vision: 5,
      alive: true, mode: 'ship', loadout: [],
    },
    enemies: [{
      id: 'visible', kind: 'drone', r: 0, c: 2, hp: 50, maxHp: 50,
      stab: 3, maxStab: 3, energy: { charge: 1, heat: 0 }, mov: 2, vision: 5,
      alive: true, skills: ['laser'], patrol: [{ r: 0, c: 1 }], role: 'patrol',
    }],
  });
  const visibleApp = createLegacyBattleApplication(visibleDto, {
    roundLength: 20, pulseTimes: [10], kMax: 1,
  });
  const visibleEnemy = visibleApp.readForTeam('A').battle.ships.find((ship) => ship.id === 'visible');
  assert.equal(visibleEnemy.skillIds, undefined);
  assert.equal(visibleEnemy.tacticalState?.patrol, undefined);
  assert.equal(visibleEnemy.tacticalState?.telegraph, undefined);
  visibleApp.close();
});


test('legacy adapter carries authored mission outcome policy into an immutable Runtime contract', () => {
  const policy = {
    success: { mode: 'all', objectiveIds: ['clear-hostiles'] },
    failure: { objectiveIds: ['protect-player'] },
  };
  const options = createLegacyRuntimeOptions(scenario({ missionOutcomePolicy: policy }), {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  assert.deepEqual(options.missionOutcomePolicy, policy);
  const runtime = new BattleRuntime(options);
  assert.deepEqual(runtime.getMissionOutcomePolicy(), policy);
  assert.equal(Object.isFrozen(runtime.getMissionOutcomePolicy()), true);
  assert.equal(Object.hasOwn(runtime.snapshot(), 'missionOutcomePolicy'), false);
});


test('legacy adapter preserves authored mission reward definitions without granting them', () => {
  const source = scenario();
  const authored = [{ id: 'credit-cache', kind: 'currency', targetId: 'credits', quantity: 100 }];
  const dto = Object.freeze({ ...source, missionRewards: authored });
  const options = createLegacyRuntimeOptions(dto, {
    roundLength: 20, pulseTimes: [5, 10, 15], kMax: 1,
  });
  assert.deepEqual(options.missionRewards, authored);
  const runtime = new BattleRuntime(options);
  assert.deepEqual(runtime.getMissionRewardDefinitions(), authored);
  assert.equal(Object.isFrozen(runtime.getMissionRewardDefinitions()), true);
  assert.equal(Object.hasOwn(runtime.snapshot(), 'missionRewards'), false);
});
