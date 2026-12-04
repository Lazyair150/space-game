/* PokeTactics bundle —— 由 build.mjs 从 24 个 ES Module 生成，请勿手改。
   修改源码后运行：node build.mjs（或 npm run build） */
(function () {
  'use strict';
  const __defs = {};
  const __cache = {};
  function __req(id) {
    if (Object.prototype.hasOwnProperty.call(__cache, id)) return __cache[id];
    const def = __defs[id];
    if (!def) throw new Error('[bundle] 缺少模块：' + id);
    const mod = def();
    __cache[id] = mod;
    return mod;
  }

__defs["src/state.js"] = function () {
  /* ==========================================================================
     单一状态树：所有系统读写同一份 state，渲染只读、规则只写。
     ========================================================================== */
  
  const state = {
    turn: 0,
    phase: 'MOVE_PHASE',        // MOVE_PHASE | SKILL_PHASE | ENEMY_TURN | GAME_OVER
    mode: 'ship',               // ship 母舰 | mecha 机甲
    hasMoved: false,
    hasActed: false,
    hasModeSwitched: false,
  
    map: [],
    player: null,
    enemies: [],
    objectives: [],
    playerSkillIds: [],
  
    selectedSkill: null,
    aim: null,
    coveredTiles: new Map(),
    applicationSkillPreview: null,
    reachable: [],
    plannedPath: [],
    intents: [],
  
    mouseWorld: { x: 0, y: 0 },
    hoverTile: null,
  
    explored: [],
    visible: [],
  
    fx: [],
    log: [],
    result: null,
    uiDirty: true,
    loadoutOpen: false,
    codexOpen: false,
  
    // 本局复盘：结算时给玩家「这一局你是怎么打的」
    stats: { shots: 0, hits: 0, emptyShots: 0, damageDealt: 0, damageTaken: 0, kills: 0, guards: 0, overheat: 0 }
  };
  
  /** 摄像机（世界像素坐标） */
  const camera = { x: 0, y: 0, zoom: 0.85 };
  
  /** 画布尺寸（CSS 像素） */
  const view = { w: 0, h: 0, dpr: 1 };
  
  return { state, camera, view };
};

__defs["src/config.js"] = function () {
  /* ==========================================================================
     SPACE // TACTICS —— 全局常量
     地砖是一切的空间单位：移动、技能覆盖、视线、资源回复都落在 20×14 的格子上。
     ========================================================================== */
  
  const MAP_W = 20;
  const MAP_H = 14;
  const TILE = 48;
  const WORLD_W = MAP_W * TILE;
  const WORLD_H = MAP_H * TILE;
  
  /** 母舰/机甲视野半径（格） */
  const VISION_RADIUS = 7;
  
  /** 电荷 / 热量 的上限 */
  const MAX_RESOURCE = 5;
  
  /** 敌人离开视野后，残影保留的回合数 */
  const GHOST_TURNS = 3;
  
  /** 每方从技能库中带走的技能数 */
  const SKILL_PICK_COUNT = 4;
  
  /** 维稳值上限 */
  const MAX_STABILITY = 3;
  
  /** 机甲近战：相邻一格、30 伤害、维稳 -1 */
  const MELEE = {
    id: 'blade',
    name: '激光刀',
    element: 'charge',
    cost: 0,
    range: 1.25,
    power: 30,
    stabLoss: 1,
    desc: '贴身斩击，相邻一格，造成 30 伤害并削减 1 点维稳。'
  };
  
  return { MAP_W, MAP_H, TILE, WORLD_W, WORLD_H, VISION_RADIUS, MAX_RESOURCE, GHOST_TURNS, SKILL_PICK_COUNT, MAX_STABILITY, MELEE };
};

__defs["src/terrain.js"] = function () {
  /* ==========================================================================
     地砖与地图生成：蜿蜒主脊 + 房间 + 支路 + 语义摆放。
     设计出处：docs/LEVELS.md；世界观出处：docs/WORLD.md。
     生成后必须通过 BFS 连通与数量校验，否则重掷（docs/METHOD.md 验收矩阵）。
     ========================================================================== */
  
  const TERRAIN = {
    DECK: 'deck',
    GRATE: 'grate',
    COOLANT: 'coolant',
    SCORCHED: 'scorched',
    CRATE: 'crate',
    WALL: 'wall'
  };
  
  const TERRAIN_META = {
    deck: {
      name: '甲板',
      fill: '#111c2b',
      line: '#1e3346',
      desc: '标准舰体甲板。每回合回复 1 电荷、1 热量。'
    },
    grate: {
      name: '格栅',
      fill: '#0d1622',
      line: '#2a4a5e',
      desc: '反应堆散热格栅。每回合 +2 电荷，不产生热量。'
    },
    coolant: {
      name: '冷却液',
      fill: '#062b3a',
      line: '#0e7490',
      desc: '泄漏的冷却液。+1 电荷，并带走 1 点热量。电系技能打中会连锁导电。'
    },
    scorched: {
      name: '熔痕',
      fill: '#2a1408',
      line: '#7c2d12',
      desc: '烧穿的甲板。每回合 +2 热量；火焰技能会继续制造熔痕。'
    },
    crate: {
      name: '货箱',
      fill: '#3a2f1f',
      line: '#a16207',
      desc: '磁锁货箱。阻挡移动与视线，光束会被挡下；被击退撞上会额外受伤。'
    },
    wall: {
      name: '舱壁',
      fill: '#1b2434',
      line: '#475569',
      desc: '舱壁。阻挡移动与视线。'
    }
  };
  
  /** 阻挡移动与视线的地砖 */
  function isBlockingTile(type) {
    return type === TERRAIN.CRATE || type === TERRAIN.WALL;
  }
  
  /** 只有格栅/熔痕这类特殊地表会改变资源回复 */
  function getResourceRegen(tileType, resource) {
    if (tileType === TERRAIN.DECK) return 1;
    if (tileType === TERRAIN.GRATE) return resource === 'charge' ? 2 : 0;
    if (tileType === TERRAIN.COOLANT) return resource === 'charge' ? 1 : -1;
    if (tileType === TERRAIN.SCORCHED) return resource === 'heat' ? 2 : 0;
    return 0;
  }
  
  function getRegenNote(tileType) {
    if (tileType === TERRAIN.GRATE) return '格栅：+2 电荷';
    if (tileType === TERRAIN.COOLANT) return '冷却液：+1 电荷 −1 热量';
    if (tileType === TERRAIN.SCORCHED) return '熔痕：+2 热量';
    if (tileType === TERRAIN.CRATE) return '货箱：阻挡';
    if (tileType === TERRAIN.WALL) return '舱壁：阻挡';
    return '甲板：+1 电荷 +1 热量';
  }
  
  function tileName(type) {
    return (TERRAIN_META[type] && TERRAIN_META[type].name) || '甲板';
  }
  
  return { isBlockingTile, getResourceRegen, getRegenNote, tileName, TERRAIN, TERRAIN_META };
};

__defs["src/pathfinding.js"] = function () {
  /* ==========================================================================
     寻路：4 向 BFS；货箱 / 舱壁阻挡，其他单位阻挡。
     ========================================================================== */
  
  const { MAP_W, MAP_H } = __req("src/config.js");
  const { state } = __req("src/state.js");
  const { isBlockingTile } = __req("src/terrain.js");
  
  const DIRS = [[-1, 0], [1, 0], [0, -1], [0, 1]];
  
  function isWalkable(r, c) {
    if (r < 0 || r >= MAP_H || c < 0 || c >= MAP_W) return false;
    return !isBlockingTile(state.map[r][c].type);
  }
  
  function isOccupied(r, c, self) {
    const p = state.player;
    if (p && p !== self && p.r === r && p.c === c) return true;
    for (const e of state.enemies) {
      if (e === self || e.alive === false) continue;
      if (e.r === r && e.c === c) return true;
    }
    return false;
  }
  
  /** 可到达的格子（含起点），按移动力上限的曼哈顿步数扩展 */
  function getReachableTiles(unit) {
    if (!unit) return [];
    const seen = new Set([`${unit.r},${unit.c}`]);
    const out = [{ r: unit.r, c: unit.c }];
    const q = [{ r: unit.r, c: unit.c, d: 0 }];
    let head = 0;
    const maxSteps = Math.max(0, Math.floor(unit.mov));
  
    while (head < q.length) {
      const cur = q[head++];
      if (cur.d >= maxSteps) continue;
      for (const [dr, dc] of DIRS) {
        const nr = cur.r + dr, nc = cur.c + dc;
        if (!isWalkable(nr, nc)) continue;
        if (isOccupied(nr, nc, unit)) continue;
        const key = `${nr},${nc}`;
        if (seen.has(key)) continue;
        seen.add(key);
        out.push({ r: nr, c: nc });
        q.push({ r: nr, c: nc, d: cur.d + 1 });
      }
    }
    return out;
  }
  
  /** 路径（不含起点），不可达返回 [] */
  function findPath(start, goal) {
    if (!start || !goal) return [];
    if (start.r === goal.r && start.c === goal.c) return [];
    if (!isWalkable(goal.r, goal.c)) return [];
  
    const startKey = `${start.r},${start.c}`;
    const prev = new Map([[startKey, null]]);
    const q = [{ r: start.r, c: start.c }];
    let head = 0;
    const goalKey = `${goal.r},${goal.c}`;
  
    while (head < q.length) {
      const cur = q[head++];
      if (`${cur.r},${cur.c}` === goalKey) break;
      for (const [dr, dc] of DIRS) {
        const nr = cur.r + dr, nc = cur.c + dc;
        if (nr < 0 || nr >= MAP_H || nc < 0 || nc >= MAP_W) continue;
        if (!isWalkable(nr, nc)) continue;
        const key = `${nr},${nc}`;
        if (prev.has(key)) continue;
        prev.set(key, cur);
        q.push({ r: nr, c: nc });
      }
    }
  
    if (!prev.has(goalKey)) return [];
    const path = [];
    let cur = { r: goal.r, c: goal.c };
    while (cur && `${cur.r},${cur.c}` !== startKey) {
      path.push(cur);
      cur = prev.get(`${cur.r},${cur.c}`);
    }
    return path.reverse();
  }
  
  function isTileFree(r, c, self) {
    return isWalkable(r, c) && !isOccupied(r, c, self);
  }
  
  /** 距离（切比雪夫，八方向步数） */
  function tileDistance(a, b) {
    return Math.max(Math.abs(a.r - b.r), Math.abs(a.c - b.c));
  }
  
  return { isWalkable, getReachableTiles, findPath, isTileFree, tileDistance };
};

__defs["src/combat.js"] = function () {
  /* ==========================================================================
     战斗原语：伤害、命中集合、日志、回合结束、胜负
     —— 不含“怎么打”的决策，只提供可复用的结算积木。
     ========================================================================== */
  
  const { MAP_W } = __req("src/config.js");
  const { state } = __req("src/state.js");
  const { TERRAIN } = __req("src/terrain.js");
  const { isTileFree, tileDistance } = __req("src/pathfinding.js");
  
  const ELEMENT_COLOR = { charge: '#38bdf8', heat: '#fb923c' };
  
  function elemColor(element) {
    return ELEMENT_COLOR[element] || '#94a3b8';
  }
  
  function pushLog(text, tone = 'system') {
    state.log.push({ text, tone, turn: state.turn });
    if (state.log.length > 60) state.log.shift();
    state.uiDirty = true;
  }
  
  /** 结束玩家回合：清掉瞄准态、进入敌方阶段 */
  function endPlayerTurn() {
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
  function targetsInCoverage(coveredTiles, caster) {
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
  function alarmNearby(radius = 9) {
    const p = state.player;
    for (const e of state.enemies) {
      if (e.alive === false) continue;
      if (tileDistance(e, p) <= radius) {
        e.alerted = true;
        e.lastKnown = { r: p.r, c: p.c };
      }
    }
  }
  
  function damageMultiplier(skill, target) {
    if (!skill) return 1;
    if (skill.bonusVs && state.map[target.r][target.c].type === skill.bonusVs) {
      return skill.bonusMul || 1.5;
    }
    return 1;
  }
  
  /** 给界面用的伤害预估：与 damageUnit 的取整顺序保持一致 */
  function estimateDamage(caster, skill, target) {
    if (!caster || !skill || !target) return 0;
    const power = Math.round(skill.power * damageMultiplier(skill, target));
    const attackerPenalty = caster.stab === 2 ? 0.7 : 1;
    const armor = target.mode === 'mecha' ? 0.8 : 1;
    const guard = target.guarding ? 0.7 : 1;
    return Math.max(1, Math.round(power * attackerPenalty * armor * guard));
  }
  
  /** 预览与结算同源：覆盖格里的敌人 → 预计伤害 / 是否击杀（ui 与 render 共用） */
  function previewTargets(caster, skill, coveredTiles) {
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
  
  function applyDamage(target, amount, opts = {}) {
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
  
  function damageUnit(caster, target, skill) {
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
  
  function knockback(caster, target, tiles) {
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
  
  function scorchTiles(coveredTiles) {
    for (const { r, c } of coveredTiles.values()) {
      const t = state.map[r][c].type;
      if (t === TERRAIN.DECK || t === TERRAIN.GRATE || t === TERRAIN.COOLANT) {
        state.map[r][c].type = TERRAIN.SCORCHED;
      }
    }
  }
  
  function checkGameOver() {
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
  
  return { elemColor, pushLog, endPlayerTurn, targetsInCoverage, alarmNearby, damageMultiplier, estimateDamage, previewTargets, applyDamage, damageUnit, knockback, scorchTiles, checkGameOver };
};

__defs["src/util.js"] = function () {
  /* ==========================================================================
     通用小工具
     ========================================================================== */
  
  function clamp(v, lo, hi) {
    return v < lo ? lo : (v > hi ? hi : v);
  }
  
  /** 可复现随机数发生器（地图生成用） */
  function mulberry32(a) {
    return function () {
      a |= 0;
      a = (a + 0x6D2B79F5) | 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }
  
  /** Fisher–Yates；返回新数组，不修改入参 */
  function shuffled(arr, rand = Math.random) {
    const out = arr.slice();
    for (let i = out.length - 1; i > 0; i--) {
      const j = Math.floor(rand() * (i + 1));
      [out[i], out[j]] = [out[j], out[i]];
    }
    return out;
  }
  
  return { clamp, mulberry32, shuffled };
};

__defs["src/camera.js"] = function () {
  /* ==========================================================================
     摄像机：平移 / 滚轮缩放 / 适合窗口
     ========================================================================== */
  
  const { TILE, WORLD_W, WORLD_H } = __req("src/config.js");
  const { camera, state, view } = __req("src/state.js");
  const { clamp } = __req("src/util.js");
  
  const MIN_ZOOM = 0.6;
  const MAX_ZOOM = 1.8;
  
  function clampCamera() {
    const vw = view.w / camera.zoom;
    const vh = view.h / camera.zoom;
    camera.x = vw >= WORLD_W ? (WORLD_W - vw) / 2 : clamp(camera.x, 0, WORLD_W - vw);
    camera.y = vh >= WORLD_H ? (WORLD_H - vh) / 2 : clamp(camera.y, 0, WORLD_H - vh);
  }
  
  function centerCameraOn(r, c) {
    camera.x = (c + 0.5) * TILE - view.w / (2 * camera.zoom);
    camera.y = (r + 0.5) * TILE - view.h / (2 * camera.zoom);
    clampCamera();
  }
  
  function fitCamera(showAll = false) {
    const pad = showAll ? 24 : Math.min(WORLD_W, WORLD_H) * 0.06;
    const zx = (view.w - pad * 2) / WORLD_W;
    const zy = (view.h - pad * 2) / WORLD_H;
    camera.zoom = clamp(Math.min(zx, zy), MIN_ZOOM, MAX_ZOOM);
    if (showAll || !state.player) {
      camera.x = 0;
      camera.y = 0;
    } else {
      centerCameraOn(state.player.r, state.player.c);
    }
    clampCamera();
  }
  
  function screenToWorld(sx, sy) {
    return { x: camera.x + sx / camera.zoom, y: camera.y + sy / camera.zoom };
  }
  
  function worldToScreen(wx, wy) {
    return { x: (wx - camera.x) * camera.zoom, y: (wy - camera.y) * camera.zoom };
  }
  
  function worldToTile(wx, wy) {
    return { r: Math.floor(wy / TILE), c: Math.floor(wx / TILE) };
  }
  
  function setZoom(newZoom, anchorScreen) {
    const before = screenToWorld(anchorScreen.x, anchorScreen.y);
    camera.zoom = clamp(newZoom, MIN_ZOOM, MAX_ZOOM);
    const after = screenToWorld(anchorScreen.x, anchorScreen.y);
    camera.x += before.x - after.x;
    camera.y += before.y - after.y;
    clampCamera();
  }
  
  function panByScreen(dx, dy) {
    camera.x -= dx / camera.zoom;
    camera.y -= dy / camera.zoom;
    clampCamera();
  }
  
  return { centerCameraOn, fitCamera, screenToWorld, worldToScreen, worldToTile, setZoom, panByScreen };
};

__defs["src/geometry.js"] = function () {
  /* ==========================================================================
     几何：瞄准形状是预览与结算的唯一来源
     ========================================================================== */
  
  const { TILE, MAP_W, MAP_H } = __req("src/config.js");
  const { state } = __req("src/state.js");
  const { isBlockingTile } = __req("src/terrain.js");
  const { clamp } = __req("src/util.js");
  
  /** 圆与轴对齐矩形是否相交（圆心到矩形最近点距离 <= r） */
  function circleRectOverlap(cx, cy, r, rx, ry, rw, rh) {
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
  function capsuleRectOverlap(a, b, radius, rx, ry, rw, rh) {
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
  
  function tileCenter(r, c) {
    return { x: c * TILE + TILE / 2, y: r * TILE + TILE / 2 };
  }
  
  /** 射线遇到货箱/舱壁时停止 */
  function findBlockedDistance(origin, ux, uy, maxLen) {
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
  function computeAim(caster, skill, targetWorld) {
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
  function getCoveredTiles(shape) {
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
  
  function refreshAim() {
    if (state.phase !== 'SKILL_PHASE' || !state.selectedSkill) {
      state.aim = null;
      state.coveredTiles = new Map();
      return;
    }
    state.aim = computeAim(state.player, state.selectedSkill, state.mouseWorld);
    state.coveredTiles = getCoveredTiles(state.aim);
  }
  
  return { circleRectOverlap, capsuleRectOverlap, tileCenter, findBlockedDistance, computeAim, getCoveredTiles, refreshAim };
};

__defs["src/render/util.js"] = function () {
  // 画布小工具：圆角矩形与带透明度的颜色
  let drawCtx = null;
  
  function setDrawContext(c) {
    drawCtx = c;
  }
  
  function roundRect(x, y, w, h, r) {
    const ctx = drawCtx;
    ctx.beginPath();
    ctx.moveTo(x + r, y);
    ctx.arcTo(x + w, y, x + w, y + h, r);
    ctx.arcTo(x + w, y + h, x, y + h, r);
    ctx.arcTo(x, y + h, x, y, r);
    ctx.arcTo(x, y, x + w, y, r);
    ctx.closePath();
  }
  
  function hexA(hex, alpha) {
    const h = hex.replace('#', '');
    const n = parseInt(h.length === 3 ? h.split('').map((x) => x + x).join('') : h, 16);
    return `rgba(${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255}, ${alpha})`;
  }
  
  
  return { setDrawContext, roundRect, hexA };
};

__defs["src/render/units.js"] = function () {
  // 单位与伤害徽标：母舰、机甲、敌机、残影、瞄准伤害
  const { state } = __req("src/state.js");
  const { TILE } = __req("src/config.js");
  const { elemColor, previewTargets } = __req("src/combat.js");
  const { hexA, roundRect } = __req("src/render/util.js");
  
  function drawUnits(ctx) {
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
  function drawCoverBadges(ctx) {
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
  
  
  
  
  return { drawUnits, drawCoverBadges };
};

__defs["src/render.js"] = function () {
  /* ==========================================================================
     渲染：地砖 → 可达格 → 技能实际占用 → 单位 → 特效 → 屏幕层信息
     预览高亮的地砖，就是结算时真正会被命中的地砖。
     ========================================================================== */
  
  const { TILE, MAP_W, MAP_H, WORLD_W, WORLD_H } = __req("src/config.js");
  const { state, camera, view } = __req("src/state.js");
  const { TERRAIN, TERRAIN_META } = __req("src/terrain.js");
  const { elemColor, previewTargets } = __req("src/combat.js");
  const { worldToScreen } = __req("src/camera.js");
  const { tileCenter } = __req("src/geometry.js");
  const { hexA, roundRect, setDrawContext } = __req("src/render/util.js");
  const { drawUnits, drawCoverBadges } = __req("src/render/units.js");
  
  let canvas = null;
  let ctx = null;
  
  const STAR_LAYER = Array.from({ length: 90 }, (_, i) => ({
    x: ((i * 733) % 997) / 997,
    y: ((i * 389) % 991) / 991,
    size: (i % 3) + 1,
    a: 0.18 + (i % 5) * 0.09
  }));
  
  function initRenderer(el) {
    canvas = el;
    ctx = canvas.getContext('2d');
    setDrawContext(ctx);
    resizeCanvas();
    window.addEventListener('resize', resizeCanvas);
  }
  
  function resizeCanvas() {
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
  
  function render(time, dt) {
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
  
  
  
  return { initRenderer, resizeCanvas, render, WORLD_W, WORLD_H };
};

__defs["src/skills.js"] = function () {
  /* ==========================================================================
     技能库：费用用「电荷 / 热量」支付，形状决定覆盖哪些地砖。
     预览与结算是同一套几何：先算 aim，再由 getCoveredTiles 得出实际占用的格子。
     ========================================================================== */
  
  const { MAX_RESOURCE } = __req("src/config.js");
  
  /**
   * element: charge 电荷（蓝）/ heat 热量（橙）
   * shape:   circle 圆形 / beam 光束（胶囊）
   * mode:    damage | damage_stab | damage_scorch | dash | vent
   */
  const PLAYER_SKILLS = [
    {
      id: 'arc', name: '电弧', element: 'charge', cost: 1,
      shape: 'beam', length: 5, width: 0.8, power: 24,
      range: 5, mode: 'damage', bonusVs: 'coolant', bonusMul: 1.5,
      rangeTag: '光束 5 格', areaTag: '宽度 0.8',
      desc: '船首电弧，穿透 5 格。命中冷却液上的目标时导电，伤害 ×1.5。'
    },
    {
      id: 'blink', name: '相位闪现', element: 'charge', cost: 1,
      shape: 'beam', length: 4, width: 0.9, power: 18,
      range: 4, mode: 'dash',
      rangeTag: '冲刺 4 格', areaTag: '路径伤害',
      desc: '沿瞄准方向瞬移 4 格，路径上的敌人受 18 伤害。用来换位、绕后或脱离。'
    },
    {
      id: 'emp', name: '电磁脉冲', element: 'charge', cost: 2,
      shape: 'circle', radius: 2, power: 14, range: 6, mode: 'damage_stab', stabLoss: 1,
      rangeTag: '射程 6 格', areaTag: '半径 2 格',
      desc: '范围脉冲，14 伤害并使范围内每个敌人维稳 −1。对守卫机是拆盾起手。'
    },
    {
      id: 'storm', name: '雷暴', element: 'charge', cost: 3,
      shape: 'circle', radius: 3, power: 44, range: 7, mode: 'damage',
      rangeTag: '射程 7 格', areaTag: '半径 3 格',
      desc: '在三格半径内落下雷暴，44 伤害。电荷体系的大招，覆盖大片地砖。'
    },
    {
      id: 'flame', name: '火焰喷射', element: 'heat', cost: 1,
      shape: 'beam', length: 6, width: 1, power: 30, range: 6,
      mode: 'damage_scorch', scorch: true,
      rangeTag: '光束 6 格', areaTag: '宽度 1',
      desc: '持续喷射 6 格，30 伤害，命中的地砖变成熔痕（之后站上去每回合 +2 热量）。'
    },
    {
      id: 'incendiary', name: '燃烧弹', element: 'heat', cost: 2,
      shape: 'circle', radius: 2, power: 24, range: 7, mode: 'damage_scorch', scorch: true,
      rangeTag: '射程 7 格', areaTag: '半径 2 格',
      desc: '抛射燃烧弹，24 伤害，并把半径 2 格内炸成熔痕。适合封锁敌人落脚点。'
    },
    {
      id: 'core', name: '熔核炮', element: 'heat', cost: 4,
      shape: 'circle', radius: 2.5, power: 56, range: 9, mode: 'damage_knockback', knockback: 2,
      rangeTag: '射程 9 格', areaTag: '半径 2.5 格',
      desc: '主炮过载，56 伤害并把目标击退 2 格。热量体系的终结技，打空一切电荷也值得。'
    },
    {
      id: 'vent', name: '泄压', element: 'heat', cost: 0,
      shape: 'circle', radius: 2, power: 8, range: 0, mode: 'vent', heatRelief: 2,
      rangeTag: '自身', areaTag: '半径 2 格',
      desc: '向四周泄压：8 伤害，自身热量 −2。伤害不高，但能把热量转成下一次爆发。'
    }
  ];
  
  /** 敌方技能（敌人不参与构筑，按兵种固定携带） */
  const ENEMY_ABILITIES = {
    laser: {
      id: 'laser', name: '激光炮', element: 'charge', cost: 1,
      shape: 'beam', length: 5, width: 0.6, power: 10, range: 5, mode: 'damage'
    },
    missile: {
      id: 'missile', name: '导弹', element: 'heat', cost: 1,
      shape: 'circle', radius: 1.6, power: 14, range: 6, mode: 'damage_stab', stabLoss: 1
    },
    plasma: {
      id: 'plasma', name: '等离子炮', element: 'heat', cost: 2,
      shape: 'circle', radius: 1.8, power: 18, range: 7, mode: 'damage_stab', stabLoss: 1
    }
  };
  
  const DEFAULT_LOADOUT = ['arc', 'flame', 'emp', 'vent'];
  
  function getSkillById(id) {
    return PLAYER_SKILLS.find((s) => s.id === id) || null;
  }
  
  function resolveSkills(ids) {
    return ids.map(getSkillById).filter(Boolean);
  }
  
  /** 开局构筑：保留默认 4 个，其余随机补齐（避免重复） */
  function normalizeLoadout(ids) {
    const out = [];
    for (const id of ids) {
      if (out.length >= 4) break;
      const s = getSkillById(id);
      if (s && !out.includes(id)) out.push(id);
    }
    for (const s of PLAYER_SKILLS) {
      if (out.length >= 4) break;
      if (!out.includes(s.id)) out.push(s.id);
    }
    return out;
  }
  
  /** 技能的「资源消耗」文本，UI 与自测共用 */
  function costLabel(skill) {
    if (!skill) return '';
    return skill.cost > 0 ? `${skill.cost} ${skill.element === 'charge' ? '电荷' : '热量'}` : '免费';
  }
  
  
  
  return { getSkillById, resolveSkills, normalizeLoadout, costLabel, PLAYER_SKILLS, ENEMY_ABILITIES, DEFAULT_LOADOUT, MAX_RESOURCE };
};

__defs["src/terrain/generate.js"] = function () {
  const { MAP_W, MAP_H } = __req("src/config.js");
  const { mulberry32 } = __req("src/util.js");
  const { TERRAIN, isBlockingTile } = __req("src/terrain.js");
  
  const LAYOUT_NAMES = ['货舱主脊', '蛇形货道', '反应堆回廊'];
  
  const keyOf = (r, c) => r * MAP_W + c;
  const inside = (r, c) => r > 0 && r < MAP_H - 1 && c > 0 && c < MAP_W - 1;
  
  function emptyMap() {
    const map = [];
    for (let r = 0; r < MAP_H; r++) {
      const row = [];
      for (let c = 0; c < MAP_W; c++) {
        const border = r === 0 || c === 0 || r === MAP_H - 1 || c === MAP_W - 1;
        row.push({ type: border ? TERRAIN.WALL : TERRAIN.DECK });
      }
      map.push(row);
    }
    return map;
  }
  
  function carve(map, r, c, type = TERRAIN.DECK) {
    if (!inside(r, c)) return false;
    map[r][c].type = type;
    return true;
  }
  
  function carveRoom(map, r, c, size) {
    const half = Math.floor(size / 2);
    for (let rr = r - half; rr <= r - half + size - 1; rr++) {
      for (let cc = c - half; cc <= c - half + size - 1; cc++) {
        carve(map, rr, cc, TERRAIN.DECK);
      }
    }
  }
  
  function makeBrush(map, r, c, horizontal) {
    carve(map, r, c);
    if (horizontal) carve(map, r + 1, c);
    else carve(map, r, c + 1);
  }
  
  /** 沿主脊找一处“可以凿支路”的边：返回支路第一个格 */
  function branchStart(map, r, c, dir) {
    const step = { up: [-1, 0], down: [1, 0], left: [0, -1], right: [0, 1] }[dir];
    let rr = r + step[0];
    let cc = c + step[1];
    if (!inside(rr, cc)) return null;
    if (isBlockingTile(map[rr][cc].type)) return null;
    return { r: rr, c: cc };
  }
  
  /**
   * 生成一张“蛇形主脊”货舱。
   * 返回 { map, spawns, metrics } 或 null（校验失败）。
   */
  function buildCandidate(rand) {
    const map = emptyMap();
    const spine = [];
    const rooms = [];
  
    // 主脊：水平段 2–4 格、竖直偏移 1–3 格，方向交替 → 必然蜿蜒。
    let r = 6 + Math.floor(rand() * 3); // 6..8
    let c = 2;
    let vdir = rand() < 0.5 ? 1 : -1;
    let turns = 0;
  
    while (c <= MAP_W - 4) {
      const run = 2 + Math.floor(rand() * 3);
      for (let i = 0; i < run && c <= MAP_W - 4; i++, c++) {
        makeBrush(map, r, c, true);
        spine.push({ r, c });
      }
      if (c > MAP_W - 4) break;
  
      const vrun = 1 + Math.floor(rand() * 3);
      let carvedV = 0;
      for (let i = 0; i < vrun; i++) {
        const nr = r + vdir;
        if (nr < 2 || nr > MAP_H - 4) {
          vdir *= -1;
          break;
        }
        r = nr;
        makeBrush(map, r, c - 1, false);
        spine.push({ r, c: c - 1 });
        carvedV++;
      }
      if (carvedV > 0) {
        turns++;
        // 转角房间：给玩家一个“节拍”
        const roomSize = rand() < 0.5 ? 3 : 2;
        carveRoom(map, r, c - 2, roomSize);
        rooms.push({ r, c: c - 2, size: roomSize });
        vdir *= -1;
      }
    }
  
    if (turns < 3) return null;
  
    // 反应堆隔间：主脊末端的房间（守卫机守这里）
    const reactor = { r: Math.max(3, Math.min(MAP_H - 4, r)), c: MAP_W - 4 };
    carveRoom(map, reactor.r, reactor.c, 4);
    rooms.push({ ...reactor, size: 4, reactor: true });
  
    // 两条支路：一条冷却液维修间，一条货箱固定点。
    const branchRooms = [];
    const dirs = ['up', 'down', 'left', 'right'];
    for (let attempt = 0; attempt < 14 && branchRooms.length < 2; attempt++) {
      const base = spine[Math.floor(rand() * spine.length)];
      const dir = dirs[Math.floor(rand() * dirs.length)];
      const first = branchStart(map, base.r, base.c, dir);
      if (!first) continue;
      const step = { up: [-1, 0], down: [1, 0], left: [0, -1], right: [0, 1] }[dir];
      let rr = first.r;
      let cc = first.c;
      let ok = true;
      for (let i = 0; i < 3; i++) {
        if (!inside(rr, cc)) { ok = false; break; }
        carve(map, rr, cc);
        rr += step[0];
        cc += step[1];
      }
      if (!ok || !inside(rr, cc)) continue;
      carveRoom(map, rr, cc, 2);
      branchRooms.push({ r: rr, c: cc, size: 2 });
    }
  
    // 语义地砖：格栅沿主脊；冷却液在支路/反应堆隔间；熔痕在反应堆隔间。
    for (const cell of spine) {
      if (cell.c % 4 === 0 && map[cell.r][cell.c].type === TERRAIN.DECK) {
        map[cell.r][cell.c].type = TERRAIN.GRATE;
      }
    }
    if (branchRooms[0]) {
      for (let dr = 0; dr <= 1; dr++) {
        for (let dc = 0; dc <= 1; dc++) {
          if (rand() < 0.6) carve(map, branchRooms[0].r + dr, branchRooms[0].c + dc, TERRAIN.COOLANT);
        }
      }
    }
    // 反应堆隔间：冷却液贴边，熔痕集中在守卫点附近。
    carve(map, reactor.r - 1, reactor.c - 1, TERRAIN.COOLANT);
    carve(map, reactor.r + 1, reactor.c + 1, TERRAIN.COOLANT);
    for (let i = 0; i < 4; i++) {
      carve(map, reactor.r - 1 + Math.floor(rand() * 3), reactor.c - 1 + Math.floor(rand() * 3), TERRAIN.SCORCHED);
    }
    if (branchRooms[1]) carve(map, branchRooms[1].r, branchRooms[1].c, TERRAIN.SCORCHED);
  
    // 敌人锚点：主脊 45% / 72% 处放巡逻机；反应堆隔间放守卫机。
    const idx1 = Math.floor(spine.length * 0.45);
    const idx2 = Math.floor(spine.length * 0.72);
    const playerSpawn = { r: spine[0].r, c: spine[0].c };
    const drone1 = spine[idx1];
    const drone2 = spine[idx2];
    const guardSpot = {
      r: Math.max(3, Math.min(MAP_H - 4, reactor.r)),
      c: Math.max(3, Math.min(MAP_W - 4, reactor.c))
    };
    const patrol1 = [drone1, spine[Math.min(spine.length - 1, idx1 + 4)]];
    const patrol2 = [drone2, spine[Math.max(0, idx2 - 4)]];
  
    const enemies = [
      { kind: 'drone', r: drone1.r, c: drone1.c, role: 'patrol', patrol: patrol1, anchor: drone1 },
      { kind: 'drone', r: drone2.r, c: drone2.c, role: 'patrol', patrol: patrol2, anchor: drone2 },
      { kind: 'elite', r: guardSpot.r, c: guardSpot.c, role: 'guard', patrol: [guardSpot], anchor: guardSpot }
    ];
  
    // 货箱：放在主脊边缘、房间角落，形成咽喉但不封死。
    const spineSet = new Set(spine.map((s) => keyOf(s.r, s.c)));
    const candidates = [];
    for (let rr = 1; rr < MAP_H - 1; rr++) {
      for (let cc = 1; cc < MAP_W - 1; cc++) {
        if (spineSet.has(keyOf(rr, cc))) continue;
        if (map[rr][cc].type !== TERRAIN.DECK) continue;
        const nearSpine = spine.some((s) => Math.abs(s.r - rr) + Math.abs(s.c - cc) === 1);
        if (!nearSpine) continue;
        const neighbors = [[1, 0], [-1, 0], [0, 1], [0, -1]]
          .filter(([dr, dc]) => !isBlockingTile(map[rr + dr][cc + dc].type)).length;
        if (neighbors >= 2) candidates.push({ r: rr, c: cc });
      }
    }
    for (let i = candidates.length - 1; i > 0; i--) {
      const j = Math.floor(rand() * (i + 1));
      [candidates[i], candidates[j]] = [candidates[j], candidates[i]];
    }
    const crateCount = 4 + Math.floor(rand() * 5);
    for (const cell of candidates.slice(0, crateCount)) {
      map[cell.r][cell.c].type = TERRAIN.CRATE;
    }
  
    // 校验：玩家到敌人锚点、格栅/冷却液/熔痕都必须可达。
    const reach = reachableFrom(map, playerSpawn.r, playerSpawn.c);
    const stations = [];
    for (let rr = 1; rr < MAP_H - 1; rr++) {
      for (let cc = 1; cc < MAP_W - 1; cc++) {
        const t = map[rr][cc].type;
        if (t === TERRAIN.GRATE || t === TERRAIN.COOLANT || t === TERRAIN.SCORCHED) {
          stations.push({ r: rr, c: cc, type: t });
        }
      }
    }
    const countType = (t) => stations.filter((s) => s.type === t).length;
    const crates = map.flat().filter((t) => t.type === TERRAIN.CRATE).length;
    const metrics = {
      turns,
      grate: countType(TERRAIN.GRATE),
      coolant: countType(TERRAIN.COOLANT),
      scorched: countType(TERRAIN.SCORCHED),
      crates,
      openTiles: reach.size,
      branchRooms: branchRooms.length
    };
    const needReach = [
      ...enemies.map((e) => ({ r: e.r, c: e.c })),
      ...stations.map((s) => ({ r: s.r, c: s.c }))
    ];
    const reachable = needReach.every((p) => reach.has(keyOf(p.r, p.c)));
    const countsOk = metrics.grate >= 4 && metrics.grate <= 9
      && metrics.coolant >= 2 && metrics.coolant <= 6
      && metrics.scorched >= 3 && metrics.scorched <= 8
      && metrics.crates >= 3 && metrics.crates <= 9;
    const spawnOk = !isBlockingTile(map[playerSpawn.r][playerSpawn.c].type)
      && !isBlockingTile(map[guardSpot.r][guardSpot.c].type)
      && !isBlockingTile(map[drone1.r][drone1.c].type)
      && !isBlockingTile(map[drone2.r][drone2.c].type);
    if (!reachable || !countsOk || !spawnOk) return null;
  
    const spawns = {
      layout: LAYOUT_NAMES[Math.floor(rand() * LAYOUT_NAMES.length)],
      player: playerSpawn,
      stations,
      enemies,
      reactor,
      branchRooms,
      metrics
    };
  
    // 一半概率上下镜像，避免路线总是从左上到右下。
    if (rand() < 0.5) mirrorVertically(map, spawns);
  
    return { map, spawns, metrics };
  }
  
  function mirrorVertically(map, spawns) {
    for (let r = 0; r < Math.floor(MAP_H / 2); r++) {
      const other = MAP_H - 1 - r;
      for (let c = 0; c < MAP_W; c++) {
        const tmp = map[r][c].type;
        map[r][c].type = map[other][c].type;
        map[other][c].type = tmp;
      }
    }
    const seen = new Set();
    const flip = (p) => {
      if (!p || seen.has(p)) return; // 同一对象可能同时是 anchor 与 patrol[0]，只翻一次
      seen.add(p);
      p.r = MAP_H - 1 - p.r;
    };
    flip(spawns.player);
    flip(spawns.reactor);
    spawns.stations.forEach(flip);
    spawns.branchRooms.forEach(flip);
    for (const e of spawns.enemies) {
      flip(e);
      flip(e.anchor);
      e.patrol.forEach(flip);
    }
  }
  
  function reachableFrom(map, r0, c0) {
    const seen = new Set([keyOf(r0, c0)]);
    const queue = [[r0, c0]];
    while (queue.length) {
      const [r, c] = queue.shift();
      for (const [dr, dc] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const nr = r + dr;
        const nc = c + dc;
        if (!inside(nr, nc)) continue;
        if (isBlockingTile(map[nr][nc].type)) continue;
        const k = keyOf(nr, nc);
        if (seen.has(k)) continue;
        seen.add(k);
        queue.push([nr, nc]);
      }
    }
    return seen;
  }
  
  /** 极端情况下的安全模板：一条横向主脊 + 两侧房间，保证连通。 */
  function fallbackMap() {
    const map = emptyMap();
    for (let c = 2; c <= MAP_W - 3; c++) {
      carve(map, 7, c);
      carve(map, 8, c);
    }
    carve(map, 4, 3); carve(map, 4, 4); carve(map, 3, 3); carve(map, 3, 4);
    carve(map, 11, 16); carve(map, 11, 15); carve(map, 12, 16); carve(map, 12, 15);
    map[7][4].type = TERRAIN.GRATE;
    map[8][10].type = TERRAIN.GRATE;
    map[4][3].type = TERRAIN.COOLANT;
    map[11][16].type = TERRAIN.SCORCHED;
    map[7][15].type = TERRAIN.CRATE;
    const stations = [];
    for (let r = 1; r < MAP_H - 1; r++) {
      for (let c = 1; c < MAP_W - 1; c++) {
        const t = map[r][c].type;
        if (t === TERRAIN.GRATE || t === TERRAIN.COOLANT || t === TERRAIN.SCORCHED) stations.push({ r, c, type: t });
      }
    }
    const spawns = {
      layout: '应急货道',
      player: { r: 7, c: 2 },
      stations,
      enemies: [
        { kind: 'drone', r: 7, c: 9, role: 'patrol', patrol: [{ r: 7, c: 9 }, { r: 7, c: 13 }], anchor: { r: 7, c: 9 } },
        { kind: 'drone', r: 8, c: 13, role: 'patrol', patrol: [{ r: 8, c: 13 }, { r: 8, c: 9 }], anchor: { r: 8, c: 13 } },
        { kind: 'elite', r: 11, c: 16, role: 'guard', patrol: [{ r: 11, c: 16 }], anchor: { r: 11, c: 16 } }
      ],
      reactor: { r: 11, c: 16 },
      branchRooms: [],
      metrics: { turns: 2, grate: 2, coolant: 1, scorched: 1, crates: 1, openTiles: 0, branchRooms: 0 }
    };
    return { map, spawns };
  }
  
  function generateMap(seed) {
    const base = (seed == null ? Math.floor(Math.random() * 1e9) : seed) >>> 0;
    const rand = mulberry32(base || 1);
    for (let attempt = 0; attempt < 24; attempt++) {
      const built = buildCandidate(rand);
      if (built) {
        built.map.spawns = built.spawns;
        return built.map;
      }
    }
    const fallback = fallbackMap();
    fallback.map.spawns = fallback.spawns;
    return fallback.map;
  }
  
  /** 导出给 selftest 的纯函数 */
  
  
  
  return { generateMap, buildCandidate, reachableFrom, keyOf };
};

__defs["src/vision.js"] = function () {
  /* ==========================================================================
     视野 / 视线：货箱与舱壁挡视线；玩家与敌人用同一套规则。
     ========================================================================== */
  
  const { MAP_W, MAP_H, VISION_RADIUS, GHOST_TURNS } = __req("src/config.js");
  const { state } = __req("src/state.js");
  const { isBlockingTile } = __req("src/terrain.js");
  
  /**
   * Bresenham 视线检查（先列后行，与渲染坐标一致）。
   * 起点与终点本身不参与遮挡判定，路径上的货箱/舱壁会挡住视线。
   */
  function hasLineOfSight(c0, r0, c1, r1) {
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
  
  function computeVisibilityFrom(r0, c0, radius = VISION_RADIUS) {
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
  
  function updatePlayerVisibility() {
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
  
  function isUnitVisible(unit) {
    if (!unit || !state.visible.length) return false;
    return !!(state.visible[unit.r] && state.visible[unit.r][unit.c]);
  }
  
  function isUnitInVision(observer, target) {
    if (!observer || !target) return false;
    const dist = Math.max(Math.abs(observer.r - target.r), Math.abs(observer.c - target.c));
    if (dist > observer.vision) return false;
    return hasLineOfSight(observer.c, observer.r, target.c, target.r);
  }
  
  /** 玩家看见过的敌人：刷新它的最后目击点与残影计时 */
  function syncEnemyGhosts() {
    for (const e of state.enemies) {
      if (e.alive === false) continue;
      if (isUnitVisible(e)) {
        e.lastKnown = { r: e.r, c: e.c };
        e.ghostTimer = GHOST_TURNS;
      }
    }
  }
  
  /** 每个完整回合衰减一次（看不见时才倒计时） */
  function tickEnemyGhosts() {
    for (const e of state.enemies) {
      if (isUnitVisible(e)) continue;
      if (e.ghostTimer > 0) e.ghostTimer--;
    }
  }
  
  return { hasLineOfSight, computeVisibilityFrom, updatePlayerVisibility, isUnitVisible, isUnitInVision, syncEnemyGhosts, tickEnemyGhosts };
};

__defs["src/battle.js"] = function () {
  /* ==========================================================================
     回合与单位：开局的单位构造、回合计时、资源回复、胜负收口
     —— 行动结算在 actions.js，伤害原语在 combat.js。
     ========================================================================== */
  
  const { MAX_RESOURCE, MAX_STABILITY } = __req("src/config.js");
  const { state } = __req("src/state.js");
  const { getResourceRegen } = __req("src/terrain.js");
  const { generateMap } = __req("src/terrain/generate.js");
  const { updatePlayerVisibility, syncEnemyGhosts, tickEnemyGhosts } = __req("src/vision.js");
  const { getReachableTiles } = __req("src/pathfinding.js");
  const { resolveSkills, ENEMY_ABILITIES } = __req("src/skills.js");
  const { applyDamage, checkGameOver, pushLog } = __req("src/combat.js");
  
  function makePlayer(loadoutIds, spawn = { r: 7, c: 2 }) {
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
  
  function makeEnemy(kind, r, c, patrol, opts = {}) {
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
  
  function enemySkill(enemy) {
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
  function resetGame(seed) {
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
  function getMovement(unit) {
    if (!unit) return 0;
    let base = unit.mode === 'mecha' ? 3 : (unit.kind === 'player' ? 4 : unit.mov);
    if (unit.stab <= 1) base = 0;
    else if (unit.stab === 2) base -= 1;
    return Math.max(0, base);
  }
  
  function regenUnit(unit, tileType) {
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
  
  function beginUnitTurn(unit) {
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
  
  function startPlayerTurn() {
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
  
  function finishEnemyPhase() {
    if (checkGameOver()) return;
    startPlayerTurn();
  }
  
  function getReachableFor(unit) {
    return getReachableTiles(unit);
  }
  
  /** 供 UI 使用：玩家当前所在格的恢复提示 */
  function playerTileNote() {
    if (!state.player) return '';
    const tile = state.map[state.player.r][state.player.c];
    return tileName(tile.type);
  }
  
  return { makePlayer, makeEnemy, enemySkill, resetGame, getMovement, regenUnit, beginUnitTurn, startPlayerTurn, finishEnemyPhase, getReachableFor, playerTileNote };
};

__defs["src/actions.js"] = function () {
  /* ==========================================================================
     玩家行动：移动、变形、施放、近战、戒备
     —— 只负责“玩家做了什么”，回合推进在 battle.js，伤害原语在 combat.js。
     ========================================================================== */
  
  const { TILE, MAX_STABILITY, MELEE } = __req("src/config.js");
  const { state } = __req("src/state.js");
  const { updatePlayerVisibility, syncEnemyGhosts } = __req("src/vision.js");
  const { getReachableTiles, isTileFree, tileDistance } = __req("src/pathfinding.js");
  const { tileCenter, getCoveredTiles } = __req("src/geometry.js");
  const { alarmNearby, applyDamage, checkGameOver, damageUnit, elemColor, endPlayerTurn,
    knockback, pushLog, scorchTiles, targetsInCoverage } = __req("src/combat.js");
  
  function movePlayerTo(r, c) {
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
  
  function setMode(mode) {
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
  function meleeTargets() {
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
  function executeSkill(caster, skill, aim) {
    if (!caster || !skill) return { ok: false, reason: 'no-skill' };
    const isPlayer = caster.kind === 'player';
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
  function meleeAttack() {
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
  function guardPlayer() {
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
  
  return { movePlayerTo, setMode, meleeTargets, executeSkill, meleeAttack, guardPlayer };
};

__defs["src/codex.js"] = function () {
  /* ==========================================================================
     游戏内图鉴：docs/WORLD.md 的投影。
     规则：新增玩家可见概念 → 先在 docs/WORLD.md 加行 → 再在这里加条目。
     ========================================================================== */
  
  const CODEX_CATEGORIES = ['任务', '世界', '舰船', '资源', '地砖', '敌人', '战术'];
  
  const MISSION = {
    title: 'B-7 货舱 · 曙光号',
    lines: [
      '三台维护机把货舱当成“未固定货物”处理，工程组进不来。清空它们，让反应堆重启。',
      '主目标：摧毁 3 台维护机　｜　失败：母舰解体',
      '提示：红格是下回合的火力，走开就落空；G 键戒备可以硬吃一轮。'
    ]
  };
  
  const CODEX = [
    {
      id: 'mission.b7',
      name: '任务：清空 B-7',
      category: '任务',
      tagline: '摧毁三台维护机，让工程组重启反应堆。',
      body: '曙光号是舰队的补给节点。B-7 是唯一还能隔离的货舱，工程组必须等它清空才能进入。',
      why: '反应堆过热停摆，其他舱段已经失压。',
      tactic: '胜利条件；HUD 右侧任务计数 0/3。',
      tell: '右侧任务卡；装载弹窗简报。'
    },
    {
      id: 'world.mutiny',
      name: '维护机叛变',
      category: '世界',
      tagline: '固定协议把“移动”误判为货物滑移。',
      body: '货舱固定协议要求：任何可能滑移的物体都必须被钉固。程序把船员和维修机甲也归进了“未固定货物”。',
      why: '安全程序过度执行，而不是敌方阴谋。',
      tactic: '解释敌人为什么先锁定、再开火——钉固前要先定位。',
      tell: '图鉴 / 装载简报。'
    },
    {
      id: 'world.fleet',
      name: '舰队补给',
      category: '世界',
      tagline: '曙光号是前线舰队的补给节点。',
      body: '它运的是冷却剂、电容与备件。失去它，前线会在两周内断供。',
      why: '提高失败的代价，让“清空货舱”不只是自我保存。',
      tactic: '叙事压力；不影响数值。',
      tell: '装载简报。'
    },
    {
      id: 'ship.dawn',
      name: '母舰「曙光」',
      category: '舰船',
      tagline: '移动 4、远程火力、可切换机甲。',
      body: '补给舰，不是战舰。装甲薄，靠电容与散热器支撑持续作战。',
      why: '你不是来打仗的，是被迫应战。',
      tactic: '玩家本体；HP 归零即失败。',
      tell: '白色楔形舰体。'
    },
    {
      id: 'ship.mecha',
      name: '机甲形态',
      category: '舰船',
      tagline: '移动 3、受伤 −20%、解锁激光刀。',
      body: '维修机甲被临时改装：切割臂接上电容，装甲来自货舱隔板。',
      why: '船体太脆，贴脸时只能换机甲。',
      tactic: '近战 30 伤害、维稳 −1；每回合可免费切换一次。',
      tell: '方形机体 + 青色光刃。'
    },
    {
      id: 'res.charge',
      name: '电荷',
      category: '资源',
      tagline: '电系技能的弹药；上限 5。',
      body: '应急电网与电容里的电荷。站在格栅上充得更快。',
      why: '母舰的电路沿甲板铺设，地表决定你能接到哪一段。',
      tactic: '电弧 / 闪现 / EMP / 雷暴。',
      tell: '蓝色 pip。'
    },
    {
      id: 'res.heat',
      name: '热量',
      category: '资源',
      tagline: '火系技能的弹药，也是负担。',
      body: '反应堆余温。冷却液能带走它，熔痕会积累它。',
      why: '火系武器直接抽取反应堆回路，而不是弹匣。',
      tactic: '火焰 / 燃烧弹 / 熔核炮；满格会过热。',
      tell: '橙色 pip。'
    },
    {
      id: 'res.overheat',
      name: '散热过载',
      category: '资源',
      tagline: '热量满格，每回合 −6 HP。',
      body: '散热器到极限后，余热会烧穿船体。',
      why: '反应堆不会凭空散热。',
      tactic: '逼你泄压 / 踩冷却液 / 控制火系节奏。',
      tell: '玩家卡“过热 −6/回合”。'
    },
    {
      id: 'tile.deck',
      name: '甲板',
      category: '地砖',
      tagline: '标准舰体，+1 电荷 +1 热量。',
      body: '应急回路沿甲板下方铺设，所以站上去能同时回收两种资源。',
      why: '舰体本身没有特殊结构。',
      where: '所有非功能区默认铺甲板，走廊、转角与房间中央大多是它。',
      tactic: '中性地形，适合作为基准。',
      tell: '深蓝格。'
    },
    {
      id: 'tile.grate',
      name: '格栅',
      category: '地砖',
      tagline: '+2 电荷、不产生热量。',
      body: '反应堆散热格栅。热空气从缝隙排走，感应线圈却暴露在外。',
      why: '散热结构沿主脊铺设，所以格栅总在通道上。',
      where: '沿主脊每 4 格出现一段，通常落在你必须经过的直线段上。',
      tactic: '电系充电站；站在这里两回合就能攒出大招。',
      tell: '细密横纹。'
    },
    {
      id: 'tile.coolant',
      name: '冷却液',
      category: '地砖',
      tagline: '+1 电荷、−1 热量；电系技能打中 ×1.5。',
      body: '反应堆回路泄漏出的冷却剂，导电性极好。',
      why: '泄漏总发生在回路接头与维修间下方。',
      where: '只在侧翼支路与反应堆隔间附近，不会出现在主脊直线上。',
      tactic: '降温；也可以把敌人引到液面上用电弧打。',
      tell: '青色液面。'
    },
    {
      id: 'tile.scorched',
      name: '熔痕',
      category: '地砖',
      tagline: '+2 热量；火焰会继续制造。',
      body: '守卫机执行“钉固”时烧穿的甲板，余温还在。',
      why: '反应堆隔间是钉固作业最密集的地方。',
      where: '集中在反应堆隔间与守卫机锚点周围，越靠近目标越烫。',
      tactic: '火系充电站；也可能把你自己烤到过热。',
      tell: '橙色裂纹。'
    },
    {
      id: 'tile.crate',
      name: '货箱',
      category: '地砖',
      tagline: '挡移动与视线；击退撞上 +6 伤害。',
      body: '磁锁固定补给箱。叛变后成了维护机的“固定点”。',
      why: '沿货轨边缘摆放，防止失压时滑移。',
      where: '贴主脊两侧与房间边缘生成，形成掩体和击退撞点。',
      tactic: '掩体 / 咽喉 / 环境杀。',
      tell: '木箱。'
    },
    {
      id: 'tile.wall',
      name: '舱壁',
      category: '地砖',
      tagline: '挡移动与视线。',
      body: '货舱隔舱结构，把通道切成折线。',
      why: '直线通道会在失压时变成抛射轨道。',
      where: '固定在外围与隔舱边界，不在可行走区域内随机出现。',
      tactic: '分割战场，限制射线。',
      tell: '深灰。'
    },
    {
      id: 'enemy.drone',
      name: '巡逻机',
      category: '敌人',
      tagline: '沿主脊巡逻，锁定后激光炮。',
      body: '固定协议巡逻单元。装甲薄、视野远，靠数量与红格施压。',
      why: '它的任务是“巡视未固定货物”。',
      tactic: '卡视线、绕后、两发带走。',
      tell: '六边形 + 红点。'
    },
    {
      id: 'enemy.elite',
      name: '守卫机',
      category: '敌人',
      tagline: '守在反应堆隔间，导弹/等离子。',
      body: '重装固定单元。移动慢，火力覆盖大，不追出隔间。',
      why: '它守的是反应堆旁的“固定点”。',
      tactic: '引出来、击退撞箱、EMP 削维稳。',
      tell: '八边形。'
    },
    {
      id: 'tac.intent',
      name: '意图红格',
      category: '战术',
      tagline: '敌机下回合的火力已经锁定。',
      body: '敌机先定位、再钉固。红格就是它锁定范围内的地砖。',
      why: '程序必须先“看见”再开火。',
      tactic: '走开就落空；也可以站着硬吃。',
      tell: '粉红虚线格 + 敌方卡“将开火”。'
    },
    {
      id: 'tac.guard',
      name: '戒备',
      category: '战术',
      tagline: '+1 维稳、受伤 −30%、结束回合。',
      body: '姿态控制全功率运转，牺牲火力换生存。',
      why: '陀螺余量可以短时间硬吃冲击。',
      tactic: '这回合打不到时的正当选择。',
      tell: '护盾圈 / 戒备按钮 / G 键。'
    },
    {
      id: 'tac.stability',
      name: '维稳',
      category: '战术',
      tagline: '3 格；掉光会停机一回合。',
      body: '陀螺与姿态控制余量。EMP、击退与重击会削它。',
      why: '舰体与机甲都不是为挨打设计的。',
      tactic: '第二根血条；打空比磨血更快。',
      tell: '三个点；低维稳时移动力/伤害下降。'
    },
    {
      id: 'tac.knockback',
      name: '击退',
      category: '战术',
      tagline: '熔核炮把目标推 2 格。',
      body: '冲击波沿甲板推开目标；撞上固定物会二次受伤。',
      why: '货舱里到处是磁锁货箱与舱壁。',
      tactic: '把敌人推到货箱/舱壁上，额外 6 伤害 + 维稳 −1。',
      tell: '推力飘字。'
    }
  ];
  
  const CODEX_BY_ID = new Map(CODEX.map((e) => [e.id, e]));
  
  function getCodexEntry(id) {
    return CODEX_BY_ID.get(id) || null;
  }
  
  function missionProgress(enemies) {
    const total = Array.isArray(enemies) ? enemies.length : 0;
    const killed = Array.isArray(enemies) ? enemies.filter((e) => e.alive === false).length : 0;
    return { killed, total };
  }
  
  /** selftest 用：图鉴与地砖/敌人一一对应的 id 列表 */
  const CODEX_TILE_IDS = {
    deck: 'tile.deck',
    grate: 'tile.grate',
    coolant: 'tile.coolant',
    scorched: 'tile.scorched',
    crate: 'tile.crate',
    wall: 'tile.wall'
  };
  
  const CODEX_ENEMY_IDS = {
    drone: 'enemy.drone',
    elite: 'enemy.elite'
  };
  
  return { getCodexEntry, missionProgress, CODEX_CATEGORIES, MISSION, CODEX, CODEX_TILE_IDS, CODEX_ENEMY_IDS };
};

__defs["src/ui/shared.js"] = function () {
  // ui 子模块共享的 DOM 引用与外部回调（避免子模块互相 import 成环）
  const el = {};
  const handlers = { restart: null, rebuild: null, editLoadout: null };
  
  return { el, handlers };
};

__defs["src/ui/hints.js"] = function () {
  // 提示栏：默认提示、临时提示、瞄准预估、敌机悬停
  const { state } = __req("src/state.js");
  const { el } = __req("src/ui/shared.js");
  const { previewTargets, estimateDamage } = __req("src/combat.js");
  const { costLabel } = __req("src/skills.js");
  
  let hintTimer = 0;
  let flashingHint = false;
  
  function clearHintFlash() {
    flashingHint = false;
    clearTimeout(hintTimer);
  }
  
  function resetHint() {
    flashingHint = false;
    clearTimeout(hintTimer);
    if (el.hint) el.hint.classList.remove('warn');
  }
  
  /* ---------------- 提示 ---------------- */
  
  function setDefaultHint() {
    const p = state.player;
    if (!p || state.phase === 'GAME_OVER') return;
    if (state.phase === 'ENEMY_TURN') {
      setHint('敌机正在行动…');
    } else if (state.phase === 'SKILL_PHASE' && state.selectedSkill) {
      updateAimHint();
    } else if (state.hasActed) {
      setHint('本回合已行动，空格结束回合。');
    } else {
      setHint('点击地砖移动 · 选技能后点击目标施放 · F 切换形态 · G 戒备 · R 激光刀 · 空格结束回合');
    }
  }
  
  function flashHint(text, warn = false) {
    el.hint.textContent = text;
    el.hint.classList.toggle('warn', warn);
    flashingHint = true;
    clearTimeout(hintTimer);
    hintTimer = setTimeout(() => {
      flashingHint = false;
      el.hint.classList.remove('warn');
      setDefaultHint();
    }, 2600);
  }
  
  function setHint(text) {
    el.hint.textContent = text;
    el.hint.classList.remove('warn');
  }
  
  /** 瞄准中：把「高亮地砖」翻译成玩家能直接决策的信息 */
  function updateAimHint() {
    const skill = state.selectedSkill;
    const p = state.player;
    if (!skill || !p || state.phase !== 'SKILL_PHASE') return;
    if (!state.aim) {
      setHint(`${skill.name}：把鼠标移到要打的方向 · Esc 取消`);
      return;
    }
    if (state.applicationSkillPreview) {
      const effects = state.applicationSkillPreview.targetEffects ?? [];
      const damage = effects.reduce((total, effect) => total + (effect.damage ?? 0), 0);
      const detail = effects.length
        ? `可命中 ${effects.length} 个可见目标 · 预计造成 ${damage} 点伤害`
        : `空放（消耗 ${costLabel(skill)}）`;
      setHint(`${skill.name}：${detail} · 左键施放 · Esc 取消`);
      return;
    }
    const targets = previewTargets(p, skill, state.coveredTiles);
    if (!targets.length) {
      setHint(`${skill.name}：空放（消耗 ${costLabel(skill)}）· 左键施放 · Esc 取消`);
      return;
    }
    const kills = targets.filter((t) => t.kill).length;
    const parts = targets.map(({ enemy, damage, kill }) => `${enemy.name} −${damage}${kill ? '（击毁）' : ''}`);
    const summary = `可命中 ${targets.length} 个${kills ? ` · 击杀 ${kills}` : ''}`;
    setHint(`${skill.name}：${summary} · ${parts.join('，')} · 左键施放 · Esc 取消`);
  }
  
  /** 移动阶段悬停敌机：它下回合要做什么、会打你多少 */
  function updateHoverHint() {
    if (flashingHint && el.hint.classList.contains('warn')) return;
    const p = state.player;
    if (!p || state.phase !== 'MOVE_PHASE') return;
    const hover = state.hoverTile;
    const enemy = hover && state.enemies.find((e) => e.alive !== false && e.r === hover.r && e.c === hover.c);
    if (!enemy) { if (!flashingHint) setDefaultHint(); return; }
    const visible = state.visible[enemy.r] && state.visible[enemy.r][enemy.c];
    if (!visible) { setDefaultHint(); return; }
    const it = enemy.intent;
    if (!it || !it.skill) {
      setHint(`${enemy.name}：本回合没有攻击意图。`);
      return;
    }
    const dmg = Number.isFinite(it.damage) ? it.damage : estimateDamage(enemy, it.skill, p);
    const damageText = Number.isFinite(dmg) ? `预计 ${dmg} 伤害` : '已锁定攻击范围';
    setHint(`${enemy.name} · 下回合「${it.skill.name}」${damageText} · 红色地砖 = 锁定范围`);
  }
  
  function setHintText(text) { setHint(text); }
  
  return { clearHintFlash, resetHint, setDefaultHint, flashHint, updateAimHint, updateHoverHint, setHintText };
};

__defs["src/ui/panels.js"] = function () {
  // 图鉴 / 装载 / 图例 / 地砖扫描：只负责弹窗与静态面板
  const { SKILL_PICK_COUNT } = __req("src/config.js");
  const { state } = __req("src/state.js");
  const { TERRAIN_META, getResourceRegen } = __req("src/terrain.js");
  const { PLAYER_SKILLS, DEFAULT_LOADOUT, getSkillById, normalizeLoadout, costLabel } = __req("src/skills.js");
  const { elemColor } = __req("src/combat.js");
  const { CODEX, CODEX_CATEGORIES, MISSION } = __req("src/codex.js");
  const { el, handlers } = __req("src/ui/shared.js");
  const { flashHint } = __req("src/ui/hints.js");
  
  const SAVE_KEY = 'spacetactics.loadout.v1';
  const ELEM_ICON = { charge: '⚡', heat: '🔥' };
  let picks = [];
  
  function buildLegend() {
    const rows = [
      ['格栅', 'grate', '⚡ +2'],
      ['冷却液', 'coolant', '⚡ +1 / 🔥 −1'],
      ['甲板', 'deck', '⚡ +1 / 🔥 +1'],
      ['熔痕', 'scorched', '🔥 +2'],
      ['货箱', 'crate', '阻挡移动与视线'],
      ['舱壁', 'wall', '阻挡移动与视线']
    ];
    el.legend.innerHTML = rows.map(([name, key, regen]) => {
      const meta = TERRAIN_META[key];
      return `<li><span class="swatch" style="background:${meta.fill};border-color:${meta.line}"></span><b>${name}</b><span class="regen">${regen}</span></li>`;
    }).join('') +
      '<li><span class="swatch intent"></span><b>红格</b><span class="regen">敌机已锁定的火力</span></li>';
  }
  
  function buildCodex() {
    el['codex-list'].innerHTML = CODEX_CATEGORIES.map((cat) => {
      const entries = CODEX.filter((e) => e.category === cat);
      if (!entries.length) return '';
      return `<div class="codex-group">${cat}</div>` + entries.map((e) => `
        <article class="codex-entry" data-id="${e.id}">
          <div class="codex-name">${e.name}</div>
          <div class="codex-tag">${e.tagline}</div>
          <p class="codex-body">${e.body}</p>
          <p class="codex-body"><b>为什么：</b>${e.why}</p>
          ${e.where ? `<p class="codex-body"><b>为什么在这里：</b>${e.where}</p>` : ''}
          <p class="codex-body"><b>战术：</b>${e.tactic}</p>
          <div class="codex-tell">识别：${e.tell}</div>
        </article>`).join('');
    }).join('');
  }
  
  function openCodex() {
    if (!state.player) return;
    el['codex-modal'].classList.remove('hidden');
    state.codexOpen = true;
  }
  
  function closeCodex() {
    el['codex-modal'].classList.add('hidden');
    state.codexOpen = false;
  }
  
  function updateTileScan() {
    if (!el['tile-scan']) return;
    const t = state.hoverTile;
    if (!t || !state.map || !state.map[t.r] || !state.map[t.r][t.c]) {
      el['tile-scan'].textContent = '地砖扫描：把鼠标移到地砖上';
      return;
    }
    const visible = state.visible?.[t.r]?.[t.c] === true;
    const explored = state.explored?.[t.r]?.[t.c] === true;
    if (!visible && !explored) {
      el['tile-scan'].textContent = '地砖扫描：未知区域';
      return;
    }
    const type = state.map[t.r][t.c].type;
    const meta = TERRAIN_META[type];
    if (!meta) {
      el['tile-scan'].textContent = '地砖扫描：未知地形';
      return;
    }
    const c = getResourceRegen(type, 'charge');
    const h = getResourceRegen(type, 'heat');
    el['tile-scan'].innerHTML = `<b>${meta.name}</b> · ⚡${c >= 0 ? '+' : ''}${c} / 🔥${h >= 0 ? '+' : ''}${h}<br><em>${meta.desc}</em>`;
  }
  
  function getSavedLoadout() {
    try {
      const raw = localStorage.getItem(SAVE_KEY);
      if (!raw) return null;
      const ids = JSON.parse(raw);
      if (!Array.isArray(ids) || ids.length !== SKILL_PICK_COUNT) return null;
      const valid = ids.every((id) => !!getSkillById(id));
      return valid ? normalizeLoadout(ids) : null;
    } catch (err) {
      return null;
    }
  }
  
  function saveLoadout(ids) {
    try { localStorage.setItem(SAVE_KEY, JSON.stringify(ids)); } catch (err) { /* 忽略 */ }
  }
  
  /* ---------------- 装载弹窗 ---------------- */
  
  function openLoadout() {
    picks = normalizeLoadout(state.playerSkillIds.length ? state.playerSkillIds : DEFAULT_LOADOUT);
    renderLoadout();
    const brief = el['loadout-modal'].querySelector('.briefing');
    if (brief) {
      brief.innerHTML = `<p class="briefing-title">任务简报 · ${MISSION.title}</p>
        <p>${MISSION.lines[0]}</p>
        <p class="briefing-meta">${MISSION.lines[1]}</p>
        <p class="briefing-meta">${MISSION.lines[2]}</p>`;
    }
    el['loadout-modal'].classList.remove('hidden');
    state.loadoutOpen = true;
  }
  
  function closeLoadout() {
    el['loadout-modal'].classList.add('hidden');
    state.loadoutOpen = false;
  }
  
  function renderLoadout() {
    el['loadout-count'].textContent = `${picks.length} / ${SKILL_PICK_COUNT}`;
    el['loadout-grid'].innerHTML = PLAYER_SKILLS.map((skill) => {
      const picked = picks.includes(skill.id);
      const accent = elemColor(skill.element);
      return `<div class="loadout-card ${picked ? 'picked' : ''}" data-id="${skill.id}" style="--accent:${accent}">
        ${picked ? '<span class="pick-badge">已装</span>' : ''}
        <div class="loadout-name">${skill.name}</div>
        <div class="loadout-line">${ELEM_ICON[skill.element]} ${costLabel(skill)} · ${skill.rangeTag} · ${skill.areaTag}</div>
        <div class="loadout-desc">${skill.desc}</div>
      </div>`;
    }).join('');
  
    el['loadout-grid'].querySelectorAll('.loadout-card').forEach((card) => {
      card.addEventListener('click', () => togglePick(card.dataset.id));
    });
  }
  
  function togglePick(id) {
    const i = picks.indexOf(id);
    if (i >= 0) picks.splice(i, 1);
    else if (picks.length >= SKILL_PICK_COUNT) {
      flashHint(`最多带 ${SKILL_PICK_COUNT} 个战技，先取消一个。`, true);
      return;
    } else picks.push(id);
    renderLoadout();
  }
  
  function confirmLoadout() {
    if (picks.length !== SKILL_PICK_COUNT) {
      flashHint(`还要再选 ${SKILL_PICK_COUNT - picks.length} 个战技。`, true);
      return;
    }
    state.playerSkillIds = picks.slice();
    saveLoadout(state.playerSkillIds);
    closeLoadout();
    if (handlers.rebuild) handlers.rebuild();
  }
  
  /* ---------------- 刷新的入口 ---------------- */
  
  function initPanels() {
    buildLegend();
    buildCodex();
  }
  
  function setPanelPicks(ids) { picks = ids; }
  function getPicks() { return picks; }
  
  return { openCodex, closeCodex, updateTileScan, getSavedLoadout, saveLoadout, openLoadout, confirmLoadout, initPanels, setPanelPicks, getPicks };
};

__defs["src/ui.js"] = function () {
  /* ==========================================================================
     界面：HUD、技能栏、战报、装载弹窗、输入绑定
     ========================================================================== */
  
  const { TILE, MAP_W, MAP_H, MAX_RESOURCE, SKILL_PICK_COUNT } = __req("src/config.js");
  const { state, camera } = __req("src/state.js");
  const { PLAYER_SKILLS, getSkillById, resolveSkills, normalizeLoadout, DEFAULT_LOADOUT, costLabel } = __req("src/skills.js");
  const { TERRAIN_META, getResourceRegen } = __req("src/terrain.js");
  const { refreshAim } = __req("src/geometry.js");
  const { worldToTile, screenToWorld, setZoom, panByScreen } = __req("src/camera.js");
  const { getReachableFor } = __req("src/battle.js");
  const { elemColor, estimateDamage, endPlayerTurn, previewTargets } = __req("src/combat.js");
  const { meleeTargets, movePlayerTo, setMode, executeSkill, meleeAttack, guardPlayer } = __req("src/actions.js");
  const { CODEX, CODEX_CATEGORIES, MISSION, missionProgress } = __req("src/codex.js");
  const { el, handlers } = __req("src/ui/shared.js");
  const { setDefaultHint, flashHint, resetHint, clearHintFlash, updateAimHint, updateHoverHint } = __req("src/ui/hints.js");
  const { initPanels, confirmLoadout, openCodex, closeCodex, updateTileScan } = __req("src/ui/panels.js");
  
  let dragging = false;
  let dragMoved = false;
  let dragStart = null;
  let suppressClick = false;
  
  const ELEM_ICON = { charge: '⚡', heat: '🔥' };
  
  function initUI(h) {
    Object.assign(handlers, h);
    [
      'game', 'turn-num', 'phase-text', 'player-name', 'player-mode', 'player-hp-fill', 'player-hp-text',
      'player-charge-pips', 'player-heat-pips', 'player-stab', 'player-terrain', 'enemy-list',
      'log', 'log-count', 'hint', 'skillbar', 'end-turn-btn', 'melee-btn', 'mode-btn', 'guard-btn',
      'restart-btn', 'rebuild-btn', 'loadout-modal', 'loadout-grid', 'loadout-count',
      'loadout-confirm', 'victory-modal', 'victory-title', 'victory-desc', 'victory-stats', 'victory-restart', 'objective-text', 'legend',
      'codex-btn', 'codex-modal', 'codex-list', 'codex-close', 'mission-progress', 'tile-scan'
    ].forEach((id) => { el[id] = document.getElementById(id); });
  
    el['restart-btn'].addEventListener('click', () => handlers.restart && handlers.restart({ fit: true }));
    el['rebuild-btn'].addEventListener('click', () => {
      if (handlers.editLoadout) handlers.editLoadout();
      else if (handlers.rebuild) handlers.rebuild();
    });
    el['loadout-confirm'].addEventListener('click', confirmLoadout);
    el['victory-restart'].addEventListener('click', () => handlers.restart && handlers.restart({ fit: true }));
    el['end-turn-btn'].addEventListener('click', requestEndTurn);
    el['melee-btn'].addEventListener('click', doMelee);
    el['mode-btn'].addEventListener('click', toggleMode);
    el['guard-btn'].addEventListener('click', doGuard);
    el['codex-btn'].addEventListener('click', openCodex);
    el['codex-close'].addEventListener('click', closeCodex);
  
    initPanels();
    bindCanvas();
    bindKeys();
    resetUIState();
  }
  function resetUIState() {
    resetHint();
    if (state.codexOpen) closeCodex();
  }
  
  /* ---------------- 图鉴 / 地砖扫描 ---------------- */
  
  function refreshUI() {
    if (!el.skillbar) return;
    const p = state.player;
    if (!p) return;
  
    el['turn-num'].textContent = state.turn;
    el['phase-text'].textContent = phaseLabel();
    renderPlayer(p);
    renderEnemies();
    renderSkillbar();
    renderLog();
    renderButtons();
    renderMission();
    updateTileScan();
    state.uiDirty = false;
  
    if (state.phase === 'AI_TURN' && flashingHint) {
      flashingHint = false;
      clearTimeout(hintTimer);
      el.hint.classList.remove('warn');
      setDefaultHint();
    }
  }
  
  function phaseLabel() {
    if (state.phase === 'MOVE_PHASE') return state.skipPlayerTurn ? '停机 · 跳过' : '你的回合';
    if (state.phase === 'SKILL_PHASE') return '瞄准中';
    if (state.phase === 'ENEMY_TURN') return '敌方行动';
    if (state.phase === 'GAME_OVER') return '任务结束';
    return '';
  }
  
  function renderMission() {
    const objective = (state.objectives ?? []).find((entry) => entry.kind === 'eliminate-faction');
    const prog = objective
      ? { killed: objective.progress, total: objective.requiredCount }
      : missionProgress(state.enemies || []);
    el['mission-progress'].textContent = `${prog.killed} / ${prog.total}`;
    if (el['objective-text']) {
      const title = objective?.title ?? '清空 B-7 货舱';
      el['objective-text'].textContent = `${title} · ${prog.killed} / ${prog.total}`;
    }
    el['mission-progress'].classList.toggle('done', prog.total > 0 && prog.killed === prog.total);
  }
  
  function renderPlayer(p) {
    const modeName = p.mode === 'mecha' ? '机甲' : '母舰';
    el['player-name'].textContent = p.name;
    el['player-mode'].textContent = modeName;
    el['player-hp-fill'].style.width = `${Math.max(0, (p.hp / p.maxHp) * 100)}%`;
    el['player-hp-fill'].classList.toggle('low', p.hp / p.maxHp < 0.35);
    el['player-hp-text'].textContent = `${Math.max(0, Math.round(p.hp))} / ${p.maxHp}`;
    renderPips(el['player-charge-pips'], 'charge', p.energy.charge);
    renderPips(el['player-heat-pips'], 'heat', p.energy.heat);
  
    el['player-stab'].textContent = `维稳 ${'●'.repeat(p.stab)}${'○'.repeat(p.maxStab - p.stab)}`;
    el['player-stab'].classList.toggle('bad', p.stab <= 1);
  
    const tile = state.map[p.r][p.c];
    const meta = TERRAIN_META[tile.type];
    if (p.mode === 'mecha') {
      el['player-terrain'].textContent = `${meta.name} · 机甲减伤 20%`;
    } else {
      const c = getResourceRegen(tile.type, 'charge');
      const h = getResourceRegen(tile.type, 'heat');
      el['player-terrain'].textContent = `${meta.name} · 每回合 ⚡+${c} 🔥${h >= 0 ? '+' : ''}${h}`;
    }
    if (p.energy.heat >= MAX_RESOURCE) {
      el['player-terrain'].textContent += ' · 过热 −6/回合';
    } else if (p.energy.heat === MAX_RESOURCE - 1) {
      el['player-terrain'].textContent += ' · 热量将满';
    }
    if (p.guarding) el['player-terrain'].textContent += ' · 戒备中';
  }
  
  function renderPips(container, kind, val) {
    let html = '';
    for (let i = 0; i < MAX_RESOURCE; i++) {
      html += `<span class="pip ${kind} ${i < val ? 'on' : ''}"></span>`;
    }
    container.innerHTML = html;
  }
  
  function renderEnemies() {
    el['enemy-list'].innerHTML = state.enemies.map((e) => {
      if (e.alive === false) {
        return `<div class="enemy-card dead">
          <div class="enemy-head"><span class="enemy-dot"></span><span>${e.name}</span><span class="enemy-status">已摧毁</span></div>
        </div>`;
      }
      const visible = state.visible[e.r] && state.visible[e.r][e.c];
      const known = visible || e.ghostTimer > 0;
      const canFire = visible && !!e.intent;
      const status = e.stunned ? '停机'
        : visible ? (e.intent ? `将开火 · ${e.intent.skill.name}` : (canFire ? '已锁定 · 可开火' : '已锁定 · 追踪中'))
        : (e.ghostTimer > 0 ? `信号丢失 · 残影 ${e.ghostTimer}` : '信号丢失');
      const hpPct = Math.max(0, (e.hp / e.maxHp) * 100);
      const hpText = known ? `${Math.max(0, Math.round(e.hp))} / ${e.maxHp}` : '?? / ??';
      const energyPips = known
        ? [0, 1].map((i) => `<span class="pip charge ${i < e.energy.charge ? 'on' : ''}"></span>`).join('') +
          [0, 1].map((i) => `<span class="pip heat ${i < e.energy.heat ? 'on' : ''}"></span>`).join('')
        : '<span class="pip charge"></span><span class="pip charge"></span><span class="pip heat"></span><span class="pip heat"></span>';
      const stabText = known ? `${'●'.repeat(e.stab)}${'○'.repeat(e.maxStab - e.stab)}` : '???';
      return `<div class="enemy-card ${e.alerted ? 'alert' : ''}">
        <div class="enemy-head"><span class="enemy-dot ${e.alerted ? 'alert' : ''}"></span><span>${e.name}</span><span class="enemy-status">${status}</span></div>
        <div class="bar-row">
          <div class="bar"><i class="bar-fill hp" style="width:${hpPct}%"></i></div>
          <span class="bar-num">${hpText}</span>
        </div>
        <div class="pips-row">
          <span class="pips-label">能力</span>
          <div class="pips">${energyPips}</div>
          <span class="enemy-stab" style="margin-left:auto">${stabText}</span>
        </div>
      </div>`;
    }).join('');
  }
  
  function renderSkillbar() {
    const p = state.player;
    const usable = (state.phase === 'MOVE_PHASE' || state.phase === 'SKILL_PHASE') && !state.hasActed;
    el.skillbar.innerHTML = p.loadout.map((skill, i) => {
      const color = elemColor(skill.element);
      const enough = skill.cost <= p.energy[skill.element];
      const selected = state.selectedSkill && state.selectedSkill.id === skill.id;
      const disabled = !enough || !usable;
      const blockReason = !usable ? '本回合已行动' : !enough ? `${ELEM_ICON[skill.element]} 不足` : '';
      return `<div class="skill-card ${selected ? 'selected' : ''} ${disabled ? 'disabled' : ''}" data-id="${skill.id}" style="--accent:${color}">
        <div class="skill-top">
          <span class="skill-name">${skill.name}</span>
          <span class="skill-el ${skill.element}">${ELEM_ICON[skill.element]}</span>
          <span class="skill-cost">${renderCostDots(skill, p)}</span>
        </div>
        <div class="skill-desc">${skill.desc}</div>
        <div class="skill-tags"><span class="tag">${skill.rangeTag}</span><span class="tag">${skill.areaTag}</span>${blockReason ? `<span class="tag low">${blockReason}</span>` : ''}</div>
        <span class="skill-key">${i + 1}</span>
      </div>`;
    }).join('');
  
    el.skillbar.querySelectorAll('.skill-card').forEach((card) => {
      card.addEventListener('click', () => {
        const skill = getSkillById(card.dataset.id);
        if (skill) toggleSkill(skill);
      });
    });
  }
  
  function renderCostDots(skill, p) {
    let html = '';
    for (let i = 0; i < Math.max(1, skill.cost); i++) {
      const on = i < p.energy[skill.element];
      html += `<span class="dot ${on ? skill.element : 'off'}"></span>`;
    }
    return html;
  }
  
  function renderLog() {
    el.log.innerHTML = state.log.map((entry) => `<p class="tone-${entry.tone}">${entry.text}</p>`).join('');
    el['log-count'].textContent = state.log.length;
    el.log.scrollTop = el.log.scrollHeight;
  }
  
  function renderButtons() {
    const p = state.player;
    const busy = state.phase === 'ENEMY_TURN' || state.phase === 'GAME_OVER' || state.hasActed;
    el['end-turn-btn'].disabled = busy;
    el['guard-btn'].disabled = busy || state.phase === 'ENEMY_TURN';
    el['melee-btn'].disabled = !(state.phase === 'MOVE_PHASE' && !state.hasActed && p.mode === 'mecha' && meleeTargets().length > 0);
    el['mode-btn'].disabled = state.phase !== 'MOVE_PHASE' || state.hasModeSwitched || state.hasActed;
    el['mode-btn'].textContent = p.mode === 'mecha' ? '切回母舰 F' : '切换机甲 F';
  }
  
  /* ---------------- 技能选择 ---------------- */
  
  function updateApplicationSkillPreview() {
    if (!handlers.application?.previewSkill || state.phase !== 'SKILL_PHASE' || !state.selectedSkill) return;
    if (!state.hoverTile) {
      state.applicationSkillPreview = null;
      state.coveredTiles = new Map();
      state.aim = null;
      return;
    }
    const preview = handlers.application.previewSkill({
      skill: state.selectedSkill,
      targetCell: state.hoverTile,
    });
    if (!preview?.ok) {
      state.applicationSkillPreview = null;
      state.coveredTiles = new Map();
      state.aim = null;
      return;
    }
    state.applicationSkillPreview = preview.plan ?? null;
    state.coveredTiles = preview.coveredTiles ?? new Map();
    state.aim = preview.aim ?? state.aim;
  }
  
  function toggleSkill(skill) {
    if (state.phase === 'SKILL_PHASE' && state.selectedSkill && state.selectedSkill.id === skill.id) {
      cancelSkill();
      return;
    }
    if (state.phase !== 'MOVE_PHASE' && state.phase !== 'SKILL_PHASE') return;
    if (state.hasActed) { flashHint('本回合已经行动过了。', true); return; }
    if (skill.cost > state.player.energy[skill.element]) {
      flashHint(`${skill.element === 'charge' ? '电荷' : '热量'}不足：${skill.name}需要 ${skill.cost} 点。`, true);
      return;
    }
    state.phase = 'SKILL_PHASE';
    state.selectedSkill = skill;
    state.reachable = [];
    refreshAim();
    updateApplicationSkillPreview();
    setDefaultHint();
    state.uiDirty = true;
  }
  
  function selectSkillById(id) {
    const skill = state.player && state.player.loadout.find((s) => s.id === id);
    if (skill) toggleSkill(skill);
  }
  
  function cancelSkill() {
    state.selectedSkill = null;
    state.aim = null;
    state.coveredTiles = new Map();
    state.applicationSkillPreview = null;
    if (state.phase === 'SKILL_PHASE') {
      state.phase = 'MOVE_PHASE';
      state.reachable = getReachableFor(state.player);
    }
    setDefaultHint();
    state.uiDirty = true;
  }
  
  async function castSelected() {
    const skill = state.selectedSkill;
    const p = state.player;
    if (!skill) return;
    if (skill.cost > p.energy[skill.element]) {
      flashHint(`${skill.element === 'charge' ? '电荷' : '热量'}不足。`, true);
      return;
    }
    refreshAim();
    updateApplicationSkillPreview();
    if (!state.aim) {
      flashHint('没有可用的瞄准点：把鼠标移到目标区域。', true);
      return;
    }
    let result;
    try {
      result = handlers.application?.releaseSkill
        ? await handlers.application.releaseSkill({ skill, aim: state.aim, targetCell: state.hoverTile })
        : executeSkill(p, skill, state.aim);
    } catch (error) {
      flashHint(error?.message ?? '技能提交失败。', true);
      return;
    }
    if (!result.ok) {
      flashHint(result.reason, true);
      return;
    }
    state.selectedSkill = null;
    state.aim = null;
    state.coveredTiles = new Map();
    state.applicationSkillPreview = null;
    state.reachable = [];
    flashHint(`${skill.name} 已施放${result.hits ? '' : '（未命中）'}。`);
    state.uiDirty = true;
  }
  
  /* ---------------- 动作 ---------------- */
  
  async function requestEndTurn() {
    if (state.phase !== 'MOVE_PHASE' && state.phase !== 'SKILL_PHASE') return;
    const idle = !state.hasActed && !state.hasMoved;
    if (state.phase === 'SKILL_PHASE') {
      state.selectedSkill = null;
      state.aim = null;
      state.coveredTiles = new Map();
    }
    if (handlers.application?.endTurn) {
      let result;
      try {
        result = await handlers.application.endTurn({ idle });
      } catch (error) {
        flashHint(error?.message ?? '无法结束当前回合。', true);
        return;
      }
      if (!result?.ok) {
        flashHint(result?.reason ?? '无法结束当前回合。', true);
        return;
      }
      flashHint(result.message ?? (idle ? '回合结束：本回合行动未使用，敌方开始行动。' : '回合结束，敌方开始行动。'));
      state.uiDirty = true;
      return;
    }
    endPlayerTurn();
    flashHint(idle ? '回合结束：本回合行动未使用，敌方开始行动。' : '回合结束，敌方开始行动。');
    state.uiDirty = true;
  }
  
  async function doMelee() {
    let result;
    try {
      result = handlers.application?.melee
        ? await handlers.application.melee()
        : meleeAttack();
    } catch (error) {
      flashHint(error?.message ?? '近战提交失败。', true);
      return;
    }
    if (!result.ok) {
      flashHint(result.reason, true);
      return;
    }
    flashHint(`激光刀命中：${result.target.name} −${result.damage}。`);
    state.uiDirty = true;
  }
  
  async function doGuard() {
    let result;
    try {
      result = handlers.application?.guard
        ? await handlers.application.guard()
        : guardPlayer();
    } catch (error) {
      flashHint(error?.message ?? '戒备提交失败。', true);
      return;
    }
    if (!result.ok) {
      flashHint(result.reason, true);
      return;
    }
    flashHint('戒备：维稳 +1，本回合受伤 −30%，敌方开始行动。');
    state.uiDirty = true;
  }
  
  function toggleMode() {
    const mode = state.player.mode === 'mecha' ? 'ship' : 'mecha';
    if (handlers.application?.transform) {
      const result = handlers.application.transform({ mode });
      if (!result?.ok) {
        flashHint(result?.reason ?? '当前无法切换形态。', true);
        return;
      }
      flashHint(mode === 'mecha' ? '已切换为机甲：移动 3、受伤 −20%，可近战。' : '已切回母舰：移动 4、远程火力。');
      state.uiDirty = true;
      return;
    }
    if (!setMode(mode)) {
      flashHint('当前无法切换形态。', true);
      return;
    }
    flashHint(mode === 'mecha' ? '已切换为机甲：移动 3、受伤 −20%，可近战。' : '已切回母舰：移动 4、远程火力。');
    state.uiDirty = true;
  }
  
  /* ---------------- 画布输入 ---------------- */
  
  function bindCanvas() {
    const canvas = el.game;
  
    canvas.addEventListener('pointerdown', (e) => {
      if (e.button === 2 || e.button === 1) {
        dragging = true;
        dragMoved = false;
        dragStart = { x: e.clientX, y: e.clientY };
        canvas.setPointerCapture(e.pointerId);
      }
    });
  
    canvas.addEventListener('pointermove', (e) => {
      const rect = canvas.getBoundingClientRect();
      const sx = e.clientX - rect.left;
      const sy = e.clientY - rect.top;
      const world = screenToWorld(sx, sy);
      state.mouseWorld = world;
      state.hoverTile = worldToTile(world.x, world.y);
      updateTileScan();
      if (state.phase === 'SKILL_PHASE') {
        refreshAim();
        updateApplicationSkillPreview();
        updateAimHint();
      } else {
        updateHoverHint();
      }
  
      if (dragging && dragStart) {
        const dx = e.clientX - dragStart.x;
        if (Math.abs(dx) + Math.abs(e.clientY - dragStart.y) > 3) dragMoved = true;
        if (dragMoved) {
          panByScreen(-dx, 0);
          dragStart = { x: e.clientX, y: e.clientY };
          suppressClick = true;
        }
      }
    });
  
    canvas.addEventListener('pointerup', (e) => {
      if (e.button === 2 || e.button === 1) {
        dragging = false;
        dragStart = null;
        setDefaultHint();
        return;
      }
      if (suppressClick) { suppressClick = false; return; }
      const rect = canvas.getBoundingClientRect();
      handleWorldClick(screenToWorld(e.clientX - rect.left, e.clientY - rect.top));
    });
  
    canvas.addEventListener('contextmenu', (e) => e.preventDefault());
  
    canvas.addEventListener('wheel', (e) => {
      e.preventDefault();
      const rect = canvas.getBoundingClientRect();
      const anchor = { x: e.clientX - rect.left, y: e.clientY - rect.top };
      const factor = e.deltaY > 0 ? 1 / 1.12 : 1.12;
      setZoom(camera.zoom * factor, anchor);
    }, { passive: false });
  }
  
  function handleWorldClick(world) {
    if (state.loadoutOpen || state.codexOpen || state.phase === 'GAME_OVER' || state.phase === 'ENEMY_TURN') return;
  
    if (state.phase === 'SKILL_PHASE') {
      state.mouseWorld = world;
      state.hoverTile = worldToTile(world.x, world.y);
      updateApplicationSkillPreview();
      void castSelected();
      return;
    }
  
    const tile = worldToTile(world.x, world.y);
    if (!tile) return;
    if (state.hasActed || state.hasMoved) return;
    if (handlers.application?.move) {
      const result = handlers.application.move({ r: tile.r, c: tile.c, world });
      if (!result?.ok) {
        flashHint(result?.reason ?? '该位置不可达。', true);
        return;
      }
      flashHint(result.message ?? '移动计划已提交，结束回合后统一结算。');
      state.uiDirty = true;
      return;
    }
    const result = movePlayerTo(tile.r, tile.c);
    if (!result.ok) {
      if (result.reason) flashHint(result.reason, true);
      return;
    }
    flashHint(`移动到「${TERRAIN_META[state.map[tile.r][tile.c].type].name}」。`);
    state.uiDirty = true;
  }
  
  /* ---------------- 键盘 ---------------- */
  
  function bindKeys() {
    window.addEventListener('keydown', (e) => {
      if (state.loadoutOpen) return;
      if (state.codexOpen) {
        if (e.key === 'Escape' || e.key === 'c' || e.key === 'C') {
          e.preventDefault();
          closeCodex();
        }
        return;
      }
      const tag = (e.target && e.target.tagName) || '';
      if (tag === 'INPUT' || tag === 'TEXTAREA') return;
  
      if (e.key === 'Escape') { cancelSkill(); return; }
      if (e.key === ' ' || e.key === 'Spacebar') { e.preventDefault(); requestEndTurn(); return; }
      if (e.key === 'c' || e.key === 'C') { e.preventDefault(); openCodex(); return; }
      if (e.key === 'f' || e.key === 'F') { toggleMode(); return; }
      if (e.key === 'g' || e.key === 'G') { doGuard(); return; }
      if (e.key === 'r' || e.key === 'R') { doMelee(); return; }
      const n = Number(e.key);
      if (n >= 1 && n <= 4 && state.player) {
        const skill = state.player.loadout[n - 1];
        if (skill) toggleSkill(skill);
      }
    });
  }
  return { initUI, resetUIState, refreshUI, selectSkillById };
};

__defs["src/ai.js"] = function () {
  /* ==========================================================================
     敌方 AI：巡逻 → 发现 → 追击 → 开火；丢失目标后去最后已知位置搜索。
     与玩家使用同一套视野与技能结算，不看剧本。
     ========================================================================== */
  
  const { MAP_W } = __req("src/config.js");
  const { state } = __req("src/state.js");
  const { isUnitInVision } = __req("src/vision.js");
  const { findPath, tileDistance, isTileFree } = __req("src/pathfinding.js");
  const { computeAim, getCoveredTiles, tileCenter } = __req("src/geometry.js");
  const { ENEMY_ABILITIES } = __req("src/skills.js");
  const { getMovement } = __req("src/battle.js");
  
  function affordable(enemy) {
    return enemy.skills
      .map((id) => ENEMY_ABILITIES[id])
      .filter((s) => s && (enemy.energy[s.element] || 0) >= s.cost);
  }
  
  /** 从当前位置是否能命中玩家（用覆盖地砖判定，和玩家技能同一套） */
  function pickEnemyAttack(enemy) {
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
  function planEnemyMove(enemy) {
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
  
  return { pickEnemyAttack, planEnemyMove };
};

__defs["src/intent.js"] = function () {
  /* ==========================================================================
     敌方意图：Into the Breach 式「提交式攻击」
     —— 玩家回合开始时，可见敌机把下回合的火力锁在具体地砖上。
     玩家走开，它就真的打空；不重算、不追着人打。
     ========================================================================== */
  
  const { state } = __req("src/state.js");
  const { pickEnemyAttack } = __req("src/ai.js");
  const { estimateDamage } = __req("src/combat.js");
  const { isUnitVisible } = __req("src/vision.js");
  
  function computeIntents() {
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
  
  function clearIntents() {
    state.intents = [];
    for (const e of state.enemies) if (e) e.intent = null;
  }
  
  
  /**
   * 规则层查询门面：给表现层「这台敌机能不能开火、会打多少」，
   * 不让 view 直接 import ai 的内部选招函数。
   */
  function hoverInfo(enemy) {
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
  
  return { computeIntents, clearIntents, hoverInfo };
};

__defs["src/main.js"] = function () {
  /* ==========================================================================
     启动与主循环：开局 / 敌方回合调度 / 结果弹窗
     ========================================================================== */
  
  const { state, camera } = __req("src/state.js");
  const { initRenderer, render } = __req("src/render.js");
  const { initUI, refreshUI, resetUIState, selectSkillById } = __req("src/ui.js");
  const { openLoadout, getSavedLoadout, openCodex } = __req("src/ui/panels.js");
  const { setDefaultHint } = __req("src/ui/hints.js");
  const { resetGame, finishEnemyPhase, beginUnitTurn, playerTileNote } = __req("src/battle.js");
  const { endPlayerTurn, pushLog } = __req("src/combat.js");
  const { executeSkill } = __req("src/actions.js");
  const { planEnemyMove, pickEnemyAttack } = __req("src/ai.js");
  const { computeIntents, clearIntents } = __req("src/intent.js");
  const { centerCameraOn, fitCamera } = __req("src/camera.js");
  const { updatePlayerVisibility, syncEnemyGhosts } = __req("src/vision.js");
  const { DEFAULT_LOADOUT } = __req("src/skills.js");
  
  const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
  
  let aiRunning = false;
  let resultShown = false;
  
  function boot() {
    const saved = getSavedLoadout();
    state.playerSkillIds = (saved || DEFAULT_LOADOUT).slice();
  
    initRenderer(document.getElementById('game'));
    initUI({
      restart: (opts) => restartGame(opts),
      rebuild: () => restartGame({ fit: true }),
      editLoadout: () => openLoadout()
    });
  
    restartGame({ fit: true });
  
    if (!saved) openLoadout();
  
    requestAnimationFrame(frame);
  }
  
  function restartGame(opts = {}) {
    resetUIState();
    hideResult();
    aiRunning = false;
    state.skipPlayerTurn = false;
  
    resetGame((Date.now() % 100000) | 0);
    computeIntents();
  
    if (opts.fit === false) centerCameraOn(state.player.r, state.player.c);
    else fitCamera();
  
    refreshUI();
    setDefaultHint();
  }
  
  async function runEnemyTurn() {
    if (aiRunning || state.phase !== 'ENEMY_TURN') return;
    aiRunning = true;
  
    for (const enemy of state.enemies) {
      if (state.phase === 'GAME_OVER') break;
      if (enemy.alive === false) continue;
  
      beginUnitTurn(enemy);
      if (enemy.stunned) {
        enemy.stunned = false;
        enemy.stab = 1;
        pushLog(`${enemy.name} 维稳崩溃：停机一回合，跳过行动。`, 'warn');
        state.uiDirty = true;
        await sleep(320);
        continue;
      }
      if (enemy.intent) {
        // 提交式攻击：锁定红格之后不追人；玩家走开就真的打空
        const locked = enemy.intent;
        enemy.intent = null;
        const res = executeSkill(enemy, locked.skill, locked.aim);
        if (res.ok) await sleep(430);
        continue;
      }
  
      const plan = planEnemyMove(enemy);
  
      for (const step of plan.path) {
        if (state.phase === 'GAME_OVER') break;
        state.uiDirty = true;
        await sleep(150);
        enemy.r = step.r;
        enemy.c = step.c;
        updatePlayerVisibility();
        syncEnemyGhosts();
      }
  
      if (state.phase === 'GAME_OVER') break;
  
      // 不立即开火：所有火力都必须在敌方回合结束时锁定成红格，
      // 玩家下一回合有一整步的反应时间——这是 Into the Breach 式承诺。
      if (plan.intent === 'scan') await sleep(150);
    }
  
    if (state.phase !== 'GAME_OVER') {
      finishEnemyPhase();
      computeIntents();
      if (state.skipPlayerTurn) {
        await sleep(1000);
        if (state.phase === 'MOVE_PHASE') {
          clearIntents();
          endPlayerTurn();
        }
      }
    }
  
    aiRunning = false;
    refreshUI();
    setDefaultHint();
    maybeShowResult();
  }
  
  function frame(time) {
    const dt = Math.min(50, frame.last ? time - frame.last : 16);
    frame.last = time;
  
    render(time, dt);
  
    if (state.uiDirty) refreshUI();
  
    if (state.phase === 'ENEMY_TURN' && !aiRunning && !resultShown) {
      runEnemyTurn();
    }
  
    if (state.phase === 'GAME_OVER' && !resultShown) maybeShowResult();
  
    requestAnimationFrame(frame);
  }
  
  function maybeShowResult() {
    if (state.phase !== 'GAME_OVER' || resultShown) return;
    resultShown = true;
    const modal = document.getElementById('victory-modal');
    const title = document.getElementById('victory-title');
    const desc = document.getElementById('victory-desc');
    const win = state.result === 'win';
    title.textContent = win ? 'B-7 已清空' : '曙光号失联';
    desc.textContent = win
      ? '工程组进入货舱，反应堆重启。曙光号恢复航线——下一次，换一套战技再进来。'
      : '船体破损超过临界值。检查一下：是不是把电荷全花在了够不到的地方？';
    const stats = document.getElementById('victory-stats');
    if (stats) {
      const s = state.stats;
      const acc = s.shots ? Math.round((s.hits / s.shots) * 100) : 0;
      const lines = [
        `本局 ${state.turn} 回合 · 出手 ${s.shots} 次 · 命中 ${s.hits} 次（${acc}%）· 击杀 ${s.kills}`,
        `造成 ${s.damageDealt} · 承受 ${s.damageTaken} · 戒备 ${s.guards} 次 · 过热 ${s.overheat} 次`
      ];
      if (s.emptyShots) lines.push(`其中 ${s.emptyShots} 次空放——下一次先确认覆盖格再按左键。`);
      stats.textContent = lines.join('\n');
    }
    modal.classList.remove('hidden');
  }
  
  function hideResult() {
    resultShown = false;
    const modal = document.getElementById('victory-modal');
    if (modal) modal.classList.add('hidden');
  }
  
  window.__pt = {
    state,
    camera,
    restartGame,
    openLoadout,
    openCodex,
    refreshUI,
    selectSkillById,
    runEnemyTurn,
    fitCamera,
    centerCameraOn,
    playerTileNote,
    updateVisibility: updatePlayerVisibility,
    computeIntents
  };
  
  boot();
  
  return {  };
};

  __req("src/main.js");
})();
