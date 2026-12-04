/* PokeTactics bundle —— 由 build.mjs 从 42 个 ES Module 生成，请勿手改。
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

__defs["src/battle/legacy-scenario.js"] = function () {
  /**
   * Pure adapter from the original Space tactical scenario into a versioned DTO.
   *
   * This is a migration boundary only: it does not execute old rules, mutate the
   * source state, or pretend that the current ship-combat Runtime can represent
   * all original mechanics. Coordinates are normalized to x=column, y=row.
   */
  const LEGACY_SCENARIO_SCHEMA = 'space.legacy-scenario.v1';
  
  const { isBlockingTile, getResourceRegen, tileName } = __req("src/terrain.js");
  
  const TERRAIN_KINDS = new Set(['deck', 'grate', 'coolant', 'scorched', 'crate', 'wall']);
  
  function clone(value) {
    if (Array.isArray(value)) return value.map(clone);
    if (value && typeof value === 'object') {
      return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, clone(item)]));
    }
    return value;
  }
  
  function freeze(value) {
    if (Array.isArray(value)) {
      value.forEach(freeze);
      return Object.freeze(value);
    }
    if (value && typeof value === 'object') {
      Object.values(value).forEach(freeze);
      return Object.freeze(value);
    }
    return value;
  }
  
  function coordinate(unit, label) {
    if (!Number.isInteger(unit?.r) || !Number.isInteger(unit?.c)) {
      throw new TypeError(`${label} 必须具有整数 r/c 坐标。`);
    }
    return Object.freeze({ x: unit.c, y: unit.r });
  }
  
  function unitDto(unit, faction, fallbackId) {
    if (!unit || typeof unit !== 'object') throw new TypeError('单位数据不能为空。');
    const id = unit.id ?? fallbackId;
    if (typeof id !== 'string' || id.length === 0) throw new TypeError('单位必须具有稳定 ID。');
    return {
      id,
      faction,
      legacyKind: unit.kind,
      name: unit.name ?? id,
      position: coordinate(unit, id),
      hull: Number.isFinite(unit.hp) ? unit.hp : null,
      maxHull: Number.isFinite(unit.maxHp) ? unit.maxHp : null,
      stability: Number.isFinite(unit.stab) ? unit.stab : null,
      maxStability: Number.isFinite(unit.maxStab) ? unit.maxStab : null,
      resources: {
        charge: Number.isFinite(unit.energy?.charge) ? unit.energy.charge : null,
        heat: Number.isFinite(unit.energy?.heat) ? unit.energy.heat : null,
      },
      movement: Number.isFinite(unit.mov) ? unit.mov : null,
      vision: Number.isFinite(unit.vision) ? unit.vision : null,
      alive: unit.alive !== false,
      stunned: unit.stunned === true,
      form: unit.mode ?? null,
      skillIds: Array.isArray(unit.loadout)
        ? unit.loadout.map((skill) => skill.id).filter(Boolean)
        : Array.isArray(unit.skills) ? [...unit.skills] : [],
      legacyIntent: unit.intent ? clone(unit.intent) : null,
      tacticalState: {
        guarding: unit.guarding === true,
        patrol: Array.isArray(unit.patrol) ? clone(unit.patrol) : [],
        patrolIndex: Number.isInteger(unit.patrolIdx) ? unit.patrolIdx : 0,
        role: unit.role ?? null,
        anchor: unit.anchor ? clone(unit.anchor) : null,
        alerted: unit.alerted === true,
        lastKnown: unit.lastKnown ? clone(unit.lastKnown) : null,
        ghostTimer: Number.isFinite(unit.ghostTimer) ? unit.ghostTimer : 0,
      },
    };
  }
  
  function createLegacyScenarioDto(state, { seed = null, scenarioId = 'legacy-generated' } = {}) {
    if (!state || !Array.isArray(state.map) || state.map.length === 0) {
      throw new TypeError('Legacy state 必须包含非空地图。');
    }
    const height = state.map.length;
    const width = state.map[0]?.length ?? 0;
    if (!width || state.map.some((row) => !Array.isArray(row) || row.length !== width)) {
      throw new TypeError('Legacy 地图必须是规则矩形。');
    }
    if (!state.player) throw new TypeError('Legacy state 缺少玩家单位。');
  
    const terrain = state.map.map((row, y) => row.map((tile, x) => {
      const kind = tile?.type ?? 'deck';
      if (!TERRAIN_KINDS.has(kind)) throw new TypeError(`未知 Legacy 地形类型：${kind}`);
      return {
        id: `tile:${x}:${y}`,
        position: { x, y },
        kind,
        name: tileName(kind),
        blocksMovement: isBlockingTile(kind),
        blocksLineOfSight: isBlockingTile(kind),
        resourceEffects: {
          chargePerTurn: getResourceRegen(kind, 'charge'),
          heatPerTurn: getResourceRegen(kind, 'heat'),
        },
        effects: kind === 'coolant' ? ['conductive-on-electric-hit']
          : kind === 'scorched' ? ['fire-skill-may-create-scorch']
            : kind === 'crate' ? ['beam-blocker', 'knockback-impact-extra-damage'] : [],
      };
    }));
  
    const enemies = (state.enemies ?? []).map((unit, index) =>
      unitDto(unit, 'enemy', unit.id ?? `enemy-${index + 1}`),
    );
  
    const dto = {
      schema: LEGACY_SCENARIO_SCHEMA,
      scenarioId,
      seed,
      source: 'legacy-space-tactics',
      dimensions: { width, height },
      turn: Number.isInteger(state.turn) ? state.turn : 0,
      legacyPhase: state.phase ?? null,
      mode: state.mode ?? state.player.mode ?? 'ship',
      terrain,
      units: [
        unitDto(state.player, 'player', 'player'),
        ...enemies,
      ],
      stats: clone(state.stats ?? {}),
      objectives: [{
        id: 'clear-hostiles',
        kind: 'eliminate-faction',
        faction: 'enemy',
        requiredCount: enemies.filter((unit) => unit.alive).length,
        title: '清除敌方单位',
      }],
      provenance: {
        layout: state.map.spawns?.layout ?? null,
        metrics: clone(state.map.metrics ?? state.map.spawns?.metrics ?? null),
        playerSpawn: clone(state.map.spawns?.player ?? null),
        reactor: clone(state.map.spawns?.reactor ?? null),
        stations: clone(state.map.spawns?.stations ?? []),
        branchRooms: clone(state.map.spawns?.branchRooms ?? []),
        enemySpawns: clone(state.map.spawns?.enemies ?? []),
      },
    };
  
    return freeze(dto);
  }
  
  return { createLegacyScenarioDto, LEGACY_SCENARIO_SCHEMA };
};

__defs["src/battle/terrain-domain.js"] = function () {
  /**
   * Space-owned terrain domain. Definitions preserve original Space terrain
   * semantics; they are not V3 resources or V3 rule contributions.
   */
  const DEFINITIONS = {
    deck: { blocksMovement: false, blocksLineOfSight: false, regen: { charge: 1, heat: 1 }, effects: [] },
    grate: { blocksMovement: false, blocksLineOfSight: false, regen: { charge: 2, heat: 0 }, effects: [] },
    coolant: { blocksMovement: false, blocksLineOfSight: false, regen: { charge: 1, heat: -1 }, effects: ['conductive-on-electric-hit'] },
    scorched: { blocksMovement: false, blocksLineOfSight: false, regen: { charge: 0, heat: 2 }, effects: ['fire-skill-may-create-scorch'] },
    crate: { blocksMovement: true, blocksLineOfSight: true, regen: { charge: 0, heat: 0 }, effects: ['beam-blocker', 'knockback-impact-extra-damage'] },
    wall: { blocksMovement: true, blocksLineOfSight: true, regen: { charge: 0, heat: 0 }, effects: [] },
  };
  
  function freeze(value) {
    if (Array.isArray(value)) { value.forEach(freeze); return Object.freeze(value); }
    if (value && typeof value === 'object') {
      Object.values(value).forEach(freeze);
      return Object.freeze(value);
    }
    return value;
  }
  
  const TERRAIN_KINDS = Object.freeze(Object.keys(DEFINITIONS));
  
  function getTerrainDefinition(kind) {
    const definition = DEFINITIONS[kind];
    if (!definition) {
      const error = new TypeError(`Unknown Space terrain kind: ${kind}`);
      error.code = 'UNKNOWN_TERRAIN_KIND';
      throw error;
    }
    return freeze({ kind, ...structuredClone(definition) });
  }
  
  function createTerrainBoard({ id, cells }) {
    if (typeof id !== 'string' || !id.trim()) throw new TypeError('TerrainBoard id is required.');
    if (!Array.isArray(cells) || cells.length === 0 || !Array.isArray(cells[0]) || cells[0].length === 0) {
      throw new TypeError('TerrainBoard cells must be a non-empty rectangular matrix.');
    }
    const height = cells.length, width = cells[0].length;
    if (cells.some((row) => !Array.isArray(row) || row.length !== width)) {
      throw new TypeError('TerrainBoard cells must be rectangular.');
    }
    const normalized = cells.map((row, y) => row.map((input, x) => {
      const definition = getTerrainDefinition(input?.kind);
      return freeze({
        id: input.id ?? `tile:${x}:${y}`,
        position: { x, y },
        kind: definition.kind,
        blocksMovement: input.blocksMovement ?? definition.blocksMovement,
        blocksLineOfSight: input.blocksLineOfSight ?? definition.blocksLineOfSight,
        resourceEffects: { ...definition.regen, ...(input.resourceEffects ?? {}) },
        effects: [...(input.effects ?? definition.effects)],
      });
    }));
    const board = {
      id, width, height, cells: freeze(normalized),
      contains(position) {
        return Number.isInteger(position?.x) && Number.isInteger(position?.y)
          && position.x >= 0 && position.x < width && position.y >= 0 && position.y < height;
      },
      cellAt(position) {
        if (!this.contains(position)) return null;
        return normalized[position.y][position.x];
      },
      blocksMovement(position) { return this.cellAt(position)?.blocksMovement ?? true; },
      blocksLineOfSight(position) { return this.cellAt(position)?.blocksLineOfSight ?? true; },
    };
    return Object.freeze(board);
  }
  
  
  /** Bresenham LOS; origin and target cells do not themselves occlude the ray. */
  function hasTerrainLineOfSight(board, from, to) {
    if (!board || typeof board.blocksLineOfSight !== 'function'
      || !board.contains(from) || !board.contains(to)) return false;
    let x = from.x, y = from.y;
    const dx = Math.abs(to.x - from.x), dy = Math.abs(to.y - from.y);
    const sx = from.x < to.x ? 1 : -1;
    const sy = from.y < to.y ? 1 : -1;
    let error = dx - dy;
    while (x !== to.x || y !== to.y) {
      const twice = 2 * error;
      if (twice > -dy) { error -= dy; x += sx; }
      if (twice < dx) { error += dx; y += sy; }
      if (x === to.x && y === to.y) return true;
      if (board.blocksLineOfSight({ x, y })) return false;
    }
    return true;
  }
  
  
  /**
   * Return a new immutable TerrainBoard with selected cells changed to a
   * different terrain kind. Dynamic terrain changes replace the board snapshot;
   * previously published read models remain immutable.
   */
  function replaceTerrainCells(board, positions, nextKind, { onlyKinds = [] } = {}) {
    if (!board || !Array.isArray(board.cells) || !Array.isArray(positions)) {
      throw new TypeError('replaceTerrainCells requires a TerrainBoard and position array.');
    }
    const definition = getTerrainDefinition(nextKind);
    const selected = new Set(positions.map((position) => {
      if (!Number.isInteger(position?.x) || !Number.isInteger(position?.y)
        || !board.contains(position)) throw new TypeError('Terrain change position is outside the board.');
      return `${position.x},${position.y}`;
    }));
    const cells = board.cells.map((row) => row.map((cell) => {
      const key = `${cell.position.x},${cell.position.y}`;
      if (!selected.has(key) || (onlyKinds.length > 0 && !onlyKinds.includes(cell.kind))) {
        return {
          id: cell.id,
          kind: cell.kind,
          blocksMovement: cell.blocksMovement,
          blocksLineOfSight: cell.blocksLineOfSight,
          resourceEffects: { ...cell.resourceEffects },
          effects: [...cell.effects],
        };
      }
      return { id: cell.id, kind: definition.kind };
    }));
    return createTerrainBoard({ id: board.id, cells });
  }
  
  return { getTerrainDefinition, createTerrainBoard, hasTerrainLineOfSight, replaceTerrainCells, TERRAIN_KINDS };
};

__defs["src/battle/legacy-runtime-adapter.js"] = function () {
  const { LEGACY_SCENARIO_SCHEMA } = __req("src/battle/legacy-scenario.js");
  const { createTerrainBoard } = __req("src/battle/terrain-domain.js");
  
  /**
   * Adapts validated legacy scenario content to the current Space battle entity
   * shape. It intentionally does not invent weapons or translate charge/heat to
   * V3 liquids. Weapon/skill execution remains a later migration step.
   */
  function createLegacyRuntimeOptions(scenario, {
    battleId = scenario?.scenarioId ?? 'legacy-battle',
    roundLength,
    pulseTimes,
    kMax,
  } = {}) {
    if (scenario?.schema !== LEGACY_SCENARIO_SCHEMA) {
      throw new TypeError('Unsupported legacy scenario schema.');
    }
    if (!Number.isInteger(roundLength) || roundLength <= 0
      || !Array.isArray(pulseTimes) || pulseTimes.length === 0
      || !Number.isInteger(kMax) || kMax < 0) {
      throw new TypeError('Legacy Runtime adapter requires explicit roundLength, pulseTimes and kMax.');
    }
    const terrainBoard = createTerrainBoard({
      id: `${scenario.scenarioId}:terrain`,
      cells: scenario.terrain.map((row) => row.map((cell) => ({
        id: cell.id,
        kind: cell.kind,
        blocksMovement: cell.blocksMovement,
        blocksLineOfSight: cell.blocksLineOfSight,
        resourceEffects: {
          charge: cell.resourceEffects?.chargePerTurn ?? 0,
          heat: cell.resourceEffects?.heatPerTurn ?? 0,
        },
        effects: cell.effects ?? [],
      }))),
    });
    const ships = scenario.units.filter((unit) => unit.alive).map((unit) => {
      const hull = Math.max(1, unit.hull ?? unit.maxHull ?? 1);
      const maxHull = Math.max(hull, unit.maxHull ?? hull);
      return {
        id: unit.id,
        team: unit.faction === 'player' ? 'A' : 'B',
        hull,
        maxHull,
        shield: 0,
        maxShield: 0,
        position: { ...unit.position },
        weapon: null,
        stability: unit.stability,
        maxStability: unit.maxStability,
        resources: { ...unit.resources },
        movement: unit.movement,
        vision: unit.vision,
        legacyKind: unit.legacyKind,
        mode: unit.form,
        skillIds: [...unit.skillIds],
        tacticalState: structuredClone(unit.tacticalState),
      };
    });
    if (ships.length < 2 || !ships.some((ship) => ship.team === 'A') || !ships.some((ship) => ship.team === 'B')) {
      throw new TypeError('Legacy battle requires at least one living player unit and one living enemy unit.');
    }
    return {
      battleId, ships, terrainBoard, roundLength, pulseTimes: [...pulseTimes], kMax,
      objectives: structuredClone(scenario.objectives ?? []),
      scenarioMetadata: {
        scenarioId: scenario.scenarioId,
        seed: scenario.seed,
        provenance: structuredClone(scenario.provenance ?? null),
        stats: structuredClone(scenario.stats ?? {}),
      },
    };
  }
  
  return { createLegacyRuntimeOptions };
};

__defs["src/battle/enemy-attack-planning.js"] = function () {
  const ENEMY_ABILITIES = Object.freeze({
    laser: Object.freeze({ id: 'laser', name: '激光炮', element: 'charge', cost: 1, shape: 'beam', length: 5, width: 0.6, power: 10, range: 5, mode: 'damage' }),
    missile: Object.freeze({ id: 'missile', name: '导弹', element: 'heat', cost: 1, shape: 'circle', radius: 1.6, power: 14, range: 6, mode: 'damage_stab', stabLoss: 1 }),
    plasma: Object.freeze({ id: 'plasma', name: '等离子炮', element: 'heat', cost: 2, shape: 'circle', radius: 1.8, power: 18, range: 7, mode: 'damage_stab', stabLoss: 1 }),
  });
  
  const distance = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
  const pointSegmentDistance = (p, a, b) => {
    const dx = b.x - a.x, dy = b.y - a.y;
    const length2 = dx * dx + dy * dy;
    const t = length2 === 0 ? 0 : Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / length2));
    return Math.hypot(p.x - (a.x + t * dx), p.y - (a.y + t * dy));
  };
  const circleRectOverlap = (cx, cy, radius, x, y) => {
    const nx = Math.max(x, Math.min(cx, x + 1));
    const ny = Math.max(y, Math.min(cy, y + 1));
    return (cx - nx) ** 2 + (cy - ny) ** 2 <= radius ** 2;
  };
  const segmentsIntersect = (a, b, c, d) => {
    const denominator = (b.x - a.x) * (d.y - c.y) - (b.y - a.y) * (d.x - c.x);
    if (Math.abs(denominator) < 1e-9) return false;
    const t = ((c.x - a.x) * (d.y - c.y) - (c.y - a.y) * (d.x - c.x)) / denominator;
    const u = ((c.x - a.x) * (b.y - a.y) - (c.y - a.y) * (b.x - a.x)) / denominator;
    return t >= 0 && t <= 1 && u >= 0 && u <= 1;
  };
  const segmentSegmentDistance = (a, b, c, d) => {
    if (segmentsIntersect(a, b, c, d)) return 0;
    return Math.min(
      pointSegmentDistance(a, c, d), pointSegmentDistance(b, c, d),
      pointSegmentDistance(c, a, b), pointSegmentDistance(d, a, b),
    );
  };
  const capsuleRectOverlap = (a, b, radius, x, y) => {
    const corners = [{ x, y }, { x: x + 1, y }, { x: x + 1, y: y + 1 }, { x, y: y + 1 }];
    const inside = (p) => p.x >= x && p.x <= x + 1 && p.y >= y && p.y <= y + 1;
    if (inside(a) || inside(b)) return true;
    for (let index = 0; index < 4; index++) {
      if (segmentSegmentDistance(a, b, corners[index], corners[(index + 1) % 4]) <= radius) return true;
    }
    return false;
  };
  
  function computeAim(enemy, player, skill, grid) {
    const origin = { x: enemy.position.x + 0.5, y: enemy.position.y + 0.5 };
    const target = { x: player.position.x + 0.5, y: player.position.y + 0.5 };
    if (skill.shape === 'circle') {
      let dx = target.x - origin.x, dy = target.y - origin.y;
      const d = Math.hypot(dx, dy);
      if (d > skill.range && d > 0) { dx = dx / d * skill.range; dy = dy / d * skill.range; }
      return { kind: 'circle', center: { x: origin.x + dx, y: origin.y + dy }, radius: skill.radius };
    }
    let dx = target.x - origin.x, dy = target.y - origin.y;
    let d = Math.hypot(dx, dy);
    if (d < 0.001) { dx = 1; dy = 0; d = 1; }
    const ux = dx / d, uy = dy / d;
    const maxLength = skill.length;
    let blocked = maxLength;
    for (let t = 0.2; t <= maxLength; t += 0.2) {
      const point = { x: origin.x + ux * t, y: origin.y + uy * t };
      const cell = { x: Math.floor(point.x), y: Math.floor(point.y) };
      if (!grid.isInside(cell) || grid.isBlocked(cell)) { blocked = Math.max(0, t - 0.2); break; }
    }
    const length = Math.max(0.35, Math.min(maxLength, d, blocked));
    return { kind: 'beam', a: origin, b: { x: origin.x + ux * length, y: origin.y + uy * length }, width: skill.width };
  }
  
  function coveredCells(aim, grid) {
    const cells = [];
    for (let y = 0; y < grid.height; y++) {
      for (let x = 0; x < grid.width; x++) {
        const hit = aim.kind === 'circle'
          ? circleRectOverlap(aim.center.x, aim.center.y, aim.radius, x, y)
          : capsuleRectOverlap(aim.a, aim.b, aim.width / 2, x, y);
        if (hit) cells.push({ x, y });
      }
    }
    return cells;
  }
  
  function deepFreeze(value) {
    if (Array.isArray(value)) { value.forEach(deepFreeze); return Object.freeze(value); }
    if (value && typeof value === 'object') { Object.values(value).forEach(deepFreeze); return Object.freeze(value); }
    return value;
  }
  
  /** Pure enemy attack/Telegraph selection; the returned target is a locked snapshot. */
  function planLegacyEnemyAttack({ enemy, player, grid } = {}) {
    if (!enemy || !player || !grid?.hasLineOfSight) return null;
    const distanceInTiles = Math.max(Math.abs(enemy.position.x - player.position.x), Math.abs(enemy.position.y - player.position.y));
    if (distanceInTiles > (enemy.vision ?? 0) || !grid.hasLineOfSight(enemy.position, player.position)) return null;
    const resources = enemy.resources ?? {};
    const available = (enemy.skillIds ?? [])
      .map((id) => ENEMY_ABILITIES[id])
      .filter((skill) => skill && (resources[skill.element] ?? 0) >= skill.cost)
      .sort((a, b) => b.power - a.power);
    for (const skill of available) {
      const aim = computeAim(enemy, player, skill, grid);
      const tiles = coveredCells(aim, grid);
      if (!tiles.some((tile) => tile.x === player.position.x && tile.y === player.position.y)) continue;
      let damage = skill.power * (enemy.stability === 2 ? 0.7 : 1);
      if (player.mode === 'mecha') damage *= 0.8;
      if (player.tacticalState?.guarding) damage *= 0.7;
      damage = Math.max(1, Math.round(damage));
      return deepFreeze({
        enemyId: enemy.id,
        skillId: skill.id,
        skillName: skill.name,
        element: skill.element,
        cost: skill.cost,
        damage,
        stabilityLoss: skill.stabLoss ?? 0,
        targetId: player.id,
        lockedTargetPosition: { ...player.position },
        aim,
        coveredTiles: tiles,
      });
    }
    return null;
  }
  
  
  
  
  
  
  return { planLegacyEnemyAttack, ENEMY_ABILITIES, computeLegacySkillAim, getCoveredGridCells };
};

__defs["src/battle/player-skill-planning.js"] = function () {
  const { computeLegacySkillAim, getCoveredGridCells } = __req("src/battle/enemy-attack-planning.js");
  
  const LEGACY_PLAYER_SKILLS = Object.freeze([
    { id: 'arc', name: '电弧', element: 'charge', cost: 1, shape: 'beam', length: 5, width: 0.8, power: 24, range: 5, mode: 'damage', bonusVs: 'coolant', bonusMul: 1.5 },
    { id: 'blink', name: '相位闪现', element: 'charge', cost: 1, shape: 'beam', length: 4, width: 0.9, power: 18, range: 4, mode: 'dash' },
    { id: 'emp', name: '电磁脉冲', element: 'charge', cost: 2, shape: 'circle', radius: 2, power: 14, range: 6, mode: 'damage_stab', stabLoss: 1 },
    { id: 'storm', name: '雷暴', element: 'charge', cost: 3, shape: 'circle', radius: 3, power: 44, range: 7, mode: 'damage' },
    { id: 'flame', name: '火焰喷射', element: 'heat', cost: 1, shape: 'beam', length: 6, width: 1, power: 30, range: 6, mode: 'damage_scorch', scorch: true },
    { id: 'incendiary', name: '燃烧弹', element: 'heat', cost: 2, shape: 'circle', radius: 2, power: 24, range: 7, mode: 'damage_scorch', scorch: true },
    { id: 'core', name: '熔核炮', element: 'heat', cost: 4, shape: 'circle', radius: 2.5, power: 56, range: 9, mode: 'damage_knockback', knockback: 2 },
    { id: 'vent', name: '泄压', element: 'heat', cost: 0, shape: 'circle', radius: 2, power: 8, range: 0, mode: 'vent', heatRelief: 2 },
  ].map((skill) => Object.freeze(skill)));
  
  const freeze = (value) => {
    if (Array.isArray(value)) { value.forEach(freeze); return Object.freeze(value); }
    if (value && typeof value === 'object') { Object.values(value).forEach(freeze); return Object.freeze(value); }
    return value;
  };
  
  function planLegacyPlayerSkill({ player, skillId, targetCell = null, enemies = [], grid } = {}) {
    if (!player || !grid || !Array.isArray(enemies)) throw new TypeError('Player skill planner requires player, enemies and grid.');
    if (player.mode === 'mecha') return null;
    const skill = LEGACY_PLAYER_SKILLS.find((entry) => entry.id === skillId);
    if (!skill || !(player.skillIds ?? []).includes(skillId)) return null;
    if ((player.resources?.[skill.element] ?? 0) < skill.cost) return null;
    if (skill.id !== 'vent' && (!Number.isInteger(targetCell?.x) || !Number.isInteger(targetCell?.y)
      || !grid.isInside(targetCell))) return null;
  
    const aimTarget = skill.id === 'vent'
      ? player.position
      : { x: targetCell.x, y: targetCell.y };
    if (skill.id !== 'vent'
      && Math.max(Math.abs(aimTarget.x - player.position.x), Math.abs(aimTarget.y - player.position.y)) > skill.range) return null;
    const aim = computeLegacySkillAim(player, { position: aimTarget }, skill, grid);
    if (!aim) return null;
    const coveredTiles = getCoveredGridCells(aim, grid);
    const targets = skill.id === 'vent'
      ? enemies.filter((unit) => coveredTiles.some((tile) => tile.x === unit.position.x && tile.y === unit.position.y))
      : enemies.filter((unit) => unit.status !== 'destroyed'
        && coveredTiles.some((tile) => tile.x === unit.position.x && tile.y === unit.position.y));
  
    const targetEffects = targets.map((target) => {
      const terrain = grid.terrainAt(target.position);
      const bonus = skill.bonusVs && terrain?.kind === skill.bonusVs ? skill.bonusMul : 1;
      let damage = Math.round(skill.power * bonus);
      if (player.stability === 2) damage = Math.round(damage * 0.7);
      if (target.mode === 'mecha') damage = Math.round(damage * 0.8);
      return freeze({
        targetId: target.id,
        damage: Math.max(1, damage),
        stabilityLoss: skill.stabLoss ?? 0,
        knockback: skill.mode === 'damage_knockback' ? skill.knockback : 0,
      });
    });
  
    let dashLanding = null;
    if (skill.mode === 'dash' && aim.kind === 'beam') {
      const dx = Math.sign(aim.b.x - aim.a.x), dy = Math.sign(aim.b.y - aim.a.y);
      const steps = Math.max(1, Math.floor(Math.hypot(aim.b.x - aim.a.x, aim.b.y - aim.a.y)));
      const occupied = new Set(enemies.filter((unit) => unit.status !== 'destroyed')
        .map((unit) => `${unit.position.x},${unit.position.y}`));
      dashLanding = { ...player.position };
      for (let step = 1; step <= steps; step++) {
        const next = { x: player.position.x + dx * step, y: player.position.y + dy * step };
        if (!grid.isInside(next) || grid.isBlocked(next) || occupied.has(`${next.x},${next.y}`)) break;
        dashLanding = next;
      }
    }
  
    return freeze({
      skillId,
      name: skill.name,
      element: skill.element,
      cost: skill.cost,
      aim,
      coveredTiles,
      targetEffects,
      scorchTiles: skill.scorch ? coveredTiles : [],
      dashLanding,
      heatRelief: skill.heatRelief ?? 0,
    });
  }
  
  return { planLegacyPlayerSkill, LEGACY_PLAYER_SKILLS };
};

