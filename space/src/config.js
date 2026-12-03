/* ==========================================================================
   SPACE // TACTICS —— 全局常量
   地砖是一切的空间单位：移动、技能覆盖、视线、资源回复都落在 20×14 的格子上。
   ========================================================================== */

export const MAP_W = 20;
export const MAP_H = 14;
export const TILE = 48;
export const WORLD_W = MAP_W * TILE;
export const WORLD_H = MAP_H * TILE;

/** 母舰/机甲视野半径（格） */
export const VISION_RADIUS = 7;

/** 电荷 / 热量 的上限 */
export const MAX_RESOURCE = 5;

/** 敌人离开视野后，残影保留的回合数 */
export const GHOST_TURNS = 3;

/** 每方从技能库中带走的技能数 */
export const SKILL_PICK_COUNT = 4;

/** 维稳值上限 */
export const MAX_STABILITY = 3;

/** 机甲近战：相邻一格、30 伤害、维稳 -1 */
export const MELEE = {
  id: 'blade',
  name: '激光刀',
  element: 'charge',
  cost: 0,
  range: 1.25,
  power: 30,
  stabLoss: 1,
  desc: '贴身斩击，相邻一格，造成 30 伤害并削减 1 点维稳。'
};
