/* ==========================================================================
   敌方意图：Into the Breach 式「提交式攻击」
   —— 玩家回合开始时，可见敌机把下回合的火力锁在具体地砖上。
   玩家走开，它就真的打空；不重算、不追着人打。
   ========================================================================== */

import { state } from './state.js';
import { pickEnemyAttack } from './ai.js';
import { estimateDamage } from './combat.js';
import { isUnitVisible } from './vision.js';

export function computeIntents() {
  state.intents = [];

  for (const e of state.enemies) {
    if (!e) continue;
    e.intent = null;
    if (e.alive === false) continue;
    if (e.stunned) continue;
    if (!isUnitVisible(e)) continue;

    const hit = pickEnemyAttack(e);
    if (!hit) continue;

    const tiles = [...hit.covered.values()].map((t) => ({ r: t.r, c: t.c }));
    e.intent = { skill: hit.skill, aim: hit.aim, tiles };
    state.intents.push({
      enemy: e,
      name: e.name,
      skill: hit.skill,
      skillName: hit.skill.name,
      tiles
    });
  }

  state.uiDirty = true;
}

export function clearIntents() {
  state.intents = [];
  for (const e of state.enemies) if (e) e.intent = null;
}


/**
 * 规则层查询门面：给表现层「这台敌机能不能开火、会打多少」，
 * 不让 view 直接 import ai 的内部选招函数。
 */
export function hoverInfo(enemy) {
  if (!enemy || enemy.alive === false) return { enemy, canFire: false };
  const hit = pickEnemyAttack(enemy);
  if (!hit) return { enemy, canFire: false };
  return {
    enemy,
    canFire: true,
    skill: hit.skill,
    skillName: hit.skill.name,
    damage: estimateDamage(enemy, hit.skill, state.player),
  };
}