__defs["src/battle/movement.js"] = function () {
  const { hasTerrainLineOfSight } = __req("src/battle/terrain-domain.js");
  const MOVEMENT_STATE = Object.freeze({
    Ready: 'ready',
    Active: 'active',
    Blocked: 'blocked',
    Completed: 'completed'
  });
  
  const MOVEMENT_REASON = Object.freeze({
    InvalidGrid: 'INVALID_GRID',
    InvalidRoute: 'INVALID_ROUTE',
    UnknownCell: 'UNKNOWN_CELL',
    BlockedCell: 'BLOCKED_CELL',
    OccupiedDestination: 'OCCUPIED_DESTINATION',
    TooEarly: 'TOO_EARLY',
    InvalidState: 'INVALID_STATE'
  });
  
  class MovementError extends Error {
    constructor(code, message, details = {}) {
      super(message);
      this.name = 'MovementError';
      this.code = code;
      this.details = details;
    }
  }
  
  function nonEmpty(value, name) {
    if (typeof value !== 'string' || value.trim() === '') {
      throw new MovementError(MOVEMENT_REASON.InvalidRoute, `${name} 必须是非空字符串。`, { field: name });
    }
  }
  
  function positiveInteger(value, name) {
    if (!Number.isInteger(value) || value <= 0) {
      throw new MovementError(MOVEMENT_REASON.InvalidRoute, `${name} 必须是正整数。`, { field: name });
    }
  }
  
  function keyOf(position) {
    return `${position.x},${position.y}`;
  }
  
  function createGrid({ id, width, height, blocked = [], terrainBoard = null }) {
    nonEmpty(id, 'id');
    positiveInteger(width, 'width');
    positiveInteger(height, 'height');
    if (!Array.isArray(blocked)) {
      throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'blocked 必须是坐标数组。');
    }
    if (terrainBoard && (terrainBoard.width !== width || terrainBoard.height !== height)) {
      throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'TerrainBoard dimensions must match the movement grid.');
    }
    const blockedKeys = new Set();
    for (const cell of blocked) {
      if (!Number.isInteger(cell?.x) || !Number.isInteger(cell?.y)) {
        throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'blocked 坐标必须是整数。', { cell });
      }
      if (cell.x < 0 || cell.x >= width || cell.y < 0 || cell.y >= height) {
        throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'blocked 坐标必须位于网格内。', { cell });
      }
      blockedKeys.add(keyOf(cell));
    }
    return Object.freeze({
      id,
      width,
      height,
      blocked: Object.freeze([...blockedKeys]),
      isInside: (position) => Number.isInteger(position?.x) && Number.isInteger(position?.y) && position.x >= 0 && position.x < width && position.y >= 0 && position.y < height,
      isBlocked: (position) => blockedKeys.has(keyOf(position)) || Boolean(terrainBoard?.blocksMovement(position)),
      blocksLineOfSight: (position) => terrainBoard ? terrainBoard.blocksLineOfSight(position) : blockedKeys.has(keyOf(position)),
      hasLineOfSight: (from, to) => hasTerrainLineOfSight(
        terrainBoard ?? {
          contains: (position) => Number.isInteger(position?.x) && Number.isInteger(position?.y)
            && position.x >= 0 && position.x < width && position.y >= 0 && position.y < height,
          blocksLineOfSight: (position) => blockedKeys.has(keyOf(position)),
        },
        from,
        to,
      ),
      terrainAt: (position) => terrainBoard?.cellAt(position) ?? null
    });
  }
  
  function createRoute({ id, actorId, waypoints }) {
    nonEmpty(id, 'id');
    nonEmpty(actorId, 'actorId');
    if (!Array.isArray(waypoints) || waypoints.length < 2) {
      throw new MovementError(MOVEMENT_REASON.InvalidRoute, '路线至少需要两个 waypoint。');
    }
    const cells = waypoints.map((point, index) => {
      if (!Number.isInteger(point?.x) || !Number.isInteger(point?.y)) {
        throw new MovementError(MOVEMENT_REASON.InvalidRoute, `waypoint ${index} 坐标必须是整数。`);
      }
      return Object.freeze({ x: point.x, y: point.y });
    });
    for (let index = 1; index < cells.length; index += 1) {
      const previous = cells[index - 1];
      const current = cells[index];
      const distance = Math.abs(previous.x - current.x) + Math.abs(previous.y - current.y);
      if (distance !== 1) {
        throw new MovementError(MOVEMENT_REASON.InvalidRoute, `waypoint ${index - 1}→${index} 不是正交相邻格。`);
      }
    }
    return Object.freeze({
      id,
      actorId,
      waypoints: Object.freeze(cells)
    });
  }
  
  class MovementPlan {
    #grid;
    #route;
    #segmentBTU;
    #segments;
    #index = 0;
    #position;
    #state = MOVEMENT_STATE.Ready;
    #reason = null;
  
    constructor({ route, grid, segmentBTU, startBTU = 0 }) {
      if (!route || !Array.isArray(route.waypoints)) {
        throw new MovementError(MOVEMENT_REASON.InvalidRoute, 'MovementPlan 需要有效路线。');
      }
      if (!grid || typeof grid.isInside !== 'function' || typeof grid.isBlocked !== 'function') {
        throw new MovementError(MOVEMENT_REASON.InvalidGrid, 'MovementPlan 需要有效网格。');
      }
      positiveInteger(segmentBTU, 'segmentBTU');
      if (!Number.isInteger(startBTU) || startBTU < 0) {
        throw new MovementError(MOVEMENT_REASON.InvalidRoute, 'startBTU 必须是大于等于 0 的整数。');
      }
      for (const [index, cell] of route.waypoints.entries()) {
        if (!grid.isInside(cell)) {
          throw new MovementError(MOVEMENT_REASON.UnknownCell, `waypoint ${index} 不在网格内。`, { cell });
        }
        if (grid.isBlocked(cell)) {
          throw new MovementError(MOVEMENT_REASON.BlockedCell, `waypoint ${index} 是不可通行格。`, { cell });
        }
      }
      this.#grid = grid;
      this.#route = route;
      this.#segmentBTU = segmentBTU;
      this.#position = route.waypoints[0];
      this.#segments = Object.freeze(
        route.waypoints.slice(1).map((to, index) =>
          Object.freeze({
            index,
            from: route.waypoints[index],
            to,
            startBTU: startBTU + index * segmentBTU,
            endBTU: startBTU + (index + 1) * segmentBTU
          })
        )
      );
    }
  
    get id() {
      return this.#route.id;
    }
  
    get actorId() {
      return this.#route.actorId;
    }
  
    get grid() {
      return this.#grid;
    }
  
    get route() {
      return this.#route;
    }
  
    get segments() {
      return this.#segments;
    }
  
    get position() {
      return this.#position;
    }
  
    get state() {
      return this.#state;
    }
  
    get reason() {
      return this.#reason;
    }
  
    get currentSegment() {
      return this.#segments[this.#index] ?? null;
    }
  
    get committedSegments() {
      return this.#index;
    }
  
    attemptNext({ btu, blocked = false, occupied = false }) {
      if (this.#state === MOVEMENT_STATE.Completed) {
        throw new MovementError(MOVEMENT_REASON.InvalidState, '移动计划已经完成。');
      }
      if (!Number.isInteger(btu) || btu < 0) {
        throw new MovementError(MOVEMENT_REASON.InvalidRoute, 'btu 必须是大于等于 0 的整数。');
      }
      const segment = this.currentSegment;
      if (!segment) {
        throw new MovementError(MOVEMENT_REASON.InvalidState, '移动计划没有待执行段。');
      }
      if (btu < segment.endBTU) {
        throw new MovementError(MOVEMENT_REASON.TooEarly, `当前段要到 BTU ${segment.endBTU} 才能提交。`, {
          btu,
          endBTU: segment.endBTU
        });
      }
      if (blocked || occupied) {
        this.#state = MOVEMENT_STATE.Blocked;
        this.#reason = blocked ? MOVEMENT_REASON.BlockedCell : MOVEMENT_REASON.OccupiedDestination;
        return this.snapshot();
      }
      this.#position = segment.to;
      this.#index += 1;
      this.#reason = null;
      this.#state = this.#index === this.#segments.length ? MOVEMENT_STATE.Completed : MOVEMENT_STATE.Active;
      return this.snapshot();
    }
  
    snapshot() {
      return Object.freeze({
        id: this.#route.id,
        actorId: this.#route.actorId,
        state: this.#state,
        reason: this.#reason,
        position: Object.freeze({ ...this.#position }),
        currentSegment: this.currentSegment ? Object.freeze({ ...this.currentSegment }) : null,
        committedSegments: this.#index,
        totalSegments: this.#segments.length,
        segments: this.#segments
      });
    }
  }
  
  
  
  
  /**
   * Deterministic four-way shortest path over the authoritative movement grid.
   * Returned path includes the start cell and is empty only when start == goal.
   */
  function findGridPath(grid, start, goal, { occupied = [], maxSteps = Infinity } = {}) {
    if (!grid?.isInside?.(start) || !grid.isInside(goal)
      || grid.isBlocked(start) || grid.isBlocked(goal)
      || !Number.isInteger(maxSteps) && maxSteps !== Infinity || maxSteps < 0) return null;
    const occupiedKeys = new Set(occupied.map(keyOf));
    const startKey = keyOf(start), goalKey = keyOf(goal);
    if (startKey === goalKey) return Object.freeze([Object.freeze({ ...start })]);
    if (occupiedKeys.has(goalKey)) return null;
    const directions = [[0, -1], [1, 0], [0, 1], [-1, 0]];
    const queue = [{ x: start.x, y: start.y }];
    const previous = new Map([[startKey, null]]);
    const distances = new Map([[startKey, 0]]);
    let head = 0;
    while (head < queue.length) {
      const current = queue[head++];
      const currentKey = keyOf(current);
      const currentDistance = distances.get(currentKey);
      if (currentDistance >= maxSteps) continue;
      for (const [dx, dy] of directions) {
        const next = { x: current.x + dx, y: current.y + dy };
        if (!grid.isInside(next) || grid.isBlocked(next)) continue;
        const nextKey = keyOf(next);
        if (previous.has(nextKey) || occupiedKeys.has(nextKey)) continue;
        previous.set(nextKey, current);
        distances.set(nextKey, currentDistance + 1);
        if (nextKey === goalKey) {
          const path = [next];
          let cursor = current;
          while (cursor) {
            path.push(cursor);
            cursor = previous.get(keyOf(cursor));
          }
          return Object.freeze(path.reverse().map((point) => Object.freeze(point)));
        }
        queue.push(next);
      }
    }
    return null;
  }
  
  return { createGrid, createRoute, findGridPath, MovementPlan, MOVEMENT_STATE, MOVEMENT_REASON, MovementError };
};

__defs["src/battle/enemy-planning.js"] = function () {
  const { findGridPath } = __req("src/battle/movement.js");
  
  function freeze(value) {
    if (Array.isArray(value)) { value.forEach(freeze); return Object.freeze(value); }
    if (value && typeof value === 'object') { Object.values(value).forEach(freeze); return Object.freeze(value); }
    return value;
  }
  
  function position(value) {
    return Number.isInteger(value?.x) && Number.isInteger(value?.y);
  }
  
  function normalizeLegacyPosition(value) {
    if (position(value)) return { x: value.x, y: value.y };
    if (Number.isInteger(value?.r) && Number.isInteger(value?.c)) return { x: value.c, y: value.r };
    return null;
  }
  
  function chebyshev(a, b) {
    return Math.max(Math.abs(a.x - b.x), Math.abs(a.y - b.y));
  }
  
  function legacyMovementAllowance(unit) {
    const base = unit?.mode === 'mecha' ? 3
      : unit?.legacyKind === 'player' ? 4
        : Number.isFinite(unit?.movement) ? unit.movement : Number.POSITIVE_INFINITY;
    if (Number.isFinite(unit?.stability) && unit.stability <= 1) return 0;
    if (unit?.stability === 2) return Math.max(0, base - 1);
    return Number.isFinite(base) ? Math.max(0, base) : base;
  }
  
  /**
   * Pure first-stage migration of the original patrol/search/guard movement
   * decision. It emits intent data only; it never writes an entity position.
   * Attack selection/Telegraph resolution remains a separate planner stage.
   */
  function planLegacyEnemyMovement({ enemy, player, grid, otherUnits = [] } = {}) {
    if (!enemy || !position(enemy.position) || !grid?.isInside?.(enemy.position)) {
      throw new TypeError('Enemy planner requires an enemy with a valid position and grid.');
    }
    const state = enemy.tacticalState ?? {};
    const nextState = structuredClone(state);
    nextState.anchor = normalizeLegacyPosition(nextState.anchor);
    nextState.lastKnown = normalizeLegacyPosition(nextState.lastKnown);
    const seesPlayer = Boolean(player && position(player.position)
      && chebyshev(enemy.position, player.position) <= (enemy.vision ?? 0)
      && grid.hasLineOfSight(enemy.position, player.position));
  
    if (seesPlayer) {
      nextState.alerted = true;
      nextState.lastKnown = { ...player.position };
    }
  
    let goal = null;
    let intent = 'idle';
    if (seesPlayer) {
      goal = player.position;
      intent = 'hunt';
    } else if (nextState.alerted && position(nextState.lastKnown)) {
      goal = nextState.lastKnown;
      intent = 'search';
    } else if (nextState.role === 'guard' && position(nextState.anchor)) {
      if (chebyshev(enemy.position, nextState.anchor) > 0) {
        goal = nextState.anchor;
        intent = 'guard-return';
      } else {
        return Object.freeze({ intent: 'guard', path: Object.freeze([]), tacticalState: freeze(nextState) });
      }
    } else if (Array.isArray(nextState.patrol) && nextState.patrol.length > 0) {
      const patrolIndex = Number.isInteger(nextState.patrolIndex) ? nextState.patrolIndex : 0;
      const target = nextState.patrol[patrolIndex % nextState.patrol.length];
      if (Number.isInteger(target?.r) && Number.isInteger(target?.c)) {
        goal = { x: target.c, y: target.r };
        intent = 'patrol';
      }
    }
  
    if (!goal || !position(goal) || !grid.isInside(goal)) {
      return Object.freeze({ intent, path: Object.freeze([]), tacticalState: freeze(nextState) });
    }
  
    if (chebyshev(enemy.position, goal) === 0) {
      if (!seesPlayer && nextState.alerted) {
        nextState.alerted = false;
        nextState.lastKnown = null;
      }
      if (intent === 'patrol' && nextState.patrol?.length) {
        const index = Number.isInteger(nextState.patrolIndex) ? nextState.patrolIndex : 0;
        nextState.patrolIndex = (index + 1) % nextState.patrol.length;
      }
      return Object.freeze({ intent: 'scan', path: Object.freeze([]), tacticalState: freeze(nextState) });
    }
  
    const occupiedUnits = otherUnits.filter((unit) => unit.id !== enemy.id
      && unit.id !== player?.id && unit.status !== 'destroyed');
    const occupied = occupiedUnits.map((unit) => unit.position).filter(position);
    const allowance = legacyMovementAllowance(enemy);
    const fullPath = findGridPath(grid, enemy.position, goal, { occupied });
    const path = fullPath && allowance > 0
      ? fullPath.slice(0, allowance + 1).filter((point, index, points) =>
        index === 0 || (!occupied.some((cell) => cell.x === point.x && cell.y === point.y)
          && !(seesPlayer && point.x === player.position.x && point.y === player.position.y)))
      : [];
    return Object.freeze({
      intent,
      path: Object.freeze(path.map((point) => Object.freeze({ ...point }))),
      tacticalState: freeze(nextState),
    });
  }
  
  return { legacyMovementAllowance, planLegacyEnemyMovement };
};

__defs["src/battle/pulse.js"] = function () {
  /* ==========================================================================
     Battle Runtime P2：固定系统脉冲与 K 额度
  
     本模块只实现“脉冲何时发生、谁有资格、是否请求 Tick、额度如何消耗”，
     不实现 V3 Tick 本身，也不实现战术行动、资源仲裁或胜负结算。
  
     刻意不提供默认值：
     - roundLength、pulseTimes、kMax 都必须显式传入；
     - 每回合 K 由 kForRound 锁定，没有隐藏的 Kmax 推导；
     - 不读墙钟、不依赖 setTimeout / Date.now。
  
     已确认语义：
     - K 小于脉冲数时采用“前 K 次有资格的脉冲”前段集中；
     - 无资格跳过、不消耗 K，也不补执行；
     - K 用尽后本回合不再请求 Tick；
     - 同一脉冲的资格来自一次快照，不随请求过程改变；
     - Tick 请求必须有稳定 RequestId；
     - Accepted 扣 K；Rejected 不扣；Unknown 不得当作拒绝；
     - Accepted 结果尚未进入 Inbox 时，禁止推进到下一脉冲。
     ========================================================================== */
  
  class BattlePulseError extends Error {
    constructor(code, message) {
      super(message);
      this.name = 'BattlePulseError';
      this.code = code;
    }
  }
  
  /**
   * 创建显式脉冲配置。没有默认回合长度、脉冲时刻或 K 上限。
   *
   * pulseTimes 是“一个回合内部”的脉冲 BTU 偏移，必须严格递增、唯一、
   * 位于 [0, roundLength)。本模块不替设计决定 L/P/N。
   *
   * @param {{ roundLength: number, pulseTimes: number[], kMax: number }} input
   */
  function createPulseConfig(input) {
    if (!input || typeof input !== 'object') {
      throw new BattlePulseError('INVALID_CONFIG', '脉冲配置必须是对象。');
    }
  
    const { roundLength, pulseTimes, kMax } = input;
  
    if (!Number.isInteger(roundLength) || roundLength <= 0) {
      throw new BattlePulseError('INVALID_CONFIG', 'roundLength 必须是正整数 BTU。');
    }
    if (!Array.isArray(pulseTimes) || pulseTimes.length === 0) {
      throw new BattlePulseError('INVALID_CONFIG', 'pulseTimes 必须是非空数组。');
    }
    if (!Number.isInteger(kMax) || kMax < 0) {
      throw new BattlePulseError('INVALID_CONFIG', 'kMax 必须是非负整数。');
    }
  
    let previous = -1;
    for (const btu of pulseTimes) {
      if (!Number.isInteger(btu) || btu <= 0 || btu >= roundLength) {
        throw new BattlePulseError(
          'INVALID_CONFIG',
          `脉冲 BTU 必须是 (0, ${roundLength}) 内的整数，不能与 RoundStart 重叠：${btu}`
        );
      }
      if (btu <= previous) {
        throw new BattlePulseError('INVALID_CONFIG', 'pulseTimes 必须严格递增且唯一。');
      }
      previous = btu;
    }
  
    return Object.freeze({
      roundLength,
      pulseTimes: Object.freeze([...pulseTimes]),
      kMax
    });
  }
  
  const REQUEST_STATUSES = new Set(['accepted', 'rejected', 'unknown']);
  
  function normalizeRequestResult(result) {
    if (typeof result === 'string') return { status: result, payload: null };
    if (!result || typeof result !== 'object') {
      throw new BattlePulseError('INVALID_REQUEST_RESULT', 'requestTick 必须返回状态对象或状态字符串。');
    }
    if (!REQUEST_STATUSES.has(result.status)) {
      throw new BattlePulseError(
        'INVALID_REQUEST_RESULT',
        `未知 Tick 请求状态：${String(result.status)}`
      );
    }
    return {
      status: result.status,
      payload: result.payload === undefined ? null : cloneValue(result.payload)
    };
  }
  
  function cloneValue(value) {
    if (Array.isArray(value)) return value.map(cloneValue);
    if (value && typeof value === 'object') {
      const out = {};
      for (const key of Object.keys(value)) out[key] = cloneValue(value[key]);
      return out;
    }
    return value;
  }
  
  function freezeValue(value) {
    if (Array.isArray(value)) {
      for (const item of value) freezeValue(item);
      return Object.freeze(value);
    }
    if (value && typeof value === 'object') {
      for (const key of Object.keys(value)) freezeValue(value[key]);
      return Object.freeze(value);
    }
    return value;
  }
  
  class BattlePulseDriver {
    /**
     * @param {{ roundLength: number, pulseTimes: number[], kMax: number }} config
     * @param {{
     *   ships: Array<string | { id: string }>,
     *   isEligible: (shipId: string, context: {
     *     btu: number,
     *     pulseId: string,
     *     roundIndex: number,
     *     pulseIndex: number
     *   }) => boolean,
     *   requestTick: (request: {
     *     requestId: string,
     *     shipId: string,
     *     btu: number,
     *     pulseId: string,
     *     roundIndex: number,
     *     pulseIndex: number
     *   }) => { status: 'accepted'|'rejected'|'unknown', payload?: unknown } | string,
     *   kForRound?: (shipId: string, roundIndex: number) => number
     * }} options
     */
    constructor(config, options) {
      if (!config || typeof config !== 'object') {
        throw new BattlePulseError('INVALID_CONFIG', 'BattlePulseDriver 需要显式配置。');
      }
      if (!options || typeof options !== 'object') {
        throw new BattlePulseError('INVALID_OPTIONS', 'BattlePulseDriver 需要显式的 ships/callbacks。');
      }
  
      const { roundLength, pulseTimes, kMax } = config;
      if (!Number.isInteger(roundLength) || roundLength <= 0) {
        throw new BattlePulseError('INVALID_CONFIG', 'roundLength 必须是正整数 BTU。');
      }
      if (!Array.isArray(pulseTimes) || pulseTimes.length === 0) {
        throw new BattlePulseError('INVALID_CONFIG', 'pulseTimes 必须是非空数组。');
      }
      if (!Number.isInteger(kMax) || kMax < 0) {
        throw new BattlePulseError('INVALID_CONFIG', 'kMax 必须是非负整数。');
      }
  
      const { ships, isEligible, requestTick, kForRound } = options;
      if (!Array.isArray(ships) || ships.length === 0) {
        throw new BattlePulseError('INVALID_OPTIONS', 'ships 必须是非空数组。');
      }
      if (typeof isEligible !== 'function') {
        throw new BattlePulseError('INVALID_OPTIONS', 'isEligible 必须是函数。');
      }
      if (typeof requestTick !== 'function') {
        throw new BattlePulseError('INVALID_OPTIONS', 'requestTick 必须是函数。');
      }
      if (kForRound !== undefined && typeof kForRound !== 'function') {
        throw new BattlePulseError('INVALID_OPTIONS', 'kForRound 必须是函数。');
      }
  
      this.config = Object.freeze({
        roundLength,
        pulseTimes: Object.freeze([...pulseTimes]),
        kMax
      });
  
      this._ships = [];
      const seenShips = new Set();
      for (const ship of ships) {
        const id = typeof ship === 'string' ? ship : ship && ship.id;
        if (typeof id !== 'string' || id.length === 0) {
          throw new BattlePulseError('INVALID_OPTIONS', '每个 ship 必须有非空 id。');
        }
        if (seenShips.has(id)) {
          throw new BattlePulseError('INVALID_OPTIONS', `ship id 重复：${id}`);
        }
        seenShips.add(id);
        this._ships.push(id);
      }
      this._shipSet = seenShips;
  
      this._isEligible = isEligible;
      this._requestTick = requestTick;
      this._kForRound = kForRound;
  
      this._roundIndex = 0;
      this._pulseIndex = 0;
      this._kRemaining = new Map();
      this._requests = new Map();
      this._inbox = new Map();
      this._pendingRequests = new Set();
      this._unknownRequests = new Set();
      this._awaitingRoundAdvance = false;
      this._closed = false;
  
      this._lockRoundK();
    }
  
    get currentBTU() {
      return this._roundIndex * this.config.roundLength + this._pulseTimes[this._pulseIndex];
    }
  
    get roundIndex() {
      return this._roundIndex;
    }
  
    get pulseIndex() {
      return this._pulseIndex;
    }
  
    get closed() {
      return this._closed;
    }
  
    get pendingRequestIds() {
      return Object.freeze([...this._pendingRequests]);
    }
  
    get unknownRequestIds() {
      return Object.freeze([...this._unknownRequests]);
    }
  
    get inbox() {
      return freezeValue(cloneValue([...this._inbox.values()]));
    }
  
    get _pulseTimes() {
      return this.config.pulseTimes;
    }
  
    kRemaining(shipId) {
      this._requireShip(shipId);
      return this._kRemaining.get(shipId);
    }
  
    /**
     * 处理当前脉冲。成功返回该脉冲的确定性结果；若仍有 Accepted 未进入
     * Inbox 或 Unknown 未对账，则不推进任何状态并抛出 PULSE_BARRIER。
     */
    runPulse() {
      if (this._closed) {
        throw new BattlePulseError('BATTLE_CLOSED', '战斗终局屏障已关闭，不能继续运行脉冲。');
      }
      if (this._pendingRequests.size > 0 || this._unknownRequests.size > 0) {
        throw new BattlePulseError(
          'PULSE_BARRIER',
          '仍有 Tick 请求未完成/未对账，不能推进到下一脉冲。'
        );
      }
      if (this._awaitingRoundAdvance) this.advanceRound();
  
      const btu = this.currentBTU;
      const pulseId = `${btu}:pulse`;
      const roundIndex = this._roundIndex;
      const pulseIndex = this._pulseIndex;
      const context = Object.freeze({ btu, pulseId, roundIndex, pulseIndex });
  
      // 资格必须来自本脉冲的一次快照；回调只读，结果冻结。
      const eligibility = new Map();
      for (const shipId of this._ships) {
        const value = this._isEligible(shipId, context);
        if (typeof value !== 'boolean') {
          throw new BattlePulseError('INVALID_ELIGIBILITY', `isEligible(${shipId}) 必须返回布尔值。`);
        }
        eligibility.set(shipId, value);
      }
      Object.freeze(eligibility);
  
      const requests = [];
      for (const shipId of this._ships) {
        if (!eligibility.get(shipId)) continue;
        const remaining = this._kRemaining.get(shipId);
        if (remaining <= 0) continue;
  
        const requestId = `pulse:${btu}:${shipId}`;
        let request = this._requests.get(requestId);
        if (!request) {
          const normalized = normalizeRequestResult(
            this._requestTick({
              requestId,
              shipId,
              btu,
              pulseId,
              roundIndex,
              pulseIndex
            })
          );
          request = Object.freeze({
            requestId,
            shipId,
            btu,
            pulseId,
            roundIndex,
            pulseIndex,
            status: normalized.status,
            payload: freezeValue(normalized.payload)
          });
          this._requests.set(requestId, request);
  
          if (request.status === 'accepted') {
            this._kRemaining.set(shipId, remaining - 1);
            this._pendingRequests.add(requestId);
          } else if (request.status === 'unknown') {
            this._unknownRequests.add(requestId);
          }
        }
        requests.push(request);
      }
  
      const result = Object.freeze({
        btu,
        pulseId,
        roundIndex,
        pulseIndex,
        eligibility: freezeValue(cloneValue(Object.fromEntries(eligibility))),
        requests: Object.freeze(requests),
        kRemaining: freezeValue(cloneValue(Object.fromEntries(this._kRemaining)))
      });
  
      this._advancePulse();
      return result;
    }
  
    /**
     * Commit the next round boundary after the final pulse has drained.
     * K is re-locked from kForRound for the new round; unused K never carries.
     */
    advanceRound() {
      if (this._closed) {
        throw new BattlePulseError('BATTLE_CLOSED', '战斗终局屏障已关闭，不能进入下一回合。');
      }
      if (!this._awaitingRoundAdvance) {
        throw new BattlePulseError('ROUND_NOT_READY', '当前回合的最后脉冲尚未完成。');
      }
      if (this._pendingRequests.size > 0 || this._unknownRequests.size > 0) {
        throw new BattlePulseError('PULSE_BARRIER', 'Tick 请求尚未完成/对账，不能进入下一回合。');
      }
      this._roundIndex += 1;
      this._pulseIndex = 0;
      this._awaitingRoundAdvance = false;
      this._lockRoundK();
      return Object.freeze({
        roundIndex: this._roundIndex,
        btu: this.currentBTU,
        kRemaining: freezeValue(cloneValue(Object.fromEntries(this._kRemaining))),
      });
    }
  
    /**
     * 对账 Unknown 请求。adapter 之后确认 Accepted/Rejected 时使用；
     * 已经确定的请求不能被改写成另一种状态。
     */
    resolveRequest(requestId, status, payload = null) {
      if (!REQUEST_STATUSES.has(status)) {
        throw new BattlePulseError('INVALID_REQUEST_RESULT', `未知 Tick 请求状态：${String(status)}`);
      }
      const request = this._requests.get(requestId);
      if (!request) {
        throw new BattlePulseError('UNKNOWN_REQUEST', `不存在请求：${requestId}`);
      }
      if (request.status !== 'unknown') {
        throw new BattlePulseError(
          'REQUEST_ALREADY_RESOLVED',
          `请求 ${requestId} 已确定为 ${request.status}，不能改写。`
        );
      }
  
      const resolved = Object.freeze({
        ...request,
        status,
        payload: payload === null ? null : freezeValue(cloneValue(payload))
      });
      this._requests.set(requestId, resolved);
      if (status !== 'unknown') {
        this._unknownRequests.delete(requestId);
      }
  
      if (status === 'accepted') {
        const remaining = this._kRemaining.get(request.shipId);
        if (remaining <= 0) {
          throw new BattlePulseError('K_EXHAUSTED', `飞船 ${request.shipId} 的 K 已耗尽，不能接受该请求。`);
        }
        this._kRemaining.set(request.shipId, remaining - 1);
        this._pendingRequests.add(requestId);
      }
  
      return resolved;
    }
  
    /**
     * 把 Accepted 请求的结果写入 Space 可观察 Inbox。写入后解除该请求的屏障。
     */
    commitInbox(requestId, result) {
      const request = this._requests.get(requestId);
      if (!request) {
        throw new BattlePulseError('UNKNOWN_REQUEST', `不存在请求：${requestId}`);
      }
      if (request.status !== 'accepted') {
        throw new BattlePulseError(
          'REQUEST_NOT_ACCEPTED',
          `请求 ${requestId} 不是 Accepted，不能写入 Inbox。`
        );
      }
      if (this._inbox.has(requestId)) {
        throw new BattlePulseError('INBOX_DUPLICATE', `请求 ${requestId} 的 Inbox 结果已存在。`);
      }
  
      const record = Object.freeze({
        requestId,
        shipId: request.shipId,
        btu: request.btu,
        pulseId: request.pulseId,
        roundIndex: request.roundIndex,
        pulseIndex: request.pulseIndex,
        result: freezeValue(cloneValue(result))
      });
      this._inbox.set(requestId, record);
      this._pendingRequests.delete(requestId);
      return record;
    }
  
    close() {
      this._closed = true;
    }
  
    snapshot() {
      return freezeValue({
        btu: this.currentBTU,
        roundIndex: this._roundIndex,
        awaitingRoundAdvance: this._awaitingRoundAdvance,
        pulseIndex: this._pulseIndex,
        closed: this._closed,
        kRemaining: cloneValue(Object.fromEntries(this._kRemaining)),
        requests: cloneValue([...this._requests.values()]),
        inbox: cloneValue([...this._inbox.values()]),
        pendingRequestIds: [...this._pendingRequests],
        unknownRequestIds: [...this._unknownRequests]
      });
    }
  
    _lockRoundK() {
      for (const shipId of this._ships) {
        const value = this._kForRound
          ? this._kForRound(shipId, this._roundIndex)
          : this.config.kMax;
        if (!Number.isInteger(value) || value < 0) {
          throw new BattlePulseError('INVALID_K', `飞船 ${shipId} 的 K 必须是非负整数。`);
        }
        this._kRemaining.set(shipId, value);
      }
    }
  
    _advancePulse() {
      if (this._pulseIndex + 1 < this._pulseTimes.length) {
        this._pulseIndex += 1;
        return;
      }
      // 最后一脉冲不能立即切回合：必须等 Accepted 结果进入 Inbox、Unknown 对账完成。
      this._awaitingRoundAdvance = true;
    }
  
    _requireShip(shipId) {
      if (!this._shipSet.has(shipId)) {
        throw new BattlePulseError('UNKNOWN_SHIP', `未知飞船：${shipId}`);
      }
    }
  }
  
  return { createPulseConfig, BattlePulseError, BattlePulseDriver };
};

