import { findGridPath } from './movement.js';

function freeze(value) {
  if (Array.isArray(value)) { value.forEach(freeze); return Object.freeze(value); }
  if (value && typeof value === 'object') { Object.values(value).forEach(freeze); return Object.freeze(value); }
  return value;
}

function position(value) {
  return Number.isInteger(value?.x) && Number.isInteger(value?.y);
}

function normalizeLegacyPosition(value) {
  if (position(value)) return { x: value.x, y: value.y };
  if (Number.isInteger(value?.r) && Number.isInteger(value?.c)) return { x: value.c, y: value.r };
  return null;
}

function chebyshev(a, b) {
  return Math.max(Math.abs(a.x - b.x), Math.abs(a.y - b.y));
}

export function legacyMovementAllowance(unit) {
  const base = unit?.mode === 'mecha' ? 3
    : unit?.legacyKind === 'player' ? 4
      : Number.isFinite(unit?.movement) ? unit.movement : Number.POSITIVE_INFINITY;
  if (Number.isFinite(unit?.stability) && unit.stability <= 1) return 0;
  if (unit?.stability === 2) return Math.max(0, base - 1);
  return Number.isFinite(base) ? Math.max(0, base) : base;
}

/**
 * Pure first-stage migration of the original patrol/search/guard movement
 * decision. It emits intent data only; it never writes an entity position.
 * Attack selection/Telegraph resolution remains a separate planner stage.
 */
export function planLegacyEnemyMovement({ enemy, player, grid, otherUnits = [] } = {}) {
  if (!enemy || !position(enemy.position) || !grid?.isInside?.(enemy.position)) {
    throw new TypeError('Enemy planner requires an enemy with a valid position and grid.');
  }
  const state = enemy.tacticalState ?? {};
  const nextState = structuredClone(state);
  nextState.anchor = normalizeLegacyPosition(nextState.anchor);
  nextState.lastKnown = normalizeLegacyPosition(nextState.lastKnown);
  const seesPlayer = Boolean(player && position(player.position)
    && chebyshev(enemy.position, player.position) <= (enemy.vision ?? 0)
    && grid.hasLineOfSight(enemy.position, player.position));

  if (seesPlayer) {
    nextState.alerted = true;
    nextState.lastKnown = { ...player.position };
  }

  let goal = null;
  let intent = 'idle';
  if (seesPlayer) {
    goal = player.position;
    intent = 'hunt';
  } else if (nextState.alerted && position(nextState.lastKnown)) {
    goal = nextState.lastKnown;
    intent = 'search';
  } else if (nextState.role === 'guard' && position(nextState.anchor)) {
    if (chebyshev(enemy.position, nextState.anchor) > 0) {
      goal = nextState.anchor;
      intent = 'guard-return';
    } else {
      return Object.freeze({ intent: 'guard', path: Object.freeze([]), tacticalState: freeze(nextState) });
    }
  } else if (Array.isArray(nextState.patrol) && nextState.patrol.length > 0) {
    const patrolIndex = Number.isInteger(nextState.patrolIndex) ? nextState.patrolIndex : 0;
    const target = nextState.patrol[patrolIndex % nextState.patrol.length];
    if (Number.isInteger(target?.r) && Number.isInteger(target?.c)) {
      goal = { x: target.c, y: target.r };
      intent = 'patrol';
    }
  }

  if (!goal || !position(goal) || !grid.isInside(goal)) {
    return Object.freeze({ intent, path: Object.freeze([]), tacticalState: freeze(nextState) });
  }

  if (chebyshev(enemy.position, goal) === 0) {
    if (!seesPlayer && nextState.alerted) {
      nextState.alerted = false;
      nextState.lastKnown = null;
    }
    if (intent === 'patrol' && nextState.patrol?.length) {
      const index = Number.isInteger(nextState.patrolIndex) ? nextState.patrolIndex : 0;
      nextState.patrolIndex = (index + 1) % nextState.patrol.length;
    }
    return Object.freeze({ intent: 'scan', path: Object.freeze([]), tacticalState: freeze(nextState) });
  }

  const occupiedUnits = otherUnits.filter((unit) => unit.id !== enemy.id
    && unit.id !== player?.id && unit.status !== 'destroyed');
  const occupied = occupiedUnits.map((unit) => unit.position).filter(position);
  const allowance = legacyMovementAllowance(enemy);
  const fullPath = findGridPath(grid, enemy.position, goal, { occupied });
  const path = fullPath && allowance > 0
    ? fullPath.slice(0, allowance + 1).filter((point, index, points) =>
      index === 0 || (!occupied.some((cell) => cell.x === point.x && cell.y === point.y)
        && !(seesPlayer && point.x === player.position.x && point.y === player.position.y)))
    : [];
  return Object.freeze({
    intent,
    path: Object.freeze(path.map((point) => Object.freeze({ ...point }))),
    tacticalState: freeze(nextState),
  });
}
