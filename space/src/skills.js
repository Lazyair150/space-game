/* ==========================================================================
   技能库：费用用「电荷 / 热量」支付，形状决定覆盖哪些地砖。
   预览与结算是同一套几何：先算 aim，再由 getCoveredTiles 得出实际占用的格子。
   ========================================================================== */

import { MAX_RESOURCE } from './config.js';

/**
 * element: charge 电荷（蓝）/ heat 热量（橙）
 * shape:   circle 圆形 / beam 光束（胶囊）
 * mode:    damage | damage_stab | damage_scorch | dash | vent
 */
export const PLAYER_SKILLS = [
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
export const ENEMY_ABILITIES = {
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

export const DEFAULT_LOADOUT = ['arc', 'flame', 'emp', 'vent'];

export function getSkillById(id) {
  return PLAYER_SKILLS.find((s) => s.id === id) || null;
}

export function resolveSkills(ids) {
  return ids.map(getSkillById).filter(Boolean);
}

/** 开局构筑：保留默认 4 个，其余随机补齐（避免重复） */
export function normalizeLoadout(ids) {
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
export function costLabel(skill) {
  if (!skill) return '';
  return skill.cost > 0 ? `${skill.cost} ${skill.element === 'charge' ? '电荷' : '热量'}` : '免费';
}

export { MAX_RESOURCE };