__defs["src/battle/timeline.js"] = function () {
  /* ==========================================================================
     Battle Runtime P1：逻辑时间内核
  
     本模块只实现“可重复的时间与事件调度”，不实现移动、武器、技能、V3 Tick
     或任何战术效果。它刻意不提供默认回合长度、因果阶段表或脉冲参数：这些
     首版规则尚未冻结，必须由配置显式传入，不能在代码里猜。
  
     边界：
     - 只有整数 BTU，不读墙钟时间，不依赖 setTimeout / Date.now / 帧率。
     - 同一 BTU、同一 CausalPhase 的事件组成一个 ResolutionBatch。
     - 批次内按 stableKey 排序；stableKey 在待处理事件中必须唯一。
     - 事件身份（id）全局唯一，重复投递被拒绝。
     - close() 是终局屏障：关闭后不再接受新事件，但已接受事件仍可 drain。
     ========================================================================== */
  
  class BattleTimelineError extends Error {
    constructor(code, message) {
      super(message);
      this.name = 'BattleTimelineError';
      this.code = code;
    }
  }
  
  /**
   * 创建显式的时间配置。没有默认值，调用方必须给出首版规则。
   *
   * @param {{ roundLength: number, causalPhases: string[] }} input
   */
  function createBattleConfig(input) {
    if (!input || typeof input !== 'object') {
      throw new BattleTimelineError('INVALID_CONFIG', '时间配置必须是对象。');
    }
  
    const { roundLength, causalPhases } = input;
  
    if (!Number.isInteger(roundLength) || roundLength <= 0) {
      throw new BattleTimelineError('INVALID_CONFIG', 'roundLength 必须是正整数 BTU。');
    }
  
    if (!Array.isArray(causalPhases) || causalPhases.length === 0) {
      throw new BattleTimelineError('INVALID_CONFIG', 'causalPhases 必须是非空数组。');
    }
  
    const seen = new Set();
    for (const phase of causalPhases) {
      if (typeof phase !== 'string' || phase.length === 0) {
        throw new BattleTimelineError('INVALID_CONFIG', 'causalPhase 必须是非空字符串。');
      }
      if (seen.has(phase)) {
        throw new BattleTimelineError('INVALID_CONFIG', `causalPhase 重复：${phase}`);
      }
      seen.add(phase);
    }
  
    return Object.freeze({
      roundLength,
      causalPhases: Object.freeze([...causalPhases])
    });
  }
  
  /**
   * 创建一个待调度事件。事件在进入队列时会被复制并冻结，调用方之后修改
   * payload 不会改变已调度事件。
   *
   * @param {{
   *   id: string,
   *   btu: number,
   *   phase: string,
   *   type: string,
   *   stableKey?: string,
   *   payload?: unknown
   * }} input
   */
  function createScheduledEvent(input) {
    if (!input || typeof input !== 'object') {
      throw new BattleTimelineError('INVALID_EVENT', '事件必须是对象。');
    }
  
    const { id, btu, phase, type, stableKey, payload = null } = input;
  
    if (typeof id !== 'string' || id.length === 0) {
      throw new BattleTimelineError('INVALID_EVENT', '事件 id 必须是非空字符串。');
    }
    if (!Number.isInteger(btu) || btu < 0) {
      throw new BattleTimelineError('INVALID_EVENT', `事件 ${id} 的 btu 必须是非负整数。`);
    }
    if (typeof phase !== 'string' || phase.length === 0) {
      throw new BattleTimelineError('INVALID_EVENT', `事件 ${id} 的 phase 必须是非空字符串。`);
    }
    if (typeof type !== 'string' || type.length === 0) {
      throw new BattleTimelineError('INVALID_EVENT', `事件 ${id} 的 type 必须是非空字符串。`);
    }
  
    const key = stableKey === undefined ? id : stableKey;
    if (typeof key !== 'string' || key.length === 0) {
      throw new BattleTimelineError('INVALID_EVENT', `事件 ${id} 的 stableKey 必须是非空字符串。`);
    }
  
    return Object.freeze({
      id,
      btu,
      phase,
      type,
      stableKey: key,
      payload: freezeValue(cloneValue(payload))
    });
  }
  
  function cloneValue(value) {
    if (Array.isArray(value)) return value.map(cloneValue);
    if (value && typeof value === 'object') {
      const out = {};
      for (const key of Object.keys(value)) out[key] = cloneValue(value[key]);
      return out;
    }
    return value;
  }
  
  function freezeValue(value) {
    if (Array.isArray(value)) {
      for (const item of value) freezeValue(item);
      return Object.freeze(value);
    }
    if (value && typeof value === 'object') {
      for (const key of Object.keys(value)) freezeValue(value[key]);
      return Object.freeze(value);
    }
    return value;
  }
  
  class BattleTimeline {
    /**
     * @param {{ roundLength: number, causalPhases: string[] }} config
     */
    constructor(config) {
      this.config = config;
      this._phaseIndex = new Map(config.causalPhases.map((phase, index) => [phase, index]));
      this._btu = 0;
      this._lastPhaseIndex = -1;
      this._sequence = 0;
      this._events = [];
      this._ids = new Set();
      this._pendingKeys = new Set();
      this._closed = false;
    }
  
    get currentBTU() {
      return this._btu;
    }
  
    get roundIndex() {
      return Math.floor(this._btu / this.config.roundLength);
    }
  
    get roundStartBTU() {
      return this.roundIndex * this.config.roundLength;
    }
  
    get roundEndBTU() {
      return this.roundStartBTU + this.config.roundLength;
    }
  
    get closed() {
      return this._closed;
    }
  
    get pendingCount() {
      return this._events.length;
    }
  
    /**
     * 关闭终局屏障：不再接受新事件，但已接受事件仍可被 drain。
     */
    close() {
      this._closed = true;
    }
  
    /**
     * 调度单个事件。失败零副作用。
     */
    schedule(input) {
      this.scheduleBatch([input]);
    }
  
    /**
     * 原子调度一批事件：任何一个失败，全部不进入队列。
     */
    scheduleBatch(inputs) {
      if (!Array.isArray(inputs) || inputs.length === 0) {
        throw new BattleTimelineError('INVALID_EVENT', 'scheduleBatch 需要至少一个事件。');
      }
      if (this._closed) {
        throw new BattleTimelineError('BATTLE_CLOSED', '战斗终局屏障已关闭，不能调度新事件。');
      }
  
      const prepared = [];
      const newIds = new Set();
      const newKeys = new Set();
  
      for (const input of inputs) {
        const event = createScheduledEvent(input);
  
        if (this._phaseIndex.get(event.phase) === undefined) {
          throw new BattleTimelineError(
            'UNKNOWN_PHASE',
            `事件 ${event.id} 使用未知因果阶段：${event.phase}`
          );
        }
        if (event.btu < this._btu) {
          throw new BattleTimelineError(
            'BTU_IN_PAST',
            `事件 ${event.id} 的 BTU ${event.btu} 早于当前 BTU ${this._btu}。`
          );
        }
        const phaseIndex = this._phaseIndex.get(event.phase);
        if (event.btu === this._btu && phaseIndex <= this._lastPhaseIndex) {
          throw new BattleTimelineError(
            'PHASE_IN_PAST',
            `事件 ${event.id} 的因果阶段 ${event.phase} 已早于或等于当前阶段。`
          );
        }
        if (this._ids.has(event.id) || newIds.has(event.id)) {
          throw new BattleTimelineError('DUPLICATE_EVENT_ID', `事件 id 重复：${event.id}`);
        }
        if (this._pendingKeys.has(event.stableKey) || newKeys.has(event.stableKey)) {
          throw new BattleTimelineError(
            'DUPLICATE_STABLE_KEY',
            `待处理事件 stableKey 重复：${event.stableKey}`
          );
        }
  
        newIds.add(event.id);
        newKeys.add(event.stableKey);
        prepared.push(event);
      }
  
      for (const event of prepared) {
        this._ids.add(event.id);
        this._pendingKeys.add(event.stableKey);
        this._sequence += 1;
        this._events.push(Object.freeze({ ...event, sequence: this._sequence }));
      }
    }
  
    /**
     * Cancel one pending event. Event identity remains reserved for the lifetime
     * of the timeline, preventing a cancelled id from being reused.
     */
    cancel(eventId) {
      const index = this._events.findIndex((event) => event.id === eventId);
      if (index < 0) return false;
      const [event] = this._events.splice(index, 1);
      this._pendingKeys.delete(event.stableKey);
      return true;
    }
  
    /**
     * 预览下一个 ResolutionBatch（同一 BTU + 同一 CausalPhase），不消费。
     * 没有事件时返回 null。
     */
    peekBatch() {
      if (this._events.length === 0) return null;
  
      this._events.sort(compareEvents(this._phaseIndex));
      const first = this._events[0];
      const btu = first.btu;
      const phase = first.phase;
      const phaseIndex = this._phaseIndex.get(phase);
      const batch = [];
  
      for (const event of this._events) {
        if (event.btu !== btu) break;
        if (event.phase !== phase) break;
        if (this._phaseIndex.get(event.phase) !== phaseIndex) break;
        batch.push(event);
      }
  
      const roundBefore = this.roundIndex;
      const roundAfter = Math.floor(btu / this.config.roundLength);
      return Object.freeze({
        batchId: `${btu}:${phase}`,
        btu,
        phase,
        roundIndex: roundAfter,
        roundBoundary: roundAfter !== roundBefore,
        events: Object.freeze(batch)
      });
    }
  
    /**
     * 取出下一个批次并提交消费。仅在消费者已准备好处理时调用。
     */
    nextBatch() {
      const batch = this.peekBatch();
      if (batch === null) return null;
      this._commitBatch(batch);
      return batch;
    }
  
    /**
     * 运行一个批次；处理器抛异常时批次仍留在队列中，允许重试或上层记录。
     * 这是与 nextBatch 的关键区别。
     */
    runNextBatch(handler) {
      if (typeof handler !== 'function') {
        throw new BattleTimelineError('INVALID_HANDLER', 'runNextBatch 需要处理函数。');
      }
      const batch = this.peekBatch();
      if (batch === null) return null;
      handler(batch);
      this._commitBatch(batch);
      return batch;
    }
  
    _commitBatch(batch) {
      const phaseIndex = this._phaseIndex.get(batch.phase);
      this._btu = batch.btu;
      this._lastPhaseIndex = phaseIndex;
      const ids = new Set(batch.events.map((event) => event.id));
      this._events = this._events.filter((event) => !ids.has(event.id));
      for (const event of batch.events) this._pendingKeys.delete(event.stableKey);
    }
  
    /**
     * 只读检查，不消费事件。
     */
    peek() {
      if (this._events.length === 0) return null;
      const sorted = [...this._events].sort(compareEvents(this._phaseIndex));
      return sorted[0];
    }
  
    /**
     * 可序列化快照。事件已冻结，但仍返回数组副本，避免外部替换容器。
     */
    snapshot() {
      return Object.freeze({
        currentBTU: this._btu,
        roundIndex: this.roundIndex,
        closed: this._closed,
        sequence: this._sequence,
        events: Object.freeze([...this._events])
      });
    }
  }
  
  function compareEvents(phaseIndex) {
    return (left, right) => {
      if (left.btu !== right.btu) return left.btu - right.btu;
      const leftPhase = phaseIndex.get(left.phase);
      const rightPhase = phaseIndex.get(right.phase);
      if (leftPhase !== rightPhase) return leftPhase - rightPhase;
      if (left.stableKey < right.stableKey) return -1;
      if (left.stableKey > right.stableKey) return 1;
      return left.sequence - right.sequence;
    };
  }
  
  return { createBattleConfig, createScheduledEvent, BattleTimelineError, BattleTimeline };
};

__defs["src/battle/combat.js"] = function () {
  /**
   * Deterministic combat resolution for the Space battle vertical slice.
   *
   * This module owns hull/shield state, projectile facts and simultaneous effect
   * batches. It does not own time (use BattleTimeline), V3 orders, or rendering.
   */
  
  const COMBAT_REASON = Object.freeze({
    INVALID_SHIP: 'INVALID_SHIP',
    INVALID_WEAPON: 'INVALID_WEAPON',
    INVALID_PROJECTILE: 'INVALID_PROJECTILE',
    INVALID_EFFECT: 'INVALID_EFFECT',
    UNKNOWN_TARGET: 'UNKNOWN_TARGET',
    TARGET_DESTROYED: 'TARGET_DESTROYED',
    OUT_OF_RANGE: 'OUT_OF_RANGE',
  });
  
  class CombatError extends Error {
    constructor(code, message, details = {}) {
      super(message);
      this.name = 'CombatError';
      this.code = code;
      this.details = details;
    }
  }
  
  const SHIP_STATUS = Object.freeze({
    Operational: 'operational',
    Destroyed: 'destroyed',
  });
  
  const numeric = (value, name, { min = 0 } = {}) => {
    if (!Number.isFinite(value) || value < min) {
      throw new CombatError(COMBAT_REASON.INVALID_SHIP, `${name} 必须是不小于 ${min} 的有限数字。`, {
        field: name,
      });
    }
  };
  
  const id = (value, name) => {
    if (typeof value !== 'string' || value.trim() === '') {
      throw new CombatError(COMBAT_REASON.INVALID_SHIP, `${name} 必须是非空字符串。`, {
        field: name,
      });
    }
    return value;
  };
  
  function createWeapon(input) {
    if (!input || typeof input !== 'object') {
      throw new CombatError(COMBAT_REASON.INVALID_WEAPON, '武器定义必须是对象。');
    }
    id(input.id, 'weapon.id');
    numeric(input.damage, 'weapon.damage', { min: 1 });
    numeric(input.shieldDamage ?? input.damage, 'weapon.shieldDamage', { min: 0 });
    numeric(input.range, 'weapon.range', { min: 0 });
    numeric(input.projectileBTU ?? 1, 'weapon.projectileBTU', { min: 0 });
    return Object.freeze({
      id: input.id,
      damage: input.damage,
      shieldDamage: input.shieldDamage ?? input.damage,
      range: input.range,
      projectileBTU: input.projectileBTU ?? 1,
    });
  }
  
  function createDefense(input = {}) {
    numeric(input.reduction ?? 0, 'defense.reduction', { min: 0 });
    numeric(input.charges ?? 0, 'defense.charges', { min: 0 });
    return Object.freeze({
      reduction: input.reduction ?? 0,
      charges: input.charges ?? 0,
    });
  }
  
  function createShip(input) {
    if (!input || typeof input !== 'object') {
      throw new CombatError(COMBAT_REASON.INVALID_SHIP, '飞船定义必须是对象。');
    }
    id(input.id, 'ship.id');
    if (!['A', 'B'].includes(input.team)) {
      throw new CombatError(COMBAT_REASON.INVALID_SHIP, 'ship.team 必须是 A 或 B。', {
        field: 'ship.team',
      });
    }
    numeric(input.hull, 'ship.hull', { min: 1 });
    numeric(input.maxHull ?? input.hull, 'ship.maxHull', { min: 1 });
    numeric(input.shield ?? 0, 'ship.shield', { min: 0 });
    numeric(input.maxShield ?? input.shield ?? 0, 'ship.maxShield', { min: 0 });
    const position = input.position ?? { x: 0, y: 0 };
    numeric(position.x, 'ship.position.x', { min: 0 });
    numeric(position.y, 'ship.position.y', { min: 0 });
    return {
      id: input.id,
      team: input.team,
      hull: Math.min(input.hull, input.maxHull ?? input.hull),
      maxHull: input.maxHull ?? input.hull,
      shield: Math.min(input.shield ?? 0, input.maxShield ?? input.shield ?? 0),
      maxShield: input.maxShield ?? input.shield ?? 0,
      position: { x: position.x, y: position.y },
      weapon: input.weapon ? createWeapon(input.weapon) : null,
      defense: createDefense(input.defense),
      stability: input.stability ?? null,
      maxStability: input.maxStability ?? null,
      resources: input.resources ? { ...input.resources } : null,
      movement: input.movement ?? null,
      vision: input.vision ?? null,
      legacyKind: input.legacyKind ?? null,
      mode: input.mode ?? null,
      skillIds: Object.freeze([...(input.skillIds ?? [])]),
      tacticalState: input.tacticalState ? structuredClone(input.tacticalState) : null,
      status: input.status ?? SHIP_STATUS.Operational,
      actions: [],
    };
  }
  
  function createProjectile(input) {
    if (!input || typeof input !== 'object') {
      throw new CombatError(COMBAT_REASON.INVALID_PROJECTILE, '弹体定义必须是对象。');
    }
    id(input.id, 'projectile.id');
    id(input.ownerId, 'projectile.ownerId');
    id(input.targetId, 'projectile.targetId');
    numeric(input.damage, 'projectile.damage', { min: 1 });
    numeric(input.shieldDamage, 'projectile.shieldDamage', { min: 0 });
    numeric(input.launchBTU, 'projectile.launchBTU', { min: 0 });
    numeric(input.impactBTU, 'projectile.impactBTU', { min: input.launchBTU });
    return Object.freeze({
      id: input.id,
      ownerId: input.ownerId,
      targetId: input.targetId,
      damage: input.damage,
      shieldDamage: input.shieldDamage,
      launchBTU: input.launchBTU,
      impactBTU: input.impactBTU,
    });
  }
  
  function distance(a, b) {
    return Math.abs(a.x - b.x) + Math.abs(a.y - b.y);
  }
  
  function inWeaponRange(attacker, target) {
    if (!attacker.weapon) return false;
    return distance(attacker.position, target.position) <= attacker.weapon.range;
  }
  
  function createEffect(input) {
    if (!input || typeof input !== 'object') {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, '效果定义必须是对象。');
    }
    id(input.id, 'effect.id');
    id(input.sourceId, 'effect.sourceId');
    id(input.targetId, 'effect.targetId');
    numeric(input.damage, 'effect.damage', { min: 0 });
    numeric(input.shieldDamage ?? input.damage, 'effect.shieldDamage', { min: 0 });
    numeric(input.stabilityLoss ?? 0, 'effect.stabilityLoss', { min: 0 });
    numeric(input.btu ?? 0, 'effect.btu', { min: 0 });
    if (input.kind && typeof input.kind !== 'string') {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'effect.kind 必须是字符串。');
    }
    return Object.freeze({
      id: input.id,
      kind: input.kind ?? 'damage',
      sourceId: input.sourceId,
      targetId: input.targetId,
      damage: input.damage,
      shieldDamage: input.shieldDamage ?? input.damage,
      stabilityLoss: input.stabilityLoss ?? 0,
      btu: input.btu ?? 0,
      tags: Object.freeze([...(input.tags ?? [])]),
    });
  }
  
  function consumeDefense(ship, shieldDamage, hullDamage) {
    if (!ship.defense || ship.defense.charges <= 0) {
      return { shieldDamage, hullDamage, used: false };
    }
    const reduction = ship.defense.reduction;
    ship.defense = Object.freeze({
      ...ship.defense,
      charges: ship.defense.charges - 1,
    });
    return {
      shieldDamage: Math.max(0, shieldDamage - reduction),
      hullDamage: Math.max(0, hullDamage - Math.max(0, reduction - shieldDamage)),
      used: true,
    };
  }
  
  /**
   * Resolve a batch from one shared pre-effect snapshot.
   * Every effect is computed before any effect mutates the ships, so two lethal
   * hits in the same batch both land.
   */
  function resolveEffectBatch({ ships, effects }) {
    const byId = new Map(ships.map((ship) => [ship.id, ship]));
    const pending = new Map();
    for (const effect of effects) {
      const target = byId.get(effect.targetId);
      if (!target) {
        throw new CombatError(COMBAT_REASON.UNKNOWN_TARGET, `未知目标：${effect.targetId}`, {
          targetId: effect.targetId,
        });
      }
      if (target.status === SHIP_STATUS.Destroyed) {
        throw new CombatError(COMBAT_REASON.TARGET_DESTROYED, `目标已被摧毁：${effect.targetId}`, {
          targetId: effect.targetId,
        });
      }
      const aggregate = pending.get(effect.targetId) ?? {
        shieldDamage: 0,
        hullDamage: 0,
        stabilityLoss: 0,
        effects: [],
      };
      aggregate.shieldDamage += effect.shieldDamage;
      aggregate.hullDamage += effect.damage;
      aggregate.stabilityLoss += effect.stabilityLoss ?? 0;
      aggregate.effects.push(effect.id);
      pending.set(effect.targetId, aggregate);
    }
  
    const applied = [];
    for (const [targetId, aggregate] of pending) {
      const target = byId.get(targetId);
      const before = {
        shield: target.shield,
        hull: target.hull,
        status: target.status,
        stability: target.stability,
      };
      let { shieldDamage, hullDamage } = aggregate;
      const defense = consumeDefense(target, shieldDamage, hullDamage);
      shieldDamage = defense.shieldDamage;
      hullDamage = defense.hullDamage;
  
      const absorbed = Math.min(target.shield, shieldDamage);
      target.shield -= absorbed;
      const overflow = Math.max(0, shieldDamage - absorbed);
      const wound = hullDamage + overflow;
      target.hull = Math.max(0, target.hull - wound);
      if (aggregate.stabilityLoss > 0 && Number.isFinite(target.stability)) {
        target.stability = Math.max(0, target.stability - aggregate.stabilityLoss);
        if (target.stability === 0) {
          target.tacticalState = { ...(target.tacticalState ?? {}), stunned: true };
        }
      }
      if (target.hull === 0) {
        target.status = SHIP_STATUS.Destroyed;
      }
      applied.push({
        targetId,
        effects: Object.freeze([...aggregate.effects]),
        before,
        after: {
          shield: target.shield,
          hull: target.hull,
          status: target.status,
          stability: target.stability,
        },
        stabilityLoss: aggregate.stabilityLoss,
        defenseUsed: defense.used,
        damage: wound,
      });
    }
  
    return {
      ships,
      applied: Object.freeze(applied),
      destroyed: Object.freeze(
        applied.filter((entry) => entry.after.status === SHIP_STATUS.Destroyed).map((entry) => entry.targetId),
      ),
    };
  }
  
  function checkTerminal(ships) {
    const aliveA = ships.filter((ship) => ship.team === 'A' && ship.status === SHIP_STATUS.Operational);
    const aliveB = ships.filter((ship) => ship.team === 'B' && ship.status === SHIP_STATUS.Operational);
    if (aliveA.length === 0 && aliveB.length === 0) return { over: true, winner: 'draw' };
    if (aliveA.length === 0) return { over: true, winner: 'B' };
    if (aliveB.length === 0) return { over: true, winner: 'A' };
    return { over: false, winner: null };
  }
  
  function cloneShip(ship) {
    return {
      ...ship,
      position: { ...ship.position },
      defense: { ...ship.defense },
      resources: ship.resources ? { ...ship.resources } : null,
      skillIds: [...(ship.skillIds ?? [])],
      tacticalState: ship.tacticalState ? structuredClone(ship.tacticalState) : null,
      actions: [...ship.actions],
    };
  }
  
  
  
  return { createWeapon, createDefense, createShip, createProjectile, distance, inWeaponRange, createEffect, resolveEffectBatch, checkTerminal, cloneShip, COMBAT_REASON, CombatError, SHIP_STATUS };
};

