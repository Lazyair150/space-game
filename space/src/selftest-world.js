/* ==========================================================================
   世界与内容自测：技能库、地砖、地图生成、图鉴、视线与瞄准
   ========================================================================== */

import { MAP_W, MAP_H, MAX_RESOURCE, MAX_STABILITY, MELEE } from './config.js';
import { state } from './state.js';
import { PLAYER_SKILLS, ENEMY_ABILITIES, getSkillById, normalizeLoadout, DEFAULT_LOADOUT } from './skills.js';
import { TERRAIN, getResourceRegen, isBlockingTile } from './terrain.js';
import { generateMap } from './terrain/generate.js';
import { hasLineOfSight, updatePlayerVisibility } from './vision.js';
import { getCoveredTiles, computeAim, tileCenter } from './geometry.js';
import { getMovement, makePlayer, makeEnemy, startPlayerTurn } from './battle.js';
import { estimateDamage, previewTargets, checkGameOver } from './combat.js';
import { executeSkill, meleeTargets, guardPlayer } from './actions.js';
import { computeIntents, clearIntents } from './intent.js';
import { CODEX, CODEX_CATEGORIES, CODEX_TILE_IDS, CODEX_ENEMY_IDS, MISSION } from './codex.js';
import { blankMap } from './selftest-harness.js';

