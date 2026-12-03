// 单位与伤害徽标：母舰、机甲、敌机、残影、瞄准伤害
import { state } from '../state.js';
import { TILE } from '../config.js';
import { elemColor, previewTargets } from '../combat.js';
import { hexA, roundRect } from './util.js';

export function drawUnits(ctx) {
  if (state.player) drawPlayer(ctx, state.player);
  for (const e of state.enemies) {
    if (e.alive === false) continue;
    const visible = state.visible[e.r] && state.visible[e.r][e.c];
    if (visible) drawEnemy(ctx, e);
    else if (e.ghostTimer > 0 && e.lastKnown) drawGhost(ctx, e);
  }
}

/**
 * 瞄准时把「这一下会怎样」直接画在目标头上：−18 / 击杀。
 * 预览与结算同源（battle.previewTargets），且只对可见敌人显示，避免用伤害数字泄漏迷雾里的位置。
 */
export function drawCoverBadges(ctx) {
  if (state.phase !== 'SKILL_PHASE' || !state.selectedSkill || !state.aim) return;
  const p = state.player;
  const skill = state.selectedSkill;
  const color = elemColor(skill.element);
  for (const { enemy, damage, kill } of previewTargets(p, skill, state.coveredTiles)) {
    if (!(state.visible[enemy.r] && state.visible[enemy.r][enemy.c])) continue;
    const cx = enemy.c * TILE + TILE / 2;
    const cy = enemy.r * TILE + TILE - 2;
    const label = kill ? `−${damage} 击杀` : `−${damage}`;
    ctx.save();
    ctx.font = 'bold 10px "Segoe UI", sans-serif';
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';
    const w = ctx.measureText(label).width + 10;
    ctx.fillStyle = kill ? 'rgba(251,113,133,0.95)' : hexA(color, 0.92);
    roundRect(cx - w / 2, cy - 13, w, 13, 6);
    ctx.fill();
    ctx.fillStyle = '#04070d';
    ctx.fillText(label, cx, cy - 6.5);
    ctx.restore();
  }
}

function drawPlayer(ctx, p) {
  const cx = p.c * TILE + TILE / 2;
  const cy = p.r * TILE + TILE / 2;
  ctx.save();
  ctx.translate(cx, cy);
  ctx.shadowColor = '#38bdf8';
  ctx.shadowBlur = 14;

  if (p.guarding) {
    ctx.save();
    ctx.setLineDash([4, 4]);
    ctx.shadowBlur = 0;
    ctx.strokeStyle = 'rgba(56,189,248,0.9)';
    ctx.lineWidth = 2;
    ctx.beginPath();
    ctx.arc(0, 0, 21, 0, Math.PI * 2);
    ctx.stroke();
    ctx.restore();
  }

  if (p.mode === 'mecha') {
    // 机甲：方形躯干 + 单边光刃
    ctx.fillStyle = '#dbeafe';
    roundRect(-10, -14, 20, 24, 4);
    ctx.fill();
    ctx.fillStyle = '#0ea5e9';
    roundRect(-6, -20, 12, 7, 2);
    ctx.fill();
    ctx.fillStyle = '#38bdf8';
    ctx.fillRect(-13, -4, 4, 14);
    ctx.fillRect(9, -4, 4, 14);
    ctx.strokeStyle = '#a78bfa';
    ctx.lineWidth = 3;
    ctx.beginPath();
    ctx.moveTo(13, 2);
    ctx.lineTo(24, -12);
    ctx.stroke();
    ctx.fillStyle = '#22d3ee';
    ctx.beginPath();
    ctx.arc(0, -4, 2.6, 0, Math.PI * 2);
    ctx.fill();
  } else {
    // 母舰：楔形舰体 + 引擎
    ctx.fillStyle = '#dbeafe';
    ctx.beginPath();
    ctx.moveTo(22, 0);
    ctx.lineTo(4, -13);
    ctx.lineTo(-14, -9);
    ctx.lineTo(-9, 0);
    ctx.lineTo(-14, 9);
    ctx.lineTo(4, 13);
    ctx.closePath();
    ctx.fill();
    ctx.fillStyle = '#0ea5e9';
    ctx.beginPath();
    ctx.moveTo(10, 0);
    ctx.lineTo(0, -5);
    ctx.lineTo(0, 5);
    ctx.closePath();
    ctx.fill();
    ctx.fillStyle = '#38bdf8';
    ctx.fillRect(-18, -4, 5, 3);
    ctx.fillRect(-18, 1, 5, 3);
  }
  ctx.restore();
  ctx.shadowBlur = 0;
}

function drawEnemy(ctx, e) {
  const cx = e.c * TILE + TILE / 2;
  const cy = e.r * TILE + TILE / 2;
  ctx.save();
  ctx.translate(cx, cy);
  ctx.shadowColor = e.kind === 'elite' ? '#f87171' : '#fb7185';
  ctx.shadowBlur = 12;
  ctx.fillStyle = e.kind === 'elite' ? '#7f1d1d' : '#881337';
  ctx.strokeStyle = '#fecdd3';
  ctx.lineWidth = 1.5;
  const sides = e.kind === 'elite' ? 8 : 6;
  const rad = e.kind === 'elite' ? 17 : 13;
  ctx.beginPath();
  for (let i = 0; i < sides; i++) {
    const a = (Math.PI * 2 * i) / sides - Math.PI / 2;
    const px = Math.cos(a) * rad, py = Math.sin(a) * rad;
    if (i === 0) ctx.moveTo(px, py);
    else ctx.lineTo(px, py);
  }
  ctx.closePath();
  ctx.fill();
  ctx.stroke();
  ctx.fillStyle = '#fb7185';
  ctx.beginPath();
  ctx.arc(0, 0, e.kind === 'elite' ? 5 : 4, 0, Math.PI * 2);
  ctx.fill();
  if (e.kind === 'elite') {
    ctx.strokeStyle = '#fca5a5';
    ctx.lineWidth = 2;
    ctx.beginPath();
    ctx.moveTo(0, 0);
    ctx.lineTo(22, 0);
    ctx.stroke();
  }
  ctx.restore();
  ctx.shadowBlur = 0;
}

function drawGhost(ctx, e) {
  const cx = e.lastKnown.c * TILE + TILE / 2;
  const cy = e.lastKnown.r * TILE + TILE / 2;
  ctx.save();
  ctx.strokeStyle = 'rgba(251,113,133,0.5)';
  ctx.setLineDash([4, 4]);
  ctx.lineWidth = 1.5;
  ctx.beginPath();
  ctx.arc(cx, cy, 15, 0, Math.PI * 2);
  ctx.stroke();
  ctx.setLineDash([]);
  ctx.fillStyle = 'rgba(251,113,133,0.12)';
  ctx.beginPath();
  ctx.arc(cx, cy, 15, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}


export { drawUnits, drawCoverBadges };
