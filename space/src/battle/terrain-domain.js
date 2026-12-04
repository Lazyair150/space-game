/**
 * Space-owned terrain domain. Definitions preserve original Space terrain
 * semantics; they are not V3 resources or V3 rule contributions.
 */
const DEFINITIONS = {
  deck: { blocksMovement: false, blocksLineOfSight: false, regen: { charge: 1, heat: 1 }, effects: [] },
  grate: { blocksMovement: false, blocksLineOfSight: false, regen: { charge: 2, heat: 0 }, effects: [] },
  coolant: { blocksMovement: false, blocksLineOfSight: false, regen: { charge: 1, heat: -1 }, effects: ['conductive-on-electric-hit'] },
  scorched: { blocksMovement: false, blocksLineOfSight: false, regen: { charge: 0, heat: 2 }, effects: ['fire-skill-may-create-scorch'] },
  crate: { blocksMovement: true, blocksLineOfSight: true, regen: { charge: 0, heat: 0 }, effects: ['beam-blocker', 'knockback-impact-extra-damage'] },
  wall: { blocksMovement: true, blocksLineOfSight: true, regen: { charge: 0, heat: 0 }, effects: [] },
};

function freeze(value) {
  if (Array.isArray(value)) { value.forEach(freeze); return Object.freeze(value); }
  if (value && typeof value === 'object') {
    Object.values(value).forEach(freeze);
    return Object.freeze(value);
  }
  return value;
}

export const TERRAIN_KINDS = Object.freeze(Object.keys(DEFINITIONS));

export function getTerrainDefinition(kind) {
  const definition = DEFINITIONS[kind];
  if (!definition) {
    const error = new TypeError(`Unknown Space terrain kind: ${kind}`);
    error.code = 'UNKNOWN_TERRAIN_KIND';
    throw error;
  }
  return freeze({ kind, ...structuredClone(definition) });
}

export function createTerrainBoard({ id, cells }) {
  if (typeof id !== 'string' || !id.trim()) throw new TypeError('TerrainBoard id is required.');
  if (!Array.isArray(cells) || cells.length === 0 || !Array.isArray(cells[0]) || cells[0].length === 0) {
    throw new TypeError('TerrainBoard cells must be a non-empty rectangular matrix.');
  }
  const height = cells.length, width = cells[0].length;
  if (cells.some((row) => !Array.isArray(row) || row.length !== width)) {
    throw new TypeError('TerrainBoard cells must be rectangular.');
  }
  const normalized = cells.map((row, y) => row.map((input, x) => {
    const definition = getTerrainDefinition(input?.kind);
    return freeze({
      id: input.id ?? `tile:${x}:${y}`,
      position: { x, y },
      kind: definition.kind,
      blocksMovement: input.blocksMovement ?? definition.blocksMovement,
      blocksLineOfSight: input.blocksLineOfSight ?? definition.blocksLineOfSight,
      resourceEffects: { ...definition.regen, ...(input.resourceEffects ?? {}) },
      effects: [...(input.effects ?? definition.effects)],
    });
  }));
  const board = {
    id, width, height, cells: freeze(normalized),
    contains(position) {
      return Number.isInteger(position?.x) && Number.isInteger(position?.y)
        && position.x >= 0 && position.x < width && position.y >= 0 && position.y < height;
    },
    cellAt(position) {
      if (!this.contains(position)) return null;
      return normalized[position.y][position.x];
    },
    blocksMovement(position) { return this.cellAt(position)?.blocksMovement ?? true; },
    blocksLineOfSight(position) { return this.cellAt(position)?.blocksLineOfSight ?? true; },
  };
  return Object.freeze(board);
}


/** Bresenham LOS; origin and target cells do not themselves occlude the ray. */
export function hasTerrainLineOfSight(board, from, to) {
  if (!board || typeof board.blocksLineOfSight !== 'function'
    || !board.contains(from) || !board.contains(to)) return false;
  let x = from.x, y = from.y;
  const dx = Math.abs(to.x - from.x), dy = Math.abs(to.y - from.y);
  const sx = from.x < to.x ? 1 : -1;
  const sy = from.y < to.y ? 1 : -1;
  let error = dx - dy;
  while (x !== to.x || y !== to.y) {
    const twice = 2 * error;
    if (twice > -dy) { error -= dy; x += sx; }
    if (twice < dx) { error += dx; y += sy; }
    if (x === to.x && y === to.y) return true;
    if (board.blocksLineOfSight({ x, y })) return false;
  }
  return true;
}


/**
 * Return a new immutable TerrainBoard with selected cells changed to a
 * different terrain kind. Dynamic terrain changes replace the board snapshot;
 * previously published read models remain immutable.
 */
export function replaceTerrainCells(board, positions, nextKind, { onlyKinds = [] } = {}) {
  if (!board || !Array.isArray(board.cells) || !Array.isArray(positions)) {
    throw new TypeError('replaceTerrainCells requires a TerrainBoard and position array.');
  }
  const definition = getTerrainDefinition(nextKind);
  const selected = new Set(positions.map((position) => {
    if (!Number.isInteger(position?.x) || !Number.isInteger(position?.y)
      || !board.contains(position)) throw new TypeError('Terrain change position is outside the board.');
    return `${position.x},${position.y}`;
  }));
  const cells = board.cells.map((row) => row.map((cell) => {
    const key = `${cell.position.x},${cell.position.y}`;
    if (!selected.has(key) || (onlyKinds.length > 0 && !onlyKinds.includes(cell.kind))) {
      return {
        id: cell.id,
        kind: cell.kind,
        blocksMovement: cell.blocksMovement,
        blocksLineOfSight: cell.blocksLineOfSight,
        resourceEffects: { ...cell.resourceEffects },
        effects: [...cell.effects],
      };
    }
    return { id: cell.id, kind: definition.kind };
  }));
  return createTerrainBoard({ id: board.id, cells });
}
