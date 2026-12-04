import { hasTerrainLineOfSight } from './terrain-domain.js';
const MOVEMENT_STATE = Object.freeze({
  Ready: 'ready',
  Active: 'active',
  Blocked: 'blocked',
  Completed: 'completed'
});

const MOVEMENT_REASON = Object.freeze({
  InvalidGrid: 'INVALID_GRID',
  InvalidRoute: 'INVALID_ROUTE',
  UnknownCell: 'UNKNOWN_CELL',
  BlockedCell: 'BLOCKED_CELL',
  OccupiedDestination: 'OCCUPIED_DESTINATION',
  TooEarly: 'TOO_EARLY',
  InvalidState: 'INVALID_STATE'
});

class MovementError extends Error {
  constructor(code, message, details = {}) {
    super(message);
    this.name = 'MovementError';
    this.code = code;
    this.details = details;
  }
}

function nonEmpty(value, name) {
  if (typeof value !== 'string' || value.trim() === '') {
    throw new MovementError(MOVEMENT_REASON.InvalidRoute, `${name} 必须是非空字符串。`, { field: name });
  }
}

function positiveInteger(value, name) {
  if (!Number.isInteger(value) || value <= 0) {
    throw new MovementError(MOVEMENT_REASON.InvalidRoute, `${name} 必须是正整数。`, { field: name });
  }
}

function keyOf(position) {
  return `${position.x},${position.y}`;
}

export function createGrid({ id, width, height, blocked = [], terrainBoard = null }) {
  nonEmpty(id, 'id');
  positiveInteger(width, 'width');
  positiveInteger(height, 'height');
  if (!Array.isArray(blocked)) {
    throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'blocked 必须是坐标数组。');
  }
  if (terrainBoard && (terrainBoard.width !== width || terrainBoard.height !== height)) {
    throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'TerrainBoard dimensions must match the movement grid.');
  }
  const blockedKeys = new Set();
  for (const cell of blocked) {
    if (!Number.isInteger(cell?.x) || !Number.isInteger(cell?.y)) {
      throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'blocked 坐标必须是整数。', { cell });
    }
    if (cell.x < 0 || cell.x >= width || cell.y < 0 || cell.y >= height) {
      throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'blocked 坐标必须位于网格内。', { cell });
    }
    blockedKeys.add(keyOf(cell));
  }
  return Object.freeze({
    id,
    width,
    height,
    blocked: Object.freeze([...blockedKeys]),
    isInside: (position) => Number.isInteger(position?.x) && Number.isInteger(position?.y) && position.x >= 0 && position.x < width && position.y >= 0 && position.y < height,
    isBlocked: (position) => blockedKeys.has(keyOf(position)) || Boolean(terrainBoard?.blocksMovement(position)),
    blocksLineOfSight: (position) => terrainBoard ? terrainBoard.blocksLineOfSight(position) : blockedKeys.has(keyOf(position)),
    hasLineOfSight: (from, to) => hasTerrainLineOfSight(
      terrainBoard ?? {
        contains: (position) => Number.isInteger(position?.x) && Number.isInteger(position?.y)
          && position.x >= 0 && position.x < width && position.y >= 0 && position.y < height,
        blocksLineOfSight: (position) => blockedKeys.has(keyOf(position)),
      },
      from,
      to,
    ),
    terrainAt: (position) => terrainBoard?.cellAt(position) ?? null
  });
}

export function createRoute({ id, actorId, waypoints }) {
  nonEmpty(id, 'id');
  nonEmpty(actorId, 'actorId');
  if (!Array.isArray(waypoints) || waypoints.length < 2) {
    throw new MovementError(MOVEMENT_REASON.InvalidRoute, '路线至少需要两个 waypoint。');
  }
  const cells = waypoints.map((point, index) => {
    if (!Number.isInteger(point?.x) || !Number.isInteger(point?.y)) {
      throw new MovementError(MOVEMENT_REASON.InvalidRoute, `waypoint ${index} 坐标必须是整数。`);
    }
    return Object.freeze({ x: point.x, y: point.y });
  });
  for (let index = 1; index < cells.length; index += 1) {
    const previous = cells[index - 1];
    const current = cells[index];
    const distance = Math.abs(previous.x - current.x) + Math.abs(previous.y - current.y);
    if (distance !== 1) {
      throw new MovementError(MOVEMENT_REASON.InvalidRoute, `waypoint ${index - 1}→${index} 不是正交相邻格。`);
    }
  }
  return Object.freeze({
    id,
    actorId,
    waypoints: Object.freeze(cells)
  });
}

export class MovementPlan {
  #grid;
  #route;
  #segmentBTU;
  #segments;
  #index = 0;
  #position;
  #state = MOVEMENT_STATE.Ready;
  #reason = null;

