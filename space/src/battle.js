/* ==========================================================================
   回合与单位：开局的单位构造、回合计时、资源回复、胜负收口
   —— 行动结算在 actions.js，伤害原语在 combat.js。
   ========================================================================== */

import { MAX_RESOURCE, MAX_STABILITY } from './config.js';
import { state } from './state.js';
import { getResourceRegen } from './terrain.js';
import { generateMap } from './terrain/generate.js';
import {
  updatePlayerVisibility, syncEnemyGhosts, tickEnemyGhosts
} from './vision.js';
import { getReachableTiles } from './pathfinding.js';
import { resolveSkills, ENEMY_ABILITIES } from './skills.js';
import { applyDamage, checkGameOver, pushLog } from './combat.js';

export function makePlayer(loadoutIds, spawn = { r: 7, c: 2 }) {
  return {
    kind: 'player',
    name: '母舰「曙光」',
    mode: 'ship',
    r: spawn.r, c: spawn.c,
    hp: 150, maxHp: 150,
    stab: MAX_STABILITY, maxStab: MAX_STABILITY,
    energy: { charge: 2, heat: 2 },
    mov: 4,
    vision: 7,
    stunned: false,
    guarding: false,
    alive: true,
    loadout: resolveSkills(loadoutIds)
  };
}

/**
 * @typedef {Object} EnemySpawn
 * @property {'drone'|'elite'} kind
 * @property {number} r
 * @property {number} c
 * @property {'patrol'|'guard'} role
 * @property {{r:number,c:number}[]} patrol
 * @property {{r:number,c:number}} anchor
 */

export function makeEnemy(kind, r, c, patrol, opts = {}) {
  if (kind === 'elite') {
    return {
      kind, name: '守卫机', r, c,
      hp: 95, maxHp: 95,
      stab: MAX_STABILITY, maxStab: MAX_STABILITY,
      energy: { charge: 1, heat: 1 },
      mov: 2, vision: 5,
      skills: ['missile', 'plasma'],
      patrol: patrol || [],
      patrolIdx: 0,
      role: opts.role || 'guard',
      anchor: opts.anchor || { r, c },
      alerted: false,
      lastKnown: null,
      ghostTimer: 0,
      stunned: false,
      alive: true,
      id: `elite-${r}-${c}`
    };
  }
  return {
    kind: 'drone', name: '巡逻机', r, c,
    hp: 60, maxHp: 60,
    stab: MAX_STABILITY, maxStab: MAX_STABILITY,
    energy: { charge: 1, heat: 1 },
    mov: 3, vision: 6,
    skills: ['laser'],
    patrol: patrol || [],
    patrolIdx: 0,
    role: opts.role || 'patrol',
    anchor: opts.anchor || { r, c },
    alerted: false,
    lastKnown: null,
    ghostTimer: 0,
    stunned: false,
    alive: true,
    id: `drone-${r}-${c}`
  };
}

export function enemySkill(enemy) {
  return enemy.skills
    .map((id) => ENEMY_ABILITIES[id])
    .find((s) => s && (enemy.energy[s.element] || 0) >= s.cost) || null;
}

/**
 * 地图生成器的输出契约（terrain/generate.js 产出，resetGame 消费）。
 * @typedef {Object} MapSpawns
 * @property {string} layout 蓝图名（日志用）
 * @property {{r:number,c:number}} player
 * @property {{r:number,c:number,type:string}[]} stations 资源站
 * @property {EnemySpawn[]} enemies
 * @property {{r:number,c:number}} reactor 反应堆锚点
 * @property {{r:number,c:number,size:number}[]} branchRooms
 * @property {{turns:number,grate:number,coolant:number,scorched:number,crates:number,openTiles:number,branchRooms:number}} metrics
 */

