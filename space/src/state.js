/* ==========================================================================
   单一状态树：所有系统读写同一份 state，渲染只读、规则只写。
   ========================================================================== */

export const state = {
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
export const camera = { x: 0, y: 0, zoom: 0.85 };

/** 画布尺寸（CSS 像素） */
export const view = { w: 0, h: 0, dpr: 1 };
