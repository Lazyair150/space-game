import { state } from '../state.js';
import { resetGame } from '../battle.js';
import { createLegacyScenarioDto } from '../battle/legacy-scenario.js';
import { createLegacyBattleApplication } from '../battle-application.js';
import { DEFAULT_LOADOUT, normalizeLoadout } from '../skills.js';
import { renderBattleCanvas } from './battle-canvas.js';

const DEV_RUNTIME_CONFIG = Object.freeze({
  roundLength: 20,
  pulseTimes: [5, 10, 15],
  kMax: 2,
});
const canvas = document.querySelector('#battle-board');
const context = canvas.getContext('2d');
const statusNode = document.querySelector('#status');
const revisionNode = document.querySelector('#revision');
const objectivesNode = document.querySelector('#objectives');
const playerHudNode = document.querySelector('#player-hud');
const enemyHudNode = document.querySelector('#enemy-hud');
const commitMoveButton = document.querySelector('#commit-move');
const transformModeButton = document.querySelector('#transform-mode');
const meleeAttackButton = document.querySelector('#melee-attack');
const guardActionButton = document.querySelector('#guard-action');
const enemyTurnButton = document.querySelector('#enemy-turn');
const resolveButton = document.querySelector('#resolve-telegraph');
const skillSelect = document.querySelector('#skill-select');
const skillModeButton = document.querySelector('#skill-mode');
const releaseSkillButton = document.querySelector('#release-skill');
let app = null;
let scenario = null;
let playerId = 'player';
let previewPath = null;
let aimMode = 'move';
let previewSkillPlan = null;
let previewTargetCell = null;
let commandSequence = 0;

function commandId(prefix) {
  commandSequence += 1;
  return `${prefix}-${commandSequence}`;
}
function status(message) { statusNode.textContent = message; }

function createSession() {
  const seedParam = Number(new URLSearchParams(location.search).get('seed'));
  const seed = Number.isInteger(seedParam) && seedParam >= 0 ? seedParam : (Date.now() % 100000);
  state.playerSkillIds = normalizeLoadout(
    Array.isArray(state.playerSkillIds) && state.playerSkillIds.length > 0
      ? state.playerSkillIds : DEFAULT_LOADOUT,
  );
  resetGame(seed);
  scenario = createLegacyScenarioDto(state, { seed, scenarioId: `legacy-${seed}` });
  playerId = scenario.units.find((unit) => unit.faction === 'player')?.id ?? 'player';
  app = createLegacyBattleApplication(scenario, DEV_RUNTIME_CONFIG);
  previewPath = null;
  const view = app.readForTeam('A');
  canvas.width = view.battle.board.width * 32;
  canvas.height = view.battle.board.height * 32;
  render();
  status(`场景 ${scenario.scenarioId} 已装载。点击地图格预览移动路线。`);
}

function appendHudLine(card, label, value) {
  const line = document.createElement('div');
  line.textContent = `${label}：${value}`;
  card.appendChild(line);
}

function renderPlayerHud(player) {
  playerHudNode.replaceChildren();
  if (!player) return;
  const card = document.createElement('div');
  card.className = 'hud-card';
  card.textContent = player.mode === 'mecha' ? '机甲形态' : '舰船形态';
  appendHudLine(card, '船体', `${player.hull}/${player.maxHull}`);
  appendHudLine(card, '护盾', `${player.shield}/${player.maxShield}`);
  appendHudLine(card, '维稳', `${player.stability}/${player.maxStability}`);
  appendHudLine(card, '电荷 / 热量', `${player.resources?.charge ?? 0} / ${player.resources?.heat ?? 0}`);
  appendHudLine(card, '行动力', player.movementAllowance ?? player.movement ?? '—');
  const action = player.actionState ?? {};
  appendHudLine(card, '本回合', [
    action.hasMoved ? '已移动' : '可移动',
    action.hasActed ? '已行动' : '可行动',
    action.hasModeSwitched ? '已切换形态' : '可切换形态',
    player.tacticalState?.stunned ? '停机' : '',
  ].filter(Boolean).join(' · '));
  playerHudNode.appendChild(card);
}

