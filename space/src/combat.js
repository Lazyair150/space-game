/* ==========================================================================
   战斗原语：伤害、命中集合、日志、回合结束、胜负
   —— 不含“怎么打”的决策，只提供可复用的结算积木。
   ========================================================================== */

import { MAP_W } from './config.js';
import { state } from './state.js';
import { TERRAIN } from './terrain.js';
import { isTileFree, tileDistance } from './pathfinding.js';

const ELEMENT_COLOR = { charge: '#38bdf8', heat: '#fb923c' };

export function elemColor(element) {
  return ELEMENT_COLOR[element] || '#94a3b8';
}

export function pushLog(text, tone = 'system') {
  state.log.push({ text, tone, turn: state.turn });
  if (state.log.length > 60) state.log.shift();
  state.uiDirty = true;
}

/** 结束玩家回合：清掉瞄准态、进入敌方阶段 */
export function endPlayerTurn() {
  if (state.phase === 'GAME_OVER') return;
  state.phase = 'ENEMY_TURN';
  state.selectedSkill = null;
  state.aim = null;
  state.coveredTiles = new Map();
  state.reachable = [];
  state.uiDirty = true;
  pushLog('回合结束，敌方行动。', 'system');
}

/** 技能命中判定的唯一来源：覆盖地砖
 *  玩家开火只伤敌机；敌机开火只伤母舰（不做友军伤害，AI 不为误伤买单）。
 */
export function targetsInCoverage(coveredTiles, caster) {
  const out = [];
  if (caster === state.player) {
    for (const e of state.enemies) {
      if (e.alive === false || e === caster) continue;
      if (coveredTiles.has(e.r * MAP_W + e.c)) out.push(e);
    }
    return out;
  }
  const p = state.player;
  if (p && p.alive !== false && coveredTiles.has(p.r * MAP_W + p.c)) out.push(p);
  return out;
}

/** 开枪/挥刀的声音：附近敌机被惊动，转向声源（事件逻辑留在战斗层，UI 只负责显示） */
export function alarmNearby(radius = 9) {
  const p = state.player;
  for (const e of state.enemies) {
    if (e.alive === false) continue;
    if (tileDistance(e, p) <= radius) {
      e.alerted = true;
      e.lastKnown = { r: p.r, c: p.c };
    }
  }
}

export function damageMultiplier(skill, target) {
  if (!skill) return 1;
  if (skill.bonusVs && state.map[target.r][target.c].type === skill.bonusVs) {
    return skill.bonusMul || 1.5;
  }
  return 1;
}

/** 给界面用的伤害预估：与 damageUnit 的取整顺序保持一致 */
export function estimateDamage(caster, skill, target) {
  if (!caster || !skill || !target) return 0;
  const power = Math.round(skill.power * damageMultiplier(skill, target));
  const attackerPenalty = caster.stab === 2 ? 0.7 : 1;
  const armor = target.mode === 'mecha' ? 0.8 : 1;
  const guard = target.guarding ? 0.7 : 1;
  return Math.max(1, Math.round(power * attackerPenalty * armor * guard));
}

/** 预览与结算同源：覆盖格里的敌人 → 预计伤害 / 是否击杀（ui 与 render 共用） */
export function previewTargets(caster, skill, coveredTiles) {
  if (!caster || !skill || !coveredTiles) return [];
  const list = [];
  for (const e of state.enemies) {
    if (e.alive === false) continue;
    if (!coveredTiles.has(e.r * MAP_W + e.c)) continue;
    const damage = estimateDamage(caster, skill, e);
    list.push({ enemy: e, damage, kill: damage >= e.hp });
  }
  return list;
}

export function applyDamage(target, amount, opts = {}) {
  if (!target || target.alive === false) return 0;
  let dmg = amount;
  if (target.mode === 'mecha' && !opts.ignoreArmor) dmg *= 0.8;
  dmg = Math.max(1, Math.round(dmg));
  target.hp = Math.max(0, target.hp - dmg);

  if (opts.stabLoss) {
    target.stab = Math.max(0, target.stab - opts.stabLoss);
    if (target.stab === 0) target.stunned = true;
  }

  state.fx.push({
    type: 'text', r: target.r, c: target.c,
    text: `-${dmg}`, color: opts.color || '#f87171', life: 1, maxLife: 1
  });

  if (target.hp <= 0) {
    target.alive = false;
    target.hp = 0;
  }
  return dmg;
}

export function damageUnit(caster, target, skill) {
  let power = Math.round(skill.power * damageMultiplier(skill, target));
  if (target === state.player && target.guarding) power = Math.round(power * 0.7);
  const attackerPenalty = caster.stab === 2 ? 0.7 : 1;
  const before = target.hp;
  const dmg = applyDamage(target, power * attackerPenalty, {
    stabLoss: skill.stabLoss || 0,
    color: elemColor(skill.element)
  });
  if (target.kind === 'player') state.stats.damageTaken += before - target.hp;
  else if (caster.kind === 'player') {
    state.stats.damageDealt += before - target.hp;
    if (target.alive === false) state.stats.kills += 1;
  }
  pushLog(`${caster.name} 的「${skill.name}」命中 ${target.name}，造成 ${dmg} 伤害` +
    (skill.stabLoss ? `，维稳 −${skill.stabLoss}` : '') + '。', caster.kind === 'player' ? 'player' : 'enemy');
  if (target.alive === false) pushLog(`${target.name} 被击毁。`, 'good');
  if (caster.kind === 'player' && target.kind === 'enemy' && target.alive !== false) {
    // 被打中的敌机会转向火力来源——这是它“听见/看见”玩家位置的唯一依据
    target.alerted = true;
    target.lastKnown = { r: caster.r, c: caster.c };
  }
  return dmg;
}

export function knockback(caster, target, tiles) {
  const dr = Math.sign(target.r - caster.r);
  const dc = Math.sign(target.c - caster.c);
  if (!dr && !dc) return { moved: 0, hitWall: false };
  let moved = 0;
  let hitWall = false;
  for (let step = 0; step < tiles; step++) {
    const nr = target.r + dr, nc = target.c + dc;
    if (isTileFree(nr, nc, target)) {
      target.r = nr; target.c = nc;
      moved++;
    } else {
      hitWall = true;
      break;
    }
  }
  return { moved, hitWall };
}

export function scorchTiles(coveredTiles) {
  for (const { r, c } of coveredTiles.values()) {
    const t = state.map[r][c].type;
    if (t === TERRAIN.DECK || t === TERRAIN.GRATE || t === TERRAIN.COOLANT) {
      state.map[r][c].type = TERRAIN.SCORCHED;
    }
  }
}

export function checkGameOver() {
  if (state.phase === 'GAME_OVER') return true;
  const alive = state.enemies.filter((e) => e.alive !== false);
  if (!alive.length) {
    state.phase = 'GAME_OVER';
    state.result = 'win';
    pushLog('全部敌对单位已清除，区域安全。', 'good');
    state.uiDirty = true;
    return true;
  }
  if (state.player.hp <= 0) {
    state.phase = 'GAME_OVER';
    state.result = 'lose';
    pushLog('母舰失去响应。', 'warn');
    state.uiDirty = true;
    return true;
  }
  return false;
}
