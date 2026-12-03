/* ==========================================================================
   视野 / 视线：货箱与舱壁挡视线；玩家与敌人用同一套规则。
   ========================================================================== */

import { MAP_W, MAP_H, VISION_RADIUS, GHOST_TURNS } from './config.js';
import { state } from './state.js';
import { isBlockingTile } from './terrain.js';

/**
 * Bresenham 视线检查（先列后行，与渲染坐标一致）。
 * 起点与终点本身不参与遮挡判定，路径上的货箱/舱壁会挡住视线。
 */
export function hasLineOfSight(c0, r0, c1, r1) {
  const dc = Math.abs(c1 - c0);
  const dr = Math.abs(r1 - r0);
  const sc = c0 < c1 ? 1 : -1;
  const sr = r0 < r1 ? 1 : -1;
  let err = dc - dr;
  let c = c0, r = r0;
  let guard = 0;

  while (guard++ < 512) {
    if (c === c1 && r === r1) return true;
    if (!(c === c0 && r === r0)) {
      if (c >= 0 && c < MAP_W && r >= 0 && r < MAP_H) {
        if (isBlockingTile(state.map[r][c].type)) return false;
      }
    }
    const e2 = 2 * err;
    if (e2 > -dr) { err -= dr; c += sc; }
    if (e2 < dc) { err += dc; r += sr; }
  }
  return true;
}

export function computeVisibilityFrom(r0, c0, radius = VISION_RADIUS) {
  const vis = Array.from({ length: MAP_H }, () => new Array(MAP_W).fill(false));
  if (r0 == null || c0 == null) return vis;

  for (let r = 0; r < MAP_H; r++) {
    for (let c = 0; c < MAP_W; c++) {
      const dist = Math.max(Math.abs(r - r0), Math.abs(c - c0));
      if (dist > radius) continue;
      if (dist === 0) { vis[r][c] = true; continue; }
      if (hasLineOfSight(c0, r0, c, r)) vis[r][c] = true;
    }
  }
  return vis;
}

export function updatePlayerVisibility() {
  if (!state.player) return;
  state.visible = computeVisibilityFrom(state.player.r, state.player.c);
  state.explored = state.explored.length
    ? state.explored
    : Array.from({ length: MAP_H }, () => new Array(MAP_W).fill(false));
  for (let r = 0; r < MAP_H; r++) {
    for (let c = 0; c < MAP_W; c++) {
      if (state.visible[r][c]) state.explored[r][c] = true;
    }
  }
}

export function isUnitVisible(unit) {
  if (!unit || !state.visible.length) return false;
  return !!(state.visible[unit.r] && state.visible[unit.r][unit.c]);
}

export function isUnitInVision(observer, target) {
  if (!observer || !target) return false;
  const dist = Math.max(Math.abs(observer.r - target.r), Math.abs(observer.c - target.c));
  if (dist > observer.vision) return false;
  return hasLineOfSight(observer.c, observer.r, target.c, target.r);
}

/** 玩家看见过的敌人：刷新它的最后目击点与残影计时 */
export function syncEnemyGhosts() {
  for (const e of state.enemies) {
    if (e.alive === false) continue;
    if (isUnitVisible(e)) {
      e.lastKnown = { r: e.r, c: e.c };
      e.ghostTimer = GHOST_TURNS;
    }
  }
}

/** 每个完整回合衰减一次（看不见时才倒计时） */
export function tickEnemyGhosts() {
  for (const e of state.enemies) {
    if (isUnitVisible(e)) continue;
    if (e.ghostTimer > 0) e.ghostTimer--;
  }
}