export const cases = [
  {
    name: '技能库：玩家 8 个、id 唯一、费用 0–4、元素合法',
    run(assert) {

    assert(PLAYER_SKILLS.length === 8, `期望 8 个，实际 ${PLAYER_SKILLS.length}`);
    const ids = new Set(PLAYER_SKILLS.map((s) => s.id));
    assert(ids.size === 8, 'id 有重复');
    for (const s of PLAYER_SKILLS) {
      assert(s.cost >= 0 && s.cost <= 4, `${s.name} 费用越界`);
      assert(s.element === 'charge' || s.element === 'heat', `${s.name} 元素非法`);
      assert(s.shape === 'beam' || s.shape === 'circle', `${s.name} 形状非法`);
    }
    return '8 / 0–4';
  
    }
  },
  {
    name: '默认构筑 4 个且全部存在',
    run(assert) {

    assert(DEFAULT_LOADOUT.length === 4, '默认构筑不是 4');
    for (const id of DEFAULT_LOADOUT) assert(!!getSkillById(id), `缺少 ${id}`);
    const norm = normalizeLoadout(['arc', 'arc', 'flame']);
    assert(norm.length === 4, 'normalizeLoadout 没有补齐');
    assert(new Set(norm).size === 4, 'normalizeLoadout 有重复');
    return norm.join(',');
  
    }
  },
  {
    name: '敌方技能池存在且费用合法',
    run(assert) {

    for (const [id, s] of Object.entries(ENEMY_ABILITIES)) {
      assert(s.cost >= 1, `${id} 费用异常`);
      assert(s.element === 'charge' || s.element === 'heat', `${id} 元素异常`);
    }
    return Object.keys(ENEMY_ABILITIES).join(',');
  
    }
  },
  {
    name: '地砖恢复：格栅偏电荷 / 熔痕偏热量 / 冷却液降温',
    run(assert) {

    assert(getResourceRegen(TERRAIN.GRATE, 'charge') === 2, '格栅电荷应为 2');
    assert(getResourceRegen(TERRAIN.GRATE, 'heat') === 0, '格栅热量应为 0');
    assert(getResourceRegen(TERRAIN.SCORCHED, 'heat') === 2, '熔痕热量应为 2');
    assert(getResourceRegen(TERRAIN.SCORCHED, 'charge') === 0, '熔痕电荷应为 0');
    assert(getResourceRegen(TERRAIN.COOLANT, 'heat') === -1, '冷却液应降温');
    assert(getResourceRegen(TERRAIN.DECK, 'charge') === 1, '甲板电荷应为 1');
    return '2/0 · 0/2 · 1/−1';
  
    }
  },
  {
    name: '生成地图：蜿蜒主脊、语义地砖齐全、三种布局、敌人角色',
    run(assert) {

    const layouts = new Set();
    const key = (r, c) => r * MAP_W + c;
    let minTurns = 99;
    for (let seed = 1; seed <= 100; seed++) {
      const map = generateMap(seed);
      const spawns = map.spawns;
      assert(spawns && spawns.layout, `种子 ${seed} 缺少布局元数据`);
      layouts.add(spawns.layout);

      const m = spawns.metrics || {};
      assert(m.turns >= 3, `种子 ${seed} 蜿蜒度不足：转向 ${m.turns}`);
      minTurns = Math.min(minTurns, m.turns);
      assert(m.grate >= 4 && m.grate <= 9, `种子 ${seed} 格栅数量 ${m.grate}`);
      assert(m.coolant >= 2 && m.coolant <= 6, `种子 ${seed} 冷却液数量 ${m.coolant}`);
      assert(m.scorched >= 3 && m.scorched <= 8, `种子 ${seed} 熔痕数量 ${m.scorched}`);
      assert(m.crates >= 3 && m.crates <= 9, `种子 ${seed} 货箱数量 ${m.crates}`);

      for (let c = 0; c < MAP_W; c++) {
        assert(map[0][c].type === TERRAIN.WALL, '上边界不是舱壁');
        assert(map[MAP_H - 1][c].type === TERRAIN.WALL, '下边界不是舱壁');
      }
      for (let r = 0; r < MAP_H; r++) {
        assert(map[r][0].type === TERRAIN.WALL, '左边界不是舱壁');
        assert(map[r][MAP_W - 1].type === TERRAIN.WALL, '右边界不是舱壁');
      }

      const p = spawns.player;
      assert(!isBlockingTile(map[p.r][p.c].type), `种子 ${seed} 玩家出生点不可站`);
      assert(spawns.enemies.length === 3, `种子 ${seed} 敌人数量异常`);
      assert(spawns.enemies.filter((e) => e.role === 'patrol').length === 2, `种子 ${seed} 巡逻机数量异常`);
      assert(spawns.enemies.filter((e) => e.role === 'guard').length === 1, `种子 ${seed} 守卫机数量异常`);

      const seen = new Set([key(p.r, p.c)]);
      const queue = [p];
      const dirs = [[1, 0], [-1, 0], [0, 1], [0, -1]];
      while (queue.length) {
        const cur = queue.shift();
        for (const [dr, dc] of dirs) {
          const nr = cur.r + dr, nc = cur.c + dc;
          if (nr < 0 || nc < 0 || nr >= MAP_H || nc >= MAP_W) continue;
          if (isBlockingTile(map[nr][nc].type)) continue;
          const k = key(nr, nc);
          if (seen.has(k)) continue;
          seen.add(k);
          queue.push({ r: nr, c: nc });
        }
      }
      for (const e of spawns.enemies) {
        assert(!isBlockingTile(map[e.r][e.c].type), `种子 ${seed} 敌人站在障碍上`);
        assert(seen.has(key(e.r, e.c)), `种子 ${seed} 敌人锚点 (${e.r},${e.c}) 不可达`);
        assert(e.anchor && !isBlockingTile(map[e.anchor.r][e.anchor.c].type), `种子 ${seed} 敌人回位点非法`);
      }
      for (const s of spawns.stations) {
        assert(seen.has(key(s.r, s.c)), `种子 ${seed} 资源站 (${s.r},${s.c}) 不可达`);
      }
    }
    assert(layouts.size === 3, `布局种类为 ${[...layouts].join('/')}，应为 3`);
    return `${[...layouts].join(' / ')} · 最少转向 ${minTurns}`;
  
    }
  },
  {
    name: '图鉴：≥18 条、id 唯一、七类齐全、地砖与敌人全覆盖',
    run(assert) {

    assert(CODEX.length >= 18, `图鉴只有 ${CODEX.length} 条`);
    const ids = new Set(CODEX.map((e) => e.id));
    assert(ids.size === CODEX.length, '图鉴 id 有重复');
    for (const cat of CODEX_CATEGORIES) {
      assert(CODEX.some((e) => e.category === cat), `缺少分类 ${cat}`);
    }
    for (const [tile, id] of Object.entries(CODEX_TILE_IDS)) {
      assert(ids.has(id), `地砖 ${tile} 缺少图鉴条目 ${id}`);
    }
    for (const [kind, id] of Object.entries(CODEX_ENEMY_IDS)) {
      assert(ids.has(id), `敌人 ${kind} 缺少图鉴条目 ${id}`);
    }
    for (const e of CODEX) {
      for (const field of ['name', 'tagline', 'body', 'why', 'tactic', 'tell']) {
        assert(typeof e[field] === 'string' && e[field].length > 0, `${e.id} 缺字段 ${field}`);
      }
    }
    assert(MISSION.lines.length === 3, '任务简报应为 3 行');
    return `${CODEX.length} 条 / ${CODEX_CATEGORIES.length} 类`;
  
    }
  },
  {
    name: '视线：货箱与舱壁阻挡',
    run(assert) {

    const map = blankMap();
    map[5][6].type = TERRAIN.CRATE;
    map[8][8].type = TERRAIN.WALL;
    const old = state.map;
    state.map = map;
    try {
      assert(hasLineOfSight(5, 5, 7, 5) === false, '货箱后仍可见');
      assert(hasLineOfSight(4, 6, 8, 6) === true, '无遮挡视线被误判');
      assert(hasLineOfSight(7, 8, 9, 8) === false, '舱壁后仍可见');
    } finally {
      state.map = old;
    }
    return 'crate/wall 阻挡';
  
    }
  },
  {
    name: '瞄准：圆形夹到射程、射线遇货箱截断',
    run(assert) {

    const map = blankMap();
    map[5][8].type = TERRAIN.CRATE;
    const old = state.map;
    state.map = map;
    try {
      const caster = { r: 5, c: 5 };
      const circle = getSkillById('storm');
      const aim = computeAim(caster, circle, tileCenter(5, 15));
      const dx = aim.cx - tileCenter(5, 5).x;
      const dist = Math.hypot(dx, aim.cy - tileCenter(5, 5).y) / 48;
      assert(dist <= circle.range + 0.01, `圆形瞄准未被夹住：${dist}`);
      assert(dist > circle.range - 0.02, `圆形瞄准夹得太近：${dist}`);

      const beamSkill = getSkillById('arc');
      const baim = computeAim(caster, beamSkill, tileCenter(5, 13));
      const lenTiles = (baim.b.x - baim.a.x) / 48;
      assert(lenTiles < 6, `射线未被货箱截断：${lenTiles}`);
      assert(lenTiles > 2, `射线过短：${lenTiles}`);
    } finally {
      state.map = old;
    }
    return 'ok';
  
    }
  },
  {
    name: '覆盖地砖：圆形包含中心格，射线按格覆盖',
    run(assert) {

    const map = blankMap();
    const old = state.map;
    state.map = map;
    try {
      const caster = { r: 5, c: 5 };
      const skill = getSkillById('storm');
      const aim = computeAim(caster, skill, tileCenter(5, 9));
      const set = getCoveredTiles(aim);
      assert(set.has(5 * MAP_W + 9), '圆形覆盖缺少中心格');
      const beam = getSkillById('arc');
      const baim = computeAim(caster, beam, tileCenter(5, 10));
      const bset = getCoveredTiles(baim);
      assert(bset.size > 3, `射线覆盖过少：${bset.size}`);
    } finally {
      state.map = old;
    }
    return 'ok';
  
    }
  },
];