/** @param {number} seed */
export function resetGame(seed) {
  state.map = generateMap(seed);
  state.stats = { shots: 0, hits: 0, emptyShots: 0, damageDealt: 0, damageTaken: 0, kills: 0, guards: 0, overheat: 0 };
  const spawns = state.map.spawns;
  state.player = makePlayer(state.playerSkillIds, spawns.player);
  state.mode = 'ship';

  state.enemies = spawns.enemies.map((e) =>
    makeEnemy(e.kind, e.r, e.c, e.patrol, { role: e.role, anchor: e.anchor })
  );

  state.turn = 0;
  state.hasMoved = false;
  state.hasActed = false;
  state.hasModeSwitched = false;
  state.selectedSkill = null;
  state.aim = null;
  state.coveredTiles = new Map();
  state.reachable = [];
  state.intents = [];
  state.fx = [];
  state.log = [];
  state.result = null;
  state.loadoutOpen = false;
  state.codexOpen = false;
  state.explored = [];
  state.visible = [];
  state.phase = 'MOVE_PHASE';

  state.player.energy.charge = 2;
  state.player.energy.heat = 2;

  updatePlayerVisibility();
  syncEnemyGhosts();
  pushLog(`新对局开始（布局「${spawns.layout}」· 种子 ${seed == null ? '随机' : seed}）。`, 'system');
  startPlayerTurn();
}

/** 受维稳影响后的移动力：2 格时 -1，1 格时无法移动 */
export function getMovement(unit) {
  if (!unit) return 0;
  let base = unit.mode === 'mecha' ? 3 : (unit.kind === 'player' ? 4 : unit.mov);
  if (unit.stab <= 1) base = 0;
  else if (unit.stab === 2) base -= 1;
  return Math.max(0, base);
}

export function regenUnit(unit, tileType) {
  const parts = [];
  for (const key of ['charge', 'heat']) {
    const delta = getResourceRegen(tileType, key);
    if (!delta) continue;
    const before = unit.energy[key];
    unit.energy[key] = Math.min(MAX_RESOURCE, Math.max(0, before + delta));
    if (unit.kind === 'player' && unit.energy[key] !== before) {
      const icon = key === 'charge' ? '⚡' : '🔥';
      parts.push(`${icon}${delta > 0 ? '+' : ''}${delta}`);
    }
  }
  if (parts.length) {
    pushLog(`母舰站在「${tileName(tileType)}」上：${parts.join('、')}。`, 'system');
  }
}

function tileName(type) {
  return { deck: '甲板', grate: '格栅', coolant: '冷却液', scorched: '熔痕', crate: '货箱', wall: '舱壁' }[type] || '甲板';
}

export function beginUnitTurn(unit) {
  const tile = state.map[unit.r][unit.c];
  if (unit.kind === 'player') {
    regenUnit(unit, tile.type);
  } else {
    for (const key of ['charge', 'heat']) {
      const delta = getResourceRegen(tile.type, key);
      unit.energy[key] = Math.min(MAX_RESOURCE, Math.max(0, unit.energy[key] + delta));
    }
  }
}

export function startPlayerTurn() {
  state.turn++;
  state.phase = 'MOVE_PHASE';
  state.selectedSkill = null;
  state.aim = null;
  state.coveredTiles = new Map();
  state.hasMoved = false;
  state.hasActed = false;
  state.hasModeSwitched = false;
  state.player.guarding = false;

  beginUnitTurn(state.player);
  updatePlayerVisibility();
  tickEnemyGhosts();
  syncEnemyGhosts();

  if (state.player.stunned) {
    state.player.stunned = false;
    state.player.stab = 1;
    state.hasMoved = true;
    state.hasActed = true;
    pushLog('维稳崩溃：母舰本回合停机，跳过行动。', 'warn');
    state.skipPlayerTurn = true;
  } else {
    state.skipPlayerTurn = false;
    pushLog(`第 ${state.turn} 回合：母舰行动。`, 'system');
  }

  // 热量满格 = 散热器过载：热量不是「另一种蓝条」，满格会烧船体
  if (state.player.energy.heat >= MAX_RESOURCE) {
    state.stats.overheat += 1;
    const dmg = applyDamage(state.player, 6, { color: '#fb923c', ignoreArmor: true });
    pushLog(`散热器过载：热量满格，船体 −${dmg} HP。`, 'warn');
  }

  state.reachable = getReachableTiles(state.player);
  state.uiDirty = true;
  checkGameOver();
}

export function finishEnemyPhase() {
  if (checkGameOver()) return;
  startPlayerTurn();
}

export function getReachableFor(unit) {
  return getReachableTiles(unit);
}

/** 供 UI 使用：玩家当前所在格的恢复提示 */
export function playerTileNote() {
  if (!state.player) return '';
  const tile = state.map[state.player.r][state.player.c];
  return tileName(tile.type);
}