function renderEnemyHud(battle) {
  enemyHudNode.replaceChildren();
  const visibleEnemies = battle.ships.filter((ship) => ship.team !== 'A');
  for (const enemy of visibleEnemies) {
    const card = document.createElement('div');
    card.className = 'hud-card';
    const title = document.createElement('strong');
    title.textContent = enemy.legacyKind ?? enemy.id;
    card.appendChild(title);
    appendHudLine(card, '状态', enemy.status === 'destroyed' ? '已摧毁'
      : enemy.tacticalState?.stunned ? '停机'
        : enemy.tacticalState?.telegraph ? `即将攻击 · ${enemy.tacticalState.telegraph.skillName}`
          : enemy.tacticalState?.alerted ? '已警觉' : '待机');
    appendHudLine(card, '船体', `${enemy.hull}/${enemy.maxHull}`);
    appendHudLine(card, '维稳', `${enemy.stability ?? '未知'}/${enemy.maxStability ?? '未知'}`);
    appendHudLine(card, '电荷 / 热量', enemy.resources
      ? `${enemy.resources.charge ?? 0} / ${enemy.resources.heat ?? 0}` : '未知');
    enemyHudNode.appendChild(card);
  }
  for (const ghost of battle.intel?.ghosts ?? []) {
    const card = document.createElement('div');
    card.className = 'hud-card ghost';
    const title = document.createElement('strong');
    title.textContent = `${ghost.legacyKind ?? ghost.id} · 信号丢失`;
    card.appendChild(title);
    appendHudLine(card, '最后位置', `(${ghost.position.x}, ${ghost.position.y})`);
    appendHudLine(card, '残影', `${ghost.ghostTurns} 回合`);
    appendHudLine(card, '最后船体', ghost.hull == null ? '未知' : `${ghost.hull}/${ghost.maxHull}`);
    appendHudLine(card, '最后维稳', ghost.stability == null ? '未知' : `${ghost.stability}/${ghost.maxStability}`);
    appendHudLine(card, '最后电荷 / 热量', ghost.resources
      ? `${ghost.resources.charge ?? 0} / ${ghost.resources.heat ?? 0}` : '未知');
    enemyHudNode.appendChild(card);
  }
  if (visibleEnemies.length === 0 && (battle.intel?.ghosts?.length ?? 0) === 0) {
    const empty = document.createElement('div');
    empty.className = 'hud-card';
    empty.textContent = '当前没有可见敌方单位或有效残影。';
    enemyHudNode.appendChild(empty);
  }
}

function render() {
  if (!app) return;
  const view = app.readForTeam('A');
  revisionNode.textContent = `第 ${(view.battle.roundIndex ?? 0) + 1} 回合 · BTU ${view.battle.btu} · Revision ${view.revision}`;
  objectivesNode.textContent = (view.battle.objectives ?? []).map((objective) =>
    `${objective.title}: ${objective.progress}/${objective.requiredCount} · ${objective.state === 'completed' ? '完成' : '进行中'}`,
  ).join('；');
  const player = view.battle.ships.find((ship) => ship.id === playerId);
  renderPlayerHud(player);
  renderEnemyHud(view.battle);
  renderBattleCanvas(context, view, {
    tileSize: 32,
    previewPath: previewPath ?? [],
    previewSkillTiles: previewSkillPlan?.coveredTiles ?? [],
    selectedShipId: playerId,
  });
  resolveButton.disabled = !app.hasPendingRoundResolution();
  const actionState = player?.actionState ?? {};
  transformModeButton.disabled = Boolean(actionState.hasModeSwitched || actionState.hasActed);
  meleeAttackButton.disabled = player?.mode !== 'mecha' || Boolean(actionState.hasActed);
  guardActionButton.disabled = Boolean(actionState.hasActed);
  releaseSkillButton.disabled = aimMode !== 'skill' || !previewSkillPlan;
  skillModeButton.textContent = aimMode === 'skill' ? '退出技能瞄准' : '进入技能瞄准';
  commitMoveButton.disabled = aimMode !== 'move' || !previewPath || previewPath.length < 2;
}

function dispatch(command) {
  const result = app.dispatch({ ...command, commandId: command.commandId ?? commandId(command.type) });
  if (result.status === 'rejected') status(`命令拒绝：${result.code} · ${result.message}`);
  return result;
}

function advancePendingMelee() {
  let steps = 0;
  while (app.hasPendingMelee() && steps < 200) {
    const advanced = dispatch({ type: 'AdvanceBattle' });
    if (advanced.status !== 'accepted') break;
    steps += 1;
  }
  if (app.hasPendingMelee()) throw new Error('近战结算超过事件上限。');
  return steps;
}

canvas.addEventListener('click', (event) => {
  if (!app) return;
  const rect = canvas.getBoundingClientRect();
  const x = Math.floor((event.clientX - rect.left) / rect.width * canvas.width / 32);
  const y = Math.floor((event.clientY - rect.top) / rect.height * canvas.height / 32);
  if (aimMode === 'skill') {
    previewTargetCell = { x, y };
    const skillPreview = app.previewPlayerSkill({
      playerId, skillId: skillSelect.value, targetCell: previewTargetCell,
    });
    previewSkillPlan = skillPreview.status === 'available' ? skillPreview.plan : null;
    previewPath = null;
    status(previewSkillPlan
      ? `技能预览：覆盖 ${previewSkillPlan.coveredTiles.length} 格，命中 ${previewSkillPlan.targetEffects.length} 个可见目标。`
      : '技能不可用：检查构筑、资源、目标格与射程。');
    render();
    return;
  }
  const player = app.readForTeam('A').battle.ships.find((ship) => ship.id === playerId);
  const result = app.previewMove({ shipId: playerId, destination: { x, y }, maxSteps: player?.movementAllowance ?? player?.movement ?? 4 });
  if (result.status !== 'available') {
    previewPath = null;
    status('该目标格不可达或被地形/单位阻挡。');
  } else {
    previewPath = result.path;
    status(`移动预览：${previewPath.length - 1} 格。预览不预留位置，提交时会重新校验。`);
  }
  render();
});

