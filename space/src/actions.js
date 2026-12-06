/* ==========================================================================
   玩家行动：移动、变形、施放、近战、戒备
   —— 只负责“玩家做了什么”，回合推进在 battle.js，伤害原语在 combat.js。
   ========================================================================== */

import { TILE, MAX_STABILITY, MELEE } from './config.js';
import { state } from './state.js';
import { updatePlayerVisibility, syncEnemyGhosts } from './vision.js';
import { getReachableTiles, isTileFree, tileDistance } from './pathfinding.js';
import { tileCenter, getCoveredTiles } from './geometry.js';
import {
  alarmNearby, applyDamage, checkGameOver, damageUnit, elemColor, endPlayerTurn,
  knockback, pushLog, scorchTiles, targetsInCoverage
} from './combat.js';

export function movePlayerTo(r, c) {
  if (state.phase !== 'MOVE_PHASE') return { ok: false, reason: '现在不是移动阶段。' };
  if (state.hasMoved) return { ok: false, reason: '本回合已经移动过了。' };
  if (state.player.stab <= 1) return { ok: false, reason: '维稳崩溃，本回合无法移动。' };
  const ok = state.reachable.some((t) => t.r === r && t.c === c);
  if (!ok) return { ok: false, reason: '这一格不在可达范围内。' };
  state.player.r = r;
  state.player.c = c;
  state.hasMoved = true;
  state.reachable = [];
  updatePlayerVisibility();
  syncEnemyGhosts();
  state.uiDirty = true;
  return { ok: true };
}

export function setMode(mode) {
  if (state.phase !== 'MOVE_PHASE' || state.hasModeSwitched) return false;
  if (mode === state.player.mode) return true;
  if (state.hasActed) return false;
  state.player.mode = mode;
  state.mode = mode;
  state.hasModeSwitched = true;
  state.reachable = getReachableTiles(state.player);
  state.uiDirty = true;
  pushLog(mode === 'mecha' ? '母舰变形为机甲形态：移动 3，受伤 −20%，解锁激光刀。' :
    '机甲回收为母舰形态：移动 4，可进行远程技能。', 'system');
  return true;
}

/** 机甲近战：相邻一格 */
export function meleeTargets() {
  const p = state.player;
  return state.enemies.filter((e) => e.alive !== false && tileDistance(p, e) <= 1);
}

function dashLanding(caster, aim) {
  const dirR = Math.sign(aim.b.y - aim.a.y);
  const dirC = Math.sign(aim.b.x - aim.a.x);
  if (!dirR && !dirC) return null;
  let best = { r: caster.r, c: caster.c };
  const steps = Math.max(1, Math.floor(Math.hypot(aim.b.x - aim.a.x, aim.b.y - aim.a.y) / TILE));
  for (let i = 1; i <= steps; i++) {
    const nr = caster.r + dirR * i, nc = caster.c + dirC * i;
    if (!isTileFree(nr, nc, caster)) break;
    best = { r: nr, c: nc };
  }
  return best;
}

