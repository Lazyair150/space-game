/* ==========================================================================
   寻路：4 向 BFS；货箱 / 舱壁阻挡，其他单位阻挡。
   ========================================================================== */

import { MAP_W, MAP_H } from './config.js';
import { state } from './state.js';
import { isBlockingTile } from './terrain.js';

const DIRS = [[-1, 0], [1, 0], [0, -1], [0, 1]];

export function isWalkable(r, c) {
  if (r < 0 || r >= MAP_H || c < 0 || c >= MAP_W) return false;
  return !isBlockingTile(state.map[r][c].type);
}

function isOccupied(r, c, self) {
  const p = state.player;
  if (p && p !== self && p.r === r && p.c === c) return true;
  for (const e of state.enemies) {
    if (e === self || e.alive === false) continue;
    if (e.r === r && e.c === c) return true;
  }
  return false;
}

/** 可到达的格子（含起点），按移动力上限的曼哈顿步数扩展 */
export function getReachableTiles(unit) {
  if (!unit) return [];
  const seen = new Set([`${unit.r},${unit.c}`]);
  const out = [{ r: unit.r, c: unit.c }];
  const q = [{ r: unit.r, c: unit.c, d: 0 }];
  let head = 0;
  const maxSteps = Math.max(0, Math.floor(unit.mov));

  while (head < q.length) {
    const cur = q[head++];
    if (cur.d >= maxSteps) continue;
    for (const [dr, dc] of DIRS) {
      const nr = cur.r + dr, nc = cur.c + dc;
      if (!isWalkable(nr, nc)) continue;
      if (isOccupied(nr, nc, unit)) continue;
      const key = `${nr},${nc}`;
      if (seen.has(key)) continue;
      seen.add(key);
      out.push({ r: nr, c: nc });
      q.push({ r: nr, c: nc, d: cur.d + 1 });
    }
  }
  return out;
}

/** 路径（不含起点），不可达返回 [] */
export function findPath(start, goal) {
  if (!start || !goal) return [];
  if (start.r === goal.r && start.c === goal.c) return [];
  if (!isWalkable(goal.r, goal.c)) return [];

  const startKey = `${start.r},${start.c}`;
  const prev = new Map([[startKey, null]]);
  const q = [{ r: start.r, c: start.c }];
  let head = 0;
  const goalKey = `${goal.r},${goal.c}`;

  while (head < q.length) {
    const cur = q[head++];
    if (`${cur.r},${cur.c}` === goalKey) break;
    for (const [dr, dc] of DIRS) {
      const nr = cur.r + dr, nc = cur.c + dc;
      if (nr < 0 || nr >= MAP_H || nc < 0 || nc >= MAP_W) continue;
      if (!isWalkable(nr, nc)) continue;
      const key = `${nr},${nc}`;
      if (prev.has(key)) continue;
      prev.set(key, cur);
      q.push({ r: nr, c: nc });
    }
  }

  if (!prev.has(goalKey)) return [];
  const path = [];
  let cur = { r: goal.r, c: goal.c };
  while (cur && `${cur.r},${cur.c}` !== startKey) {
    path.push(cur);
    cur = prev.get(`${cur.r},${cur.c}`);
  }
  return path.reverse();
}

export function isTileFree(r, c, self) {
  return isWalkable(r, c) && !isOccupied(r, c, self);
}

/** 距离（切比雪夫，八方向步数） */
export function tileDistance(a, b) {
  return Math.max(Math.abs(a.r - b.r), Math.abs(a.c - b.c));
}