__defs["src/battle/battle-sim.js"] = function () {
  /**
   * Headless vertical slice: ship → weapon → projectile → simultaneous impact →
   * optional skill release → terminal check.
   *
   * This is deliberately small and deterministic; it is not the final game loop.
   * Every timing value is explicit. No Date.now(), setTimeout or frame rate.
   */
  
  const { BattleTimeline, createBattleConfig, createScheduledEvent } = __req("src/battle/timeline.js");
  const { COMBAT_REASON,
    CombatError,
    checkTerminal,
    createEffect,
    createProjectile,
    createShip,
    distance,
    inWeaponRange,
    resolveEffectBatch, } = __req("src/battle/combat.js");
  
  const SIM_PHASES = Object.freeze(['Pulse', 'Movement', 'Launch', 'Impact', 'RoundStart', 'Terminal']);
  
  function createSimConfig({ roundLength = 20 } = {}) {
    return createBattleConfig({ roundLength, causalPhases: SIM_PHASES });
  }
  
  function createSkill(input) {
    const id = input?.id;
    if (typeof id !== 'string' || id.trim() === '') {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'skill.id 必须是非空字符串。');
    }
    if (!Number.isFinite(input.damage) || input.damage < 0) {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'skill.damage 必须是非负数字。');
    }
    if (!Number.isFinite(input.range) || input.range < 0) {
      throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'skill.range 必须是非负数字。');
    }
    return Object.freeze({
      id,
      name: input.name ?? id,
      damage: input.damage,
      shieldDamage: input.shieldDamage ?? input.damage,
      range: input.range,
      tags: Object.freeze([...(input.tags ?? [])]),
    });
  }
  
  class BattleSim {
    constructor({ battleId = 'sim', ships, config = createSimConfig() }) {
      if (!Array.isArray(ships) || ships.length < 2) {
        throw new CombatError(COMBAT_REASON.INVALID_SHIP, '至少需要两艘飞船。');
      }
      this.battleId = battleId;
      this.config = config;
      this.ships = ships.map((ship) => createShip(ship));
      this.timeline = new BattleTimeline(config);
      this.projectiles = new Map();
      this.readySkills = new Set();
      this.trace = [];
      this.result = null;
      this._sequence = 0;
    }
  
    _nextId(prefix) {
      this._sequence += 1;
      return `${this.battleId}:${prefix}:${this._sequence}`;
    }
  
    getShip(shipId) {
      const ship = this.ships.find((entry) => entry.id === shipId);
      if (!ship) throw new CombatError(COMBAT_REASON.INVALID_SHIP, `未知飞船：${shipId}`);
      return ship;
    }
  
    markSkillReady(shipId, skill) {
      this.getShip(shipId);
      this.readySkills.add(`${shipId}:${skill.id}`);
      return true;
    }
  
    scheduleWeapon({ attackerId, targetId, btu }) {
      const attacker = this.getShip(attackerId);
      const target = this.getShip(targetId);
      if (!attacker.weapon) {
        throw new CombatError(COMBAT_REASON.INVALID_WEAPON, `${attackerId} 没有武器。`);
      }
      if (attacker.status !== 'operational') {
        throw new CombatError(COMBAT_REASON.INVALID_SHIP, `${attackerId} 已摧毁。`);
      }
      this.timeline.schedule(
        createScheduledEvent({
          id: this._nextId('weapon'),
          btu,
          phase: 'Launch',
          type: 'weapon.launch',
          stableKey: `${attackerId}:${targetId}:${btu}`,
          payload: { attackerId, targetId },
        }),
      );
      return this;
    }
  
    scheduleSkill({ shipId, targetId, skill, btu }) {
      const ship = this.getShip(shipId);
      const target = this.getShip(targetId);
      if (!this.readySkills.has(`${shipId}:${skill.id}`)) {
        throw new CombatError(COMBAT_REASON.INVALID_EFFECT, `技能尚未 Ready：${skill.id}`);
      }
      if (distance(ship.position, target.position) > skill.range) {
        throw new CombatError(COMBAT_REASON.OUT_OF_RANGE, `技能目标超出射程：${targetId}`);
      }
      this.timeline.schedule(
        createScheduledEvent({
          id: this._nextId('skill'),
          btu,
          phase: 'Impact',
          type: 'skill.release',
          stableKey: `${shipId}:${skill.id}:${btu}`,
          payload: { shipId, targetId, skillId: skill.id, damage: skill.damage, shieldDamage: skill.shieldDamage, range: skill.range },
        }),
      );
      this.readySkills.delete(`${shipId}:${skill.id}`);
      return this;
    }
  
    scheduleLegacyMelee({ shipId, targetId, damage, stabilityLoss = 1, lockedOriginPosition = null, btu }) {
      this.getShip(shipId);
      this.getShip(targetId);
      this.timeline.schedule(createScheduledEvent({
        id: this._nextId('legacy-melee'),
        btu,
        phase: 'Impact',
        type: 'legacy.player-melee.impact',
        stableKey: `${shipId}:melee:${targetId}:${btu}`,
        payload: { shipId, targetId, damage, stabilityLoss, lockedOriginPosition },
      }));
      return this;
    }
  
    scheduleLegacySkill({ shipId, plan, btu }) {
      const ship = this.getShip(shipId);
      if (ship.status !== 'operational') {
        throw new CombatError(COMBAT_REASON.INVALID_SHIP, `技能施放者不可用：${shipId}`);
      }
      if (!plan || typeof plan.skillId !== 'string' || !Array.isArray(plan.targetEffects)
        || typeof plan.element !== 'string' || !Number.isFinite(plan.cost) || plan.cost < 0) {
        throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'Legacy skill plan is invalid.');
      }
      if (!Number.isInteger(btu) || btu <= this.timeline.currentBTU) {
        throw new CombatError(COMBAT_REASON.INVALID_EFFECT, '技能结算时间必须晚于当前 BTU。');
      }
      if ((ship.resources?.[plan.element] ?? 0) < plan.cost) {
        throw new CombatError(COMBAT_REASON.INVALID_EFFECT, '技能资源不足。');
      }
      if (plan.dashLanding) {
        this.timeline.schedule(createScheduledEvent({
          id: this._nextId('legacy-skill-dash'),
          btu,
          phase: 'Movement',
          type: 'legacy.player-skill.dash',
          stableKey: shipId + ':dash:' + plan.skillId + ':' + btu,
          payload: { shipId, landing: plan.dashLanding, skillId: plan.skillId },
        }));
      }
      this.timeline.schedule(createScheduledEvent({
        id: this._nextId('legacy-skill'),
        btu,
        phase: 'Impact',
        type: 'legacy.player-skill.release',
        stableKey: `${shipId}:${plan.skillId}:${btu}`,
        payload: {
          shipId,
          skillId: plan.skillId,
          element: plan.element,
          cost: plan.cost,
          targetEffects: plan.targetEffects,
          coveredTiles: plan.coveredTiles ?? [],
          scorchTiles: plan.scorchTiles ?? [],
          dashLanding: plan.dashLanding ?? null,
          heatRelief: plan.heatRelief ?? 0,
          lockedOriginPosition: plan.lockedOriginPosition ?? null,
        },
      }));
      return this;
    }
  
    _log(kind, data) {
      this.trace.push(Object.freeze({ kind, btu: this.timeline.currentBTU, ...data }));
    }
  
    _launch(attackerId, targetId) {
      const attacker = this.getShip(attackerId);
      const target = this.getShip(targetId);
      if (attacker.status !== 'operational' || target.status !== 'operational') {
        this._log('weapon.cancelled', { attackerId, targetId });
        return;
      }
      if (!inWeaponRange(attacker, target)) {
        this._log('weapon.outOfRange', { attackerId, targetId });
        return;
      }
      const impactBTU = this.timeline.currentBTU + attacker.weapon.projectileBTU;
      const projectile = createProjectile({
        id: this._nextId('projectile'),
        ownerId: attackerId,
        targetId,
        damage: attacker.weapon.damage,
        shieldDamage: attacker.weapon.shieldDamage,
        launchBTU: this.timeline.currentBTU,
        impactBTU,
      });
      this.projectiles.set(projectile.id, projectile);
      this._log('projectile.launched', {
        projectileId: projectile.id,
        ownerId: attackerId,
        targetId,
        impactBTU,
      });
      this.timeline.schedule(
        createScheduledEvent({
          id: this._nextId('impact'),
          btu: impactBTU,
          phase: 'Impact',
          type: 'projectile.impact',
          stableKey: projectile.id,
          payload: { projectileId: projectile.id },
        }),
      );
    }
  
    _impactBatch(events) {
      const effects = [];
      const skills = [];
      const legacySkills = [];
      const legacyMelee = [];
      const meleeMisses = [];
      const telegraphs = [];
      const misses = [];
      const cancelledTelegraphs = [];
      for (const event of events) {
        if (event.type === 'projectile.impact') {
          const projectile = this.projectiles.get(event.payload.projectileId);
          if (!projectile) continue;
          this.projectiles.delete(projectile.id);
          effects.push(
            createEffect({
              id: projectile.id,
              sourceId: projectile.ownerId,
              targetId: projectile.targetId,
              damage: projectile.damage,
              shieldDamage: projectile.shieldDamage,
              btu: this.timeline.currentBTU,
              tags: ['projectile'],
            }),
          );
        } else if (event.type === 'enemy.telegraph.impact') {
          const plan = event.payload.plan;
          const source = this.ships.find((ship) => ship.id === plan.enemyId);
          const target = this.ships.find((ship) => ship.id === plan.targetId);
          if (!source || source.status !== 'operational') {
            cancelledTelegraphs.push({ enemyId: plan.enemyId, targetId: plan.targetId, skillId: plan.skillId, reason: 'source-destroyed' });
            continue;
          }
          if (plan.lockedOriginPosition
            && (source.position.x !== plan.lockedOriginPosition.x
              || source.position.y !== plan.lockedOriginPosition.y)) {
            cancelledTelegraphs.push({ enemyId: plan.enemyId, targetId: plan.targetId, skillId: plan.skillId, reason: 'source-displaced' });
            continue;
          }
          const available = source.resources?.[plan.element] ?? 0;
          if (available < plan.cost) {
            cancelledTelegraphs.push({ enemyId: plan.enemyId, targetId: plan.targetId, skillId: plan.skillId, reason: 'resource-unavailable' });
            continue;
          }
          source.resources[plan.element] = available - plan.cost;
          const covered = plan.coveredTiles.some((tile) => tile.x === target?.position.x && tile.y === target?.position.y);
          if (!target || target.status !== 'operational' || !covered) {
            misses.push({ enemyId: plan.enemyId, targetId: plan.targetId, skillId: plan.skillId });
            continue;
          }
          const effect = createEffect({
            id: this._nextId('telegraph-effect'),
            sourceId: plan.enemyId,
            targetId: plan.targetId,
            damage: plan.damage,
            shieldDamage: 0,
            stabilityLoss: plan.stabilityLoss,
            btu: this.timeline.currentBTU,
            tags: ['enemy-telegraph', plan.skillId],
          });
          effects.push(effect);
          telegraphs.push({ plan, effectId: effect.id, resourceAfter: source.resources[plan.element] });
        } else if (event.type === 'legacy.player-melee.impact') {
          const { shipId, targetId, damage, stabilityLoss, lockedOriginPosition } = event.payload;
          const attacker = this.ships.find((ship) => ship.id === shipId);
          const target = this.ships.find((ship) => ship.id === targetId);
          if (!attacker || attacker.status !== 'operational' || !target || target.status !== 'operational') continue;
          if (lockedOriginPosition
            && (attacker.position.x !== lockedOriginPosition.x
              || attacker.position.y !== lockedOriginPosition.y)) {
            meleeMisses.push({ shipId, targetId, skillId: 'blade', reason: 'source-displaced' });
            continue;
          }
          const adjacent = Math.max(
            Math.abs(attacker.position.x - target.position.x),
            Math.abs(attacker.position.y - target.position.y),
          ) <= 1;
          if (!adjacent) {
            meleeMisses.push({ shipId, targetId, skillId: 'blade' });
            continue;
          }
          const effect = createEffect({
            id: this._nextId('melee-effect'),
            sourceId: shipId,
            targetId,
            damage,
            shieldDamage: 0,
            stabilityLoss,
            btu: this.timeline.currentBTU,
            tags: ['legacy-melee', 'blade'],
          });
          effects.push(effect);
          legacyMelee.push({ shipId, targetId, effectId: effect.id });
        } else if (event.type === 'legacy.player-skill.release') {
          const ship = this.getShip(event.payload.shipId);
          const { skillId, element, cost, targetEffects } = event.payload;
          if (ship.status !== 'operational') {
            this._log('legacy.player-skill.cancelled', { shipId: ship.id, skillId, reason: 'source-destroyed' });
            continue;
          }
          // Blink intentionally relocates the actor in the Movement phase.
          // Validate its landing cell; ordinary skills validate their planned origin.
          const lockedOrigin = event.payload.dashLanding ?? event.payload.lockedOriginPosition;
          if (lockedOrigin && (ship.position.x !== lockedOrigin.x || ship.position.y !== lockedOrigin.y)) {
            this._log('legacy.player-skill.cancelled', { shipId: ship.id, skillId, reason: 'source-displaced' });
            continue;
          }
          const available = ship.resources?.[element] ?? 0;
          if (available < cost) {
            this._log('legacy.player-skill.cancelled', { shipId: ship.id, skillId, reason: 'resource-unavailable' });
            continue;
          }
          ship.resources[element] = available - cost;
          if (Number.isFinite(ship.resources.heat) && event.payload.heatRelief > 0) {
            ship.resources.heat = Math.max(0, ship.resources.heat - event.payload.heatRelief);
          }
          const effectIds = [];
          const missedTargets = [];
          for (const targetEffect of targetEffects) {
            const target = this.ships.find((entry) => entry.id === targetEffect.targetId);
            if (!target || target.status !== 'operational') continue;
            const remainsCovered = (event.payload.coveredTiles ?? []).some((tile) =>
              tile.x === target.position.x && tile.y === target.position.y);
            if (!remainsCovered) { missedTargets.push(target.id); continue; }
            const effect = createEffect({
              id: this._nextId('legacy-skill-effect'),
              sourceId: ship.id,
              targetId: target.id,
              damage: targetEffect.damage,
              shieldDamage: 0,
              stabilityLoss: targetEffect.stabilityLoss ?? 0,
              btu: this.timeline.currentBTU,
              tags: ['legacy-player-skill', skillId],
            });
            effects.push(effect);
            effectIds.push(effect.id);
          }
          legacySkills.push({ event, effectIds, missedTargets, resourceAfter: ship.resources[element] });
        } else if (event.type === 'skill.release') {
          const ship = this.getShip(event.payload.shipId);
          const target = this.getShip(event.payload.targetId);
          if (ship.status !== 'operational' || target.status !== 'operational') {
            this._log('skill.cancelled', { shipId: ship.id, targetId: target.id, skillId: event.payload.skillId });
            continue;
          }
          if (distance(ship.position, target.position) > event.payload.range) {
            this._log('skill.outOfRange', { shipId: ship.id, targetId: target.id, skillId: event.payload.skillId });
            continue;
          }
          const effect = createEffect({
            id: this._nextId('skill-effect'),
            sourceId: ship.id,
            targetId: target.id,
            damage: event.payload.damage,
            shieldDamage: event.payload.shieldDamage,
            btu: this.timeline.currentBTU,
            tags: ['skill', event.payload.skillId],
          });
          effects.push(effect);
          skills.push({ event, effectId: effect.id });
        }
      }
      for (const miss of misses) this._log('enemy.telegraph.missed', miss);
      for (const miss of meleeMisses) this._log('legacy.player-melee.missed', miss);
      for (const cancelled of cancelledTelegraphs) this._log('enemy.telegraph.cancelled', cancelled);
      const resolution = effects.length > 0 ? resolveEffectBatch({ ships: this.ships, effects }) : { applied: [], destroyed: [] };
      const sourcesByTarget = new Map();
      for (const effect of effects) {
        const sources = sourcesByTarget.get(effect.targetId) ?? new Set();
        sources.add(effect.sourceId);
        sourcesByTarget.set(effect.targetId, sources);
      }
      for (const entry of resolution.applied) {
        this._log('damage.applied', {
          ...entry,
          sourceIds: [...(sourcesByTarget.get(entry.targetId) ?? [])].sort(),
        });
      }
      for (const melee of legacyMelee) {
        this._log('legacy.player-melee.hit', melee);
      }
      for (const attack of telegraphs) {
        this._log('enemy.telegraph.hit', {
          enemyId: attack.plan.enemyId,
          targetId: attack.plan.targetId,
          skillId: attack.plan.skillId,
          effectId: attack.effectId,
          resourceAfter: attack.resourceAfter,
        });
      }
      for (const skill of legacySkills) {
        this._log('legacy.player-skill.released', {
          shipId: skill.event.payload.shipId,
          skillId: skill.event.payload.skillId,
          effectIds: skill.effectIds,
          missedTargets: skill.missedTargets,
          resourceAfter: skill.resourceAfter,
        });
      }
      for (const skill of skills) {
        this._log('skill.released', {
          shipId: skill.event.payload.shipId,
          targetId: skill.event.payload.targetId,
          skillId: skill.event.payload.skillId,
          effectId: skill.effectId,
        });
      }
      if (resolution.destroyed.length > 0) {
        this._log('ship.destroyed', { ids: resolution.destroyed });
      }
    }
  
    applySystemDamage({ targetId, damage, reason, btu = this.timeline.currentBTU } = {}) {
      const target = this.getShip(targetId);
      if (!Number.isFinite(damage) || damage < 0 || typeof reason !== 'string' || !reason) {
        throw new CombatError(COMBAT_REASON.INVALID_EFFECT, 'System damage requires a target, non-negative damage and reason.');
      }
      if (target.status !== 'operational' || damage === 0) return null;
      const before = { hull: target.hull, status: target.status };
      target.hull = Math.max(0, target.hull - damage);
      if (target.hull === 0) target.status = 'destroyed';
      const applied = Object.freeze({
        targetId,
        sourceId: 'system',
        reason,
        damage: before.hull - target.hull,
        before,
        after: { hull: target.hull, status: target.status },
        bypassedShield: true,
        bypassedDefense: true,
        btu,
      });
      this._log('system.damage.applied', applied);
      if (target.status === 'destroyed') {
        this._log('ship.destroyed', { ids: [targetId], reason });
      }
      const terminal = checkTerminal(this.ships);
      if (terminal.over) {
        this._terminal = terminal;
        this._terminalBTU = this.timeline.currentBTU;
      }
      return applied;
    }
  
    step() {
      if (this.result) return null;
      if (this._terminal) {
        const terminalWork = new Set([
          'projectile.impact',
          'enemy.telegraph.impact',
          'legacy.player-skill.release',
          'legacy.player-melee.impact',
        ]);
        while (this.timeline.pendingCount > 0) {
          const nextEvent = this.timeline.peek();
          if (terminalWork.has(nextEvent.type)) break;
          this.timeline.cancel(nextEvent.id);
        }
        if (this.timeline.pendingCount === 0) {
          this._finish(this._terminal);
          return null;
        }
      }
      if (this.timeline.pendingCount === 0) {
        this._finish();
        return null;
      }
      const batch = this.timeline.nextBatch();
      this._log('batch.begin', { batchId: batch.batchId, phase: batch.phase, events: batch.events.length });
      if (batch.phase === 'Launch') {
        for (const event of batch.events) {
          if (event.type === 'weapon.launch') this._launch(event.payload.attackerId, event.payload.targetId);
        }
      } else if (batch.phase === 'Impact') {
        this._impactBatch(batch.events);
        const terminal = checkTerminal(this.ships);
        if (terminal.over) {
          this._terminal = terminal;
          this._terminalBTU = this.timeline.currentBTU;
        }
      }
      this._log('batch.end', { batchId: batch.batchId, phase: batch.phase });
      return batch;
    }
  
    _finish(terminal = this._terminal ?? checkTerminal(this.ships)) {
      if (this.result) return this.result;
      this.timeline.close();
      this.result = Object.freeze({
        over: terminal.over,
        winner: terminal.winner,
        btu: this.timeline.currentBTU,
        ships: this.ships.map((ship) => ({
          id: ship.id,
          team: ship.team,
          hull: ship.hull,
          shield: ship.shield,
          status: ship.status,
        })),
        trace: this.trace,
      });
      return this.result;
    }
  
    run() {
      while (!this.result) {
        const batch = this.step();
        if (!batch && !this.result) this._finish();
      }
      return this.result;
    }
  }
  
  /**
   * A fixed, deterministic vertical-slice scenario. It is intentionally not a
   * game-balance statement; it proves the combat chain can run end to end.
   */
  function createVerticalSliceSim() {
    const sim = new BattleSim({
      battleId: 'demo-1',
      config: createSimConfig({ roundLength: 20 }),
      ships: [
        {
          id: 'A-1',
          team: 'A',
          hull: 30,
          shield: 10,
          position: { x: 0, y: 0 },
          weapon: { id: 'railgun', damage: 12, shieldDamage: 8, range: 6, projectileBTU: 2 },
          defense: { reduction: 2, charges: 1 },
        },
        {
          id: 'B-1',
          team: 'B',
          hull: 26,
          shield: 8,
          position: { x: 4, y: 0 },
          weapon: { id: 'missile', damage: 10, shieldDamage: 10, range: 8, projectileBTU: 3 },
          defense: { reduction: 1, charges: 1 },
        },
      ],
    });
  
    const skill = createSkill({ id: 'overload', name: '过载齐射', damage: 16, shieldDamage: 12, range: 5 });
    sim.markSkillReady('A-1', skill);
    sim.scheduleWeapon({ attackerId: 'A-1', targetId: 'B-1', btu: 2 });
    sim.scheduleWeapon({ attackerId: 'B-1', targetId: 'A-1', btu: 4 });
    sim.scheduleSkill({ shipId: 'A-1', targetId: 'B-1', skill, btu: 8 });
    return sim;
  }
  
  
  function createFleetDemoSim() {
    const sim = new BattleSim({
      battleId: 'fleet-demo',
      config: createSimConfig({ roundLength: 20 }),
      ships: [
        { id: 'A-1', team: 'A', hull: 34, shield: 12, position: { x: 1, y: 1 }, weapon: { id: 'railgun', damage: 12, shieldDamage: 8, range: 6, projectileBTU: 2 }, defense: { reduction: 2, charges: 1 } },
        { id: 'A-2', team: 'A', hull: 22, shield: 8, position: { x: 1, y: 2 }, weapon: { id: 'laser', damage: 8, shieldDamage: 6, range: 5, projectileBTU: 1 }, defense: { reduction: 1, charges: 1 } },
        { id: 'A-3', team: 'A', hull: 18, shield: 5, position: { x: 2, y: 3 }, weapon: { id: 'autocannon', damage: 6, shieldDamage: 4, range: 4, projectileBTU: 1 }, defense: { reduction: 0, charges: 0 } },
        { id: 'B-1', team: 'B', hull: 28, shield: 9, position: { x: 6, y: 1 }, weapon: { id: 'missile', damage: 11, shieldDamage: 9, range: 7, projectileBTU: 3 }, defense: { reduction: 1, charges: 1 } },
        { id: 'B-2', team: 'B', hull: 20, shield: 6, position: { x: 6, y: 2 }, weapon: { id: 'laser', damage: 8, shieldDamage: 6, range: 5, projectileBTU: 1 }, defense: { reduction: 1, charges: 0 } },
        { id: 'B-3', team: 'B', hull: 16, shield: 4, position: { x: 5, y: 3 }, weapon: { id: 'autocannon', damage: 6, shieldDamage: 4, range: 4, projectileBTU: 1 }, defense: { reduction: 0, charges: 0 } },
      ],
    });
    const overload = createSkill({ id: 'overload', name: '过载齐射', damage: 16, shieldDamage: 12, range: 6 });
    const lance = createSkill({ id: 'lance', name: '贯穿 lance', damage: 12, shieldDamage: 18, range: 7 });
    sim.markSkillReady('A-1', overload);
    sim.markSkillReady('A-2', lance);
    const schedule = [
      ['A-1', 'B-1', 2], ['A-2', 'B-2', 3], ['A-3', 'B-3', 3],
      ['B-1', 'A-1', 4], ['B-2', 'A-2', 5], ['B-3', 'A-3', 5],
      ['A-1', 'B-2', 6], ['A-2', 'B-3', 7], ['B-1', 'A-2', 8],
      ['A-3', 'B-3', 9], ['B-3', 'A-3', 10], ['A-1', 'B-3', 11],
    ];
    for (const [attackerId, targetId, btu] of schedule) sim.scheduleWeapon({ attackerId, targetId, btu });
    sim.scheduleSkill({ shipId: 'A-1', targetId: 'B-1', skill: overload, btu: 9 });
    sim.scheduleSkill({ shipId: 'A-2', targetId: 'B-2', skill: lance, btu: 10 });
    return sim;
  }
  
  function runVerticalSlice() {
    return createVerticalSliceSim().run();
  }
  
  if (typeof process !== 'undefined' && process.argv?.[1] && import.meta.url === `file://${process.argv[1].replace(/\\/g, '/')}`) {
    const result = runVerticalSlice();
    console.log(JSON.stringify(result, null, 2));
  }
  
  return { createSimConfig, createSkill, createVerticalSliceSim, createFleetDemoSim, runVerticalSlice, SIM_PHASES, BattleSim };
};

__defs["src/battle/action.js"] = function () {
  /* ==========================================================================
     Battle Runtime P3：行动生命周期内核
  
     本模块只实现“行动状态机 + 类型化阶段”，不实现移动、武器、技能、资源
     预留、冲突仲裁或 V3 Tick。行动不拥有全局时间，只向 Runtime 暴露阶段
     与阶段事件描述；何时调度由上层决定。
  
     刻意不做的事：
     - 不提供默认阶段名或默认时长；
     - 不自动推进 BTU；
     - 不把 Blocked 塞进行动状态（Blocked 属于 P4 的资源/依赖协议）；
     - 不把“阶段完成”自动等同于“行动完成”。
     ========================================================================== */
  
  class BattleActionError extends Error {
    constructor(code, message) {
      super(message);
      this.name = 'BattleActionError';
      this.code = code;
    }
  }
  
  const ACTION_STATE = Object.freeze({
    Planned: 'Planned',
    Locked: 'Locked',
    Admitted: 'Admitted',
    Executing: 'Executing',
    Completed: 'Completed',
    Interrupted: 'Interrupted',
    Failed: 'Failed',
    Cancelled: 'Cancelled'
  });
  
  const PHASE_STATE = Object.freeze({
    Pending: 'Pending',
    Active: 'Active',
    Completed: 'Completed'
  });
  
  const TERMINAL_STATES = new Set([
    ACTION_STATE.Completed,
    ACTION_STATE.Interrupted,
    ACTION_STATE.Failed,
    ACTION_STATE.Cancelled
  ]);
  
  function cloneValue(value) {
    if (Array.isArray(value)) return value.map(cloneValue);
    if (value && typeof value === 'object') {
      const out = {};
      for (const key of Object.keys(value)) out[key] = cloneValue(value[key]);
      return out;
    }
    return value;
  }
  
  function freezeValue(value) {
    if (Array.isArray(value)) {
      for (const item of value) freezeValue(item);
      return Object.freeze(value);
    }
    if (value && typeof value === 'object') {
      for (const key of Object.keys(value)) freezeValue(value[key]);
      return Object.freeze(value);
    }
    return value;
  }
  
  /**
   * 创建行动定义。阶段必须显式给出；没有默认阶段。
   *
   * @param {{
   *   id: string,
   *   ownerId: string,
   *   type: string,
   *   phases: Array<{ name: string, payload?: unknown }>
   * }} input
   */
  function createActionDefinition(input) {
    if (!input || typeof input !== 'object') {
      throw new BattleActionError('INVALID_DEFINITION', '行动定义必须是对象。');
    }
  
    const { id, ownerId, type, phases } = input;
    if (typeof id !== 'string' || id.length === 0) {
      throw new BattleActionError('INVALID_DEFINITION', '行动 id 必须是非空字符串。');
    }
    if (typeof ownerId !== 'string' || ownerId.length === 0) {
      throw new BattleActionError('INVALID_DEFINITION', 'ownerId 必须是非空字符串。');
    }
    if (typeof type !== 'string' || type.length === 0) {
      throw new BattleActionError('INVALID_DEFINITION', '行动 type 必须是非空字符串。');
    }
    if (!Array.isArray(phases) || phases.length === 0) {
      throw new BattleActionError('INVALID_DEFINITION', 'phases 必须是非空数组。');
    }
  
    const normalizedPhases = [];
    const names = new Set();
    for (const phase of phases) {
      if (!phase || typeof phase !== 'object') {
        throw new BattleActionError('INVALID_DEFINITION', '每个阶段必须是对象。');
      }
      const { name, payload = null } = phase;
      if (typeof name !== 'string' || name.length === 0) {
        throw new BattleActionError('INVALID_DEFINITION', '阶段 name 必须是非空字符串。');
      }
      if (names.has(name)) {
        throw new BattleActionError('INVALID_DEFINITION', `阶段重复：${name}`);
      }
      names.add(name);
      normalizedPhases.push(
        Object.freeze({
          name,
          payload: freezeValue(cloneValue(payload))
        })
      );
    }
  
    return Object.freeze({
      id,
      ownerId,
      type,
      phases: Object.freeze(normalizedPhases)
    });
  }
  
  class BattleAction {
    constructor(definition) {
      this.definition = definition;
      this._state = ACTION_STATE.Planned;
      this._phaseIndex = 0;
      this._phaseStates = definition.phases.map(() => PHASE_STATE.Pending);
      this._reason = null;
      this._started = false;
    }
  
    get id() {
      return this.definition.id;
    }
  
    get ownerId() {
      return this.definition.ownerId;
    }
  
    get type() {
      return this.definition.type;
    }
  
    get state() {
      return this._state;
    }
  
    get phaseIndex() {
      return this._phaseIndex;
    }
  
    get reason() {
      return this._reason;
    }
  
    get finished() {
      return TERMINAL_STATES.has(this._state);
    }
  
    phaseState(index) {
      if (!Number.isInteger(index) || index < 0 || index >= this._phaseStates.length) {
        throw new BattleActionError('INVALID_PHASE_INDEX', `阶段索引越界：${index}`);
      }
      return this._phaseStates[index];
    }
  
    lock() {
      this._requireState(ACTION_STATE.Planned, 'lock');
      this._state = ACTION_STATE.Locked;
      return this;
    }
  
    admit() {
      this._requireState(ACTION_STATE.Locked, 'admit');
      this._state = ACTION_STATE.Admitted;
      return this;
    }
  
    begin() {
      this._requireState(ACTION_STATE.Admitted, 'begin');
      this._state = ACTION_STATE.Executing;
      this._started = true;
      this._phaseStates[this._phaseIndex] = PHASE_STATE.Active;
      return this;
    }
  
    completePhase() {
      this._requireState(ACTION_STATE.Executing, 'completePhase');
      if (this._phaseStates[this._phaseIndex] !== PHASE_STATE.Active) {
        throw new BattleActionError('PHASE_NOT_ACTIVE', '当前阶段尚未开始。');
      }
      this._phaseStates[this._phaseIndex] = PHASE_STATE.Completed;
      return this;
    }
  
    nextPhase() {
      this._requireState(ACTION_STATE.Executing, 'nextPhase');
      if (this._phaseStates[this._phaseIndex] !== PHASE_STATE.Completed) {
        throw new BattleActionError('PHASE_NOT_COMPLETED', '当前阶段尚未完成，不能进入下一阶段。');
      }
      if (this._phaseIndex >= this._phaseStates.length - 1) {
        throw new BattleActionError('NO_MORE_PHASES', '没有下一阶段；请调用 complete()。');
      }
      this._phaseIndex += 1;
      this._phaseStates[this._phaseIndex] = PHASE_STATE.Active;
      return this;
    }
  
    complete() {
      this._requireState(ACTION_STATE.Executing, 'complete');
      if (this._phaseStates.some(state => state !== PHASE_STATE.Completed)) {
        throw new BattleActionError('PHASES_INCOMPLETE', '仍有阶段未完成，不能完成行动。');
      }
      this._state = ACTION_STATE.Completed;
      return this;
    }
  
    interrupt(reason) {
      this._requireNotFinished('interrupt');
      if (this._state === ACTION_STATE.Planned) {
        throw new BattleActionError('INVALID_TRANSITION', 'Planned 行动不能直接 Interrupted；请 Cancelled。');
      }
      const normalizedReason = normalizeReason(reason);
      this._state = ACTION_STATE.Interrupted;
      this._reason = normalizedReason;
      return this;
    }
  
    fail(reason) {
      this._requireNotFinished('fail');
      if (this._state === ACTION_STATE.Planned) {
        throw new BattleActionError('INVALID_TRANSITION', 'Planned 行动不能直接 Failed；请 Cancelled。');
      }
      const normalizedReason = normalizeReason(reason);
      this._state = ACTION_STATE.Failed;
      this._reason = normalizedReason;
      return this;
    }
  
    cancel(reason) {
      if (this._state !== ACTION_STATE.Planned && this._state !== ACTION_STATE.Locked) {
        throw new BattleActionError(
          'ACTION_ALREADY_STARTED',
          `行动 ${this.id} 已进入 ${this._state}，不能免费取消。`
        );
      }
      const normalizedReason = normalizeReason(reason);
      this._state = ACTION_STATE.Cancelled;
      this._reason = normalizedReason;
      return this;
    }
  
    /**
     * 返回当前阶段的确定性事件描述；不调度、不推进时间。
     * 上层可用 stableKey 把它写入 P1 时间线。
     */
    phaseEventDescriptor(kind) {
      if (kind !== 'started' && kind !== 'completed') {
        throw new BattleActionError('INVALID_EVENT_KIND', '阶段事件只能是 started/completed。');
      }
      if (this._state !== ACTION_STATE.Executing) {
        throw new BattleActionError('ACTION_NOT_EXECUTING', '只有 Executing 行动能产生阶段事件。');
      }
      const phase = this.definition.phases[this._phaseIndex];
      return Object.freeze({
        type: 'ACTION_PHASE',
        actionId: this.id,
        ownerId: this.ownerId,
        phaseIndex: this._phaseIndex,
        phaseName: phase.name,
        event: kind,
        stableKey: `${this.id}:phase:${this._phaseIndex}:${kind}`,
        payload: phase.payload
      });
    }
  
    snapshot() {
      return freezeValue({
        id: this.id,
        ownerId: this.ownerId,
        type: this.type,
        state: this._state,
        phaseIndex: this._phaseIndex,
        phaseStates: [...this._phaseStates],
        phaseNames: this.definition.phases.map(phase => phase.name),
        reason: this._reason
      });
    }
  
    _requireState(expected, operation) {
      if (this._state !== expected) {
        throw new BattleActionError(
          'INVALID_TRANSITION',
          `${operation} 需要 ${expected}，当前是 ${this._state}。`
        );
      }
    }
  
    _requireNotFinished(operation) {
      if (TERMINAL_STATES.has(this._state)) {
        throw new BattleActionError(
          'ACTION_FINISHED',
          `${operation} 不能在终态 ${this._state} 上执行。`
        );
      }
    }
  }
  
  class BattleActionRegistry {
    constructor() {
      this._actions = new Map();
    }
  
    create(definitionInput) {
      const definition = createActionDefinition(definitionInput);
      if (this._actions.has(definition.id)) {
        throw new BattleActionError('ACTION_DUPLICATE', `行动 id 重复：${definition.id}`);
      }
      const action = new BattleAction(definition);
      this._actions.set(definition.id, action);
      return action;
    }
  
    get(id) {
      const action = this._actions.get(id);
      if (!action) throw new BattleActionError('UNKNOWN_ACTION', `未知行动：${id}`);
      return action;
    }
  
    has(id) {
      return this._actions.has(id);
    }
  
    get size() {
      return this._actions.size;
    }
  
    snapshot() {
      return freezeValue([...this._actions.values()].map(action => action.snapshot()));
    }
  }
  
  function normalizeReason(reason) {
    if (reason === undefined || reason === null) return null;
    if (typeof reason !== 'string' || reason.length === 0) {
      throw new BattleActionError('INVALID_REASON', 'reason 必须是非空字符串或省略。');
    }
    return reason;
  }
  
  return { createActionDefinition, ACTION_STATE, PHASE_STATE, BattleActionError, BattleAction, BattleActionRegistry };
};

