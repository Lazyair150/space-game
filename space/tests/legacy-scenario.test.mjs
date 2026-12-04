import test from 'node:test';
import assert from 'node:assert/strict';
import { createLegacyScenarioDto, LEGACY_SCENARIO_SCHEMA } from '../src/battle/legacy-scenario.js';

function fixture() {
  return {
    turn: 3,
    phase: 'MOVE_PHASE',
    mode: 'ship',
    map: Object.assign([
      [{ type: 'wall' }, { type: 'deck' }, { type: 'crate' }],
      [{ type: 'grate' }, { type: 'coolant' }, { type: 'scorched' }],
    ], {
      spawns: {
        layout: '测试舱段',
        player: { r: 1, c: 0 },
        reactor: { r: 1, c: 2 },
        stations: [{ r: 0, c: 1, type: 'grate' }],
        branchRooms: [{ r: 1, c: 1, size: 3 }],
        enemies: [{ id: 'drone-1', r: 0, c: 1, patrol: [{ r: 0, c: 1 }], role: 'patrol' }],
      },
      metrics: { grate: 1, coolant: 1 },
    }),
    player: {
      kind: 'player', name: '母舰「曙光」', r: 1, c: 0, hp: 120, maxHp: 150,
      stab: 2, maxStab: 3, energy: { charge: 2, heat: 4 }, mov: 3,
      vision: 7, alive: true, mode: 'ship', loadout: [{ id: 'arc' }, { id: 'emp' }],
    },
    enemies: [{
      id: 'drone-1', kind: 'drone', name: '巡逻机', r: 0, c: 1, hp: 60,
      maxHp: 60, stab: 3, maxStab: 3, energy: { charge: 1, heat: 1 },
      mov: 3, vision: 6, alive: true, skills: ['laser'],
      patrol: [{ r: 0, c: 1 }], role: 'patrol', anchor: { r: 0, c: 1 }, intent: { skill: 'laser', aim: { r: 1, c: 1 } },
    }],
  };
}

test('legacy scenario DTO preserves original board, terrain semantics and unit data', () => {
  const source = fixture();
  const dto = createLegacyScenarioDto(source, { seed: 42, scenarioId: 'test-42' });
  assert.equal(dto.schema, LEGACY_SCENARIO_SCHEMA);
  assert.deepEqual(dto.dimensions, { width: 3, height: 2 });
  assert.equal(dto.terrain[0][2].blocksMovement, true);
  assert.equal(dto.terrain[1][0].kind, 'grate');
  assert.deepEqual(dto.terrain[1][0].resourceEffects, { chargePerTurn: 2, heatPerTurn: 0 });
  assert.deepEqual(dto.terrain[1][1].resourceEffects, { chargePerTurn: 1, heatPerTurn: -1 });
  assert.deepEqual(dto.terrain[1][2].effects, ['fire-skill-may-create-scorch']);
  assert.deepEqual(dto.units[0].position, { x: 0, y: 1 });
  assert.equal(dto.units[0].resources.charge, 2);
  assert.deepEqual(dto.units[1].skillIds, ['laser']);
  assert.equal(dto.provenance.layout, '测试舱段');
  assert.deepEqual(dto.provenance.stations, [{ r: 0, c: 1, type: 'grate' }]);
  assert.deepEqual(dto.provenance.branchRooms, [{ r: 1, c: 1, size: 3 }]);
  assert.equal(dto.units[1].tacticalState.role, 'patrol');
  assert.deepEqual(dto.units[1].tacticalState.patrol, [{ r: 0, c: 1 }]);
  assert.equal(dto.seed, 42);
});

test('scenario DTO preserves only explicitly authored weapon data with normalized defaults', () => {
  const source = fixture();
  source.player.weapon = { id: 'starter-railgun', damage: 12, range: 6 };
  const dto = createLegacyScenarioDto(source);
  assert.deepEqual(dto.units[0].weapon, {
    id: 'starter-railgun',
    damage: 12,
    shieldDamage: 12,
    range: 6,
    projectileBTU: 1,
  });
  assert.equal(dto.units[1].weapon, null);
  assert.throws(() => createLegacyScenarioDto({
    ...fixture(),
    player: { ...fixture().player, weapon: { id: '', damage: 12, range: 6 } },
  }), /weapon.id/);
  assert.throws(() => createLegacyScenarioDto({
    ...fixture(),
    player: { ...fixture().player, weapon: { id: 'bad', damage: 0, range: 6 } },
  }), /weapon 参数无效/);
});

