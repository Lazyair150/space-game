/**
 * Pure adapter from the original Space tactical scenario into a versioned DTO.
 *
 * This is a migration boundary only: it does not execute old rules, mutate the
 * source state, or pretend that the current ship-combat Runtime can represent
 * all original mechanics. Coordinates are normalized to x=column, y=row.
 */
export const LEGACY_SCENARIO_SCHEMA = 'space.legacy-scenario.v1';

import { isBlockingTile, getResourceRegen, tileName } from '../terrain.js';

const TERRAIN_KINDS = new Set(['deck', 'grate', 'coolant', 'scorched', 'crate', 'wall']);

function clone(value) {
  if (Array.isArray(value)) return value.map(clone);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, clone(item)]));
  }
  return value;
}

function freeze(value) {
  if (Array.isArray(value)) {
    value.forEach(freeze);
    return Object.freeze(value);
  }
  if (value && typeof value === 'object') {
    Object.values(value).forEach(freeze);
    return Object.freeze(value);
  }
  return value;
}

function coordinate(unit, label) {
  if (!Number.isInteger(unit?.r) || !Number.isInteger(unit?.c)) {
    throw new TypeError(`${label} 必须具有整数 r/c 坐标。`);
  }
  return Object.freeze({ x: unit.c, y: unit.r });
}

function weaponDto(weapon, unitId) {
  if (weapon == null) return null;
  if (!weapon || typeof weapon !== 'object' || Array.isArray(weapon)) {
    throw new TypeError(`单位 ${unitId} 的 weapon 必须是对象。`);
  }
  if (typeof weapon.id !== 'string' || weapon.id.trim() === '') {
    throw new TypeError(`单位 ${unitId} 的 weapon.id 必须是非空字符串。`);
  }
  if (!Number.isFinite(weapon.damage) || weapon.damage < 1
    || !Number.isFinite(weapon.shieldDamage ?? weapon.damage) || (weapon.shieldDamage ?? weapon.damage) < 0
    || !Number.isFinite(weapon.range) || weapon.range < 0
    || !Number.isFinite(weapon.projectileBTU ?? 1) || (weapon.projectileBTU ?? 1) < 0) {
    throw new TypeError(`单位 ${unitId} 的 weapon 参数无效。`);
  }
  return {
    id: weapon.id,
    damage: weapon.damage,
    shieldDamage: weapon.shieldDamage ?? weapon.damage,
    range: weapon.range,
    projectileBTU: weapon.projectileBTU ?? 1,
  };
}

function unitDto(unit, faction, fallbackId) {
  if (!unit || typeof unit !== 'object') throw new TypeError('单位数据不能为空。');
  const id = unit.id ?? fallbackId;
  if (typeof id !== 'string' || id.length === 0) throw new TypeError('单位必须具有稳定 ID。');
  return {
    id,
    faction,
    legacyKind: unit.kind,
    name: unit.name ?? id,
    position: coordinate(unit, id),
    hull: Number.isFinite(unit.hp) ? unit.hp : null,
    maxHull: Number.isFinite(unit.maxHp) ? unit.maxHp : null,
    stability: Number.isFinite(unit.stab) ? unit.stab : null,
    maxStability: Number.isFinite(unit.maxStab) ? unit.maxStab : null,
    resources: {
      charge: Number.isFinite(unit.energy?.charge) ? unit.energy.charge : null,
      heat: Number.isFinite(unit.energy?.heat) ? unit.energy.heat : null,
    },
    movement: Number.isFinite(unit.mov) ? unit.mov : null,
    vision: Number.isFinite(unit.vision) ? unit.vision : null,
    weapon: weaponDto(unit.weapon, id),
    alive: unit.alive !== false,
    stunned: unit.stunned === true,
    form: unit.mode ?? null,
    skillIds: Array.isArray(unit.loadout)
      ? unit.loadout.map((skill) => skill.id).filter(Boolean)
      : Array.isArray(unit.skills) ? [...unit.skills] : [],
    legacyIntent: unit.intent ? clone(unit.intent) : null,
    tacticalState: {
      guarding: unit.guarding === true,
      patrol: Array.isArray(unit.patrol) ? clone(unit.patrol) : [],
      patrolIndex: Number.isInteger(unit.patrolIdx) ? unit.patrolIdx : 0,
      role: unit.role ?? null,
      anchor: unit.anchor ? clone(unit.anchor) : null,
      alerted: unit.alerted === true,
      lastKnown: unit.lastKnown ? clone(unit.lastKnown) : null,
      ghostTimer: Number.isFinite(unit.ghostTimer) ? unit.ghostTimer : 0,
    },
  };
}

