/* ==========================================================================
   渲染：地砖 → 可达格 → 技能实际占用 → 单位 → 特效 → 屏幕层信息
   预览高亮的地砖，就是结算时真正会被命中的地砖。
   ========================================================================== */

import { TILE, MAP_W, MAP_H, WORLD_W, WORLD_H } from './config.js';
import { state, camera, view } from './state.js';
import { TERRAIN, TERRAIN_META } from './terrain.js';
import { elemColor, previewTargets } from './combat.js';
import { worldToScreen } from './camera.js';
import { tileCenter } from './geometry.js';
import { hexA, roundRect, setDrawContext } from './render/util.js';
import { drawUnits, drawCoverBadges } from './render/units.js';

let canvas = null;
let ctx = null;

const STAR_LAYER = Array.from({ length: 90 }, (_, i) => ({
  x: ((i * 733) % 997) / 997,
  y: ((i * 389) % 991) / 991,
  size: (i % 3) + 1,
  a: 0.18 + (i % 5) * 0.09
}));

export function initRenderer(el) {
  canvas = el;
  ctx = canvas.getContext('2d');
  setDrawContext(ctx);
  resizeCanvas();
  window.addEventListener('resize', resizeCanvas);
}

export function resizeCanvas() {
  if (!canvas) return;
  const rect = canvas.getBoundingClientRect();
  const dpr = Math.min(2, window.devicePixelRatio || 1);
  view.w = Math.max(1, Math.round(rect.width));
  view.h = Math.max(1, Math.round(rect.height));
  view.dpr = dpr;
  canvas.width = Math.round(view.w * dpr);
  canvas.height = Math.round(view.h * dpr);
}

function pixelTransform() {
  ctx.setTransform(view.dpr, 0, 0, view.dpr, 0, 0);
}

function worldTransform() {
  const z = camera.zoom * view.dpr;
  ctx.setTransform(z, 0, 0, z, -camera.x * z, -camera.y * z);
}

export function render(time, dt) {
  if (!ctx) return;
  tickFx(dt);

  pixelTransform();
  drawBackground(time);

  worldTransform();
  drawTiles();
  drawReachable();
  drawPlannedPath();
  drawIntents();
  drawPreview();
  drawHover();
  drawUnits(ctx);
  drawIntentLabels();
  drawCoverBadges(ctx);
  drawWorldFx();

  pixelTransform();
  drawScreenInfo();
  drawVignette();
}

function drawBackground(time) {
  const g = ctx.createRadialGradient(view.w * 0.5, view.h * 0.45, 40, view.w * 0.5, view.h * 0.5, Math.max(view.w, view.h) * 0.8);
  g.addColorStop(0, '#0a1424');
  g.addColorStop(0.55, '#060b14');
  g.addColorStop(1, '#02040a');
  ctx.fillStyle = g;
  ctx.fillRect(0, 0, view.w, view.h);

  for (const s of STAR_LAYER) {
    ctx.globalAlpha = s.a;
    ctx.fillStyle = '#9fd8ff';
    ctx.fillRect(s.x * view.w, s.y * view.h, s.size, s.size);
  }
  ctx.globalAlpha = 1;
}

function drawTiles() {
  for (let r = 0; r < MAP_H; r++) {
    for (let c = 0; c < MAP_W; c++) {
      const tile = state.map[r][c];
      const meta = TERRAIN_META[tile.type] || TERRAIN_META.deck;
      const x = c * TILE, y = r * TILE;
      const explored = state.explored[r] && state.explored[r][c];
      const visible = state.visible[r] && state.visible[r][c];

      ctx.globalAlpha = !explored ? 0.07 : (visible ? 1 : 0.5);
      drawTileFace(tile.type, x, y, meta);
      ctx.globalAlpha = 1;
    }
  }
}