  constructor({ route, grid, segmentBTU, startBTU = 0 }) {
    if (!route || !Array.isArray(route.waypoints)) {
      throw new MovementError(MOVEMENT_REASON.InvalidRoute, 'MovementPlan 需要有效路线。');
    }
    if (!grid || typeof grid.isInside !== 'function' || typeof grid.isBlocked !== 'function') {
      throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'MovementPlan 需要有效网格。');
    }
    positiveInteger(segmentBTU, 'segmentBTU');
    if (!Number.isInteger(startBTU) || startBTU < 0) {
      throw new MovementError(MOVEMENT_REASON.InvalidRoute, 'startBTU 必须是大于等于 0 的整数。');
    }
    for (const [index, cell] of route.waypoints.entries()) {
      if (!grid.isInside(cell)) {
        throw new MovementError(MOVEMENT_REASON.UnknownCell, `waypoint ${index} 不在网格内。`, { cell });
      }
      if (grid.isBlocked(cell)) {
        throw new MovementError(MOVEMENT_REASON.BlockedCell, `waypoint ${index} 是不可通行格。`, { cell });
      }
    }
    this.#grid = grid;
    this.#route = route;
    this.#segmentBTU = segmentBTU;
    this.#position = route.waypoints[0];
    this.#segments = Object.freeze(
      route.waypoints.slice(1).map((to, index) =>
        Object.freeze({
          index,
          from: route.waypoints[index],
          to,
          startBTU: startBTU + index * segmentBTU,
          endBTU: startBTU + (index + 1) * segmentBTU
        })
      )
    );
  }

  get id() {
    return this.#route.id;
  }

  get actorId() {
    return this.#route.actorId;
  }

  get grid() {
    return this.#grid;
  }

  get route() {
    return this.#route;
  }

  get segments() {
    return this.#segments;
  }

  get position() {
    return this.#position;
  }

  get state() {
    return this.#state;
  }

  get reason() {
    return this.#reason;
  }

  get currentSegment() {
    return this.#segments[this.#index] ?? null;
  }

  get committedSegments() {
    return this.#index;
  }

  attemptNext({ btu, blocked = false, occupied = false }) {
    if (this.#state === MOVEMENT_STATE.Completed) {
      throw new MovementError(MOVEMENT_REASON.InvalidState, '移动计划已经完成。');
    }
    if (!Number.isInteger(btu) || btu < 0) {
      throw new MovementError(MOVEMENT_REASON.InvalidRoute, 'btu 必须是大于等于 0 的整数。');
    }
    const segment = this.currentSegment;
    if (!segment) {
      throw new MovementError(MOVEMENT_REASON.InvalidState, '移动计划没有待执行段。');
    }
    if (btu < segment.endBTU) {
      throw new MovementError(MOVEMENT_REASON.TooEarly, `当前段要到 BTU ${segment.endBTU} 才能提交。`, {
        btu,
        endBTU: segment.endBTU
      });
    }
    if (blocked || occupied) {
      this.#state = MOVEMENT_STATE.Blocked;
      this.#reason = blocked ? MOVEMENT_REASON.BlockedCell : MOVEMENT_REASON.OccupiedDestination;
      return this.snapshot();
    }
    this.#position = segment.to;
    this.#index += 1;
    this.#reason = null;
    this.#state = this.#index === this.#segments.length ? MOVEMENT_STATE.Completed : MOVEMENT_STATE.Active;
    return this.snapshot();
  }

  snapshot() {
    return Object.freeze({
      id: this.#route.id,
      actorId: this.#route.actorId,
      state: this.#state,
      reason: this.#reason,
      position: Object.freeze({ ...this.#position }),
      currentSegment: this.currentSegment ? Object.freeze({ ...this.currentSegment }) : null,
      committedSegments: this.#index,
      totalSegments: this.#segments.length,
      segments: this.#segments
    });
  }
}

export { MOVEMENT_STATE, MOVEMENT_REASON, MovementError };


/**
 * Deterministic four-way shortest path over the authoritative movement grid.
 * Returned path includes the start cell and is empty only when start == goal.
 */
export function findGridPath(grid, start, goal, { occupied = [], maxSteps = Infinity } = {}) {
  if (!grid?.isInside?.(start) || !grid.isInside(goal)
    || grid.isBlocked(start) || grid.isBlocked(goal)
    || !Number.isInteger(maxSteps) && maxSteps !== Infinity || maxSteps < 0) return null;
  const occupiedKeys = new Set(occupied.map(keyOf));
  const startKey = keyOf(start), goalKey = keyOf(goal);
  if (startKey === goalKey) return Object.freeze([Object.freeze({ ...start })]);
  if (occupiedKeys.has(goalKey)) return null;
  const directions = [[0, -1], [1, 0], [0, 1], [-1, 0]];
  const queue = [{ x: start.x, y: start.y }];
  const previous = new Map([[startKey, null]]);
  const distances = new Map([[startKey, 0]]);
  let head = 0;
  while (head < queue.length) {
    const current = queue[head++];
    const currentKey = keyOf(current);
    const currentDistance = distances.get(currentKey);
    if (currentDistance >= maxSteps) continue;
    for (const [dx, dy] of directions) {
      const next = { x: current.x + dx, y: current.y + dy };
      if (!grid.isInside(next) || grid.isBlocked(next)) continue;
      const nextKey = keyOf(next);
      if (previous.has(nextKey) || occupiedKeys.has(nextKey)) continue;
      previous.set(nextKey, current);
      distances.set(nextKey, currentDistance + 1);
      if (nextKey === goalKey) {
        const path = [next];
        let cursor = current;
        while (cursor) {
          path.push(cursor);
          cursor = previous.get(keyOf(cursor));
        }
        return Object.freeze(path.reverse().map((point) => Object.freeze(point)));
      }
      queue.push(next);
    }
  }
  return null;
}
