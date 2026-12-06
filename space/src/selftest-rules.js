/* ==========================================================================
   规则自测：维稳、结算、预览、敌火、近战、意图、戒备、击退、过热、胜负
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
import { executeSkill, meleeTargets, meleeAttack, guardPlayer, setMode } from './actions.js';
import { computeIntents, clearIntents } from './intent.js';
import { CODEX, CODEX_CATEGORIES, CODEX_TILE_IDS, CODEX_ENEMY_IDS, MISSION } from './codex.js';
import { blankMap } from './selftest-harness.js';

export const cases = [
  {
    name: '维稳：2 格降速、1 格不能移动',
    run(assert) {

    const p = makePlayer(DEFAULT_LOADOUT);
    p.stab = 3;
    assert(getMovement(p) === 4, '满维稳移动应为 4');
    p.stab = 2;
    assert(getMovement(p) === 3, '2 格维稳移动应 −1');
    p.stab = 1;
    assert(getMovement(p) === 0, '1 格维稳应无法移动');
    p.mode = 'mecha';
    p.stab = 3;
    assert(getMovement(p) === 3, '机甲移动应为 3');
    return '4/3/0 · mecha 3';
  
    }
  },
  {
    name: '技能结算：电弧命中相邻巡逻机并扣资源',
    run(assert) {

    const map = blankMap();
    map[5][8].type = TERRAIN.DECK;
    const oldMap = state.map;
    const oldPlayer = state.player;
    const oldEnemies = state.enemies;
    const oldPhase = state.phase;
    state.map = map;
    state.player = makePlayer(DEFAULT_LOADOUT);
    state.player.r = 5;
    state.player.c = 5;
    state.player.energy.charge = 2;
    state.player.hasActed = false;
    const drone = makeEnemy('drone', 5, 8);
    state.enemies = [drone];
    state.phase = 'SKILL_PHASE';
    let detail = '';
    try {
      const skill = getSkillById('arc');
      const aim = computeAim(state.player, skill, tileCenter(drone.r, drone.c));
      const beforeHp = drone.hp;
      const predicted = estimateDamage(state.player, skill, drone);
      const res = executeSkill(state.player, skill, aim);
      assert(res.ok, '施放失败');
      assert(res.hits === 1, `命中数 ${res.hits}`);
      assert(drone.hp < beforeHp, '伤害未生效');
      assert(beforeHp - drone.hp === predicted, `预估 ${predicted} 与实际 ${beforeHp - drone.hp} 不一致`);
      assert(state.player.energy.charge === 1, `电弧应消耗 1 电荷，实际剩 ${state.player.energy.charge}`);
      assert(state.hasActed === true, '施放后应标记已行动');
      assert(state.phase === 'ENEMY_TURN', '施放后应结束玩家回合');
      detail = `${beforeHp - drone.hp} dmg / 电荷 1`;
    } finally {
      state.map = oldMap;
      state.player = oldPlayer;
      state.enemies = oldEnemies;
      state.phase = oldPhase;
    }
    return detail;
  
    }
  },
  {
    name: '预览与结算同源：覆盖目标的伤害与击杀判定',
    run(assert) {

    const map = blankMap();
    const oldMap = state.map;
    const oldPlayer = state.player;
    const oldEnemies = state.enemies;
    state.map = map;
    state.player = makePlayer(DEFAULT_LOADOUT);
    state.player.r = 5;
    state.player.c = 5;
    const drone = makeEnemy('drone', 5, 8);
    state.enemies = [drone];
    try {
      const skill = getSkillById('arc');
      const aim = computeAim(state.player, skill, tileCenter(drone.r, drone.c));
      const covered = getCoveredTiles(aim);
      const preview = previewTargets(state.player, skill, covered);
      assert(preview.length === 1, `预览目标数错误：${preview.length}`);
      assert(preview[0].damage === estimateDamage(state.player, skill, drone), '预览伤害与 estimateDamage 不一致');
      assert(preview[0].kill === false, '满血不应判击杀');
      drone.hp = preview[0].damage;
      const lethal = previewTargets(state.player, skill, covered);
      assert(lethal[0].kill === true, '伤害等于剩余 HP 时应判击杀');
      return `${preview[0].damage} dmg → 击杀判定`;
    } finally {
      state.map = oldMap;
      state.player = oldPlayer;
      state.enemies = oldEnemies;
    }
  
    }
  },
  {
    name: '敌机开火：激光炮真的会伤到母舰',
    run(assert) {

    const map = blankMap();
    const oldMap = state.map;
    const oldPlayer = state.player;
    const oldEnemies = state.enemies;
    const oldPhase = state.phase;
    state.map = map;
    state.player = makePlayer(DEFAULT_LOADOUT);
    state.player.r = 5;
    state.player.c = 5;
    state.player.hp = 150;
    state.player.energy.charge = 2;
    const drone = makeEnemy('drone', 5, 6);
    drone.energy.charge = 1;
    state.enemies = [drone];
    state.phase = 'ENEMY_TURN';
    try {
      const skill = ENEMY_ABILITIES.laser;
      const aim = computeAim(drone, skill, tileCenter(state.player.r, state.player.c));
      const res = executeSkill(drone, skill, aim);
      assert(res.ok, '敌机施放失败');
      assert(state.player.hp < 150, `母舰未受伤：${state.player.hp}`);
      assert(state.log.some((l) => l.text.includes('命中 母舰')), '缺少敌机命中文案');
    } finally {
      state.map = oldMap;
      state.player = oldPlayer;
      state.enemies = oldEnemies;
      state.phase = oldPhase;
    }
    return '母舰 −10';
  
    }
  },
  {
    name: '近战：仅机甲、相邻可斩',
    run(assert) {

    const map = blankMap();
    const oldMap = state.map;
    const oldPlayer = state.player;
    const oldEnemies = state.enemies;
    const oldMode = state.mode;
    state.map = map;
    state.player = makePlayer(DEFAULT_LOADOUT);
    state.player.r = 5;
    state.player.c = 5;
    state.mode = 'ship';
    state.enemies = [makeEnemy('drone', 5, 6)];
    try {
      state.player.stab = 3;
      assert(meleeTargets().length === 1, '相邻敌人未被识别');
      assert(MELEE.range > 1 && MELEE.range < 2, '近战距离异常');
    } finally {
      state.map = oldMap;
      state.player = oldPlayer;
      state.enemies = oldEnemies;
      state.mode = oldMode;
    }
    return 'range 1.25';
  
    }
  },
  {
    name: '意图：可见敌机锁定火力，隐藏后清除',
    run(assert) {

    const map = blankMap();
    const oldMap = state.map, oldPlayer = state.player, oldEnemies = state.enemies;
    const oldVisible = state.visible, oldExplored = state.explored, oldIntents = state.intents;
    const oldPhase = state.phase, oldTurn = state.turn;
    state.map = map;
    state.phase = 'MOVE_PHASE';
    state.turn = 1;
    state.player = makePlayer(DEFAULT_LOADOUT, { r: 5, c: 5 });
    state.enemies = [makeEnemy('drone', 5, 7)];
    state.intents = [];
    try {
      updatePlayerVisibility();
      computeIntents();
      assert(state.intents.length === 1, `意图数量异常：${state.intents.length}`);
      assert(!!state.enemies[0].intent, '敌机没有 intent');
      assert(state.intents[0].tiles.some((t) => t.r === 5 && t.c === 5), '意图未覆盖玩家所在格');

      state.enemies[0].r = 1;
      state.enemies[0].c = 15;
      updatePlayerVisibility();
      computeIntents();
      assert(state.intents.length === 0, '隐藏后意图未清除');
      assert(!state.enemies[0].intent, '隐藏后仍保留 intent');
    } finally {
      state.map = oldMap; state.player = oldPlayer; state.enemies = oldEnemies;
      state.visible = oldVisible; state.explored = oldExplored; state.intents = oldIntents;
      state.phase = oldPhase; state.turn = oldTurn;
    }
    return '1 → 0';
  
    }
  },
  {
    name: '戒备：+1 维稳、结束回合、受伤 ×0.7',
    run(assert) {

    const map = blankMap();
    const oldMap = state.map, oldPlayer = state.player, oldEnemies = state.enemies;
    const oldPhase = state.phase, oldActed = state.hasActed, oldLog = state.log.length;
    state.map = map;
    state.phase = 'MOVE_PHASE';
    state.hasActed = false;
    state.player = makePlayer(DEFAULT_LOADOUT, { r: 5, c: 5 });
    state.enemies = [makeEnemy('drone', 5, 8)];
    try {
      const g = guardPlayer();
      assert(g.ok, '戒备失败');
      assert(state.player.guarding === true, '未进入戒备');
      assert(state.player.stab === 3, '戒备未 +1 维稳');
      assert(state.phase === 'ENEMY_TURN', '戒备未结束回合');

      const before = state.player.hp;
      const aim = computeAim(state.enemies[0], ENEMY_ABILITIES.laser, tileCenter(state.player.r, state.player.c));
      const res = executeSkill(state.enemies[0], ENEMY_ABILITIES.laser, aim);
      assert(res.ok, '敌机开火失败');
      const dmg = before - state.player.hp;
      assert(dmg === 7, `戒备减伤异常：${dmg}`);
    } finally {
      state.map = oldMap; state.player = oldPlayer; state.enemies = oldEnemies;
      state.phase = oldPhase; state.hasActed = oldActed; state.log.length = oldLog;
    }
    return '10 → 7';
  
    }
  },
  {
    name: '击退：目标撞上货箱追加 6 伤害并 −1 维稳',
    run(assert) {

    const map = blankMap();
    map[5][3].type = TERRAIN.CRATE;
    const oldMap = state.map, oldPlayer = state.player, oldEnemies = state.enemies;
    const oldPhase = state.phase, oldActed = state.hasActed, oldLog = state.log.length;
    state.map = map;
    state.phase = 'SKILL_PHASE';
    state.hasActed = false;
    state.player = makePlayer(DEFAULT_LOADOUT, { r: 5, c: 5 });
    const elite = makeEnemy('elite', 5, 4);
    state.enemies = [elite];
    state.enemies.forEach((e) => { e.alive = true; });
    try {
      state.player.energy.heat = MAX_RESOURCE;
      const beforeHp = elite.hp;
      const aim = computeAim(state.player, getSkillById('core'), tileCenter(elite.r, elite.c));
      const res = executeSkill(state.player, getSkillById('core'), aim);
      assert(res.ok, '熔核炮施放失败');
      assert(elite.hp === beforeHp - 56 - 6, `撞墙伤害异常：${beforeHp} → ${elite.hp}`);
      assert(elite.stab === 2, `撞墙维稳异常：${elite.stab}`);
    } finally {
      state.map = oldMap; state.player = oldPlayer; state.enemies = oldEnemies;
      state.phase = oldPhase; state.hasActed = oldActed; state.log.length = oldLog;
    }
    return '−62 / 维稳 3→2';
  
    }
  },
  {
    name: '过热：热量满格每回合烧 6 HP，未满不触发',
    run(assert) {

    const map = blankMap();
    const oldMap = state.map;
    const oldPlayer = state.player;
    const oldEnemies = state.enemies;
    const oldPhase = state.phase;
    const oldTurn = state.turn;
    const oldLog = state.log.length;
    state.map = map;
    map[5][5].type = TERRAIN.DECK;
    state.player = makePlayer(DEFAULT_LOADOUT, { r: 5, c: 5 });
    state.player.hp = 150;
    state.player.energy.heat = MAX_RESOURCE;
    state.enemies = [makeEnemy('drone', 1, 18)];
    state.phase = 'MOVE_PHASE';
    try {
      startPlayerTurn();
      assert(state.player.hp === 144, `过热伤害异常：${state.player.hp}`);
      assert(state.log.some((l) => l.text.includes('散热器过载')), '缺少过热日志');

      state.player.hp = 150;
      state.player.energy.heat = 3;
      state.phase = 'MOVE_PHASE';
      startPlayerTurn();
      assert(state.player.hp === 150, `未满格也触发了过热：${state.player.hp}`);
    } finally {
      state.map = oldMap;
      state.player = oldPlayer;
      state.enemies = oldEnemies;
      state.phase = oldPhase;
      state.turn = oldTurn;
      state.log.length = oldLog;
    }
    return '满 5 → −6 / 未满 → 0';
  
    }
  },
  {
    name: '胜负：母舰 HP 归零即失联',
    run(assert) {

    const oldPhase = state.phase;
    const oldResult = state.result;
    const oldPlayer = state.player;
    const oldEnemies = state.enemies;
    state.player = makePlayer(DEFAULT_LOADOUT);
    state.player.hp = 0;
    state.phase = 'MOVE_PHASE';
    state.enemies = [makeEnemy('drone', 1, 1)];
    try {
      checkGameOver();
      assert(state.phase === 'GAME_OVER', '失败后阶段未结束');
      assert(state.result === 'lose', `失败结果错误：${state.result}`);
    } finally {
      state.phase = oldPhase;
      state.result = oldResult;
      state.player = oldPlayer;
      state.enemies = oldEnemies;
    }
    return 'HP 0 → lose';
  
    }
  },
  {
    name: '资源上限与开局值：5 上限、开局各 2',
    run(assert) {

    const p = makePlayer(DEFAULT_LOADOUT);
    assert(MAX_RESOURCE === 5, '资源上限不是 5');
    assert(MAX_STABILITY === 3, '维稳上限不是 3');
    assert(p.energy.charge === 2 && p.energy.heat === 2, '开局资源不是 2/2');
    return '5 / 2·2';
  
    }
  },

  {
    name: '形态切换：UI 命令返回契约与单回合限制',
    run(assert) {
      const old = {
        map: state.map, player: state.player, mode: state.mode, phase: state.phase,
        hasActed: state.hasActed, hasModeSwitched: state.hasModeSwitched,
        reachable: state.reachable, uiDirty: state.uiDirty, log: state.log,
      };
      state.map = blankMap();
      state.player = makePlayer(DEFAULT_LOADOUT, { r: 5, c: 5 });
      state.mode = 'ship';
      state.player.mode = 'ship';
      state.phase = 'MOVE_PHASE';
      state.hasActed = false;
      state.hasModeSwitched = false;
      state.log = [];
      try {
        assert(setMode('mecha') === true, '成功切换必须返回 true');
        assert(state.mode === 'mecha' && state.player.mode === 'mecha', '形态状态未同步');
        assert(setMode('ship') === false, '同一回合第二次切换必须拒绝');
        return 'ship → mecha · second switch rejected';
      } finally {
        state.map = old.map;
        state.player = old.player;
        state.mode = old.mode;
        state.phase = old.phase;
        state.hasActed = old.hasActed;
        state.hasModeSwitched = old.hasModeSwitched;
        state.reachable = old.reachable;
        state.uiDirty = old.uiDirty;
        state.log = old.log;
      }
    }
  },
  {
    name: '技能命令：玩家与敌方技能必须处于各自合法阶段',
    run(assert) {
      const old = {
        map: state.map, player: state.player, enemies: state.enemies,
        phase: state.phase, fx: state.fx, stats: state.stats,
      };
      state.map = blankMap();
      state.player = makePlayer(DEFAULT_LOADOUT, { r: 5, c: 5 });
      state.player.energy.charge = 2;
      const drone = makeEnemy('drone', 5, 8);
      drone.energy.charge = 1;
      state.enemies = [drone];
      state.fx = [];
      state.stats = { ...state.stats };
      const playerSkill = getSkillById('arc');
      const playerAim = computeAim(state.player, playerSkill, tileCenter(drone.r, drone.c));
      const enemyAim = computeAim(drone, ENEMY_ABILITIES.laser, tileCenter(state.player.r, state.player.c));
      try {
        state.phase = 'MOVE_PHASE';
        const playerEnergy = state.player.energy.charge;
        const playerResult = executeSkill(state.player, playerSkill, playerAim);
        assert(!playerResult.ok && playerResult.reason === 'phase', '玩家不能在 MOVE_PHASE 直接施法');
        assert(state.player.energy.charge === playerEnergy && state.fx.length === 0, '阶段拒绝产生了副作用');

        state.phase = 'GAME_OVER';
        const gameOverResult = executeSkill(state.player, playerSkill, playerAim);
        assert(!gameOverResult.ok && gameOverResult.reason === 'game-over', 'GAME_OVER 必须拒绝施法');
        assert(state.player.energy.charge === playerEnergy, 'GAME_OVER 拒绝仍扣除了资源');

        state.phase = 'MOVE_PHASE';
        const enemyEnergy = drone.energy.charge;
        const enemyResult = executeSkill(drone, ENEMY_ABILITIES.laser, enemyAim);
        assert(!enemyResult.ok && enemyResult.reason === 'phase', '敌方不能在玩家回合施法');
        assert(drone.energy.charge === enemyEnergy && state.player.hp === 150, '敌方阶段拒绝产生了副作用');
        return 'MOVE/GAME_OVER reject · enemy phase gate';
      } finally {
        state.map = old.map;
        state.player = old.player;
        state.enemies = old.enemies;
        state.phase = old.phase;
        state.fx = old.fx;
        state.stats = old.stats;
      }
    }
  },
  {
    name: '近战命令：只允许在玩家行动阶段执行',
    run(assert) {
      const old = {
        map: state.map, player: state.player, enemies: state.enemies, mode: state.mode,
        phase: state.phase, hasActed: state.hasActed, fx: state.fx, stats: state.stats, log: state.log,
      };
      state.map = blankMap();
      state.player = makePlayer(DEFAULT_LOADOUT, { r: 5, c: 5 });
      state.player.mode = 'mecha';
      state.mode = 'mecha';
      state.enemies = [makeEnemy('drone', 5, 6)];
      state.phase = 'SKILL_PHASE';
      state.hasActed = false;
      state.fx = [];
      state.stats = { ...state.stats };
      state.log = [];
      const before = state.enemies[0].hp;
      try {
        const rejected = meleeAttack();
        assert(!rejected.ok && rejected.reason === 'phase', '瞄准阶段必须拒绝近战');
        assert(state.enemies[0].hp === before && !state.hasActed, '阶段拒绝改变了战斗状态');

        state.phase = 'MOVE_PHASE';
        const accepted = meleeAttack();
        assert(accepted.ok, '合法玩家阶段的近战应成功');
        assert(state.enemies[0].hp < before && state.phase === 'ENEMY_TURN', '近战没有造成伤害并结束回合');
        return 'SKILL_PHASE reject · MOVE_PHASE accepted';
      } finally {
        state.map = old.map;
        state.player = old.player;
        state.enemies = old.enemies;
        state.mode = old.mode;
        state.phase = old.phase;
        state.hasActed = old.hasActed;
        state.fx = old.fx;
        state.stats = old.stats;
        state.log = old.log;
      }
    }
  },
];