function drawTileFace(type, x, y, meta) {
  const pad = 2;
  const s = TILE - pad * 2;
  ctx.fillStyle = meta.fill;
  roundRect(x + pad, y + pad, s, s, 3);
  ctx.fill();

  if (type === TERRAIN.DECK) {
    ctx.strokeStyle = meta.line;
    ctx.lineWidth = 1;
    roundRect(x + pad + 0.5, y + pad + 0.5, s - 1, s - 1, 3);
    ctx.stroke();
    const seed = ((x / TILE) * 7 + (y / TILE) * 13) % 5;
    ctx.fillStyle = 'rgba(56,189,248,0.10)';
    ctx.fillRect(x + 8 + seed * 3, y + 9, 2, 2);
    ctx.fillRect(x + TILE - 12, y + TILE - 13 - seed * 2, 2, 2);
  } else if (type === TERRAIN.GRATE) {
    ctx.strokeStyle = meta.line;
    ctx.lineWidth = 1.4;
    for (let i = 8; i < TILE - 4; i += 7) {
      ctx.beginPath();
      ctx.moveTo(x + 6, y + i);
      ctx.lineTo(x + TILE - 6, y + i);
      ctx.stroke();
    }
    ctx.fillStyle = 'rgba(56,189,248,0.16)';
    ctx.fillRect(x + 6, y + TILE - 9, TILE - 12, 2);
  } else if (type === TERRAIN.COOLANT) {
    const g = ctx.createRadialGradient(x + TILE / 2, y + TILE / 2, 3, x + TILE / 2, y + TILE / 2, TILE * 0.6);
    g.addColorStop(0, 'rgba(34,211,238,0.35)');
    g.addColorStop(1, 'rgba(8,47,73,0)');
    ctx.fillStyle = g;
    ctx.fillRect(x, y, TILE, TILE);
    ctx.strokeStyle = 'rgba(34,211,238,0.5)';
    ctx.lineWidth = 1.2;
    for (let i = 0; i < 2; i++) {
      ctx.beginPath();
      for (let px = 6; px <= TILE - 6; px += 4) {
        const py = y + 16 + i * 12 + Math.sin((px + x) * 0.25 + i) * 2;
        if (px === 6) ctx.moveTo(x + px, py);
        else ctx.lineTo(x + px, py);
      }
      ctx.stroke();
    }
  } else if (type === TERRAIN.SCORCHED) {
    ctx.strokeStyle = 'rgba(251,146,60,0.55)';
    ctx.lineWidth = 1.2;
    ctx.beginPath();
    ctx.moveTo(x + 8, y + 12);
    ctx.lineTo(x + 20, y + 24);
    ctx.lineTo(x + 16, y + 38);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(x + 38, y + 9);
    ctx.lineTo(x + 30, y + 26);
    ctx.lineTo(x + 38, y + 40);
    ctx.stroke();
    ctx.fillStyle = 'rgba(251,146,60,0.10)';
    ctx.fillRect(x + 4, y + 4, TILE - 8, TILE - 8);
  } else if (type === TERRAIN.CRATE) {
    ctx.strokeStyle = meta.line;
    ctx.lineWidth = 1.4;
    ctx.strokeRect(x + 7.5, y + 7.5, TILE - 15, TILE - 15);
    ctx.beginPath();
    ctx.moveTo(x + 8, y + 8);
    ctx.lineTo(x + TILE - 8, y + TILE - 8);
    ctx.moveTo(x + TILE - 8, y + 8);
    ctx.lineTo(x + 8, y + TILE - 8);
    ctx.stroke();
  } else if (type === TERRAIN.WALL) {
    ctx.fillStyle = 'rgba(148,163,184,0.10)';
    ctx.fillRect(x + 2, y + 2, TILE - 4, 4);
    ctx.strokeStyle = meta.line;
    ctx.lineWidth = 1;
    roundRect(x + 2.5, y + 2.5, TILE - 5, TILE - 5, 2);
    ctx.stroke();
  }
}

function drawReachable() {
  if (state.phase !== 'MOVE_PHASE' || state.hasMoved || !state.reachable.length) return;
  for (const t of state.reachable) {
    if (t.r === state.player.r && t.c === state.player.c) continue;
    ctx.fillStyle = 'rgba(56,189,248,0.15)';
    roundRect(t.c * TILE + 3, t.r * TILE + 3, TILE - 6, TILE - 6, 4);
    ctx.fill();
    ctx.strokeStyle = 'rgba(56,189,248,0.38)';
    ctx.lineWidth = 1;
    ctx.stroke();
  }
}

