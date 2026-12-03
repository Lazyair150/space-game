/* ==========================================================================
   几何：瞄准形状是预览与结算的唯一来源
   ========================================================================== */

import { TILE, MAP_W, MAP_H } from './config.js';
import { state } from './state.js';
import { isBlockingTile } from './terrain.js';
import { clamp } from './util.js';

/** 圆与轴对齐矩形是否相交（圆心到矩形最近点距离 <= r） */
export function circleRectOverlap(cx, cy, r, rx, ry, rw, rh) {
  const nx = clamp(cx, rx, rx + rw);
  const ny = clamp(cy, ry, ry + rh);
  const dx = cx - nx, dy = cy - ny;
  return dx * dx + dy * dy <= r * r;
}

function pointInRect(p, rx, ry, rw, rh) {
  return p.x >= rx && p.x <= rx + rw && p.y >= ry && p.y <= ry + rh;
}

function pointSegDist(p, a, b) {
  const abx = b.x - a.x, aby = b.y - a.y;
  const apx = p.x - a.x, apy = p.y - a.y;
  const len2 = abx * abx + aby * aby;
  let t = len2 === 0 ? 0 : (apx * abx + apy * aby) / len2;
  t = clamp(t, 0, 1);
  const dx = apx - abx * t, dy = apy - aby * t;
  return Math.hypot(dx, dy);
}

function segmentsIntersect(p1, p2, p3, p4) {
  const d = (p2.x - p1.x) * (p4.y - p3.y) - (p2.y - p1.y) * (p4.x - p3.x);
  if (Math.abs(d) < 1e-9) return false;
  const t = ((p3.x - p1.x) * (p4.y - p3.y) - (p3.y - p1.y) * (p4.x - p3.x)) / d;
  const u = ((p3.x - p1.x) * (p2.y - p1.y) - (p3.y - p1.y) * (p2.x - p1.x)) / d;
  return t >= 0 && t <= 1 && u >= 0 && u <= 1;
}

function segSegDist(a, b, c, d) {
  if (segmentsIntersect(a, b, c, d)) return 0;
  return Math.min(
    pointSegDist(a, c, d), pointSegDist(b, c, d),
    pointSegDist(c, a, b), pointSegDist(d, a, b)
  );
}

/** 胶囊体（有宽度的线段）与轴对齐矩形是否相交 */
export function capsuleRectOverlap(a, b, radius, rx, ry, rw, rh) {
  if (pointInRect(a, rx, ry, rw, rh) || pointInRect(b, rx, ry, rw, rh)) return true;
  const corners = [
    { x: rx, y: ry }, { x: rx + rw, y: ry },
    { x: rx + rw, y: ry + rh }, { x: rx, y: ry + rh }
  ];
  for (let i = 0; i < 4; i++) {
    if (segSegDist(a, b, corners[i], corners[(i + 1) % 4]) <= radius) return true;
  }
  return false;
}

export function tileCenter(r, c) {
  return { x: c * TILE + TILE / 2, y: r * TILE + TILE / 2 };
}

/** 射线遇到货箱/舱壁时停止 */
export function findBlockedDistance(origin, ux, uy, maxLen) {
  const step = TILE * 0.2;
  for (let t = step; t <= maxLen; t += step) {
    const px = origin.x + ux * t;
    const py = origin.y + uy * t;
    const r = Math.floor(py / TILE);
    const c = Math.floor(px / TILE);
    if (r < 0 || r >= MAP_H || c < 0 || c >= MAP_W) return Math.max(0, t - step);
    if (isBlockingTile(state.map[r][c].type)) return Math.max(0, t - step);
  }
  return maxLen;
}

/** 由「施法者 + 技能 + 世界坐标目标点」生成几何形状 */
export function computeAim(caster, skill, targetWorld) {
  const origin = tileCenter(caster.r, caster.c);

  if (skill.shape === 'circle') {
    const maxR = skill.range * TILE;
    let dx = targetWorld.x - origin.x;
    let dy = targetWorld.y - origin.y;
    const d = Math.hypot(dx, dy);
    if (d > maxR && d > 0.0001) {
      dx = dx / d * maxR;
      dy = dy / d * maxR;
    }
    return {
      kind: 'circle',
      cx: origin.x + dx,
      cy: origin.y + dy,
      radius: skill.radius * TILE
    };
  }

  if (skill.shape === 'beam') {
    let dx = targetWorld.x - origin.x;
    let dy = targetWorld.y - origin.y;
    let d = Math.hypot(dx, dy);
    if (d < 0.001) { dx = 1; dy = 0; d = 1; }
    const ux = dx / d, uy = dy / d;
    const maxLen = skill.length * TILE;
    const blocked = findBlockedDistance(origin, ux, uy, maxLen);
    const len = Math.max(TILE * 0.35, Math.min(maxLen, d, blocked));
    return {
      kind: 'beam',
      a: origin,
      b: { x: origin.x + ux * len, y: origin.y + uy * len },
      width: skill.width * TILE
    };
  }
  return null;
}

/** 形状覆盖的格子集合（预览与结算的唯一来源） */
export function getCoveredTiles(shape) {
  const out = new Map();
  if (!shape) return out;

  if (shape.kind === 'circle') {
    const r0 = Math.max(0, Math.floor((shape.cy - shape.radius) / TILE));
    const r1 = Math.min(MAP_H - 1, Math.floor((shape.cy + shape.radius) / TILE));
    const c0 = Math.max(0, Math.floor((shape.cx - shape.radius) / TILE));
    const c1 = Math.min(MAP_W - 1, Math.floor((shape.cx + shape.radius) / TILE));
    for (let r = r0; r <= r1; r++) {
      for (let c = c0; c <= c1; c++) {
        if (circleRectOverlap(shape.cx, shape.cy, shape.radius, c * TILE, r * TILE, TILE, TILE)) {
          out.set(r * MAP_W + c, { r, c });
        }
      }
    }
  } else if (shape.kind === 'beam') {
    const rad = shape.width / 2;
    const minX = Math.min(shape.a.x, shape.b.x) - rad;
    const maxX = Math.max(shape.a.x, shape.b.x) + rad;
    const minY = Math.min(shape.a.y, shape.b.y) - rad;
    const maxY = Math.max(shape.a.y, shape.b.y) + rad;
    const r0 = Math.max(0, Math.floor(minY / TILE));
    const r1 = Math.min(MAP_H - 1, Math.floor(maxY / TILE));
    const c0 = Math.max(0, Math.floor(minX / TILE));
    const c1 = Math.min(MAP_W - 1, Math.floor(maxX / TILE));
    for (let r = r0; r <= r1; r++) {
      for (let c = c0; c <= c1; c++) {
        if (capsuleRectOverlap(shape.a, shape.b, rad, c * TILE, r * TILE, TILE, TILE)) {
          out.set(r * MAP_W + c, { r, c });
        }
      }
    }
  }
  return out;
}

export function refreshAim() {
  if (state.phase !== 'SKILL_PHASE' || !state.selectedSkill) {
    state.aim = null;
    state.coveredTiles = new Map();
    return;
  }
  state.aim = computeAim(state.player, state.selectedSkill, state.mouseWorld);
  state.coveredTiles = getCoveredTiles(state.aim);
}