__defs["src/battle/resources.js"] = function () {
  const POOL_KIND = Object.freeze({
    Inventory: 'inventory',
    Capacity: 'capacity',
    Exclusive: 'exclusive',
    Flow: 'flow',
    Instant: 'instant'
  });
  
  const RESERVATION_STATE = Object.freeze({
    Active: 'active',
    Committed: 'committed',
    Released: 'released'
  });
  
  const CAPABILITY_STATUS = Object.freeze({
    Available: 'available',
    Degraded: 'degraded',
    Restricted: 'restricted',
    Unavailable: 'unavailable',
    Unknown: 'unknown'
  });
  
  const RESOURCE_REASON = Object.freeze({
    InvalidPool: 'INVALID_POOL',
    UnknownPool: 'UNKNOWN_POOL',
    DuplicatePool: 'DUPLICATE_POOL',
    InvalidKind: 'INVALID_KIND',
    InvalidReservation: 'INVALID_RESERVATION',
    DuplicateReservation: 'DUPLICATE_RESERVATION',
    InsufficientCapacity: 'INSUFFICIENT_CAPACITY',
    ExclusiveConflict: 'EXCLUSIVE_CONFLICT',
    InvalidState: 'INVALID_STATE',
    InvalidInterval: 'INVALID_INTERVAL',
    InvalidCapability: 'INVALID_CAPABILITY'
  });
  
  class ResourceError extends Error {
    constructor(code, message, details = {}) {
      super(message);
      this.name = 'ResourceError';
      this.code = code;
      this.details = details;
    }
  }
  
  function positiveInteger(value, name) {
    if (!Number.isInteger(value) || value <= 0) {
      throw new ResourceError(RESOURCE_REASON.InvalidReservation, `${name} 必须是正整数。`, { field: name });
    }
  }
  
  function identifier(value, name) {
    if (typeof value !== 'string' || value.trim() === '') {
      throw new ResourceError(RESOURCE_REASON.InvalidReservation, `${name} 必须是非空字符串。`, { field: name });
    }
  }
  
  function normalizeInterval(fromBTU, untilBTU, required) {
    if (!required && (fromBTU === null || fromBTU === undefined) && (untilBTU === null || untilBTU === undefined)) {
      return { fromBTU: null, untilBTU: null };
    }
    if (!Number.isInteger(fromBTU) || fromBTU < 0) {
      throw new ResourceError(RESOURCE_REASON.InvalidInterval, 'fromBTU 必须是大于等于 0 的整数。', { fromBTU });
    }
    if (!Number.isInteger(untilBTU) || untilBTU <= fromBTU) {
      throw new ResourceError(RESOURCE_REASON.InvalidInterval, 'untilBTU 必须是大于 fromBTU 的整数。', { fromBTU, untilBTU });
    }
    return { fromBTU, untilBTU };
  }
  
  function peakUsage(reservations, interval) {
    const points = [];
    for (const item of reservations) {
      const from = Math.max(interval.fromBTU, item.fromBTU);
      const until = Math.min(interval.untilBTU, item.untilBTU);
      if (from >= until) continue;
      points.push([from, item.amount], [until, -item.amount]);
    }
    points.sort((a, b) => a[0] - b[0] || a[1] - b[1]);
    let used = 0;
    let peak = 0;
    for (const [, delta] of points) {
      used += delta;
      if (used > peak) peak = used;
    }
    return peak;
  }
  
  function overlaps(left, right) {
    return left.fromBTU < right.untilBTU && right.fromBTU < left.untilBTU;
  }
  
  function freezeReservation(reservation) {
    return Object.freeze({ ...reservation });
  }
  
  function createResourcePool({ id, kind, capacity, unit = 'unit' }) {
    identifier(id, 'id');
    if (!Object.values(POOL_KIND).includes(kind)) {
      throw new ResourceError(RESOURCE_REASON.InvalidKind, `未知资源池类型：${kind}`, { kind });
    }
    positiveInteger(capacity, 'capacity');
    if (kind === POOL_KIND.Exclusive && capacity !== 1) {
      throw new ResourceError(RESOURCE_REASON.InvalidPool, '独占池的 capacity 必须为 1。', { id });
    }
    return Object.freeze({ id, kind, capacity, unit, total: capacity, committed: 0, reserved: 0 });
  }
  
  class ResourceBook {
    #pools = new Map();
    #reservations = new Map();
  
    constructor(pools = []) {
      for (const pool of pools) {
        if (this.#pools.has(pool.id)) {
          throw new ResourceError(RESOURCE_REASON.DuplicatePool, `资源池重复：${pool.id}`, { id: pool.id });
        }
        this.#pools.set(pool.id, {
          id: pool.id,
          kind: pool.kind,
          capacity: pool.capacity,
          unit: pool.unit,
          total: pool.total ?? pool.capacity,
          committed: 0
        });
      }
    }
  
    pool(id) {
      const pool = this.#requirePool(id);
      return Object.freeze({
        id: pool.id,
        kind: pool.kind,
        capacity: pool.capacity,
        unit: pool.unit,
        total: pool.total,
        committed: pool.committed,
        available: this.available(id)
      });
    }
  
    reservation(id) {
      identifier(id, 'reservationId');
      const reservation = this.#reservations.get(id);
      if (!reservation) {
        throw new ResourceError(RESOURCE_REASON.InvalidReservation, `未知预留：${id}`, { id });
      }
      return freezeReservation(reservation);
    }
  
    available(id, fromBTU = 0, untilBTU = Number.MAX_SAFE_INTEGER) {
      const pool = this.#requirePool(id);
      const reservations = [...this.#reservations.values()].filter((item) => item.poolId === id && item.state !== RESERVATION_STATE.Released);
      if (pool.kind === POOL_KIND.Inventory) {
        const reserved = reservations
          .filter((item) => item.state === RESERVATION_STATE.Active)
          .reduce((sum, item) => sum + item.amount, 0);
        return pool.total - pool.committed - reserved;
      }
      if (pool.kind === POOL_KIND.Instant) {
        return Math.max(0, pool.total - pool.committed);
      }
      const interval = normalizeInterval(fromBTU, untilBTU, true);
      const used = peakUsage(reservations, interval);
      return Math.max(0, pool.capacity - used);
    }
  
    reserve(request) {
      const records = this.#validateReservation(request, [...this.#reservations.values()]);
      const record = records[0];
      this.#reservations.set(record.id, record);
      return freezeReservation(record);
    }
  
    reserveBatch(requests) {
      if (!Array.isArray(requests) || requests.length === 0) {
        throw new ResourceError(RESOURCE_REASON.InvalidReservation, 'reserveBatch 需要非空请求数组。');
      }
      const existing = [...this.#reservations.values()];
      const pending = [];
      const records = [];
      for (const request of requests) {
        const [record] = this.#validateReservation(request, [...existing, ...pending]);
        pending.push(record);
        records.push(record);
      }
      for (const record of records) {
        this.#reservations.set(record.id, record);
      }
      return Object.freeze(records.map(freezeReservation));
    }
  
    commit(id) {
      identifier(id, 'reservationId');
      const reservation = this.#requireReservation(id);
      if (reservation.state !== RESERVATION_STATE.Active) {
        throw new ResourceError(RESOURCE_REASON.InvalidState, `预留 ${id} 当前不是 active。`, { id, state: reservation.state });
      }
      const pool = this.#requirePool(reservation.poolId);
      reservation.state = RESERVATION_STATE.Committed;
      if (pool.kind === POOL_KIND.Inventory) {
        pool.committed += reservation.amount;
      }
      return freezeReservation(reservation);
    }
  
    release(id) {
      identifier(id, 'reservationId');
      const reservation = this.#requireReservation(id);
      if (reservation.state === RESERVATION_STATE.Released) {
        throw new ResourceError(RESOURCE_REASON.InvalidState, `预留 ${id} 已经释放。`, { id });
      }
      const pool = this.#requirePool(reservation.poolId);
      if (pool.kind === POOL_KIND.Inventory && reservation.state === RESERVATION_STATE.Committed) {
        throw new ResourceError(RESOURCE_REASON.InvalidState, '库存型已提交预留不能释放。', { id });
      }
      reservation.state = RESERVATION_STATE.Released;
      return freezeReservation(reservation);
    }
  
    consume({ id, poolId, amount = 1, actionId = '', phaseId = '' }) {
      identifier(id, 'id');
      if (this.#reservations.has(id)) {
        throw new ResourceError(RESOURCE_REASON.DuplicateReservation, `预留 id 重复：${id}`, { id });
      }
      identifier(poolId, 'poolId');
      positiveInteger(amount, 'amount');
      const pool = this.#requirePool(poolId);
      if (pool.kind !== POOL_KIND.Inventory && pool.kind !== POOL_KIND.Instant) {
        throw new ResourceError(RESOURCE_REASON.InvalidPool, '只有库存型或瞬时型资源池可以 consume。', { poolId });
      }
      if (this.available(poolId) < amount) {
        throw new ResourceError(RESOURCE_REASON.InsufficientCapacity, `资源池 ${poolId} 可用量不足。`, {
          poolId,
          requested: amount,
          available: this.available(poolId)
        });
      }
      pool.committed += amount;
      const reservation = Object.freeze({
        id,
        poolId,
        actionId,
        phaseId,
        amount,
        fromBTU: null,
        untilBTU: null,
        state: RESERVATION_STATE.Committed
      });
      this.#reservations.set(id, { ...reservation });
      return reservation;
    }
  
    snapshot() {
      const pools = [...this.#pools.values()].map((pool) =>
        Object.freeze({
          id: pool.id,
          kind: pool.kind,
          capacity: pool.capacity,
          unit: pool.unit,
          total: pool.total,
          committed: pool.committed,
          available: this.available(pool.id, pool.kind === POOL_KIND.Inventory || pool.kind === POOL_KIND.Instant ? null : 0, pool.kind === POOL_KIND.Inventory || pool.kind === POOL_KIND.Instant ? null : Number.MAX_SAFE_INTEGER)
        })
      );
      return Object.freeze({
        pools: Object.freeze(pools),
        reservations: Object.freeze([...this.#reservations.values()].map(freezeReservation))
      });
    }
  
    #validateReservation(request, existing) {
      if (!request || typeof request !== 'object') {
        throw new ResourceError(RESOURCE_REASON.InvalidReservation, '预留请求必须是对象。');
      }
      const { id, poolId, actionId = '', phaseId = '', amount = 1 } = request;
      identifier(id, 'id');
      identifier(poolId, 'poolId');
      positiveInteger(amount, 'amount');
      if (existing.some((item) => item.id === id)) {
        throw new ResourceError(RESOURCE_REASON.DuplicateReservation, `预留 id 重复：${id}`, { id });
      }
      const pool = this.#requirePool(poolId);
      if (pool.kind === POOL_KIND.Instant) {
        throw new ResourceError(RESOURCE_REASON.InvalidPool, '瞬时型资源使用 consume，不使用 reserve。', { poolId });
      }
      if (pool.kind === POOL_KIND.Exclusive && amount !== 1) {
        throw new ResourceError(RESOURCE_REASON.InvalidReservation, '独占型预留的 amount 必须为 1。', { id });
      }
      const interval = normalizeInterval(
        request.fromBTU,
        request.untilBTU,
        pool.kind !== POOL_KIND.Inventory
      );
      const active = existing.filter(
        (item) => item.poolId === poolId && item.state !== RESERVATION_STATE.Released
      );
      if (pool.kind === POOL_KIND.Inventory) {
        const reserved = active
          .filter((item) => item.state === RESERVATION_STATE.Active)
          .reduce((sum, item) => sum + item.amount, 0);
        if (pool.total - pool.committed - reserved < amount) {
          throw new ResourceError(RESOURCE_REASON.InsufficientCapacity, `资源池 ${poolId} 可用量不足。`, {
            poolId,
            requested: amount,
            available: pool.total - pool.committed - reserved
          });
        }
      } else if (pool.kind === POOL_KIND.Exclusive) {
        if (active.some((item) => overlaps(item, interval))) {
          throw new ResourceError(RESOURCE_REASON.ExclusiveConflict, `独占资源 ${poolId} 已被占用。`, { poolId });
        }
      } else {
        const used = peakUsage(active, interval);
        if (used + amount > pool.capacity) {
          throw new ResourceError(RESOURCE_REASON.InsufficientCapacity, `资源池 ${poolId} 在区间内容量不足。`, {
            poolId,
            requested: amount,
            available: pool.capacity - used
          });
        }
      }
      return [
        {
          id,
          poolId,
          actionId,
          phaseId,
          amount,
          fromBTU: interval.fromBTU,
          untilBTU: interval.untilBTU,
          state: RESERVATION_STATE.Active
        }
      ];
    }
  
    #requirePool(id) {
      const pool = this.#pools.get(id);
      if (!pool) {
        throw new ResourceError(RESOURCE_REASON.UnknownPool, `未知资源池：${id}`, { id });
      }
      return pool;
    }
  
    #requireReservation(id) {
      const reservation = this.#reservations.get(id);
      if (!reservation) {
        throw new ResourceError(RESOURCE_REASON.InvalidReservation, `未知预留：${id}`, { id });
      }
      return reservation;
    }
  }
  
  function createCapabilityProvision({
    id,
    capabilityId,
    providerId,
    status = CAPABILITY_STATUS.Available,
    capacity = 1,
    dependsOn = []
  }) {
    identifier(id, 'id');
    identifier(capabilityId, 'capabilityId');
    identifier(providerId, 'providerId');
    if (!Object.values(CAPABILITY_STATUS).includes(status)) {
      throw new ResourceError(RESOURCE_REASON.InvalidCapability, `未知能力状态：${status}`, { status });
    }
    positiveInteger(capacity, 'capacity');
    if (!Array.isArray(dependsOn) || dependsOn.some((item) => typeof item !== 'string' || item.trim() === '')) {
      throw new ResourceError(RESOURCE_REASON.InvalidCapability, 'dependsOn 必须是非空字符串数组。');
    }
    return Object.freeze({
      id,
      capabilityId,
      providerId,
      status,
      capacity,
      dependsOn: Object.freeze([...dependsOn])
    });
  }
  
  class CapabilityProfile {
    #provisions = new Map();
  
    constructor({ shipId, provisions = [] }) {
      identifier(shipId, 'shipId');
      this.shipId = shipId;
      for (const provision of provisions) {
        if (this.#provisions.has(provision.id)) {
          throw new ResourceError(RESOURCE_REASON.InvalidCapability, `能力提供重复：${provision.id}`, { id: provision.id });
        }
        this.#provisions.set(provision.id, provision);
      }
    }
  
    resolve(capabilityId) {
      identifier(capabilityId, 'capabilityId');
      const provisions = [...this.#provisions.values()].filter((item) => item.capabilityId === capabilityId);
      if (provisions.length === 0) {
        return Object.freeze({
          capabilityId,
          status: CAPABILITY_STATUS.Unknown,
          available: false,
          reason: 'NO_PROVISION'
        });
      }
      const rank = [CAPABILITY_STATUS.Available, CAPABILITY_STATUS.Degraded, CAPABILITY_STATUS.Restricted, CAPABILITY_STATUS.Unavailable, CAPABILITY_STATUS.Unknown];
      const best = rank.find((status) => provisions.some((item) => item.status === status));
      if (best === CAPABILITY_STATUS.Unknown) {
        return Object.freeze({ capabilityId, status: best, available: false, reason: 'UNKNOWN_PROVISION' });
      }
      return Object.freeze({
        capabilityId,
        status: best,
        available: best === CAPABILITY_STATUS.Available || best === CAPABILITY_STATUS.Degraded,
        reason: null
      });
    }
  
    snapshot() {
      return Object.freeze([...this.#provisions.values()].map((item) => Object.freeze({ ...item, dependsOn: Object.freeze([...item.dependsOn]) })));
    }
  }
  
  
  
  return { createResourcePool, createCapabilityProvision, ResourceBook, CapabilityProfile, POOL_KIND, RESERVATION_STATE, CAPABILITY_STATUS, RESOURCE_REASON, ResourceError };
};

__defs["src/battle/ship-assembly.js"] = function () {
  /**
   * Pre-battle ship assembly.
   *
   * This module owns only the stable configuration: hull slots, component
   * definitions, installed component instances and derived capability
   * provisions. It does not own V3 runtime state or battle-time damage.
   */
  
  const SHIP_SLOT_KIND = Object.freeze({
    WORKBENCH: 'workbench',
    REACTOR: 'reactor',
    PROPULSION: 'propulsion',
    SENSOR: 'sensor',
    WEAPON: 'weapon',
    UTILITY: 'utility',
  });
  
  const COMPONENT_STATE = Object.freeze({
    INTACT: 'intact',
    DAMAGED: 'damaged',
    DESTROYED: 'destroyed',
  });
  
  const SHIP_ASSEMBLY_REASON = Object.freeze({
    INVALID_BLUEPRINT: 'INVALID_BLUEPRINT',
    INVALID_COMPONENT: 'INVALID_COMPONENT',
    INVALID_INSTALLATION: 'INVALID_INSTALLATION',
    UNKNOWN_SLOT: 'UNKNOWN_SLOT',
    UNKNOWN_COMPONENT: 'UNKNOWN_COMPONENT',
    SLOT_MISMATCH: 'SLOT_MISMATCH',
    SLOT_OCCUPIED: 'SLOT_OCCUPIED',
    DUPLICATE_INSTANCE: 'DUPLICATE_INSTANCE',
    DUPLICATE_SLOT: 'DUPLICATE_SLOT',
    DUPLICATE_COMPONENT: 'DUPLICATE_COMPONENT',
    INVALID_STATE: 'INVALID_STATE',
  });
  
  class ShipAssemblyError extends Error {
    constructor(code, message, details = {}) {
      super(message);
      this.name = 'ShipAssemblyError';
      this.code = code;
      this.details = details;
    }
  }
  
  function requireId(value, field) {
    if (typeof value !== 'string' || value.trim() === '') {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, `${field} 必须是非空字符串。`, { field });
    }
    return value;
  }
  
  function clone(value) {
    return value === undefined ? undefined : structuredClone(value);
  }
  
  function deepFreeze(value) {
    if (Array.isArray(value)) {
      for (const item of value) deepFreeze(item);
      return Object.freeze(value);
    }
    if (value && typeof value === 'object') {
      for (const key of Object.keys(value)) deepFreeze(value[key]);
      return Object.freeze(value);
    }
    return value;
  }
  
  function isPlainObject(value) {
    return value !== null && typeof value === 'object' && !Array.isArray(value);
  }
  
  function createComponentDefinition({
    id,
    revision = 1,
    slotKind,
    capabilities = [],
    tags = [],
  } = {}) {
    requireId(id, 'component id');
    requireId(slotKind, 'slotKind');
    if (!Number.isInteger(revision) || revision <= 0) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, 'revision 必须是正整数。', { id });
    }
    if (!Object.values(SHIP_SLOT_KIND).includes(slotKind)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, `未知槽位类型：${slotKind}`, { id });
    }
    if (!Array.isArray(capabilities)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, 'capabilities 必须是数组。', { id });
    }
    const seen = new Set();
    const normalizedCapabilities = capabilities.map((provision) => {
      if (!isPlainObject(provision)) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, '能力提供项必须是对象。', { id });
      }
      requireId(provision.capability, 'capability');
      if (seen.has(provision.capability)) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.DUPLICATE_COMPONENT, `组件 ${id} 重复提供能力 ${provision.capability}。`, {
          id,
          capability: provision.capability,
        });
      }
      seen.add(provision.capability);
      return deepFreeze({ capability: provision.capability, parameters: clone(provision.parameters ?? {}) });
    });
    return deepFreeze({
      id,
      revision,
      slotKind,
      capabilities: normalizedCapabilities,
      tags: [...tags],
    });
  }
  
  function createShipBlueprint({
    id,
    revision = 1,
    driverLiquid,
    slots = [],
    baseCapabilities = [],
  } = {}) {
    requireId(id, 'blueprint id');
    if (!['yin', 'yang'].includes(driverLiquid)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, 'driverLiquid 必须是 yin 或 yang。', { id });
    }
    if (!Number.isInteger(revision) || revision <= 0) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, 'revision 必须是正整数。', { id });
    }
    const slotIds = new Set();
    const normalizedSlots = slots.map((slot) => {
      if (!isPlainObject(slot)) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, 'slot 必须是对象。', { id });
      }
      requireId(slot.slotId, 'slotId');
      if (slotIds.has(slot.slotId)) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.DUPLICATE_SLOT, `槽位重复：${slot.slotId}`, { slotId: slot.slotId });
      }
      slotIds.add(slot.slotId);
      if (!Object.values(SHIP_SLOT_KIND).includes(slot.kind)) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, `未知槽位类型：${slot.kind}`, { slotId: slot.slotId });
      }
      const accepts = slot.accepts ?? [slot.kind];
      if (!Array.isArray(accepts) || accepts.length === 0 || !accepts.every((kind) => Object.values(SHIP_SLOT_KIND).includes(kind))) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_BLUEPRINT, `槽位 ${slot.slotId} 的 accepts 非法。`, { slotId: slot.slotId });
      }
      return deepFreeze({ slotId: slot.slotId, kind: slot.kind, accepts });
    });
    return deepFreeze({
      id,
      revision,
      driverLiquid,
      slots: normalizedSlots,
      baseCapabilities: baseCapabilities.map((provision) => {
        requireId(provision.capability, 'capability');
        return deepFreeze({ capability: provision.capability, parameters: clone(provision.parameters ?? {}) });
      }),
    });
  }
  
  function createComponentInstance({ instanceId, definitionId, slotId, state = COMPONENT_STATE.INTACT } = {}) {
    requireId(instanceId, 'instanceId');
    requireId(definitionId, 'definitionId');
    requireId(slotId, 'slotId');
    if (!Object.values(COMPONENT_STATE).includes(state)) {
      throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_STATE, `未知组件状态：${state}`, { instanceId });
    }
    return deepFreeze({ instanceId, definitionId, slotId, state });
  }
  
  class ShipAssembly {
    constructor({ blueprint, definitions, installations = [] }) {
      this.blueprint = blueprint;
      if (!Array.isArray(definitions) || definitions.length === 0) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.INVALID_COMPONENT, 'definitions 不能为空。');
      }
      this.definitions = new Map();
      for (const definition of definitions) {
        if (this.definitions.has(definition.id)) {
          throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.DUPLICATE_COMPONENT, `组件定义重复：${definition.id}`, {
            definitionId: definition.id,
          });
        }
        this.definitions.set(definition.id, definition);
      }
  
      this.slots = new Map(blueprint.slots.map((slot) => [slot.slotId, slot]));
      this.instances = new Map();
      this.bySlot = new Map();
      for (const installation of installations) {
        this._install(installation);
      }
    }
  
    _install(installation) {
      const instance = createComponentInstance(installation);
      if (this.instances.has(instance.instanceId)) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.DUPLICATE_INSTANCE, `组件实例重复：${instance.instanceId}`, {
          instanceId: instance.instanceId,
        });
      }
      const slot = this.slots.get(instance.slotId);
      if (!slot) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.UNKNOWN_SLOT, `未知槽位：${instance.slotId}`, { slotId: instance.slotId });
      }
      const definition = this.definitions.get(instance.definitionId);
      if (!definition) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.UNKNOWN_COMPONENT, `未知组件定义：${instance.definitionId}`, {
          definitionId: instance.definitionId,
        });
      }
      if (!slot.accepts.includes(definition.slotKind)) {
        throw new ShipAssemblyError(
          SHIP_ASSEMBLY_REASON.SLOT_MISMATCH,
          `组件 ${definition.id} 不能安装到槽位 ${slot.slotId}（需要 ${slot.accepts.join('/')}，实际 ${definition.slotKind}）。`,
          { slotId: slot.slotId, definitionId: definition.id },
        );
      }
      if (this.bySlot.has(slot.slotId)) {
        throw new ShipAssemblyError(SHIP_ASSEMBLY_REASON.SLOT_OCCUPIED, `槽位 ${slot.slotId} 已被占用。`, {
          slotId: slot.slotId,
        });
      }
      this.instances.set(instance.instanceId, { ...instance, definition });
      this.bySlot.set(slot.slotId, instance.instanceId);
    }
  
    capabilities() {
      const providers = new Map();
      const add = (capability, parameters, source, state) => {
        if (!providers.has(capability)) providers.set(capability, []);
        providers.get(capability).push({ parameters: clone(parameters), source, state });
      };
  
      for (const provision of this.blueprint.baseCapabilities) {
        add(provision.capability, provision.parameters, { kind: 'ship', id: this.blueprint.id }, 'intact');
      }
      for (const instance of this.instances.values()) {
        for (const provision of instance.definition.capabilities) {
          add(provision.capability, provision.parameters, { kind: 'component', id: instance.instanceId, definitionId: instance.definitionId }, instance.state);
        }
      }
  
      const result = [];
      for (const [capability, entries] of providers) {
        const intact = entries.filter((entry) => entry.state === COMPONENT_STATE.INTACT);
        const damaged = entries.filter((entry) => entry.state === COMPONENT_STATE.DAMAGED);
        const status = intact.length > 0 ? 'available' : damaged.length > 0 ? 'degraded' : 'unavailable';
        result.push(
          deepFreeze({
            capability,
            status,
            providers: entries.map((entry) => ({
              source: entry.source,
              state: entry.state,
              parameters: entry.parameters,
            })),
          }),
        );
      }
      result.sort((left, right) => left.capability.localeCompare(right.capability));
      return deepFreeze(result);
    }
  
    capability(name) {
      return this.capabilities().find((profile) => profile.capability === name);
    }
  
    snapshot() {
      return deepFreeze({
        blueprintId: this.blueprint.id,
        blueprintRevision: this.blueprint.revision,
        driverLiquid: this.blueprint.driverLiquid,
        slots: this.blueprint.slots.map((slot) => ({ ...slot })),
        instances: Array.from(this.instances.values(), (instance) => ({
          instanceId: instance.instanceId,
          definitionId: instance.definitionId,
          slotId: instance.slotId,
          state: instance.state,
        })),
        capabilities: this.capabilities(),
      });
    }
  }
  
  function assembleShip({ blueprint, definitions, installations = [] } = {}) {
    return new ShipAssembly({ blueprint, definitions, installations });
  }
  
  return { createComponentDefinition, createShipBlueprint, createComponentInstance, assembleShip, SHIP_SLOT_KIND, COMPONENT_STATE, SHIP_ASSEMBLY_REASON, ShipAssemblyError, ShipAssembly };
};

