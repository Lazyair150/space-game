import { MAP_W, MAP_H } from '../config.js';
import { mulberry32 } from '../util.js';
import { TERRAIN, isBlockingTile } from '../terrain.js';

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

export function generateMap(seed) {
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

export { buildCandidate, reachableFrom, keyOf };