export function createLegacyScenarioDto(state, { seed = null, scenarioId = 'legacy-generated' } = {}) {
  if (!state || !Array.isArray(state.map) || state.map.length === 0) {
    throw new TypeError('Legacy state 必须包含非空地图。');
  }
  const height = state.map.length;
  const width = state.map[0]?.length ?? 0;
  if (!width || state.map.some((row) => !Array.isArray(row) || row.length !== width)) {
    throw new TypeError('Legacy 地图必须是规则矩形。');
  }
  if (!state.player) throw new TypeError('Legacy state 缺少玩家单位。');

  const terrain = state.map.map((row, y) => row.map((tile, x) => {
    const kind = tile?.type ?? 'deck';
    if (!TERRAIN_KINDS.has(kind)) throw new TypeError(`未知 Legacy 地形类型：${kind}`);
    return {
      id: `tile:${x}:${y}`,
      position: { x, y },
      kind,
      name: tileName(kind),
      blocksMovement: isBlockingTile(kind),
      blocksLineOfSight: isBlockingTile(kind),
      resourceEffects: {
        chargePerTurn: getResourceRegen(kind, 'charge'),
        heatPerTurn: getResourceRegen(kind, 'heat'),
      },
      effects: kind === 'coolant' ? ['conductive-on-electric-hit']
        : kind === 'scorched' ? ['fire-skill-may-create-scorch']
          : kind === 'crate' ? ['beam-blocker', 'knockback-impact-extra-damage'] : [],
    };
  }));

  const enemies = (state.enemies ?? []).map((unit, index) =>
    unitDto(unit, 'enemy', unit.id ?? `enemy-${index + 1}`),
  );

  const dto = {
    schema: LEGACY_SCENARIO_SCHEMA,
    scenarioId,
    missionId: state.missionId ?? scenarioId,
    missionOwnerTeam: state.missionOwnerTeam ?? 'A',
    seed,
    source: 'legacy-space-tactics',
    dimensions: { width, height },
    turn: Number.isInteger(state.turn) ? state.turn : 0,
    legacyPhase: state.phase ?? null,
    mode: state.mode ?? state.player.mode ?? 'ship',
    terrain,
    units: [
      unitDto(state.player, 'player', 'player'),
      ...enemies,
    ],
    stats: clone(state.stats ?? {}),
    missionOutcomePolicy: state.missionOutcomePolicy == null ? null : clone(state.missionOutcomePolicy),
    missionRewards: state.missionRewards == null ? [] : clone(state.missionRewards),
    objectives: [{
      id: 'clear-hostiles',
      kind: 'eliminate-faction',
      faction: 'enemy',
      requiredCount: enemies.filter((unit) => unit.alive).length,
      title: '清除敌方单位',
    }],
    provenance: {
      layout: state.map.spawns?.layout ?? null,
      metrics: clone(state.map.metrics ?? state.map.spawns?.metrics ?? null),
      playerSpawn: clone(state.map.spawns?.player ?? null),
      reactor: clone(state.map.spawns?.reactor ?? null),
      stations: clone(state.map.spawns?.stations ?? []),
      branchRooms: clone(state.map.spawns?.branchRooms ?? []),
      enemySpawns: clone(state.map.spawns?.enemies ?? []),
    },
  };

  return freeze(dto);
}