test('DTO is deeply immutable and does not alias mutable legacy state', () => {
  const source = fixture();
  const dto = createLegacyScenarioDto(source);
  source.map[0][1].type = 'wall';
  source.player.energy.charge = 0;
  source.enemies[0].patrol[0].r = 1;
  assert.equal(dto.terrain[0][1].kind, 'deck');
  assert.equal(dto.units[0].resources.charge, 2);
  assert.deepEqual(dto.units[1].position, { x: 1, y: 0 });
  assert.equal(Object.isFrozen(dto.terrain[0][1]), true);
  assert.equal(Object.isFrozen(dto.units[0].resources), true);
  assert.throws(() => { dto.units[0].position.x = 99; }, TypeError);
});

test('invalid or non-rectangular legacy maps are rejected', () => {
  assert.throws(() => createLegacyScenarioDto({ map: [], player: {} }), /地图/);
  assert.throws(() => createLegacyScenarioDto({ map: [[{}], [{}, {}]], player: {} }), /矩形/);
  assert.throws(() => createLegacyScenarioDto({ map: [[{}]], player: null }), /玩家/);
  assert.throws(() => createLegacyScenarioDto({ map: [[{ type: 'lava' }]], player: { r: 0, c: 0 } }), /未知 Legacy 地形类型/);
});


test('scenario DTO preserves an explicitly authored mission outcome policy immutably', () => {
  const source = fixture();
  source.missionOutcomePolicy = {
    success: { mode: 'all', objectiveIds: ['clear-hostiles'] },
    failure: { objectiveIds: ['protect-player'] },
  };
  const dto = createLegacyScenarioDto(source);
  assert.deepEqual(dto.missionOutcomePolicy, source.missionOutcomePolicy);
  assert.equal(Object.isFrozen(dto.missionOutcomePolicy), true);
  assert.equal(Object.isFrozen(dto.missionOutcomePolicy.success.objectiveIds), true);
  source.missionOutcomePolicy.success.objectiveIds.push('late-edit');
  assert.deepEqual(dto.missionOutcomePolicy.success.objectiveIds, ['clear-hostiles']);
});

test('scenario DTO preserves a stable authored mission identity separate from scenario variant', () => {
  const source = fixture();
  source.missionId = 'campaign-mission-07';
  source.missionOwnerTeam = 'B';
  const authored = createLegacyScenarioDto(source, { scenarioId: 'mission-07-variant-b' });
  assert.equal(authored.scenarioId, 'mission-07-variant-b');
  assert.equal(authored.missionId, 'campaign-mission-07');
  assert.equal(authored.missionOwnerTeam, 'B');

  const fallback = createLegacyScenarioDto(fixture(), { scenarioId: 'mission-08' });
  assert.equal(fallback.missionId, 'mission-08');
  assert.equal(fallback.missionOwnerTeam, 'A');
});

test('scenario DTO keeps mission outcome policy absent when not authored', () => {
  const dto = createLegacyScenarioDto(fixture());
  assert.equal(dto.missionOutcomePolicy, null);
});


test('scenario DTO preserves explicitly authored mission reward definitions immutably', () => {
  const source = fixture();
  source.missionRewards = [{ id: 'credit-cache', kind: 'currency', targetId: 'credits', quantity: 100 }];
  const dto = createLegacyScenarioDto(source);
  assert.deepEqual(dto.missionRewards, source.missionRewards);
  assert.equal(Object.isFrozen(dto.missionRewards), true);
  assert.equal(Object.isFrozen(dto.missionRewards[0]), true);
  source.missionRewards[0].quantity = 999;
  assert.equal(dto.missionRewards[0].quantity, 100);
});

test('scenario DTO defaults to an empty mission reward table', () => {
  assert.deepEqual(createLegacyScenarioDto(fixture()).missionRewards, []);
});