/** 施放技能：结算、扣费、特效、日志。返回是否成功 */
export function executeSkill(caster, skill, aim) {
  if (!caster || !skill) return { ok: false, reason: 'no-skill' };
  const isPlayer = caster.kind === 'player';
  if (state.phase === 'GAME_OVER') return { ok: false, reason: 'game-over' };
  if (isPlayer && state.phase !== 'SKILL_PHASE') return { ok: false, reason: 'phase' };
  if (!isPlayer && state.phase !== 'ENEMY_TURN') return { ok: false, reason: 'phase' };
  if (isPlayer && state.hasActed) return { ok: false, reason: 'acted' };
  if ((caster.energy[skill.element] || 0) < skill.cost) {
    return { ok: false, reason: 'resource' };
  }
  if (!aim) return { ok: false, reason: 'no-aim' };

  caster.energy[skill.element] -= skill.cost;
  state.fx.push({ type: 'flash', color: elemColor(skill.element), life: 0.5, maxLife: 0.5 });

  if (aim.kind === 'beam') {
    state.fx.push({
      type: 'beam', a: aim.a, b: aim.b, width: aim.width,
      color: elemColor(skill.element), life: 0.55, maxLife: 0.55
    });
  } else if (aim.kind === 'circle') {
    state.fx.push({
      type: 'circle', x: aim.cx, y: aim.cy, radius: aim.radius,
      color: elemColor(skill.element), life: 0.55, maxLife: 0.55
    });
  }

  const covered = getCoveredTiles(aim);
  let hits = 0;
  if (isPlayer) state.stats.shots += 1;

  if (skill.mode === 'dash') {
    const targets = targetsInCoverage(covered, caster);
    if (isPlayer) {
      const landing = dashLanding(caster, aim);
      if (landing) {
        state.player.r = landing.r;
        state.player.c = landing.c;
        updatePlayerVisibility();
        syncEnemyGhosts();
      }
      for (const e of targets) { if (e !== caster) { damageUnit(caster, e, skill); hits++; } }
      state.reachable = [];
      pushLog(`母舰相位闪现至 (${state.player.r}, ${state.player.c})。`, 'player');
    }
  } else if (skill.mode === 'vent') {
    const targets = targetsInCoverage(covered, caster);
    state.player.energy.heat = Math.max(0, state.player.energy.heat - (skill.heatRelief || 0));
    for (const e of targets) { damageUnit(caster, e, skill); hits++; }
    pushLog(`泄压：${hits ? `灼伤 ${hits} 个目标，` : ''}自身热量 −${skill.heatRelief || 0}。`, 'player');
  } else {
    const targets = targetsInCoverage(covered, caster);
    for (const e of targets) {
      damageUnit(caster, e, skill);
      hits++;
      if (skill.mode === 'damage_knockback' && e.alive !== false) {
        const info = knockback(caster, e, skill.knockback || 1);
        if (info.hitWall) {
          const bonus = applyDamage(e, 6, { stabLoss: 1, color: '#fb923c' });
          pushLog(`${e.name} 被撞上障碍，额外 ${bonus} 伤害、维稳 −1。`, 'player');
          if (e.alive === false) pushLog(`${e.name} 被击毁。`, 'good');
        } else if (info.moved > 0) {
          pushLog(`${e.name} 被击退 ${info.moved} 格。`, 'player');
        }
      }
    }
    if (skill.scorch) {
      scorchTiles(covered);
      pushLog('覆盖的地砖被烧成熔痕。', 'player');
    }
    if (!hits) pushLog(`「${skill.name}」没有命中目标。`, 'warn');
  }

  if (isPlayer) {
    state.stats.hits += hits;
    if (!hits) state.stats.emptyShots += 1;
    alarmNearby(9);
  }
  checkGameOver();

  if (isPlayer) {
    state.hasActed = true;
    state.selectedSkill = null;
    state.aim = null;
    state.coveredTiles = new Map();
    state.uiDirty = true;
    if (state.phase !== 'GAME_OVER') endPlayerTurn();
  }

  return { ok: true, hits };
}

/** 玩家近战（仅机甲）：相邻敌人，30 伤害 + 维稳 −1 */
export function meleeAttack() {
  if (state.phase !== 'MOVE_PHASE') return { ok: false, reason: 'phase' };
  if (state.mode !== 'mecha' || state.hasActed) return { ok: false, reason: 'mode-or-acted' };
  const targets = meleeTargets();
  if (!targets.length) return { ok: false, reason: 'no-target' };
  const t = targets[0];
  const before = t.hp;
  const dmg = applyDamage(t, MELEE.power, { stabLoss: MELEE.stabLoss, color: '#a78bfa' });
  state.stats.shots += 1;
  state.stats.hits += 1;
  state.stats.damageDealt += before - t.hp;
  if (t.alive === false) state.stats.kills += 1;
  state.fx.push({ type: 'beam', a: tileCenter(state.player.r, state.player.c), b: tileCenter(t.r, t.c), width: TILE * 0.5, color: '#a78bfa', life: 0.4, maxLife: 0.4 });
  pushLog(`机甲激光刀斩击 ${t.name}，造成 ${dmg} 伤害，维稳 −1。`, 'player');
  if (t.alive === false) pushLog(`${t.name} 被击毁。`, 'good');
  else { t.alerted = true; t.lastKnown = { r: state.player.r, c: state.player.c }; }
  alarmNearby(9);
  state.hasActed = true;
  state.uiDirty = true;
  checkGameOver();
  if (state.phase !== 'GAME_OVER') endPlayerTurn();
  return { ok: true, hits: 1, damage: dmg, target: { name: t.name, r: t.r, c: t.c } };
}

/** 戒备（XCOM 式 hunker down）：放弃攻击，+1 维稳，本回合受伤 −30% */
export function guardPlayer() {
  const p = state.player;
  if (!p || state.phase === 'GAME_OVER' || state.phase === 'ENEMY_TURN') {
    return { ok: false, reason: '现在不能戒备。' };
  }
  if (state.hasActed) return { ok: false, reason: '本回合已经行动过了。' };
  p.guarding = true;
  state.stats.guards += 1;
  p.stab = Math.min(MAX_STABILITY, p.stab + 1);
  pushLog('母舰进入戒备：维稳 +1，本回合受到的伤害 −30%。', 'player');
  const c = tileCenter(p.r, p.c);
  state.fx.push({ type: 'circle', x: c.x, y: c.y, radius: TILE * 0.8, color: '#38bdf8', life: 0.5, maxLife: 0.5 });
  state.hasActed = true;
  state.selectedSkill = null;
  state.aim = null;
  state.coveredTiles = new Map();
  state.uiDirty = true;
  endPlayerTurn();
  return { ok: true };
}
