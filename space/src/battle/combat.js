/**
 * Deterministic combat resolution for the Space battle vertical slice.
 *
 * This module owns hull/shield state, projectile facts and simultaneous effect
 * batches. It does not own time (use BattleTimeline), V3 orders, or rendering.
 */

export const COMBAT_REASON = Object.freeze({
  INVALID_SHIP: 'INVALID_SHIP',
  INVALID_WEAPON: 'INVALID_WEAPON',
  INVALID_PROJECTILE: 'INVALID_PROJECTILE',
  INVALID_EFFECT: 'INVALID_EFFECT',
  UNKNOWN_TARGET: 'UNKNOWN_TARGET',
  TARGET_DESTROYED: 'TARGET_DESTROYED',
  OUT_OF_RANGE: 'OUT_OF_RANGE',
});

export class CombatError extends Error {
  constructor(code, message, details = {}) {
    super(message);
    this.name = 'CombatError';
    this.code = code;
    this.details = details;
  }
}

const SHIP_STATUS = Object.freeze({
  Operational: 'operational',
  Destroyed: 'destroyed',
});

const numeric = (value, name, { min = 0 } = {}) => {
  if (!Number.isFinite(value) || value < min) {
    throw new CombatError(COMBAT_REASON.INVALID_SHIP, `${name} 必须是不小于 ${min} 的有限数字。`, {
      field: name,
    });
  }
};

const id = (value, name) => {
  if (typeof value !== 'string' || value.trim() === '') {
    throw new CombatError(COMBAT_REASON.INVALID_SHIP, `${name} 必须是非空字符串。`, {
      field: name,
    });
  }
  return value;
};

export function createWeapon(input) {
  if (!input || typeof input !== 'object') {
    throw new CombatError(COMBAT_REASON.INVALID_WEAPON, '武器定义必须是对象。');
  }
  id(input.id, 'weapon.id');
  numeric(input.damage, 'weapon.damage', { min: 1 });
  numeric(input.shieldDamage ?? input.damage, 'weapon.shieldDamage', { min: 0 });
  numeric(input.range, 'weapon.range', { min: 0 });
  numeric(input.projectileBTU ?? 1, 'weapon.projectileBTU', { min: 0 });
  if (!Number.isInteger(input.projectileBTU ?? 1)) {
    throw new CombatError(COMBAT_REASON.INVALID_WEAPON, 'weapon.projectileBTU 必须是整数 BTU。');
  }
  const guidanceMode = input.guidanceMode ?? 'direct';
  if (!['direct', 'homing'].includes(guidanceMode)) {
    throw new CombatError(COMBAT_REASON.INVALID_WEAPON, 'weapon.guidanceMode 必须是 direct 或 homing。');
  }
  numeric(input.guidanceRange ?? input.range, 'weapon.guidanceRange', { min: 0 });
  return Object.freeze({
    id: input.id,
    damage: input.damage,
    shieldDamage: input.shieldDamage ?? input.damage,
    range: input.range,
    projectileBTU: input.projectileBTU ?? 1,
    guidanceMode,
    guidanceRange: input.guidanceRange ?? input.range,
  });
}

export function createDefense(input = {}) {
  numeric(input.reduction ?? 0, 'defense.reduction', { min: 0 });
  numeric(input.charges ?? 0, 'defense.charges', { min: 0 });
  return Object.freeze({
    reduction: input.reduction ?? 0,
    charges: input.charges ?? 0,
  });
}

export function createShip(input) {
  if (!input || typeof input !== 'object') {
    throw new CombatError(COMBAT_REASON.INVALID_SHIP, '飞船定义必须是对象。');
  }
  id(input.id, 'ship.id');
  if (!['A', 'B'].includes(input.team)) {
    throw new CombatError(COMBAT_REASON.INVALID_SHIP, 'ship.team 必须是 A 或 B。', {
      field: 'ship.team',
    });
  }
  numeric(input.hull, 'ship.hull', { min: 1 });
  numeric(input.maxHull ?? input.hull, 'ship.maxHull', { min: 1 });
  numeric(input.shield ?? 0, 'ship.shield', { min: 0 });
  numeric(input.maxShield ?? input.shield ?? 0, 'ship.maxShield', { min: 0 });
  const position = input.position ?? { x: 0, y: 0 };
  numeric(position.x, 'ship.position.x', { min: 0 });
  numeric(position.y, 'ship.position.y', { min: 0 });
  return {
    id: input.id,
    team: input.team,
    hull: Math.min(input.hull, input.maxHull ?? input.hull),
    maxHull: input.maxHull ?? input.hull,
    shield: Math.min(input.shield ?? 0, input.maxShield ?? input.shield ?? 0),
    maxShield: input.maxShield ?? input.shield ?? 0,
    position: { x: position.x, y: position.y },
    weapon: input.weapon ? createWeapon(input.weapon) : null,
    defense: createDefense(input.defense),
    stability: input.stability ?? null,
    maxStability: input.maxStability ?? null,
    resources: input.resources ? { ...input.resources } : null,
    movement: input.movement ?? null,
    vision: input.vision ?? null,
    legacyKind: input.legacyKind ?? null,
    mode: input.mode ?? null,
    skillIds: Object.freeze([...(input.skillIds ?? [])]),
    tacticalState: input.tacticalState ? structuredClone(input.tacticalState) : null,
    status: input.status ?? SHIP_STATUS.Operational,
    actions: [],
  };
}

