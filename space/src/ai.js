/* ==========================================================================
   敌方 AI：巡逻 → 发现 → 追击 → 开火；丢失目标后去最后已知位置搜索。
   与玩家使用同一套视野与技能结算，不看剧本。
   ========================================================================== */

import { MAP_W } from './config.js';
import { state } from './state.js';
import { isUnitInVision } from './vision.js';
import { findPath, tileDistance, isTileFree } from './pathfinding.js';
import { computeAim, getCoveredTiles, tileCenter } from './geometry.js';
import { ENEMY_ABILITIES } from './skills.js';
import { getMovement } from './battle.js';

function affordable(enemy) {
  return enemy.skills
    .map((id) => ENEMY_ABILITIES[id])
    .filter((s) => s && (enemy.energy[s.element] || 0) >= s.cost);
}

/** 从当前位置是否能命中玩家（用覆盖地砖判定，和玩家技能同一套） */
export function pickEnemyAttack(enemy) {
  const player = state.player;
  if (!player || enemy.alive === false) return null;
  if (!isUnitInVision(enemy, player)) return null;
  const options = affordable(enemy).sort((a, b) => b.power - a.power);
  for (const skill of options) {
    const aim = computeAim(enemy, skill, tileCenter(player.r, player.c));
    if (!aim) continue;
    const covered = getCoveredTiles(aim);
    if (covered.has(player.r * MAP_W + player.c)) {
      return { skill, aim, covered };
    }
  }
  return null;
}

/** 决策：这一回合往哪走。返回路径（不含起点）与意图文本 */
export function planEnemyMove(enemy) {
  const player = state.player;
  const sees = isUnitInVision(enemy, player);
  if (sees) {
    enemy.alerted = true;
    enemy.lastKnown = { r: player.r, c: player.c };
  }

  // 能打就先打；打不到则靠近到能打的位置
  const attack = sees ? pickEnemyAttack(enemy) : null;
  if (attack) {
    return { path: [], intent: 'fire' };
  }

  let goal = null;
  if (sees) goal = { r: player.r, c: player.c };
  else if (enemy.alerted && enemy.lastKnown) goal = enemy.lastKnown;
  else if (enemy.role === 'guard' && enemy.anchor) {
    // 守卫机守隔间：没警觉就回锚点，不追出房间。
    if (tileDistance(enemy, enemy.anchor) > 0) goal = enemy.anchor;
    else return { path: [], intent: 'guard' };
  } else goal = enemy.patrol[enemy.patrolIdx] || null;

  if (!goal) return { path: [], intent: 'idle' };

  if (tileDistance(enemy, goal) === 0) {
    if (enemy.alerted) {
      enemy.lastKnown = null;
      enemy.alerted = false;
    }
    if (enemy.patrol.length) enemy.patrolIdx = (enemy.patrolIdx + 1) % enemy.patrol.length;
    return { path: [], intent: 'scan' };
  }

  const path = findPath(enemy, goal);
  const maxSteps = getMovement(enemy);
  const steps = path.slice(0, maxSteps);

  // 不踩玩家/友军；若最后一步是玩家所在格，停在它前面
  const walk = [];
  for (const step of steps) {
    if (!isTileFree(step.r, step.c, enemy)) break;
    walk.push(step);
  }
  return { path: walk, intent: sees ? 'hunt' : (enemy.alerted ? 'search' : 'patrol') };
}