function drawPlannedPath() {
  const path = state.plannedPath;
  if (!Array.isArray(path) || path.length < 2) return;
  ctx.save();
  ctx.strokeStyle = 'rgba(56,189,248,0.92)';
  ctx.fillStyle = 'rgba(56,189,248,0.92)';
  ctx.lineWidth = 2.5;
  ctx.setLineDash([7, 5]);
  ctx.beginPath();
  path.forEach((point, index) => {
    const x = (point.x + 0.5) * TILE;
    const y = (point.y + 0.5) * TILE;
    if (index === 0) ctx.moveTo(x, y);
    else ctx.lineTo(x, y);
  });
  ctx.stroke();
  ctx.setLineDash([]);
  const destination = path[path.length - 1];
  ctx.beginPath();
  ctx.arc((destination.x + 0.5) * TILE, (destination.y + 0.5) * TILE, 5, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}

function drawIntents() {
  if (state.phase === 'GAME_OVER') return;
  if (!state.intents || !state.intents.length) return;
  const hover = state.hoverTile;
  for (const it of state.intents) {
    if (!it.enemy || it.enemy.alive === false) continue;
    const e = it.enemy;
    const focused = !!hover && hover.r === e.r && hover.c === e.c;
    ctx.setLineDash([5, 4]);
    ctx.lineWidth = focused ? 2.4 : 1.6;
    for (const t of it.tiles) {
      ctx.fillStyle = focused ? 'rgba(251,113,133,0.34)' : 'rgba(251,113,133,0.18)';
      roundRect(t.c * TILE + 2, t.r * TILE + 2, TILE - 4, TILE - 4, 3);
      ctx.fill();
      ctx.strokeStyle = focused ? 'rgba(251,113,133,1)' : 'rgba(251,113,133,0.7)';
      ctx.stroke();
    }
    ctx.setLineDash([]);
  }
  ctx.setLineDash([]);
}

/** 意图文字画在单位之后，避免被血条/机体盖住；瞄准阶段不画，让位给伤害徽标 */
function drawIntentLabels() {
  if (state.phase !== 'MOVE_PHASE' || !state.intents || !state.intents.length) return;
  const hover = state.hoverTile;
  for (const it of state.intents) {
    const e = it.enemy;
    if (!e || e.alive === false) continue;
    const focused = !!hover && hover.r === e.r && hover.c === e.c;
    ctx.font = 'bold 10px "Segoe UI", sans-serif';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'bottom';
    ctx.lineWidth = 2.5;
    ctx.strokeStyle = 'rgba(4,7,13,0.8)';
    ctx.strokeText(focused ? '锁定中' : '将开火', e.c * TILE + TILE / 2, e.r * TILE + TILE - 1);
    ctx.fillStyle = focused ? '#fecdd3' : '#fb7185';
    ctx.fillText(focused ? '锁定中' : '将开火', e.c * TILE + TILE / 2, e.r * TILE + TILE - 1);
  }
  ctx.textBaseline = 'alphabetic';
}

function drawPreview() {
  if (state.phase !== 'SKILL_PHASE' || !state.selectedSkill || !state.aim) return;
  const skill = state.selectedSkill;
  const color = elemColor(skill.element);

  for (const { r, c } of state.coveredTiles.values()) {
    ctx.fillStyle = hexA(color, 0.22);
    roundRect(c * TILE + 2, r * TILE + 2, TILE - 4, TILE - 4, 3);
    ctx.fill();
    ctx.strokeStyle = hexA(color, 0.65);
    ctx.lineWidth = 1.5;
    ctx.stroke();
  }

  ctx.strokeStyle = hexA(color, 0.55);
  ctx.lineWidth = 2;
  ctx.setLineDash([6, 5]);
  if (state.aim.kind === 'beam') {
    ctx.beginPath();
    ctx.moveTo(state.aim.a.x, state.aim.a.y);
    ctx.lineTo(state.aim.b.x, state.aim.b.y);
    ctx.stroke();
  } else if (state.aim.kind === 'circle') {
    ctx.beginPath();
    ctx.arc(state.aim.cx, state.aim.cy, state.aim.radius, 0, Math.PI * 2);
    ctx.stroke();
  }
  ctx.setLineDash([]);

  // 射程提示
  const p = state.player;
  if (state.aim.kind === 'circle' && skill.range > 0) {
    ctx.strokeStyle = 'rgba(148,163,184,0.18)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.arc(tileCenter(p.r, p.c).x, tileCenter(p.r, p.c).y, skill.range * TILE, 0, Math.PI * 2);
    ctx.stroke();
  }
}

function drawHover() {
  if (!state.hoverTile) return;
  const { r, c } = state.hoverTile;
  if (r < 0 || r >= MAP_H || c < 0 || c >= MAP_W) return;
  ctx.strokeStyle = 'rgba(226,232,240,0.55)';
  ctx.lineWidth = 1.2;
  roundRect(c * TILE + 1.5, r * TILE + 1.5, TILE - 3, TILE - 3, 4);
  ctx.stroke();
}

function drawWorldFx() {
  for (const fx of state.fx) {
    const t = Math.max(0, fx.life / (fx.maxLife || 1));
    ctx.globalAlpha = Math.max(0, Math.min(1, t));
    if (fx.type === 'beam') {
      ctx.strokeStyle = fx.color;
      ctx.lineWidth = fx.width || 6;
      ctx.lineCap = 'round';
      ctx.shadowColor = fx.color;
      ctx.shadowBlur = 16;
      ctx.beginPath();
      ctx.moveTo(fx.a.x, fx.a.y);
      ctx.lineTo(fx.b.x, fx.b.y);
      ctx.stroke();
      ctx.shadowBlur = 0;
    } else if (fx.type === 'circle') {
      ctx.strokeStyle = fx.color;
      ctx.lineWidth = 3;
      ctx.shadowColor = fx.color;
      ctx.shadowBlur = 18;
      ctx.beginPath();
      ctx.arc(fx.x, fx.y, fx.radius * (1.15 - t * 0.15), 0, Math.PI * 2);
      ctx.stroke();
      ctx.globalAlpha *= 0.25;
      ctx.fillStyle = fx.color;
      ctx.beginPath();
      ctx.arc(fx.x, fx.y, fx.radius * (1.15 - t * 0.15), 0, Math.PI * 2);
      ctx.fill();
      ctx.shadowBlur = 0;
    }
  }
  ctx.globalAlpha = 1;
}

function drawScreenInfo() {
  if (!state.player) return;

  drawUnitInfo(state.player, '#38bdf8');
  for (const e of state.enemies) {
    if (e.alive === false) continue;
    const visible = state.visible[e.r] && state.visible[e.r][e.c];
    if (visible) drawUnitInfo(e, '#fb7185');
    else if (e.ghostTimer > 0 && e.lastKnown) {
      const p = worldToScreen(e.lastKnown.c * TILE + TILE / 2, e.lastKnown.r * TILE + TILE / 2);
      ctx.font = '700 13px ui-sans-serif, system-ui, sans-serif';
      ctx.textAlign = 'center';
      ctx.fillStyle = 'rgba(251,113,133,0.85)';
      ctx.fillText('?', p.x, p.y + 5);
      ctx.textAlign = 'left';
    }
  }

  // 飘字
  for (const fx of state.fx) {
    if (fx.type !== 'text') continue;
    const t = Math.max(0, fx.life / (fx.maxLife || 1));
    const p = worldToScreen(fx.c * TILE + TILE / 2, fx.r * TILE + TILE / 2);
    ctx.globalAlpha = t;
    ctx.font = '800 20px ui-sans-serif, system-ui, sans-serif';
    ctx.textAlign = 'center';
    ctx.fillStyle = fx.color;
    ctx.fillText(fx.text, p.x, p.y - 20 - (1 - t) * 26);
    ctx.textAlign = 'left';
  }
  ctx.globalAlpha = 1;

  if (state.fx.some((f) => f.type === 'flash')) {
    const f = state.fx.find((x) => x.type === 'flash');
    ctx.globalAlpha = 0.08 * (f.life / f.maxLife);
    ctx.fillStyle = f.color;
    ctx.fillRect(0, 0, view.w, view.h);
    ctx.globalAlpha = 1;
  }
}

function drawUnitInfo(unit, color) {
  const p = worldToScreen(unit.c * TILE + TILE / 2, unit.r * TILE + TILE / 2);
  const w = unit.kind === 'player' ? 58 : 46;
  const y = p.y - (unit.kind === 'player' ? 40 : 34);
  const hpPct = Math.max(0, unit.hp / unit.maxHp);

  ctx.fillStyle = 'rgba(2,6,14,0.72)';
  roundRect(p.x - w / 2 - 2, y - 2, w + 4, 13, 4);
  ctx.fill();

  ctx.fillStyle = 'rgba(148,163,184,0.25)';
  roundRect(p.x - w / 2, y, w, 5, 2);
  ctx.fill();
  ctx.fillStyle = color;
  roundRect(p.x - w / 2, y, w * hpPct, 5, 2);
  ctx.fill();

  ctx.fillStyle = '#e2e8f0';
  ctx.font = '700 9px ui-sans-serif, system-ui, sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText(unit.kind === 'player' ? (unit.mode === 'mecha' ? '机甲' : '母舰') : unit.name, p.x, y + 15);
  ctx.textAlign = 'left';

  // 维稳点
  for (let i = 0; i < unit.maxStab; i++) {
    const x = p.x - unit.maxStab * 4 + i * 9;
    ctx.beginPath();
    ctx.arc(x, y + 22, 2.4, 0, Math.PI * 2);
    ctx.fillStyle = i < unit.stab ? '#fbbf24' : 'rgba(251,191,36,0.18)';
    ctx.fill();
  }
}

function drawVignette() {
  const g = ctx.createRadialGradient(view.w / 2, view.h / 2, Math.min(view.w, view.h) * 0.35, view.w / 2, view.h / 2, Math.max(view.w, view.h) * 0.75);
  g.addColorStop(0, 'rgba(0,0,0,0)');
  g.addColorStop(1, 'rgba(0,0,0,0.45)');
  ctx.fillStyle = g;
  ctx.fillRect(0, 0, view.w, view.h);
}

function tickFx(dt) {
  if (!state.fx.length) return;
  for (const fx of state.fx) {
    if (fx.maxLife) fx.life = Math.max(0, fx.life - dt / 1000);
  }
  state.fx = state.fx.filter((fx) => fx.life > 0);
}

export { WORLD_W, WORLD_H };