export function createProjectile(input) {
  if (!input || typeof input !== 'object') {
    throw new CombatError(COMBAT_REASON.INVALID_PROJECTILE, '弹体定义必须是对象。');
  }
  id(input.id, 'projectile.id');
  id(input.ownerId, 'projectile.ownerId');
  id(input.targetId, 'projectile.targetId');
  numeric(input.damage, 'projectile.damage', { min: 1 });
  numeric(input.shieldDamage, 'projectile.shieldDamage', { min: 0 });
  numeric(input.launchBTU, 'projectile.launchBTU', { min: 0 });
  numeric(input.impactBTU, 'projectile.impactBTU', { min: input.launchBTU });
  if (!Number.isInteger(input.launchBTU) || !Number.isInteger(input.impactBTU)) {
    throw new CombatError(COMBAT_REASON.INVALID_PROJECTILE, '弹体 BTU 必须是整数。');
  }
  const originPosition = input.originPosition ? { ...input.originPosition } : null;
  const targetPosition = input.targetPosition ? { ...input.targetPosition } : null;
  for (const [name, position] of [['originPosition', originPosition], ['targetPosition', targetPosition]]) {
    if (position && (!Number.isFinite(position.x) || !Number.isFinite(position.y))) {
      throw new CombatError(COMBAT_REASON.INVALID_PROJECTILE, `projectile.${name} 必须包含有限坐标。`);
    }
  }
  const normalizeTeams = (teams, field) => {
    if (!Array.isArray(teams) || teams.some((team) => !['A', 'B'].includes(team))) {
      throw new CombatError(COMBAT_REASON.INVALID_PROJECTILE, `projectile.${field} 必须是 A/B 阵营数组。`);
    }
    return Object.freeze([...new Set(teams)].sort());
  };
  const visibleToTeams = normalizeTeams(input.visibleToTeams ?? [], 'visibleToTeams');
  const targetVisibleToTeams = normalizeTeams(input.targetVisibleToTeams ?? [], 'targetVisibleToTeams');
  const durationBTU = input.impactBTU - input.launchBTU;
  const guidanceMode = input.guidanceMode ?? 'direct';
  if (!['direct', 'homing'].includes(guidanceMode)) {
    throw new CombatError(COMBAT_REASON.INVALID_PROJECTILE, 'projectile.guidanceMode 必须是 direct 或 homing。');
  }
  numeric(input.guidanceRange ?? Number.MAX_SAFE_INTEGER, 'projectile.guidanceRange', { min: 0 });
  const guidanceRange = input.guidanceRange ?? Number.MAX_SAFE_INTEGER;
  const dx = (targetPosition?.x ?? originPosition?.x ?? 0) - (originPosition?.x ?? 0);
  const dy = (targetPosition?.y ?? originPosition?.y ?? 0) - (originPosition?.y ?? 0);
  const initialDistance = Math.hypot(dx, dy);
  const speedPerBTU = durationBTU > 0 ? initialDistance / durationBTU : 0;
  const velocity = initialDistance > 0 && speedPerBTU > 0
    ? { x: dx / initialDistance * speedPerBTU, y: dy / initialDistance * speedPerBTU }
    : { x: 0, y: 0 };
  return Object.freeze({
    id: input.id,
    ownerId: input.ownerId,
    targetId: input.targetId,
    damage: input.damage,
    shieldDamage: input.shieldDamage,
    launchBTU: input.launchBTU,
    impactBTU: input.impactBTU,
    originPosition: originPosition ? Object.freeze(originPosition) : null,
    targetPosition: targetPosition ? Object.freeze(targetPosition) : null,
    position: originPosition ? Object.freeze(durationBTU === 0 && targetPosition
      ? { ...targetPosition } : { ...originPosition }) : null,
    visibleToTeams,
    targetVisibleToTeams,
    flightDurationBTU: durationBTU,
    flightProgressBTU: 0,
    guidanceMode,
    guidanceRange,
    guidanceState: guidanceMode === 'homing' ? 'locked' : 'none',
    speedPerBTU,
    velocity: Object.freeze(velocity),
  });
}

