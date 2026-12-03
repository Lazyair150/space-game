/* ==========================================================================
   地砖与地图生成：蜿蜒主脊 + 房间 + 支路 + 语义摆放。
   设计出处：docs/LEVELS.md；世界观出处：docs/WORLD.md。
   生成后必须通过 BFS 连通与数量校验，否则重掷（docs/METHOD.md 验收矩阵）。
   ========================================================================== */

export const TERRAIN = {
  DECK: 'deck',
  GRATE: 'grate',
  COOLANT: 'coolant',
  SCORCHED: 'scorched',
  CRATE: 'crate',
  WALL: 'wall'
};

export const TERRAIN_META = {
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
export function isBlockingTile(type) {
  return type === TERRAIN.CRATE || type === TERRAIN.WALL;
}

/** 只有格栅/熔痕这类特殊地表会改变资源回复 */
export function getResourceRegen(tileType, resource) {
  if (tileType === TERRAIN.DECK) return 1;
  if (tileType === TERRAIN.GRATE) return resource === 'charge' ? 2 : 0;
  if (tileType === TERRAIN.COOLANT) return resource === 'charge' ? 1 : -1;
  if (tileType === TERRAIN.SCORCHED) return resource === 'heat' ? 2 : 0;
  return 0;
}

export function getRegenNote(tileType) {
  if (tileType === TERRAIN.GRATE) return '格栅：+2 电荷';
  if (tileType === TERRAIN.COOLANT) return '冷却液：+1 电荷 −1 热量';
  if (tileType === TERRAIN.SCORCHED) return '熔痕：+2 热量';
  if (tileType === TERRAIN.CRATE) return '货箱：阻挡';
  if (tileType === TERRAIN.WALL) return '舱壁：阻挡';
  return '甲板：+1 电荷 +1 热量';
}

export function tileName(type) {
  return (TERRAIN_META[type] && TERRAIN_META[type].name) || '甲板';
}