__defs["src/battle/runtime.js"] = function () {
  const { planLegacyPlayerSkill } = __req("src/battle/player-skill-planning.js");
  function deepFreeze(value) {
    if (Array.isArray(value)) { value.forEach(deepFreeze); return Object.freeze(value); }
    if (value && typeof value === 'object') { Object.values(value).forEach(deepFreeze); return Object.freeze(value); }
    return value;
  }
  
  const { planLegacyEnemyAttack } = __req("src/battle/enemy-attack-planning.js");
  const { legacyMovementAllowance, planLegacyEnemyMovement } = __req("src/battle/enemy-planning.js");
  /**
   * BattleRuntime is the single coordinator for one battle:
   * timeline, pulse/K, combat, action lifecycle, resources, ship assembly and
   * movement. It does not own the external V3 server; a synchronous port can be
   * attached when a caller has already obtained a tick decision.
   */
  const { BattlePulseDriver,
    createPulseConfig, } = __req("src/battle/pulse.js");
  const { BattleSim,
    createSimConfig,
    createSkill, } = __req("src/battle/battle-sim.js");
  const { createShip, distance } = __req("src/battle/combat.js");
  const { createScheduledEvent } = __req("src/battle/timeline.js");
  const { BattleActionRegistry } = __req("src/battle/action.js");
  const { ResourceBook, createResourcePool } = __req("src/battle/resources.js");
  const { assembleShip } = __req("src/battle/ship-assembly.js");
  const { createGrid, createRoute, findGridPath, MovementPlan } = __req("src/battle/movement.js");
  const { replaceTerrainCells } = __req("src/battle/terrain-domain.js");
  const { MAX_RESOURCE } = __req("src/config.js");
  
  const DEFAULT_WEAPON = Object.freeze({ damage: 6, shieldDamage: 6, range: 3, projectileBTU: 1 });
  
  function firstProvider(assembly, capability) {
    return assembly.capability(capability)?.providers?.[0]?.parameters ?? null;
  }
  
  function numberOr(value, fallback) {
    return Number.isFinite(value) ? value : fallback;
  }
  
  function createAssembledShip({ assembly, team = 'A', id, position = { x: 0, y: 0 } } = {}) {
    if (!assembly) throw new Error('createAssembledShip 需要 assembly。');
    const hull = numberOr(firstProvider(assembly, 'hull')?.maxHp ?? firstProvider(assembly, 'hull')?.hp, 30);
    const shield = numberOr(firstProvider(assembly, 'shield')?.maxShield, 0);
    const energy = numberOr(firstProvider(assembly, 'energy')?.capacity, 3);
    const weaponParams = firstProvider(assembly, 'weapon');
    const weapon = weaponParams
      ? {
          id: `${assembly.blueprint.id}:weapon`,
          damage: numberOr(weaponParams.damage, DEFAULT_WEAPON.damage),
          shieldDamage: numberOr(weaponParams.shieldDamage, numberOr(weaponParams.damage, DEFAULT_WEAPON.shieldDamage)),
          range: numberOr(weaponParams.range, DEFAULT_WEAPON.range),
          projectileBTU: numberOr(weaponParams.projectileBTU, DEFAULT_WEAPON.projectileBTU),
        }
      : null;
    return {
      ship: createShip({
        id: id ?? `${assembly.blueprint.id}-1`,
        team,
        hull,
        shield,
        position,
        weapon,
      }),
      energyCapacity: energy,
      blueprintId: assembly.blueprint.id,
    };
  }
  
  function buildShips(ships, assembly) {
    if (Array.isArray(ships) && ships.length > 0) {
      return { ships, energyCapacities: new Map() };
    }
    const entries = Array.isArray(assembly) ? assembly : assembly ? [assembly] : [];
    if (entries.length < 2) {
      throw new Error('BattleRuntime 需要至少两艘飞船或两份 assembly。');
    }
    const built = entries.map((entry, index) => {
      const resolved = entry.assembly ?? assembleShip(entry);
      return createAssembledShip({
        assembly: resolved,
        team: entry.team ?? (index === 0 ? 'A' : 'B'),
        id: entry.id ?? `${resolved.blueprint.id}-${index + 1}`,
        position: entry.position ?? { x: index === 0 ? 1 : 6, y: 1 },
      });
    });
    return {
      ships: built.map((entry) => entry.ship),
      energyCapacities: new Map(built.map((entry) => [entry.ship.id, entry.energyCapacity])),
      assemblies: built.map((entry) => ({ id: entry.ship.id, blueprintId: entry.blueprintId })),
    };
  }
  
  function createV3AdapterPort(adapter, { decisions = [], defaultDecision = null } = {}) {
    if (!adapter || typeof adapter.submit !== 'function') {
      throw new Error('createV3AdapterPort 需要带 submit 的 adapter。');
    }
    const resolved = new Map();
    for (const decision of decisions) {
      if (!decision?.requestId) throw new Error('decision 需要 requestId。');
      resolved.set(decision.requestId, decision);
    }
    return {
      submit(request) {
        if (resolved.has(request.requestId)) {
          const decision = resolved.get(request.requestId);
          resolved.delete(request.requestId);
          return decision;
        }
        if (defaultDecision) return defaultDecision;
        return { status: 'unknown', payload: { reason: 'awaiting-v3-decision', requestId: request.requestId } };
      },
      async resolve(request) {
        const result = await adapter.submit(request);
        resolved.set(request.requestId, result);
        return result;
      },
      pending() {
        return resolved.size;
      },
    };
  }
  
  class BattleRuntime {
    constructor({
      battleId = 'runtime',
      ships = null,
      assembly = null,
      roundLength = 20,
      pulseTimes = [1, 6, 11, 16],
      kMax = 1,
      skills = [],
      port = null,
      grid = null,
      terrainBoard = null,
      objectives = [],
      scenarioMetadata = null,
    } = {}) {
      const built = buildShips(ships, assembly);
      this.sim = new BattleSim({
        battleId,
        ships: built.ships,
        config: createSimConfig({ roundLength }),
      });
      this.skills = new Map(skills.map((skill) => [skill.id, createSkill(skill)]));
      this.port = port;
      this.terrainBoard = terrainBoard;
      this.objectives = deepFreeze(structuredClone(objectives));
      this.scenarioMetadata = scenarioMetadata ? deepFreeze(structuredClone(scenarioMetadata)) : null;
      this.roundPhase = 'Planning';
      this.stats = {
        shots: 0, hits: 0, emptyShots: 0, damageDealt: 0, damageTaken: 0,
        kills: 0, guards: 0, overheat: 0,
        ...(scenarioMetadata?.stats ?? {}),
      };
      this.grid = grid ?? createGrid({
        id: `${battleId}:grid`,
        width: terrainBoard?.width ?? 8,
        height: terrainBoard?.height ?? 5,
        terrainBoard,
      });
      const occupiedAtStart = new Set();
      for (const ship of this.sim.ships) {
        if (!this.grid.isInside(ship.position) || this.grid.isBlocked(ship.position)) {
          throw new Error(`飞船 ${ship.id} 的初始位置无效或被地形阻挡。`);
        }
        const key = `${ship.position.x},${ship.position.y}`;
        if (occupiedAtStart.has(key)) throw new Error(`多艘飞船不能占据同一格：${key}`);
        occupiedAtStart.add(key);
      }
      this.energyCapacities = built.energyCapacities;
      this.resources = new ResourceBook(
        this.sim.ships.map((ship) =>
          createResourcePool({
            id: `energy:${ship.id}`,
            kind: 'capacity',
            capacity: this.energyCapacities.get(ship.id) ?? 3,
            unit: 'energy',
          }),
        ),
      );
      this.actions = new BattleActionRegistry();
      this._activeActions = new Map();
      this._movementPlans = new Map();
      this._roundActionState = new Map(this.sim.ships.map((ship) => [ship.id, {
        hasMoved: false,
        hasActed: false,
        hasModeSwitched: false,
      }]));
      this._scheduledPlayerSkillCosts = new Map();
      this._scheduledPlayerSkillSlots = new Set();
      this._pendingTelegraphEventIds = new Set();
      this._intelByTeam = new Map();
      this.roundLength = roundLength;
      this.pulse = new BattlePulseDriver(
        createPulseConfig({ roundLength, pulseTimes, kMax }),
        {
          ships: this.sim.ships,
          isEligible: (shipId) => this._isEligible(shipId),
          requestTick: (request) => (this.port ? this.port.submit(request, this) : this._requestTick(request)),
        },
      );
      this._schedulePulses(0);
      this._refreshIntel();
    }
  
    get timeline() { return this.sim.timeline; }
    get trace() { return this.sim.trace; }
    get result() { return this.sim.result; }
    get btu() { return this.timeline.currentBTU; }
  
    _readyKey(shipId, skillId) { return `${shipId}:${skillId}`; }
  
    _isEligible(shipId) {
      const ship = this.sim.getShip(shipId);
      if (ship.status !== 'operational') return false;
      return [...this.sim.readySkills].some((key) => key.startsWith(`${shipId}:`));
    }
  
    _requestTick(request) {
      const ship = this.sim.getShip(request.shipId);
      const skillKey = [...this.sim.readySkills].find((key) => key.startsWith(`${request.shipId}:`));
      if (!skillKey) return 'rejected';
      const skillId = skillKey.slice(request.shipId.length + 1);
      const skill = this.skills.get(skillId);
      if (!skill) return { status: 'rejected', payload: { reason: 'unknown-skill' } };
      const target = this.sim.ships.find(
        (other) => other.id !== ship.id && other.status === 'operational' && distance(ship.position, other.position) <= skill.range,
      );
      if (!target) return { status: 'rejected', payload: { reason: 'no-target' } };
      return { status: 'accepted', payload: { skillId, targetId: target.id } };
    }
  
    _schedulePulses(roundIndex) {
      for (const time of this.pulse.config.pulseTimes) {
        const btu = roundIndex * this.roundLength + time;
        this.timeline.schedule(createScheduledEvent({
          id: `${this.sim.battleId}:pulse:${btu}`,
          btu,
          phase: 'Pulse',
          type: 'pulse.tick',
          stableKey: `pulse:${btu}`,
          payload: { btu, roundIndex },
        }));
      }
    }
  
    _scheduleRoundStart(roundIndex) {
      const btu = roundIndex * this.roundLength;
      this.timeline.schedule(createScheduledEvent({
        id: `${this.sim.battleId}:round-start:${roundIndex}`,
        btu,
        phase: 'RoundStart',
        type: 'round.start',
        stableKey: `round-start:${roundIndex}`,
        payload: { roundIndex },
      }));
      this._schedulePulses(roundIndex);
    }
  
    _applyRoundStartResources() {
      for (const ship of this.sim.ships) {
        if (ship.status !== 'operational' || !ship.resources) continue;
        const terrain = this.grid.terrainAt(ship.position);
        const changes = {};
        for (const key of ['charge', 'heat']) {
          const before = ship.resources[key] ?? 0;
          const delta = terrain?.resourceEffects?.[key] ?? 0;
          const after = Math.min(MAX_RESOURCE, Math.max(0, before + delta));
          ship.resources[key] = after;
          if (after !== before) changes[key] = { before, delta, after };
        }
        if (Object.keys(changes).length > 0) {
          this.sim._log('terrain.resource-regenerated', {
            shipId: ship.id,
            terrain: terrain?.kind ?? 'unknown',
            changes,
          });
        }
        if (ship.legacyKind === 'player' && (ship.resources.heat ?? 0) >= MAX_RESOURCE) {
          this.stats.overheat += 1;
          const applied = this.sim.applySystemDamage({
            targetId: ship.id,
            damage: 6,
            reason: 'overheat',
            btu: this.btu,
          });
          this.sim._log('legacy.overheat', {
            shipId: ship.id,
            heat: ship.resources.heat,
            damage: applied?.damage ?? 0,
            overheatCount: this.stats.overheat,
          });
        }
      }
    }
  
    _resolvePulse() {
      const pulse = this.pulse.runPulse();
      for (const request of pulse.requests) {
        if (request.status !== 'accepted') continue;
        this.pulse.commitInbox(request.requestId, request.payload);
        const { skillId, targetId } = request.payload ?? {};
        const skill = this.skills.get(skillId);
        if (!skill) continue;
        const actionId = `action:${request.requestId}`;
        const reservationId = `resource:${request.requestId}`;
        this.resources.reserve({
          id: reservationId,
          poolId: `energy:${request.shipId}`,
          amount: 1,
          actionId,
          fromBTU: request.btu,
          untilBTU: request.btu + 1,
        });
        const action = this.actions.create({
          id: actionId,
          ownerId: request.shipId,
          type: 'skill',
          phases: [{ name: 'resolve', payload: { skillId, targetId } }],
        });
        action.lock().admit().begin();
        this._activeActions.set(actionId, { action, reservationId, resolveBTU: request.btu + 1 });
        this.sim.scheduleSkill({ shipId: request.shipId, targetId, skill, btu: request.btu + 1 });
      }
      if (pulse.pulseIndex === this.pulse.config.pulseTimes.length - 1) {
        this._scheduleRoundStart(pulse.roundIndex + 1);
      }
      return pulse;
    }
  
    scheduleWeapon({ attackerId, targetId, btu = this.btu + 1 } = {}) {
      this._assertPlanningPhase();
      const attacker = this.sim.getShip(attackerId);
      const target = this.sim.getShip(targetId);
      if (attacker.status !== 'operational') {
        const error = new Error(`攻击舰不可用：${attackerId}`);
        error.code = 'ACTOR_UNAVAILABLE';
        throw error;
      }
      if (target.status !== 'operational') {
        const error = new Error(`目标不可用：${targetId}`);
        error.code = 'TARGET_UNAVAILABLE';
        throw error;
      }
      if (!attacker.weapon) {
        const error = new Error(`攻击舰没有可用武器：${attackerId}`);
        error.code = 'WEAPON_UNAVAILABLE';
        throw error;
      }
      if (!Number.isInteger(btu) || btu <= this.btu) {
        const error = new Error('武器发射时间必须晚于当前 BTU。');
        error.code = 'INVALID_SCHEDULE_TIME';
        throw error;
      }
      this.sim.scheduleWeapon({ attackerId, targetId, btu });
      return Object.freeze({ attackerId, targetId, scheduledBTU: btu });
    }
  
    lockEnemyTelegraphs({ playerId } = {}) {
      this._assertPlanningPhase();
      const player = this.sim.getShip(playerId);
      const enemies = this.sim.ships.filter((ship) => ship.team !== player.team && ship.status === 'operational'
        && !this._roundActionState.get(ship.id)?.hasActed
        && !ship.tacticalState?.stunned);
      const locked = [];
      for (const enemy of enemies) {
        const movement = [...this._movementPlans.values()].find((entry) => entry.shipId === enemy.id);
        const projectedPosition = movement?.plan.route.waypoints.at(-1) ?? enemy.position;
        const attackOrigin = projectedPosition === enemy.position
          ? enemy : { ...enemy, position: { ...projectedPosition } };
        const rawPlan = planLegacyEnemyAttack({ enemy: attackOrigin, player, grid: this.grid });
        const plan = rawPlan ? deepFreeze({
          ...rawPlan,
          lockedOriginPosition: { ...projectedPosition },
        }) : null;
        const tacticalState = structuredClone(enemy.tacticalState ?? {});
        tacticalState.telegraph = plan;
        enemy.tacticalState = tacticalState;
        if (plan) {
          const actionState = this._roundActionState.get(enemy.id);
          if (actionState) actionState.hasActed = true;
          const visibleToTeams = ['A', 'B'].filter((team) => team !== enemy.team
            && Boolean(this._intelByTeam.get(team)?.visible[enemy.position.y]?.[enemy.position.x]));
          this.sim._log('enemy.telegraph.locked', {
            enemyId: enemy.id,
            enemyTeam: enemy.team,
            enemyPosition: { ...enemy.position },
            visibleToTeams,
            skillId: plan.skillId,
            targetId: plan.targetId,
            lockedTargetPosition: { ...plan.lockedTargetPosition },
            coveredTiles: plan.coveredTiles.map((tile) => ({ ...tile })),
          });
          locked.push(plan);
        }
      }
      return Object.freeze(locked);
    }
  
    resolveEnemyTelegraphs() {
      if (!this.hasPendingRoundResolution()) {
        const error = new Error('必须先锁定本回合计划，才能排程敌方 Telegraph。');
        error.code = 'ROUND_NOT_LOCKED';
        throw error;
      }
      const pending = [];
      for (const enemy of this.sim.ships.filter((ship) => ship.status === 'operational')) {
        const plan = enemy.tacticalState?.telegraph;
        if (!plan) continue;
        enemy.tacticalState = { ...enemy.tacticalState, telegraph: null };
        const movement = [...this._movementPlans.values()].find((entry) => entry.shipId === enemy.id);
        const finalMovementSegment = movement?.plan.segments.at(-1) ?? null;
        const impactBTU = finalMovementSegment?.endBTU ?? this.btu + 1;
        const eventId = this.sim._nextId('enemy-telegraph');
        this.timeline.schedule(createScheduledEvent({
          id: eventId,
          btu: impactBTU,
          phase: 'Impact',
          type: 'enemy.telegraph.impact',
          stableKey: eventId,
          payload: { plan },
        }));
        this._pendingTelegraphEventIds.add(eventId);
        pending.push(Object.freeze({ eventId, enemyId: enemy.id, skillId: plan.skillId, impactBTU }));
      }
      return Object.freeze(pending);
    }
  
    planEnemyMoves({ playerId, segmentBTU = 2 } = {}) {
      this._assertPlanningPhase();
      if (!Number.isInteger(segmentBTU) || segmentBTU <= 0) {
        const error = new Error('Enemy movement segmentBTU must be a positive integer.');
        error.code = 'INVALID_SEGMENT_BTU';
        throw error;
      }
      const player = this.sim.getShip(playerId);
      const operationalEnemies = this.sim.ships.filter((ship) => ship.team !== player.team && ship.status === 'operational');
      const busy = operationalEnemies.find((enemy) => [...this._movementPlans.values()].some((entry) => entry.shipId === enemy.id));
      if (busy) {
        const error = new Error(`Enemy already has an active movement plan: ${busy.id}`);
        error.code = 'MOVEMENT_ALREADY_SCHEDULED';
        throw error;
      }
      const enemies = operationalEnemies.filter((ship) => !this._roundActionState.get(ship.id)?.hasMoved
        && !this._roundActionState.get(ship.id)?.hasActed
        && !ship.tacticalState?.stunned);
      const planned = enemies.map((enemy) => ({
        enemy,
        result: planLegacyEnemyMovement({
          enemy,
          player,
          grid: this.grid,
          otherUnits: this.sim.ships,
        }),
      }));
      const output = [];
      for (const { enemy, result } of planned) {
        enemy.tacticalState = structuredClone(result.tacticalState);
        let movement = null;
        if (result.path.length > 1) {
          movement = this.scheduleMove({
            shipId: enemy.id,
            waypoints: result.path,
            segmentBTU,
          });
        }
        this.sim._log('enemy.plan', {
          enemyId: enemy.id,
          intent: result.intent,
          path: result.path,
        });
        output.push(Object.freeze({
          enemyId: enemy.id,
          intent: result.intent,
          path: result.path,
          movement,
        }));
      }
      return Object.freeze(output);
    }
  
    scheduleMeleeAttack({ playerId, btu = null } = {}) {
      this._assertPlanningPhase();
      const player = this.sim.getShip(playerId);
      const actionState = this._roundActionState.get(playerId);
      if (player.team !== 'A' || player.status !== 'operational' || player.mode !== 'mecha') {
        const error = new Error('激光刀仅可由机甲形态的己方飞船使用。');
        error.code = 'MELEE_MODE_UNAVAILABLE';
        throw error;
      }
      if (actionState?.hasActed) {
        const error = new Error('本回合已经执行行动。');
        error.code = 'ROUND_ACTION_SPENT';
        throw error;
      }
      const origin = this._plannedPosition(playerId);
      const target = this.sim.ships.find((ship) => ship.team !== player.team
        && ship.status === 'operational'
        && Math.max(
          Math.abs(origin.x - ship.position.x),
          Math.abs(origin.y - ship.position.y),
        ) <= 1);
      if (!target) {
        const error = new Error('没有相邻的可攻击敌方单位。');
        error.code = 'MELEE_NO_TARGET';
        throw error;
      }
      const scheduledBTU = this._resolvePostMovementBTU(playerId, btu, '近战');
      const damage = Math.max(1, Math.round(30 * (player.stability === 2 ? 0.7 : 1)));
      this.sim.scheduleLegacyMelee({
        shipId: playerId,
        targetId: target.id,
        damage,
        stabilityLoss: 1,
        lockedOriginPosition: { ...origin },
        btu: scheduledBTU,
      });
      if (actionState) actionState.hasActed = true;
      return Object.freeze({ shipId: playerId, targetId: target.id, damage, btu: scheduledBTU });
    }
  
    transformShip({ shipId, mode } = {}) {
      this._assertPlanningPhase();
      const ship = this.sim.getShip(shipId);
      const actionState = this._roundActionState.get(shipId);
      if (ship.team !== 'A' || ship.status !== 'operational') {
        const error = new Error('只有己方可用飞船能够切换形态。');
        error.code = 'TRANSFORM_UNAVAILABLE';
        throw error;
      }
      if (!['ship', 'mecha'].includes(mode)) {
        const error = new Error('未知飞船形态。');
        error.code = 'INVALID_SHIP_MODE';
        throw error;
      }
      if (ship.mode === mode) return Object.freeze({ shipId, mode, changed: false });
      if (actionState?.hasModeSwitched || actionState?.hasActed) {
        const error = new Error('本回合已切换形态或已行动。');
        error.code = 'ROUND_ACTION_SPENT';
        throw error;
      }
      ship.mode = mode;
      ship.movement = mode === 'mecha' ? 3 : 4;
      if (actionState) actionState.hasModeSwitched = true;
      this.sim._log('ship.transformed', { shipId, mode, movement: ship.movement });
      return Object.freeze({ shipId, mode, changed: true, movement: ship.movement });
    }
  
    guardShip({ shipId } = {}) {
      this._assertPlanningPhase();
      const ship = this.sim.getShip(shipId);
      const actionState = this._roundActionState.get(shipId);
      if (ship.team !== 'A' || ship.status !== 'operational' || actionState?.hasActed) {
        const error = new Error('当前飞船不能进入戒备。');
        error.code = 'ROUND_ACTION_SPENT';
        throw error;
      }
      ship.stability = Math.min(ship.maxStability ?? 3, (ship.stability ?? 0) + 1);
      ship.tacticalState = { ...(ship.tacticalState ?? {}), guarding: true };
      if (actionState) actionState.hasActed = true;
      this.sim._log('ship.guarding', { shipId, stability: ship.stability, damageReduction: 0.3 });
      return Object.freeze({ shipId, stability: ship.stability, guarding: true });
    }
  
    schedulePlayerSkill({ playerId, skillId, targetCell = null, btu = null } = {}) {
      this._assertPlanningPhase();
      const player = this.sim.getShip(playerId);
      const actionState = this._roundActionState.get(playerId);
      if (player.mode === 'mecha') {
        const error = new Error('机甲形态不能释放母舰技能。');
        error.code = 'SKILL_MODE_UNAVAILABLE';
        throw error;
      }
      if (player.status !== 'operational') {
        const error = new Error(`技能施放者不可用：${playerId}`);
        error.code = 'ACTOR_UNAVAILABLE';
        throw error;
      }
      const scheduledBTU = this._resolvePostMovementBTU(playerId, btu, '技能');
      const preview = this.previewPlayerSkill({ playerId, skillId, targetCell });
      if (!preview) {
        const error = new Error(`技能不可用或目标无效：${skillId}`);
        error.code = 'SKILL_UNAVAILABLE';
        throw error;
      }
      const origin = this._plannedPosition(playerId);
      const lockedOriginPosition = preview.dashLanding ?? origin;
      const plan = deepFreeze({ ...preview, lockedOriginPosition: { ...lockedOriginPosition } });
      if (plan.dashLanding && [...this._movementPlans.values()].some((entry) => entry.shipId === playerId)) {
        const error = new Error('Blink 不能与同一飞船的移动计划并行。');
        error.code = 'MOVEMENT_ALREADY_SCHEDULED';
        throw error;
      }
      const slotKey = `${playerId}:${scheduledBTU}`;
      if (this._scheduledPlayerSkillSlots.has(slotKey)) {
        const error = new Error('同一艘飞船在同一 BTU 只能提交一个玩家技能。');
        error.code = 'SKILL_SLOT_RESERVED';
        throw error;
      }
      if (actionState?.hasActed) {
        const error = new Error('本回合已执行行动。');
        error.code = 'ROUND_ACTION_SPENT';
        throw error;
      }
      const resourceKey = `${playerId}:${plan.element}`;
      const reserved = this._scheduledPlayerSkillCosts.get(resourceKey) ?? 0;
      const available = player.resources?.[plan.element] ?? 0;
      if (available - reserved < plan.cost) {
        const error = new Error('技能资源已被其他待结算技能预留。');
        error.code = 'SKILL_RESOURCE_RESERVED';
        throw error;
      }
      this.sim.scheduleLegacySkill({ shipId: playerId, plan, btu: scheduledBTU });
      this._scheduledPlayerSkillSlots.add(slotKey);
      this._scheduledPlayerSkillCosts.set(resourceKey, reserved + plan.cost);
      if (actionState) actionState.hasActed = true;
      if (plan.dashLanding && actionState) actionState.hasMoved = true;
      return Object.freeze({ playerId, skillId, scheduledBTU, targetCount: plan.targetEffects.length });
    }
  
    previewPlayerSkill({ playerId, skillId, targetCell = null } = {}) {
      const player = this.sim.getShip(playerId);
      const origin = this._plannedPosition(playerId);
      const planningPlayer = origin.x === player.position.x && origin.y === player.position.y
        ? player
        : { ...player, position: origin };
      const enemies = this.sim.ships.filter((ship) => ship.team !== player.team
        && Math.max(
          Math.abs(origin.x - ship.position.x),
          Math.abs(origin.y - ship.position.y),
        ) <= (planningPlayer.vision ?? 0)
        && this.grid.hasLineOfSight(origin, ship.position));
      return planLegacyPlayerSkill({
        player: planningPlayer, skillId, targetCell, enemies, grid: this.grid,
      });
    }
  
    _plannedPosition(shipId) {
      const movement = [...this._movementPlans.values()].find((entry) => entry.shipId === shipId);
      return movement?.plan.route.waypoints.at(-1) ?? this.sim.getShip(shipId).position;
    }
  
    _resolvePostMovementBTU(shipId, requestedBTU, actionName) {
      const movement = [...this._movementPlans.values()].find((entry) => entry.shipId === shipId);
      const finalSegmentBTU = movement?.plan.segments.at(-1)?.endBTU ?? null;
      const earliestBTU = Math.max(this.btu + 1, finalSegmentBTU ?? this.btu + 1);
      const scheduledBTU = requestedBTU ?? earliestBTU;
      if (!Number.isInteger(scheduledBTU) || scheduledBTU <= this.btu) {
        const error = new Error(`${actionName}结算时间必须晚于当前 BTU。`);
        error.code = 'INVALID_SCHEDULE_TIME';
        throw error;
      }
      if (scheduledBTU < earliestBTU) {
        const error = new Error(`${actionName}必须等待本回合移动计划完成后才能结算。`);
        error.code = 'ACTION_BEFORE_MOVEMENT';
        throw error;
      }
      return scheduledBTU;
    }
  
    hasPendingPlayerSkills() {
      return this._scheduledPlayerSkillSlots.size > 0;
    }
  
    hasPendingTelegraphs() {
      return this._pendingTelegraphEventIds.size > 0;
    }
  
    hasLockedEnemyTelegraphs() {
      return this.sim.ships.some((ship) => ship.tacticalState?.telegraph);
    }
  
    hasPendingMelee() {
      return this.timeline.snapshot().events.some((event) => event.type === 'legacy.player-melee.impact');
    }
  
    hasPendingMovement() {
      return this._movementPlans.size > 0;
    }
  
    previewMove({ shipId, destination, maxSteps = Infinity } = {}) {
      const ship = this.sim.getShip(shipId);
      const occupied = this.sim.ships
        .filter((other) => other.id !== shipId && other.status === 'operational')
        .map((other) => other.position);
      const path = findGridPath(this.grid, ship.position, destination, { occupied, maxSteps });
      return path ? Object.freeze(path.map((point) => Object.freeze({ ...point }))) : null;
    }
  
    scheduleMove({ shipId, destination, waypoints, segmentBTU = 2, blocked = () => false } = {}) {
      this._assertPlanningPhase();
      const ship = this.sim.getShip(shipId);
      if ([...this._movementPlans.values()].some((entry) => entry.shipId === shipId)) {
        const error = new Error(`飞船已有进行中的移动计划：${shipId}`);
        error.code = 'MOVEMENT_ALREADY_SCHEDULED';
        throw error;
      }
      const actionState = this._roundActionState.get(shipId);
      if (actionState?.hasMoved || actionState?.hasActed) {
        const error = new Error('本回合已移动或已行动，不能再次提交移动。');
        error.code = 'ROUND_ACTION_SPENT';
        throw error;
      }
      const route = createRoute({
        id: this.sim._nextId('move'),
        actorId: shipId,
        waypoints: waypoints ?? [ship.position, destination],
      });
      const origin = route.waypoints[0];
      if (origin.x !== ship.position.x || origin.y !== ship.position.y) {
        const error = new Error('移动路线起点必须与飞船当前权威位置一致。');
        error.code = 'INVALID_ROUTE_ORIGIN';
        throw error;
      }
      const movementAllowance = legacyMovementAllowance(ship);
      if (Number.isFinite(movementAllowance) && route.waypoints.length - 1 > movementAllowance) {
        const error = new Error(`移动路线超过当前行动力：${route.waypoints.length - 1}/${movementAllowance}。`);
        error.code = 'MOVEMENT_LIMIT_EXCEEDED';
        throw error;
      }
      const plan = new MovementPlan({
        route,
        grid: this.grid,
        segmentBTU,
        startBTU: this.btu,
      });
      const eventIds = [];
      this._movementPlans.set(route.id, { plan, shipId, blocked, eventIds });
      if (actionState) actionState.hasMoved = true;
      for (const [index, segment] of plan.segments.entries()) {
        const eventId = `${route.id}:segment:${index}`;
        eventIds.push(eventId);
        this.timeline.schedule(createScheduledEvent({
          id: eventId,
          btu: segment.endBTU,
          phase: 'Movement',
          type: 'movement.segment',
          stableKey: `move:${route.id}:${index}`,
          payload: { planId: route.id, segmentIndex: index, to: segment.to },
        }));
      }
      return plan.snapshot();
    }
  
    cancelMove({ shipId } = {}) {
      this._assertPlanningPhase();
      const entry = [...this._movementPlans.entries()].find(([, value]) => value.shipId === shipId);
      if (!entry) return false;
      const [planId, value] = entry;
      for (const eventId of value.eventIds) this.timeline.cancel(eventId);
      this._movementPlans.delete(planId);
      if (value.plan.committedSegments === 0) {
        const actionState = this._roundActionState.get(shipId);
        if (actionState) actionState.hasMoved = false;
      }
      this.sim._log('movement.cancelled', { planId, shipId, committedSegments: value.plan.committedSegments });
      return true;
    }
  
    _resolveMovement(batch) {
      const candidates = batch.events
        .map((event) => ({ event, entry: this._movementPlans.get(event.payload.planId) }))
        .filter((item) => item.entry);
      const dashCandidates = batch.events
        .filter((event) => event.type === 'legacy.player-skill.dash')
        .map((event) => ({ event, ship: this.sim.getShip(event.payload.shipId) }));
  
      // Movement plans and Blink share one same-BTU occupancy snapshot.
      const occupancy = new Map();
      for (const ship of this.sim.ships) {
        occupancy.set(`${ship.position.x},${ship.position.y}`, ship.id);
      }
      const destinations = new Map();
      const addDestination = (key) => destinations.set(key, (destinations.get(key) ?? 0) + 1);
      for (const item of candidates) addDestination(`${item.event.payload.to.x},${item.event.payload.to.y}`);
      for (const item of dashCandidates) addDestination(`${item.event.payload.landing.x},${item.event.payload.landing.y}`);
      const contested = new Set([...destinations.entries()]
        .filter(([, count]) => count > 1).map(([key]) => key));
  
      for (const { event, entry } of candidates) {
        const ship = this.sim.getShip(entry.shipId);
        const targetKey = `${event.payload.to.x},${event.payload.to.y}`;
        const occupant = occupancy.get(targetKey);
        const occupied = (occupant !== undefined && occupant !== ship.id) || contested.has(targetKey);
        try {
          const from = { ...ship.position };
          const result = entry.plan.attemptNext({
            btu: batch.btu,
            blocked: entry.blocked(event.payload) || this.grid.isBlocked(event.payload.to),
            occupied,
          });
          ship.position = { ...result.position };
          if (from.x !== ship.position.x || from.y !== ship.position.y) {
            this.sim._log('ship.moved', {
              shipId: ship.id,
              from,
              to: { ...ship.position },
              segment: result.committedSegments,
            });
          }
          if (result.state === 'completed' || result.state === 'blocked') {
            this._movementPlans.delete(event.payload.planId);
          }
        } catch (error) {
          this.sim._log('movement.error', { planId: event.payload.planId, message: error.message });
        }
      }
  
      for (const { event, ship } of dashCandidates) {
        const landing = event.payload.landing;
        const key = `${landing.x},${landing.y}`;
        const occupant = occupancy.get(key);
        if (ship.status !== 'operational' || !this.grid.isInside(landing)
          || this.grid.isBlocked(landing) || (occupant !== undefined && occupant !== ship.id)
          || contested.has(key)) {
          this.sim._log('ship.dash.blocked', { shipId: ship.id, landing, skillId: event.payload.skillId });
          continue;
        }
        const from = { ...ship.position };
        ship.position = { ...landing };
        this.sim._log('ship.dashed', { shipId: ship.id, from, to: { ...landing }, skillId: event.payload.skillId });
      }
    }
  
    _applyLegacySkillWorldEffects(batch) {
      for (const event of batch.events) {
        if (event.type !== 'legacy.player-skill.release') continue;
        const payload = event.payload;
        const actor = this.sim.getShip(payload.shipId);
        if (actor.status !== 'operational') continue;
        if (this.terrainBoard && payload.scorchTiles?.length) {
          this.terrainBoard = replaceTerrainCells(this.terrainBoard, payload.scorchTiles, 'scorched', {
            onlyKinds: ['deck', 'grate', 'coolant'],
          });
          this.grid = createGrid({
            id: this.grid.id,
            width: this.grid.width,
            height: this.grid.height,
            terrainBoard: this.terrainBoard,
          });
          this.sim._log('terrain.scorched', {
            sourceId: payload.shipId,
            skillId: payload.skillId,
            cells: payload.scorchTiles.filter((cell) => this.terrainBoard.cellAt(cell)?.kind === 'scorched'),
          });
        }
  
        const release = [...this.sim.trace].reverse().find((entry) => entry.kind === 'legacy.player-skill.released'
          && entry.btu === batch.btu && entry.shipId === payload.shipId && entry.skillId === payload.skillId);
        const missed = new Set(release?.missedTargets ?? []);
        for (const targetEffect of payload.targetEffects ?? []) {
          if (missed.has(targetEffect.targetId)) continue;
          const target = this.sim.ships.find((ship) => ship.id === targetEffect.targetId);
          if (!target || target.status !== 'operational' || target.team === actor.team) continue;
          target.tacticalState = {
            ...(target.tacticalState ?? {}),
            alerted: true,
            lastKnown: { ...actor.position },
          };
          this.sim._log('enemy.alerted', { enemyId: target.id, sourceId: actor.id, lastKnown: { ...actor.position } });
        }
        const knockbacks = (payload.targetEffects ?? []).filter((effect) => effect.knockback > 0 && !missed.has(effect.targetId));
        const planned = knockbacks.map((effect) => {
          const target = this.sim.ships.find((ship) => ship.id === effect.targetId);
          if (!target || target.status !== 'operational') return null;
          const dx = Math.sign(target.position.x - actor.position.x);
          const dy = Math.sign(target.position.y - actor.position.y);
          if (dx === 0 && dy === 0) return null;
          let position = { ...target.position };
          for (let step = 0; step < effect.knockback; step += 1) {
            const next = { x: position.x + dx, y: position.y + dy };
            const occupied = this.sim.ships.some((ship) => ship.id !== target.id
              && ship.status === 'operational'
              && ship.position.x === next.x && ship.position.y === next.y);
            if (!this.grid.isInside(next) || this.grid.isBlocked(next) || occupied) break;
            position = next;
          }
          return { target, from: { ...target.position }, to: position, skillId: payload.skillId };
        }).filter((entry) => entry && (entry.from.x !== entry.to.x || entry.from.y !== entry.to.y));
        const destinations = new Map();
        for (const entry of planned) {
          const key = `${entry.to.x},${entry.to.y}`;
          destinations.set(key, (destinations.get(key) ?? 0) + 1);
        }
        for (const entry of planned) {
          if (destinations.get(`${entry.to.x},${entry.to.y}`) > 1) continue;
          entry.target.position = { ...entry.to };
          this.sim._log('ship.knockback', {
            shipId: entry.target.id, from: entry.from, to: entry.to, skillId: entry.skillId,
          });
        }
      }
    }
  
    _applyLegacyMeleeWorldEffects(batch) {
      for (const event of batch.events) {
        if (event.type !== 'legacy.player-melee.impact') continue;
        const hit = [...this.sim.trace].reverse().find((entry) => entry.kind === 'legacy.player-melee.hit'
          && entry.btu === batch.btu && entry.shipId === event.payload.shipId
          && entry.targetId === event.payload.targetId);
        if (!hit) continue;
        const player = this.sim.getShip(event.payload.shipId);
        for (const enemy of this.sim.ships) {
          if (enemy.team === player.team || enemy.status !== 'operational') continue;
          const distance = Math.max(
            Math.abs(player.position.x - enemy.position.x),
            Math.abs(player.position.y - enemy.position.y),
          );
          if (distance > 9) continue;
          enemy.tacticalState = {
            ...(enemy.tacticalState ?? {}),
            alerted: true,
            lastKnown: { ...player.position },
          };
          this.sim._log('enemy.alerted', {
            enemyId: enemy.id,
            sourceId: player.id,
            reason: 'melee-alarm',
            lastKnown: { ...player.position },
          });
        }
      }
    }
  
    _assertPlanningPhase() {
      if (this.roundPhase !== 'Planning') {
        const error = new Error('本回合计划已经锁定，不能再提交或修改行动。');
        error.code = 'ROUND_NOT_PLANNING';
        throw error;
      }
    }
  
    commitRound() {
      if (this.roundPhase !== 'Planning') {
        const error = new Error('当前回合已经锁定或正在结算。');
        error.code = 'ROUND_NOT_PLANNING';
        throw error;
      }
      this.roundPhase = 'Locked';
      const roundIndex = this.pulse.roundIndex;
      const btu = this.btu;
      this.sim._log('round.plan-locked', { roundIndex, btu });
      return Object.freeze({ roundIndex, btu, roundPhase: this.roundPhase });
    }
  
    hasPendingRoundResolution() {
      return this.roundPhase === 'Locked' || this.roundPhase === 'Resolving';
    }
  
    step() {
      if (this.roundPhase === 'Locked') this.roundPhase = 'Resolving';
      if (this.pulse.unknownRequestIds.length > 0 || this.pulse.pendingRequestIds.length > 0) {
        const error = new Error('V3 Tick 请求尚未对账/提交 Inbox，战斗逻辑时间保持屏障。');
        error.code = 'PULSE_BARRIER';
        throw error;
      }
      const batch = this.sim.step();
      if (!batch) {
        if (this.sim.result) this.roundPhase = 'Terminal';
        return null;
      }
      if (batch.phase === 'Impact') {
        for (const event of batch.events) {
          if (event.type === 'enemy.telegraph.impact') this._pendingTelegraphEventIds.delete(event.id);
          if (event.type !== 'legacy.player-skill.release') continue;
          const { shipId, element, cost } = event.payload;
          this._scheduledPlayerSkillSlots.delete(`${shipId}:${batch.btu}`);
          const resourceKey = `${shipId}:${element}`;
          const remaining = Math.max(0, (this._scheduledPlayerSkillCosts.get(resourceKey) ?? 0) - cost);
          if (remaining === 0) this._scheduledPlayerSkillCosts.delete(resourceKey);
          else this._scheduledPlayerSkillCosts.set(resourceKey, remaining);
        }
      }
      if (batch.phase === 'Movement') this._resolveMovement(batch);
      if (batch.phase === 'Pulse') this._resolvePulse();
      if (batch.phase === 'Impact') {
        this._applyLegacySkillWorldEffects(batch);
        this._applyLegacyMeleeWorldEffects(batch);
      }
      if (batch.phase === 'RoundStart') {
        this.pulse.advanceRound();
        for (const actionState of this._roundActionState.values()) {
          actionState.hasMoved = false;
          actionState.hasActed = false;
          actionState.hasModeSwitched = false;
        }
        for (const ship of this.sim.ships) {
          const tacticalState = { ...(ship.tacticalState ?? {}), guarding: false };
          if (tacticalState.stunned) {
            tacticalState.stunned = false;
            ship.stability = 1;
            const actionState = this._roundActionState.get(ship.id);
            if (actionState) {
              actionState.hasMoved = true;
              actionState.hasActed = true;
            }
            this.sim._log('ship.stunned-turn-skipped', { shipId: ship.id, stability: ship.stability });
          }
          ship.tacticalState = tacticalState;
        }
        this._applyRoundStartResources();
        this._refreshIntel({ roundBoundary: true });
        if (!this.sim._terminal) this.roundPhase = 'Planning';
        this.sim._log('round.started', {
          roundIndex: this.pulse.roundIndex,
          btu: batch.btu,
          kRemaining: this.pulse.snapshot().kRemaining,
        });
      }
      if (batch.phase === 'Impact') this._settleActions(batch.btu);
      this._refreshIntel();
      return batch;
    }
  
    _settleActions(btu) {
      for (const [actionId, entry] of this._activeActions) {
        if (entry.resolveBTU > btu) continue;
        entry.action.completePhase();
        entry.action.complete();
        this.resources.commit(entry.reservationId);
        this._activeActions.delete(actionId);
      }
    }
  
    runUntilIdle(limit = 200) {
      let count = 0;
      while (!this.result && count < limit) {
        this.step();
        count += 1;
      }
      if (count >= limit && !this.result) throw new Error('BattleRuntime 未在限制内结束。');
      return this.result;
    }
  
    _refreshIntel({ roundBoundary = false } = {}) {
      for (const team of ['A', 'B']) {
        const previous = this._intelByTeam.get(team);
        const visible = Array.from({ length: this.grid.height }, () => Array(this.grid.width).fill(false));
        const explored = previous?.explored
          ? previous.explored.map((row) => [...row])
          : Array.from({ length: this.grid.height }, () => Array(this.grid.width).fill(false));
        const rememberedTerrain = previous?.terrain
          ? previous.terrain.map((row) => row.map((cell) => cell ? { ...cell } : null))
          : Array.from({ length: this.grid.height }, () => Array(this.grid.width).fill(null));
        const contacts = new Map(previous?.contacts ?? []);
        const observers = this.sim.ships.filter((ship) => ship.team === team && ship.status === 'operational');
        for (const observer of observers) {
          const radius = Math.max(0, observer.vision ?? 0);
          for (let y = 0; y < this.grid.height; y += 1) {
            for (let x = 0; x < this.grid.width; x += 1) {
              const target = { x, y };
              const distance = Math.max(Math.abs(observer.position.x - x), Math.abs(observer.position.y - y));
              if (distance <= radius && this.grid.hasLineOfSight(observer.position, target)) visible[y][x] = true;
            }
          }
        }
        const enemies = this.sim.ships.filter((ship) => ship.team !== team);
        for (const enemy of enemies) {
          const isVisible = Boolean(visible[enemy.position.y]?.[enemy.position.x]);
          if (isVisible) {
            contacts.set(enemy.id, {
              id: enemy.id,
              position: { ...enemy.position },
              hull: enemy.hull,
              maxHull: enemy.maxHull,
              stability: enemy.stability,
              maxStability: enemy.maxStability,
              resources: enemy.resources ? { ...enemy.resources } : null,
              legacyKind: enemy.legacyKind,
              status: enemy.status,
              alerted: enemy.tacticalState?.alerted === true,
              ghostTurns: 3,
              lastSeenBTU: this.btu,
            });
          } else if (roundBoundary && contacts.has(enemy.id)) {
            const contact = contacts.get(enemy.id);
            const ghostTurns = contact.ghostTurns - 1;
            if (ghostTurns <= 0) contacts.delete(enemy.id);
            else contacts.set(enemy.id, { ...contact, ghostTurns });
          }
        }
        for (let y = 0; y < this.grid.height; y += 1) {
          for (let x = 0; x < this.grid.width; x += 1) {
            if (!visible[y][x]) continue;
            explored[y][x] = true;
            const terrain = this.grid.terrainAt({ x, y });
            rememberedTerrain[y][x] = {
              kind: terrain?.kind ?? (this.grid.isBlocked({ x, y }) ? 'blocked' : 'deck'),
              blocksMovement: this.grid.isBlocked({ x, y }),
              blocksLineOfSight: this.grid.blocksLineOfSight({ x, y }),
            };
          }
        }
        this._intelByTeam.set(team, { visible, explored, terrain: rememberedTerrain, contacts });
      }
    }
  
    snapshotForTeam(team) {
      if (!['A', 'B'].includes(team)) throw new TypeError('Viewer team must be A or B.');
      const full = this.snapshot();
      const intel = this._intelByTeam.get(team);
      const visibleEnemies = full.ships.filter((ship) => ship.team !== team
        && Boolean(intel?.visible[ship.position.y]?.[ship.position.x]));
      const visibleIds = new Set([
        ...full.ships.filter((ship) => ship.team === team).map((ship) => ship.id),
        ...visibleEnemies.map((ship) => ship.id),
      ]);
      const friendly = full.ships.filter((ship) => ship.team === team);
      const projectedEnemies = visibleEnemies.map((ship) => ({
        id: ship.id,
        team: ship.team,
        hull: ship.hull,
        maxHull: ship.maxHull,
        shield: ship.shield,
        maxShield: ship.maxShield,
        position: ship.position,
        status: ship.status,
        mode: ship.mode,
        stability: ship.stability,
        maxStability: ship.maxStability,
        resources: ship.resources,
        legacyKind: ship.legacyKind,
        tacticalState: ship.tacticalState ? {
          alerted: ship.tacticalState.alerted === true,
          stunned: ship.tacticalState.stunned === true,
          guarding: ship.tacticalState.guarding === true,
          ...(ship.tacticalState.telegraph ? {
            telegraph: {
              skillId: ship.tacticalState.telegraph.skillId,
              skillName: ship.tacticalState.telegraph.skillName,
              damage: ship.tacticalState.telegraph.damage,
              coveredTiles: ship.tacticalState.telegraph.coveredTiles,
            },
          } : {}),
        } : null,
      }));
      const ghosts = [...(intel?.contacts ?? new Map()).values()]
        .filter((contact) => {
          const liveEnemy = full.ships.find((ship) => ship.id === contact.id);
          const currentlyVisible = liveEnemy
            && Boolean(intel?.visible[liveEnemy.position.y]?.[liveEnemy.position.x]);
          return !currentlyVisible && contact.ghostTurns > 0;
        })
        .map((contact) => ({
          id: contact.id,
          position: { ...contact.position },
          hull: contact.hull,
          maxHull: contact.maxHull,
          stability: contact.stability,
          maxStability: contact.maxStability,
          resources: contact.resources ? { ...contact.resources } : null,
          legacyKind: contact.legacyKind,
          status: contact.status,
          alerted: contact.alerted,
          ghostTurns: contact.ghostTurns,
          lastSeenBTU: contact.lastSeenBTU,
        }));
      const cells = full.board.cells.map((row, y) => row.map((cell, x) => {
        if (intel.visible[y][x]) return cell;
        if (intel.explored[y][x] && intel.terrain[y][x]) return intel.terrain[y][x];
        return { kind: 'unknown', blocksMovement: false, blocksLineOfSight: false };
      }));
      return deepFreeze({
        ...full,
        board: { ...full.board, cells },
        ships: [...friendly, ...projectedEnemies],
        movement: full.movement.filter((entry) => visibleIds.has(entry.actorId)),
        actions: undefined,
        resources: undefined,
        intel: {
          visibleEnemyIds: visibleEnemies.map((ship) => ship.id),
          knownContacts: [...(intel?.contacts ?? new Map()).values()].map((contact) => ({
            id: contact.id, position: { ...contact.position }, ghostTurns: contact.ghostTurns,
            lastSeenBTU: contact.lastSeenBTU,
          })),
          visibleCells: intel.visible,
          exploredCells: intel.explored,
          ghosts,
        },
      });
    }
  
    snapshot() {
      return Object.freeze({
        battleId: this.sim.battleId,
        btu: this.btu,
        roundIndex: this.pulse.roundIndex,
        roundPhase: this.roundPhase,
        pendingEvents: this.timeline.pendingCount,
        board: Object.freeze({
          width: this.grid.width,
          height: this.grid.height,
          cells: Object.freeze(Array.from({ length: this.grid.height }, (_, y) => Object.freeze(
            Array.from({ length: this.grid.width }, (_, x) => {
              const terrain = this.grid.terrainAt({ x, y });
              return Object.freeze({
                kind: terrain?.kind ?? (this.grid.isBlocked({ x, y }) ? 'blocked' : 'deck'),
                blocksMovement: this.grid.isBlocked({ x, y }),
                blocksLineOfSight: this.grid.blocksLineOfSight({ x, y }),
              });
            }),
          ))),
        }),
        result: this.result,
        scenario: this.scenarioMetadata,
        stats: { ...this.stats },
        objectives: this.objectives.map((objective) => {
          const targetTeam = objective.faction === 'enemy' ? 'B'
            : objective.faction === 'player' ? 'A' : objective.faction;
          const destroyed = this.sim.ships.filter((ship) => ship.team === targetTeam && ship.status === 'destroyed').length;
          const requiredCount = objective.requiredCount ?? 1;
          return {
            ...objective,
            progress: Math.min(requiredCount, destroyed),
            remaining: Math.max(0, requiredCount - destroyed),
            state: destroyed >= requiredCount ? 'completed' : 'active',
          };
        }),
        portConnected: Boolean(this.port),
        ships: this.sim.ships.map((ship) => Object.freeze({
          id: ship.id,
          team: ship.team,
          hull: ship.hull,
          maxHull: ship.maxHull,
          shield: ship.shield,
          maxShield: ship.maxShield,
          position: Object.freeze({ ...ship.position }),
          status: ship.status,
          weapon: ship.weapon,
          stability: ship.stability,
          maxStability: ship.maxStability,
          resources: ship.resources ? Object.freeze({ ...ship.resources }) : null,
          movement: ship.movement,
          movementAllowance: legacyMovementAllowance(ship),
          vision: ship.vision,
          legacyKind: ship.legacyKind,
          mode: ship.mode,
          skillIds: ship.skillIds,
          tacticalState: ship.tacticalState ? deepFreeze(structuredClone(ship.tacticalState)) : null,
          actionState: deepFreeze({ ...(this._roundActionState.get(ship.id) ?? {}) }),
        })),
        movement: Object.freeze([...this._movementPlans.values()].map((entry) => entry.plan.snapshot())),
        actions: this.actions.snapshot(),
        resources: this.resources.snapshot(),
      });
    }
  }
  
  return { createAssembledShip, createV3AdapterPort, BattleRuntime };
};