export function advanceProjectile(projectile, btu, { targetPosition = null } = {}) {
  if (!projectile || !Number.isInteger(btu) || btu < projectile.launchBTU || btu > projectile.impactBTU) {
    throw new CombatError(COMBAT_REASON.INVALID_PROJECTILE, '弹体推进 BTU 无效。');
  }
  if (!projectile.originPosition || !projectile.targetPosition) {
    throw new CombatError(COMBAT_REASON.INVALID_PROJECTILE, '弹体缺少空间轨迹端点。');
  }
  const duration = projectile.flightDurationBTU;
  const progress = Math.min(duration, Math.max(0, btu - projectile.launchBTU));
  if (projectile.guidanceMode === 'homing') {
    const destination = targetPosition ?? projectile.targetPosition;
    const dx = destination.x - projectile.position.x;
    const dy = destination.y - projectile.position.y;
    const remaining = Math.hypot(dx, dy);
    const velocity = targetPosition && remaining > 0
      ? { x: dx / remaining * projectile.speedPerBTU, y: dy / remaining * projectile.speedPerBTU }
      : projectile.velocity;
    const stepLength = Math.hypot(velocity.x, velocity.y);
    const lastKnownPointIsAhead = projectile.guidanceState === 'lost'
      && dx * velocity.x + dy * velocity.y > 0;
    const position = remaining <= stepLength && (targetPosition || lastKnownPointIsAhead)
      ? { ...destination }
      : {
        x: projectile.position.x + velocity.x,
        y: projectile.position.y + velocity.y,
      };
    return Object.freeze({
      ...projectile,
      position: Object.freeze(position),
      targetPosition: targetPosition ? Object.freeze({ ...targetPosition }) : projectile.targetPosition,
      velocity: Object.freeze(velocity),
      flightProgressBTU: progress,
    });
  }
  const ratio = duration === 0 ? 1 : progress / duration;
  const position = {
    x: projectile.originPosition.x + (projectile.targetPosition.x - projectile.originPosition.x) * ratio,
    y: projectile.originPosition.y + (projectile.targetPosition.y - projectile.originPosition.y) * ratio,
  };
  return Object.freeze({
    ...projectile,
    position: Object.freeze(position),
    flightProgressBTU: progress,
  });
}

export function distance(a, b) {
  return Math.abs(a.x - b.x) + Math.abs(a.y - b.y);
}

export function inWeaponRange(attacker, target) {
  if (!attacker.weapon) return false;
  return distance(attacker.position, target.position) <= attacker.weapon.range;
}

export function createEffect(input) {
  if (!input || typeof input !== 'object') {
    throw new CombatError(COMBAT_REASON.INVALID_EFFECT, '效果定义必须是对象。');
  }
  id(input.id, 'effect.id');
  id(input.sourceId, 'effect.sourceId');
  id(input.targetId, 'effect.targetId');
  numeric(input.damage, 'effect.damage', { min: 0 });
  numeric(input.shieldDamage ?? input.damage, 'effect.shieldDamage', { min: 0 });
  numeric(input.stabilityLoss ?? 0, 'effect.stabilityLoss', { min: 0 });
  numeric(input.btu ?? 0, 'effect.btu', { min: 0 });
  if (input.kind && typeof input.kind !== 'string') {
    throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'effect.kind 必须是字符串。');
  }
  return Object.freeze({
    id: input.id,
    kind: input.kind ?? 'damage',
    sourceId: input.sourceId,
    targetId: input.targetId,
    damage: input.damage,
    shieldDamage: input.shieldDamage ?? input.damage,
    stabilityLoss: input.stabilityLoss ?? 0,
    btu: input.btu ?? 0,
    tags: Object.freeze([...(input.tags ?? [])]),
  });
}

function consumeDefense(ship, shieldDamage, hullDamage) {
  if (!ship.defense || ship.defense.charges <= 0) {
    return { shieldDamage, hullDamage, used: false };
  }
  const reduction = ship.defense.reduction;
  ship.defense = Object.freeze({
    ...ship.defense,
    charges: ship.defense.charges - 1,
  });
  return {
    shieldDamage: Math.max(0, shieldDamage - reduction),
    hullDamage: Math.max(0, hullDamage - Math.max(0, reduction - shieldDamage)),
    used: true,
  };
}