commitMoveButton.addEventListener('click', () => {
  if (!previewPath || previewPath.length < 2) return;
  const result = dispatch({
    type: 'MoveShip',
    shipId: playerId,
    waypoints: previewPath,
    segmentBTU: 1,
  });
  if (result.status === 'accepted') status('玩家移动已加入本轮计划；敌方行动锁定后统一结算。');
  previewPath = null;
  render();
});

skillModeButton.addEventListener('click', () => {
  aimMode = aimMode === 'skill' ? 'move' : 'skill';
  previewPath = null;
  previewSkillPlan = null;
  previewTargetCell = null;
  status(aimMode === 'skill' ? '技能瞄准：点击目标格预览覆盖范围。' : '移动规划：点击目标格预览路径。');
  render();
});

skillSelect.addEventListener('change', () => {
  previewSkillPlan = null;
  previewTargetCell = null;
  render();
});

releaseSkillButton.addEventListener('click', () => {
  if (!previewSkillPlan || !previewTargetCell) return;
  const result = dispatch({
    type: 'ReleasePlayerSkill',
    playerId,
    skillId: skillSelect.value,
    targetCell: previewTargetCell,
    btu: app.readForTeam('A').battle.btu + 1,
  });
  if (result.status === 'accepted') status(`技能 ${skillSelect.value} 已加入本轮计划，等待统一结算。`);
  previewSkillPlan = null;
  previewTargetCell = null;
  render();
});

transformModeButton.addEventListener('click', () => {
  const player = app.readForTeam('A').battle.ships.find((ship) => ship.id === playerId);
  const mode = player?.mode === 'mecha' ? 'ship' : 'mecha';
  const result = dispatch({ type: 'TransformShip', shipId: playerId, mode });
  if (result.status === 'accepted') status(`形态切换为 ${mode}。`);
  render();
});

meleeAttackButton.addEventListener('click', () => {
  const result = dispatch({ type: 'MeleeAttack', playerId });
  if (result.status === 'accepted') status('机甲激光刀已加入本轮计划，等待统一结算。');
  render();
});

guardActionButton.addEventListener('click', () => {
  const result = dispatch({ type: 'GuardShip', shipId: playerId });
  if (result.status === 'accepted') status('已进入戒备：维稳恢复，受到的攻击伤害降低。');
  render();
});

enemyTurnButton.addEventListener('click', () => {
  const result = dispatch({ type: 'PlanEnemyMoves', playerId, segmentBTU: 1 });
  if (result.status === 'accepted') {
    dispatch({ type: 'LockEnemyTelegraphs', playerId });
    dispatch({ type: 'CommitRound' });
    const visibleTelegraphs = app.readForTeam('A').battle.ships.filter((ship) => ship.tacticalState?.telegraph).length;
    status(`第 ${(app.readForTeam('A').battle.roundIndex ?? 0) + 1} 回合计划已锁定；当前可见 Telegraph ${visibleTelegraphs} 个，其他敌方行动将在统一结算中处理。`);
  }
  render();
});

resolveButton.addEventListener('click', () => {
  const result = dispatch({ type: 'ResolveEnemyTelegraphs' });
  if (result.status === 'accepted') {
    let steps = 0;
    while (app.hasPendingRoundResolution() && steps < 200) {
      const advanced = dispatch({ type: 'AdvanceBattle' });
      if (advanced.status !== 'accepted') break;
      steps += 1;
    }
    if (steps >= 200) throw new Error('本轮结算超过事件上限。');
    if (app.hasPendingRoundResolution()) {
      status('结算已暂停：V3 Tick/Inbox 屏障或待处理事件尚未完成；逻辑时间未跨过未确认结果。');
    } else if (app.readForTeam('A').battle.result?.over) {
      status('战斗已结束；终局屏障已阻止后续回合推进。');
    } else {
      status('本轮双方移动、技能、近战与 Telegraph 已按 BTU 因果阶段统一结算。');
    }
  }
  render();
});

document.querySelector('#refresh').addEventListener('click', () => {
  app?.close();
  aimMode = 'move';
  previewSkillPlan = null;
  previewTargetCell = null;
  createSession();
});

try {
  createSession();
} catch (error) {
  status(`战斗 Session 创建失败：${error.message}`);
  console.error(error);
}