__defs["src/battle-application.js"] = function () {
  const { createLegacyRuntimeOptions } = __req("src/battle/legacy-runtime-adapter.js");
  const { BattleRuntime } = __req("src/battle/runtime.js");
  
  const COMMAND = Object.freeze({
    MOVE_SHIP: 'MoveShip',
    CANCEL_MOVE: 'CancelMove',
    PLAN_ENEMY_MOVES: 'PlanEnemyMoves',
    LOCK_ENEMY_TELEGRAPHS: 'LockEnemyTelegraphs',
    RESOLVE_ENEMY_TELEGRAPHS: 'ResolveEnemyTelegraphs',
    LAUNCH_WEAPON: 'LaunchWeapon',
    RELEASE_PLAYER_SKILL: 'ReleasePlayerSkill',
    TRANSFORM_SHIP: 'TransformShip',
    GUARD_SHIP: 'GuardShip',
    MELEE_ATTACK: 'MeleeAttack',
    COMMIT_ROUND: 'CommitRound',
    ADVANCE: 'AdvanceBattle',
  });
  
  function accepted(data = {}) {
    return Object.freeze({ status: 'accepted', data: Object.freeze(data) });
  }
  function rejected(code, message) {
    return Object.freeze({ status: 'rejected', code, message });
  }
  
  function cloneAndFreeze(value) {
    if (Array.isArray(value)) return Object.freeze(value.map(cloneAndFreeze));
    if (value && typeof value === 'object') {
      const copy = {};
      for (const [key, entry] of Object.entries(value)) copy[key] = cloneAndFreeze(entry);
      return Object.freeze(copy);
    }
    return value;
  }
  
  function stableValue(value) {
    if (Array.isArray(value)) return value.map(stableValue);
    if (value && typeof value === 'object') {
      return Object.fromEntries(Object.keys(value).sort().map((key) => [key, stableValue(value[key])]));
    }
    return value;
  }
  
  function commandFingerprint(command) {
    return JSON.stringify(stableValue(command));
  }
  
  const TEAM_LOG_KINDS = new Set([
    'ship.transformed', 'ship.guarding', 'ship.moved', 'movement.cancelled', 'ship.dashed',
    'ship.dash.blocked', 'legacy.player-skill.released', 'legacy.player-skill.cancelled',
    'skill.released', 'weapon.cancelled', 'weapon.outOfRange', 'projectile.launched',
    'ship.stunned-turn-skipped', 'legacy.overheat', 'terrain.resource-regenerated',
  ]);
  
  function projectCombatLog(trace, battle, team) {
    const friendlyIds = new Set(battle.ships.filter((ship) => ship.team === team).map((ship) => ship.id));
    const entries = [];
    const append = (kind, event, fields = {}) => entries.push({ kind, btu: event.btu, ...fields });
    for (const event of trace) {
      if (event.kind === 'enemy.telegraph.locked') {
        if ((event.visibleToTeams ?? []).includes(team)) append('enemy.telegraph.spotted', event, {
          enemyId: event.enemyId,
          enemyPosition: event.enemyPosition,
          skillId: event.skillId,
          targetId: event.targetId,
          lockedTargetPosition: event.lockedTargetPosition,
          coveredTiles: event.coveredTiles,
        });
        continue;
      }
      if (event.kind === 'round.plan-locked' || event.kind === 'round.started') {
        append(event.kind, event, { roundIndex: event.roundIndex });
        continue;
      }
      if (event.kind === 'damage.applied') {
        if (friendlyIds.has(event.targetId)) append('damage.received', event, {
          targetId: event.targetId, damage: event.damage, shieldDamage: event.shieldDamage ?? 0,
        });
        else {
          const sourceIds = (event.sourceIds ?? (event.sourceId ? [event.sourceId] : []))
            .filter((id) => friendlyIds.has(id));
          if (sourceIds.length === 1) append('damage.dealt', event, {
            sourceId: sourceIds[0], damage: event.damage, shieldDamage: event.shieldDamage ?? 0,
          });
          else if (sourceIds.length > 1) append('damage.dealt', event, {
            sourceIds, damage: event.damage, shieldDamage: event.shieldDamage ?? 0,
          });
        }
        continue;
      }
      if (event.kind === 'system.damage.applied') {
        if (friendlyIds.has(event.targetId)) append('damage.received', event, {
          targetId: event.targetId, damage: event.damage, reason: event.reason,
        });
        continue;
      }
      if (event.kind === 'ship.destroyed') {
        const ids = (event.ids ?? []).filter((id) => friendlyIds.has(id));
        if (ids.length) append('ship.destroyed', event, { ids });
        continue;
      }
      if (!TEAM_LOG_KINDS.has(event.kind)) continue;
      const actorId = event.shipId ?? event.attackerId ?? event.ownerId;
      if (!friendlyIds.has(actorId)) continue;
      switch (event.kind) {
        case 'ship.transformed': append(event.kind, event, { shipId: actorId, mode: event.mode }); break;
        case 'ship.guarding': append(event.kind, event, { shipId: actorId, stability: event.stability }); break;
        case 'ship.moved': append(event.kind, event, { shipId: actorId, from: event.from, to: event.to, segment: event.segment }); break;
        case 'movement.cancelled': append(event.kind, event, { shipId: actorId, committedSegments: event.committedSegments }); break;
        case 'ship.dashed': append(event.kind, event, { shipId: actorId, from: event.from, to: event.to }); break;
        case 'ship.dash.blocked': append(event.kind, event, { shipId: actorId, skillId: event.skillId }); break;
        case 'legacy.player-skill.released': append('skill.released', event, { shipId: actorId, skillId: event.skillId, resourceAfter: event.resourceAfter }); break;
        case 'legacy.player-skill.cancelled': append('skill.cancelled', event, { shipId: actorId, skillId: event.skillId, reason: event.reason }); break;
        case 'skill.released': append(event.kind, event, { shipId: actorId, skillId: event.skillId }); break;
        case 'weapon.cancelled':
        case 'weapon.outOfRange': append(event.kind, event, { shipId: actorId }); break;
        case 'projectile.launched': append('weapon.launched', event, { shipId: actorId, impactBTU: event.impactBTU }); break;
        case 'ship.stunned-turn-skipped': append(event.kind, event, { shipId: actorId }); break;
        case 'legacy.overheat': append(event.kind, event, { shipId: actorId, damage: event.damage }); break;
        case 'terrain.resource-regenerated': {
          const changes = {};
          for (const key of ['charge', 'heat']) {
            const change = event.changes?.[key];
            if (change) changes[key] = {
              before: change.before,
              delta: change.delta,
              after: change.after,
            };
          }
          append('resource.regenerated', event, { shipId: actorId, changes });
          break;
        }
        default: break;
      }
    }
    return cloneAndFreeze(entries.slice(-100));
  }
  
  /**
   * One application boundary for one battle session.
   * UI sends commands and consumes immutable read models; it never receives
   * Runtime, BattleSim, or mutable domain objects.
   */
  class BattleApplication {
    #runtime;
    #closed = false;
    #revision = 0;
    #listeners = new Set();
    #commands = new Map();
    #notifying = false;
  
    constructor(options = {}) {
      this.#runtime = new BattleRuntime(options);
      this.sessionId = options.battleId ?? 'runtime';
    }
  
    dispatch(command) {
      if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
      if (this.#notifying) return rejected('REENTRANT_COMMAND', 'A command cannot be dispatched from a state notification.');
      if (!command || typeof command.type !== 'string' || command.type.trim() === '') {
        return rejected('INVALID_COMMAND', 'A command type is required.');
      }
  
      if (command.commandId) {
        const fingerprint = commandFingerprint(command);
        const previous = this.#commands.get(command.commandId);
        if (previous) {
          return previous.fingerprint === fingerprint
            ? previous.result
            : rejected('COMMAND_ID_REUSED', 'This CommandId was already used with a different payload.');
        }
      }
  
      if (command.expectedRevision !== undefined && command.expectedRevision !== this.#revision) {
        return rejected('STALE_REVISION', `Expected revision ${command.expectedRevision}, current revision is ${this.#revision}.`);
      }
  
      let result;
      try {
        switch (command.type) {
          case COMMAND.MOVE_SHIP: {
            const plan = this.#runtime.scheduleMove({
              shipId: command.shipId,
              destination: command.destination,
              waypoints: command.waypoints,
              segmentBTU: command.segmentBTU,
            });
            result = accepted({ plan });
            break;
          }
          case COMMAND.RESOLVE_ENEMY_TELEGRAPHS: {
            if (!this.#runtime.hasPendingRoundResolution()) this.#runtime.commitRound();
            this.#runtime.resolveEnemyTelegraphs();
            result = accepted({ scheduled: true });
            break;
          }
          case COMMAND.LOCK_ENEMY_TELEGRAPHS: {
            this.#runtime.lockEnemyTelegraphs({ playerId: command.playerId });
            result = accepted({ locked: true });
            break;
          }
          case COMMAND.PLAN_ENEMY_MOVES: {
            this.#runtime.planEnemyMoves({
              playerId: command.playerId,
              segmentBTU: command.segmentBTU,
            });
            result = accepted();
            break;
          }
          case COMMAND.CANCEL_MOVE: {
            const cancelled = this.#runtime.cancelMove({ shipId: command.shipId });
            result = cancelled ? accepted({ shipId: command.shipId })
              : rejected('NO_ACTIVE_MOVE', `No active movement plan for ${command.shipId}.`);
            break;
          }
          case COMMAND.MELEE_ATTACK: {
            result = accepted(this.#runtime.scheduleMeleeAttack({
              playerId: command.playerId,
              btu: command.btu,
            }));
            break;
          }
          case COMMAND.TRANSFORM_SHIP: {
            result = accepted(this.#runtime.transformShip({ shipId: command.shipId, mode: command.mode }));
            break;
          }
          case COMMAND.GUARD_SHIP: {
            result = accepted(this.#runtime.guardShip({ shipId: command.shipId }));
            break;
          }
          case COMMAND.RELEASE_PLAYER_SKILL: {
            const scheduled = this.#runtime.schedulePlayerSkill({
              playerId: command.playerId,
              skillId: command.skillId,
              targetCell: command.targetCell ?? null,
              btu: command.btu,
            });
            result = accepted(scheduled);
            break;
          }
          case COMMAND.LAUNCH_WEAPON: {
            const scheduled = this.#runtime.scheduleWeapon({
              attackerId: command.attackerId,
              targetId: command.targetId,
              btu: command.btu ?? this.#runtime.btu + 1,
            });
            result = accepted(scheduled);
            break;
          }
          case COMMAND.COMMIT_ROUND: {
            const round = this.#runtime.commitRound();
            result = accepted({ roundIndex: round.roundIndex, roundPhase: round.roundPhase });
            break;
          }
          case COMMAND.ADVANCE: {
            if (!this.#runtime.hasPendingRoundResolution()) this.#runtime.commitRound();
            const batch = this.#runtime.step();
            result = batch ? accepted({ batch }) : rejected('NO_PENDING_EVENT', 'There is no pending battle event.');
            break;
          }
          default:
            result = rejected('UNKNOWN_COMMAND', `Unsupported command: ${command.type}`);
        }
      } catch (error) {
        result = rejected(error.code ?? 'COMMAND_FAILED', error.message);
      }
  
      if (command.commandId) {
        this.#commands.set(command.commandId, {
          fingerprint: commandFingerprint(command),
          result,
        });
      }
      if (result.status === 'accepted') {
        this.#revision += 1;
        this.#publish();
      }
      return result;
    }
  
    previewPlayerSkill({ playerId, skillId, targetCell = null } = {}) {
      if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
      try {
        const plan = this.#runtime.previewPlayerSkill({ playerId, skillId, targetCell });
        return plan
          ? Object.freeze({ status: 'available', plan })
          : Object.freeze({ status: 'unavailable', plan: null });
      } catch (error) {
        return rejected(error.code ?? 'SKILL_PREVIEW_FAILED', error.message);
      }
    }
  
    previewMove({ shipId, destination, maxSteps = Infinity } = {}) {
      if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
      try {
        const path = this.#runtime.previewMove({ shipId, destination, maxSteps });
        return path
          ? Object.freeze({ status: 'available', path })
          : Object.freeze({ status: 'unreachable', path: null });
      } catch (error) {
        return rejected(error.code ?? 'PREVIEW_FAILED', error.message);
      }
    }
  
    hasPendingRoundResolution() {
      return !this.#closed && this.#runtime.hasPendingRoundResolution();
    }
  
    hasPendingPlayerSkills() {
      return !this.#closed && this.#runtime.hasPendingPlayerSkills();
    }
  
    hasPendingTelegraphs() {
      return !this.#closed && this.#runtime.hasPendingTelegraphs();
    }
  
    hasLockedEnemyTelegraphs() {
      return !this.#closed && this.#runtime.hasLockedEnemyTelegraphs();
    }
  
    hasPendingMelee() {
      return !this.#closed && this.#runtime.hasPendingMelee();
    }
  
    hasPendingMovement() {
      return !this.#closed && this.#runtime.hasPendingMovement();
    }
  
    readForTeam(team) {
      if (this.#closed) return rejected('SESSION_CLOSED', 'Battle session is closed.');
      const battle = this.#runtime.snapshotForTeam(team);
      return Object.freeze({
        revision: this.#revision,
        battle,
        combatLog: projectCombatLog(this.#runtime.trace, battle, team),
      });
    }
  
    read() {
      return cloneAndFreeze({
        sessionId: this.sessionId,
        revision: this.#revision,
        closed: this.#closed,
        battle: this.#runtime.snapshot(),
        events: this.#runtime.trace,
      });
    }
  
    subscribe(listener) {
      if (this.#closed) throw new Error('Battle session is closed.');
      if (typeof listener !== 'function') throw new TypeError('listener 必须是函数。');
      this.#listeners.add(listener);
      return () => this.#listeners.delete(listener);
    }
  
    #publish() {
      const view = this.read();
      this.#notifying = true;
      try {
        for (const listener of [...this.#listeners]) {
          try { listener(view); } catch { /* presentation observers cannot roll back domain commits */ }
        }
      } finally {
        this.#notifying = false;
      }
    }
  
    close() {
      if (this.#closed) return false;
      this.#closed = true;
      this.#runtime.pulse.close();
      this.#listeners.clear();
      return true;
    }
  
    get closed() { return this.#closed; }
  }
  
  function createBattleApplication(options) {
    return new BattleApplication(options);
  }
  
  
  
  
  /** Application-layer composition for a migrated legacy scenario. */
  function createLegacyBattleApplication(scenario, runtimeConfig = {}) {
    return createBattleApplication(createLegacyRuntimeOptions(scenario, runtimeConfig));
  }
  
  return { createBattleApplication, createLegacyBattleApplication, BattleApplication, BATTLE_COMMAND };
};

__defs["src/presentation/legacy-state-projection.js"] = function () {
  const { resolveSkills } = __req("src/skills.js");
  
  function coordinate(position) {
    if (!position) return null;
    if (Number.isInteger(position.x) && Number.isInteger(position.y)) {
      return { r: position.y, c: position.x };
    }
    if (Number.isInteger(position.r) && Number.isInteger(position.c)) {
      return { r: position.r, c: position.c };
    }
    return null;
  }
  
  function copyGrid(grid) {
    return Array.isArray(grid) ? grid.map((row) => row.map(Boolean)) : [];
  }
  
  function projectUnit(ship, metadata, { player = false } = {}) {
    const position = coordinate(ship.position);
    const resources = ship.resources ?? metadata?.resources ?? {};
    const skills = metadata?.skillIds ?? ship.skillIds ?? [];
    const tacticalState = ship.tacticalState ?? {};
    const lastKnown = coordinate(tacticalState.lastKnown);
    const unit = {
      id: ship.id,
      kind: player ? 'player' : (metadata?.legacyKind ?? 'drone'),
      name: metadata?.name ?? (player ? '母舰「曙光」' : ship.id),
      r: position.r,
      c: position.c,
      hp: ship.hull ?? metadata?.hull ?? 0,
      maxHp: ship.maxHull ?? metadata?.maxHull ?? 1,
      stab: ship.stability ?? metadata?.stability ?? 0,
      maxStab: ship.maxStability ?? metadata?.maxStability ?? 3,
      energy: {
        charge: resources.charge ?? 0,
        heat: resources.heat ?? 0,
      },
      ...(player ? {
        mov: ship.movementAllowance ?? ship.movement ?? metadata?.movement ?? 0,
        vision: ship.vision ?? metadata?.vision ?? 0,
      } : {}),
      mode: ship.mode ?? metadata?.form ?? 'ship',
      guarding: tacticalState.guarding === true,
      stunned: tacticalState.stunned === true,
      alerted: tacticalState.alerted === true,
      lastKnown,
      ghostTimer: 0,
      alive: ship.status === 'operational',
      intent: null,
    };
    if (player) unit.loadout = resolveSkills(skills);
    const telegraph = tacticalState.telegraph;
    if (telegraph) {
      unit.intent = {
        skill: { id: telegraph.skillId, name: telegraph.skillName },
        damage: telegraph.damage,
        coveredTiles: (telegraph.coveredTiles ?? []).map(coordinate),
      };
    }
    return unit;
  }
  
  /**
   * Projects a team-scoped Application Read Model into the legacy HUD's
   * presentation shape. It does not read BattleSim or mutate the source state.
   */
  function projectLegacyPresentationState({
    scenario,
    readModel,
    ui = {},
    roundLength = 20,
  } = {}) {
    if (!scenario?.units || !Array.isArray(scenario.units)) {
      throw new TypeError('Legacy presentation projection requires a Scenario DTO.');
    }
    const battle = readModel?.battle ?? readModel;
    if (!battle?.board?.cells || !Array.isArray(battle.ships)) {
      throw new TypeError('Legacy presentation projection requires a Battle Read Model.');
    }
    if (!Number.isInteger(roundLength) || roundLength <= 0) {
      throw new TypeError('roundLength must be a positive integer.');
    }
  
    const playerDefinition = scenario.units.find((unit) => unit.faction === 'player');
    if (!playerDefinition) throw new TypeError('Scenario DTO has no player unit.');
    const playerShip = battle.ships.find((ship) => ship.id === playerDefinition.id);
    if (!playerShip) throw new TypeError('Team Read Model does not contain the player ship.');
  
    const metadataById = new Map(scenario.units.map((unit) => [unit.id, unit]));
    const playerTeam = playerShip.team;
    const visibleEnemies = battle.ships.filter((ship) => ship.team !== playerTeam);
    const enemyViews = visibleEnemies.map((ship) => projectUnit(ship, metadataById.get(ship.id)));
    const visibleEnemyIds = new Set(enemyViews.map((enemy) => enemy.id));
    const ghosts = (battle.intel?.ghosts ?? [])
      .filter((ghost) => !visibleEnemyIds.has(ghost.id))
      .map((ghost) => {
        const position = coordinate(ghost.position);
        return {
          id: ghost.id,
          kind: 'ghost',
          name: '未知信号',
          r: position.r,
          c: position.c,
          hp: 0,
          maxHp: 1,
          stab: 0,
          maxStab: 3,
          energy: { charge: 0, heat: 0 },
          mov: 0,
          vision: 0,
          mode: 'ship',
          guarding: false,
          stunned: false,
          alerted: false,
          lastKnown: position,
          ghostTimer: ghost.ghostTurns,
          alive: true,
          ghostOnly: true,
          intent: null,
          skills: [],
        };
      });
  
    const map = battle.board.cells.map((row) => row.map((cell) => ({ type: cell.kind ?? 'unknown' })));
    const player = projectUnit(playerShip, playerDefinition, { player: true });
    const intents = enemyViews
      .filter((enemy) => enemy.intent)
      .map((enemy) => ({
        enemy,
        tiles: enemy.intent.coveredTiles.map((tile) => ({ r: tile.r, c: tile.c })),
      }));
    const roundIndex = Number.isInteger(battle.roundIndex)
      ? battle.roundIndex
      : Math.floor((battle.btu ?? 0) / roundLength);
    const result = battle.result
      ? (battle.result.winner === playerTeam ? 'win' : 'lose')
      : null;
  
    return {
      turn: (scenario.turn ?? 0) + roundIndex,
      phase: result ? 'GAME_OVER' : (ui.phase ?? 'MOVE_PHASE'),
      mode: player.mode,
      hasMoved: playerShip.actionState?.hasMoved === true,
      hasActed: playerShip.actionState?.hasActed === true,
      hasModeSwitched: playerShip.actionState?.hasModeSwitched === true,
      map,
      player,
      enemies: [...enemyViews, ...ghosts],
      playerSkillIds: [...(playerShip.skillIds ?? playerDefinition.skillIds ?? [])],
      selectedSkill: ui.selectedSkill ?? null,
      aim: ui.aim ?? null,
      coveredTiles: ui.coveredTiles instanceof Map ? new Map(ui.coveredTiles) : new Map(),
      applicationSkillPreview: ui.applicationSkillPreview ?? null,
      reachable: Array.isArray(ui.reachable) ? [...ui.reachable] : [],
      plannedPath: Array.isArray(ui.plannedPath) ? ui.plannedPath.map((point) => ({ ...point })) : [],
      intents,
      visible: copyGrid(battle.intel?.visibleCells),
      explored: copyGrid(battle.intel?.exploredCells),
      stats: { ...(battle.stats ?? scenario.stats ?? {}) },
      objectives: (battle.objectives ?? []).map((objective) => ({ ...objective })),
      log: Array.isArray(ui.log) ? [...ui.log] : [],
      fx: Array.isArray(ui.fx) ? [...ui.fx] : [],
      result,
      skipPlayerTurn: false,
      loadoutOpen: ui.loadoutOpen === true,
      codexOpen: ui.codexOpen === true,
      mouseWorld: ui.mouseWorld ? { ...ui.mouseWorld } : { x: 0, y: 0 },
      hoverTile: ui.hoverTile ? { ...ui.hoverTile } : null,
      uiDirty: true,
    };
  }
  
  return { projectLegacyPresentationState };
};

__defs["src/main-application.js"] = function () {
  const { state, camera } = __req("src/state.js");
  const { initRenderer, render } = __req("src/render.js");
  const { initUI, refreshUI, resetUIState, selectSkillById } = __req("src/ui.js");
  const { openLoadout, getSavedLoadout, openCodex } = __req("src/ui/panels.js");
  const { setDefaultHint } = __req("src/ui/hints.js");
  const { resetGame, playerTileNote } = __req("src/battle.js");
  const { DEFAULT_LOADOUT } = __req("src/skills.js");
  const { centerCameraOn, fitCamera } = __req("src/camera.js");
  const { createLegacyScenarioDto } = __req("src/battle/legacy-scenario.js");
  const { createLegacyBattleApplication } = __req("src/battle-application.js");
  const { projectLegacyPresentationState } = __req("src/presentation/legacy-state-projection.js");
  
  const APPLICATION_CONFIG = Object.freeze({
    roundLength: 20,
    pulseTimes: [5, 10, 15],
    kMax: 1,
  });
  const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
  
  let app = null;
  let scenario = null;
  let playerId = 'player';
  let commandSequence = 0;
  let resolving = false;
  let resultShown = false;
  
  function appendLog(text, tone = 'system') {
    state.log ??= [];
    state.log.push({ text, tone });
    if (state.log.length > 80) state.log.splice(0, state.log.length - 80);
    state.uiDirty = true;
  }
  
  function syncFromApplication(phase = state.phase) {
    if (!app || !scenario) return;
    const ui = {
      phase,
      selectedSkill: state.selectedSkill,
      aim: state.aim,
      coveredTiles: state.coveredTiles,
      applicationSkillPreview: state.applicationSkillPreview,
      reachable: state.reachable,
      plannedPath: state.plannedPath,
      log: state.log,
      fx: state.fx,
      loadoutOpen: state.loadoutOpen,
      codexOpen: state.codexOpen,
      mouseWorld: state.mouseWorld,
      hoverTile: state.hoverTile,
    };
    const projection = projectLegacyPresentationState({
      scenario,
      readModel: app.readForTeam('A'),
      ui,
      roundLength: APPLICATION_CONFIG.roundLength,
    });
    Object.assign(state, projection);
  }
  
  function dispatch(command) {
    if (!app) return { ok: false, reason: '战斗应用尚未初始化。' };
    const result = app.dispatch({
      ...command,
      commandId: command.commandId ?? `legacy-ui-${++commandSequence}-${command.type}`,
    });
    if (result.status === 'rejected') {
      return {
        ok: false,
        reason: result.message ?? result.code ?? '命令被拒绝。',
        code: result.code,
        data: result.data,
      };
    }
    return { ok: true, data: result.data, status: result.status };
  }
  
  function createSession(seed) {
    app?.close();
    resetGame(seed);
    scenario = createLegacyScenarioDto(state, {
      seed,
      scenarioId: `legacy-product-${seed}`,
    });
    playerId = scenario.units.find((unit) => unit.faction === 'player')?.id ?? 'player';
    app = createLegacyBattleApplication(scenario, APPLICATION_CONFIG);
    state.selectedSkill = null;
    state.applicationSkillPreview = null;
    state.aim = null;
    state.coveredTiles = new Map();
    state.reachable = [];
    state.plannedPath = [];
    syncFromApplication('MOVE_PHASE');
  }
  
  function restartGame(opts = {}) {
    resetUIState();
    hideResult();
    resolving = false;
    state.skipPlayerTurn = false;
    const seed = (Date.now() % 100000) | 0;
    createSession(seed);
    if (opts.fit === false) centerCameraOn(state.player.r, state.player.c);
    else fitCamera();
    refreshUI();
    setDefaultHint();
  }
  
  async function resolveRound({ idle = false } = {}) {
    if (!app) return { ok: false, reason: '战斗应用尚未初始化。' };
    if (resolving) return { ok: false, reason: '当前回合正在结算。' };
    resolving = true;
    state.phase = 'ENEMY_TURN';
    state.selectedSkill = null;
    state.applicationSkillPreview = null;
    state.aim = null;
    state.coveredTiles = new Map();
    syncFromApplication('ENEMY_TURN');
    refreshUI();
    setDefaultHint();
  
    try {
      const plan = dispatch({ type: 'PlanEnemyMoves', playerId });
      if (!plan.ok) return plan;
      const locked = dispatch({ type: 'LockEnemyTelegraphs', playerId });
      if (!locked.ok) return locked;
      const committed = dispatch({ type: 'CommitRound' });
      if (!committed.ok) return committed;
      const resolved = dispatch({ type: 'ResolveEnemyTelegraphs' });
      if (!resolved.ok) return resolved;
  
      let steps = 0;
      while (app.hasPendingRoundResolution() && !app.readForTeam('A').battle.result && steps < 240) {
        const advanced = dispatch({ type: 'AdvanceBattle' });
        if (!advanced.ok) {
          if (app.readForTeam('A').battle.result) break;
          return advanced;
        }
        steps += 1;
        syncFromApplication('ENEMY_TURN');
        refreshUI();
        await sleep(65);
      }
  
      const battle = app.readForTeam('A').battle;
      if (app.hasPendingRoundResolution() && !battle.result) {
        return { ok: false, reason: '本回合结算超过事件上限，已停止自动推进。' };
      }
      const nextPhase = battle.result ? 'GAME_OVER' : 'MOVE_PHASE';
      state.plannedPath = [];
      state.reachable = [];
      syncFromApplication(nextPhase);
      refreshUI();
      if (battle.result) maybeShowResult();
      setDefaultHint();
      appendLog(battle.result
        ? (battle.result.winner === 'A' ? '战斗胜利。' : '战斗结束。')
        : (idle ? '本回合未执行行动，敌方响应完成。' : '本回合结算完成。'));
      return { ok: true, message: battle.result ? '战斗结束。' : '敌方响应完成，进入下一回合。' };
    } finally {
      resolving = false;
    }
  }
  
  const applicationHandlers = {
    move({ r, c }) {
      if (state.hasMoved || state.hasActed) return { ok: false, reason: '本回合移动或行动槽已使用。' };
      const player = app.readForTeam('A').battle.ships.find((ship) => ship.id === playerId);
      const preview = app.previewMove({
        shipId: playerId,
        destination: { x: c, y: r },
        maxSteps: player?.movementAllowance ?? player?.movement ?? 4,
      });
      if (preview.status !== 'available') return { ok: false, reason: '目标格不可达或路径被阻挡。' };
      const result = dispatch({
        type: 'MoveShip',
        shipId: playerId,
        waypoints: preview.path,
        segmentBTU: 1,
      });
      if (!result.ok) return result;
      state.plannedPath = preview.path.map((point) => ({ x: point.x, y: point.y }));
      syncFromApplication('MOVE_PHASE');
      appendLog(`移动计划已提交：${preview.path.length - 1} 格。`);
      refreshUI();
      return { ok: true, message: '移动计划已提交，结束回合后统一结算。' };
    },
  
    previewSkill({ skill, targetCell }) {
      const preview = app.previewPlayerSkill({
        playerId,
        skillId: skill.id,
        targetCell: targetCell ? { x: targetCell.c, y: targetCell.r } : null,
      });
      if (preview.status !== 'available') return { ok: false, reason: preview.reason ?? '技能目标无效。' };
      const plan = preview.plan;
      const coveredTiles = new Map((plan.coveredTiles ?? []).map((tile) => [
        `${tile.y},${tile.x}`,
        { r: tile.y, c: tile.x },
      ]));
      return { ok: true, aim: plan.aim, coveredTiles, plan };
    },
  
    async releaseSkill({ skill, targetCell }) {
      const preview = this.previewSkill({ skill, targetCell });
      if (!preview.ok) return preview;
      const result = dispatch({
        type: 'ReleasePlayerSkill',
        playerId,
        skillId: skill.id,
        targetCell: targetCell ? { x: targetCell.c, y: targetCell.r } : null,
      });
      if (!result.ok) return result;
      const hits = result.data?.targetCount ?? preview.plan.targetEffects.length;
      appendLog(`技能计划已提交：${skill.name}，预计命中 ${hits} 个目标。`);
      const resolved = await resolveRound({ idle: false });
      if (!resolved.ok) return resolved;
      return { ok: true, hits };
    },
  
    transform({ mode }) {
      const result = dispatch({ type: 'TransformShip', shipId: playerId, mode });
      if (!result.ok) return result;
      syncFromApplication(state.phase);
      appendLog(mode === 'mecha' ? '已切换为机甲形态。' : '已切回母舰形态。');
      refreshUI();
      return { ok: true, mode };
    },
  
    async melee() {
      const result = dispatch({ type: 'MeleeAttack', playerId });
      if (!result.ok) return result;
      const target = scenario.units.find((unit) => unit.id === result.data.targetId);
      appendLog(`激光刀锁定目标：${target?.name ?? result.data.targetId}。`);
      const resolved = await resolveRound({ idle: false });
      if (!resolved.ok) return resolved;
      return {
        ok: true,
        target: { name: target?.name ?? result.data.targetId },
        damage: result.data.damage,
      };
    },
  
    async guard() {
      const result = dispatch({ type: 'GuardShip', playerId });
      if (!result.ok) return result;
      appendLog('已进入戒备姿态。');
      const resolved = await resolveRound({ idle: false });
      if (!resolved.ok) return resolved;
      return { ok: true };
    },
  
    endTurn: resolveRound,
  };
  
  function frame(time) {
    const dt = Math.min(50, frame.last ? time - frame.last : 16);
    frame.last = time;
    render(time, dt);
    if (state.uiDirty) refreshUI();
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
        `造成 ${s.damageDealt} · 承受 ${s.damageTaken} · 戒备 ${s.guards} 次 · 过热 ${s.overheat} 次`,
      ];
      if (s.emptyShots) lines.push(`其中 ${s.emptyShots} 次空放——下一次先确认覆盖格再按左键。`);
      stats.textContent = lines.join('\n');
    }
    modal?.classList.remove('hidden');
  }
  
  function hideResult() {
    resultShown = false;
    document.getElementById('victory-modal')?.classList.add('hidden');
  }
  
  function bootApplication() {
    const saved = getSavedLoadout();
    state.playerSkillIds = (saved || DEFAULT_LOADOUT).slice();
    initRenderer(document.getElementById('game'));
    initUI({
      restart: (opts) => restartGame(opts),
      rebuild: () => restartGame({ fit: true }),
      editLoadout: () => openLoadout(),
      application: applicationHandlers,
    });
    restartGame({ fit: true });
    if (!saved) openLoadout();
    requestAnimationFrame(frame);
  
    window.__pt = {
      state,
      camera,
      restartGame,
      openLoadout,
      openCodex,
      refreshUI,
      selectSkillById,
      runEnemyTurn: resolveRound,
      fitCamera,
      centerCameraOn,
      playerTileNote,
      readModel: () => app?.readForTeam('A') ?? null,
    };
  }
  
  return { bootApplication };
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
  const { bootApplication } = __req("src/main-application.js");
  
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
  
  if (new URLSearchParams(window.location.search).get('runtime') === '1') {
    bootApplication();
  } else {
    boot();
  }
  
  return {  };
};

  __req("src/main.js");
})();