/**
 * Resolve a batch from one shared pre-effect snapshot.
 * Every effect is computed before any effect mutates the ships, so two lethal
 * hits in the same batch both land.
 */
export function resolveEffectBatch({ ships, effects }) {
  const byId = new Map(ships.map((ship) => [ship.id, ship]));
  const pending = new Map();
  for (const effect of effects) {
    const target = byId.get(effect.targetId);
    if (!target) {
      throw new CombatError(COMBAT_REASON.UNKNOWN_TARGET, `未知目标：${effect.targetId}`, {
        targetId: effect.targetId,
      });
    }
    if (target.status === SHIP_STATUS.Destroyed) {
      throw new CombatError(COMBAT_REASON.TARGET_DESTROYED, `目标已被摧毁：${effect.targetId}`, {
        targetId: effect.targetId,
      });
    }
    const aggregate = pending.get(effect.targetId) ?? {
      shieldDamage: 0,
      hullDamage: 0,
      stabilityLoss: 0,
      effects: [],
    };
    aggregate.shieldDamage += effect.shieldDamage;
    aggregate.hullDamage += effect.damage;
    aggregate.stabilityLoss += effect.stabilityLoss ?? 0;
    aggregate.effects.push(effect.id);
    pending.set(effect.targetId, aggregate);
  }

  const applied = [];
  for (const [targetId, aggregate] of pending) {
    const target = byId.get(targetId);
    const before = {
      shield: target.shield,
      hull: target.hull,
      status: target.status,
      stability: target.stability,
    };
    let { shieldDamage, hullDamage } = aggregate;
    const guardUsed = target.tacticalState?.guarding === true && (shieldDamage > 0 || hullDamage > 0);
    if (guardUsed) {
      shieldDamage = Math.ceil(shieldDamage * 0.7);
      hullDamage = Math.ceil(hullDamage * 0.7);
    }
    const defense = consumeDefense(target, shieldDamage, hullDamage);
    shieldDamage = defense.shieldDamage;
    hullDamage = defense.hullDamage;

    const absorbed = Math.min(target.shield, shieldDamage);
    target.shield -= absorbed;
    const overflow = Math.max(0, shieldDamage - absorbed);
    const wound = hullDamage + overflow;
    target.hull = Math.max(0, target.hull - wound);
    if (aggregate.stabilityLoss > 0 && Number.isFinite(target.stability)) {
      target.stability = Math.max(0, target.stability - aggregate.stabilityLoss);
      if (target.stability === 0) {
        target.tacticalState = { ...(target.tacticalState ?? {}), stunned: true };
      }
    }
    if (target.hull === 0) {
      target.status = SHIP_STATUS.Destroyed;
    }
    applied.push({
      targetId,
      effects: Object.freeze([...aggregate.effects]),
      before,
      after: {
        shield: target.shield,
        hull: target.hull,
        status: target.status,
        stability: target.stability,
      },
      stabilityLoss: aggregate.stabilityLoss,
      defenseUsed: defense.used,
      guardUsed,
      damage: wound,
    });
  }

  return {
    ships,
    applied: Object.freeze(applied),
    destroyed: Object.freeze(
      applied.filter((entry) => entry.after.status === SHIP_STATUS.Destroyed).map((entry) => entry.targetId),
    ),
  };
}

export function checkTerminal(ships) {
  const aliveA = ships.filter((ship) => ship.team === 'A' && ship.status === SHIP_STATUS.Operational);
  const aliveB = ships.filter((ship) => ship.team === 'B' && ship.status === SHIP_STATUS.Operational);
  if (aliveA.length === 0 && aliveB.length === 0) return { over: true, winner: 'draw' };
  if (aliveA.length === 0) return { over: true, winner: 'B' };
  if (aliveB.length === 0) return { over: true, winner: 'A' };
  return { over: false, winner: null };
}

export function cloneShip(ship) {
  return {
    ...ship,
    position: { ...ship.position },
    defense: { ...ship.defense },
    resources: ship.resources ? { ...ship.resources } : null,
    skillIds: [...(ship.skillIds ?? [])],
    tacticalState: ship.tacticalState ? structuredClone(ship.tacticalState) : null,
    actions: [...ship.actions],
  };
}

export { SHIP_STATUS };
