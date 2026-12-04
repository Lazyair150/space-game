import { state } from '../state.js';
import { resetGame } from '../battle.js';
import { createLegacyScenarioDto } from '../battle/legacy-scenario.js';
import { createLegacyBattleApplication } from '../battle-application.js';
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
const commitMoveButton = document.querySelector('#commit-move');
const enemyTurnButton = document.querySelector('#enemy-turn');
const resolveButton = document.querySelector('#resolve-telegraph');
let app = null;
let scenario = null;
let playerId = 'player';
let previewPath = null;
let commandSequence = 0;

function commandId(prefix) {
  commandSequence += 1;
  return `${prefix}-${commandSequence}`;
}
function status(message) { statusNode.textContent = message; }

function createSession() {
  const seedParam = Number(new URLSearchParams(location.search).get('seed'));
  const seed = Number.isInteger(seedParam) && seedParam >= 0 ? seedParam : (Date.now() % 100000);
  resetGame(seed);
  scenario = createLegacyScenarioDto(state, { seed, scenarioId: `legacy-${seed}` });
  playerId = scenario.units.find((unit) => unit.faction === 'player')?.id ?? 'player';
  app = createLegacyBattleApplication(scenario, DEV_RUNTIME_CONFIG);
  previewPath = null;
  const view = app.read();
  canvas.width = view.battle.board.width * 32;
  canvas.height = view.battle.board.height * 32;
  render();
  status(`场景 ${scenario.scenarioId} 已装载。点击地图格预览移动路线。`);
}

function render() {
  if (!app) return;
  const view = app.read();
  revisionNode.textContent = `Revision ${view.revision} · BTU ${view.battle.btu}`;
  renderBattleCanvas(context, view, {
    tileSize: 32,
    previewPath: previewPath ?? [],
    selectedShipId: playerId,
  });
  commitMoveButton.disabled = !previewPath || previewPath.length < 2;
  resolveButton.disabled = !view.battle.ships.some((ship) => ship.tacticalState?.telegraph);
}

function dispatch(command) {
  const result = app.dispatch({ ...command, commandId: command.commandId ?? commandId(command.type) });
  if (result.status === 'rejected') status(`命令拒绝：${result.code} · ${result.message}`);
  return result;
}

function advanceUntil(predicate, limit = 100) {
  let steps = 0;
  while (predicate(app.read().battle) && steps < limit) {
    const result = dispatch({ type: 'AdvanceBattle' });
    if (result.status !== 'accepted') break;
    steps += 1;
  }
  if (steps >= limit) throw new Error('战斗事件超过单次推进上限。');
  return steps;
}

canvas.addEventListener('click', (event) => {
  if (!app) return;
  const rect = canvas.getBoundingClientRect();
  const x = Math.floor((event.clientX - rect.left) / rect.width * canvas.width / 32);
  const y = Math.floor((event.clientY - rect.top) / rect.height * canvas.height / 32);
  const player = app.read().battle.ships.find((ship) => ship.id === playerId);
  const result = app.previewMove({ shipId: playerId, destination: { x, y }, maxSteps: player?.movement ?? 4 });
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
  if (result.status === 'accepted') {
    advanceUntil((battle) => battle.movement.length > 0);
    status('玩家移动已由 Timeline 提交。可以规划敌方行动。');
  }
  previewPath = null;
  render();
});

enemyTurnButton.addEventListener('click', () => {
  const result = dispatch({ type: 'PlanEnemyMoves', playerId, segmentBTU: 1 });
  if (result.status === 'accepted') {
    advanceUntil((battle) => battle.movement.length > 0);
    const locked = dispatch({ type: 'LockEnemyTelegraphs', playerId });
    status(`敌方移动计划 ${result.data.plans.length} 个；锁定 Telegraph ${locked.data?.telegraphs?.length ?? 0} 个。`);
  }
  render();
});

resolveButton.addEventListener('click', () => {
  const result = dispatch({ type: 'ResolveEnemyTelegraphs' });
  if (result.status === 'accepted') {
    advanceUntil((battle) => battle.pendingEvents > 0);
    const hits = app.read().events.filter((event) => event.kind === 'enemy.telegraph.hit').length;
    const misses = app.read().events.filter((event) => event.kind === 'enemy.telegraph.missed').length;
    status(`Telegraph 事件结算完成。累计命中 ${hits}，打空 ${misses}。`);
  }
  render();
});

document.querySelector('#refresh').addEventListener('click', () => {
  app?.close();
  createSession();
});

try {
  createSession();
} catch (error) {
  status(`战斗 Session 创建失败：${error.message}`);
  console.error(error);
}
