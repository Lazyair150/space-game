import { state, camera } from './state.js';
import { initRenderer, render } from './render.js';
import { initUI, refreshUI, resetUIState, selectSkillById } from './ui.js';
import { openLoadout, getSavedLoadout, openCodex } from './ui/panels.js';
import { setDefaultHint } from './ui/hints.js';
import { resetGame, playerTileNote } from './battle.js';
import { DEFAULT_LOADOUT } from './skills.js';
import { centerCameraOn, fitCamera } from './camera.js';
import { createLegacyScenarioDto } from './battle/legacy-scenario.js';
import { createLegacyBattleApplication } from './battle-application.js';
import { projectLegacyPresentationState } from './presentation/legacy-state-projection.js';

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

export function bootApplication() {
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
