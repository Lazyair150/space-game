import { state } from '../state.js';
import { resetGame } from '../battle.js';
import { createLegacyScenarioDto } from '../battle/legacy-scenario.js';
import { createLegacyBattleApplication } from '../battle-application.js';
import { PLAYER_SKILLS, DEFAULT_LOADOUT, normalizeLoadout, costLabel } from '../skills.js';
import { CODEX, CODEX_CATEGORIES, MISSION } from '../codex.js';
import { renderBattleCanvas } from './battle-canvas.js';
import { TERRAIN_META, getResourceRegen } from '../terrain.js';
import { hasTerrainLineOfSight } from '../battle/terrain-domain.js';

const RUNTIME_CONFIG = Object.freeze({ roundLength: 20, pulseTimes: [5, 10, 15], kMax: 2 });
const STARTER_WEAPON = Object.freeze({
  id: 'railgun',
  damage: 12,
  shieldDamage: 8,
  range: 7,
  projectileBTU: 2,
});
const TILE_SIZE = 32;
const $ = (selector) => document.querySelector(selector);
const canvas = $('#game');
const context = canvas.getContext('2d');
const nodes = {
  turn: $('#turn-num'), phase: $('#phase-text'), v3Status: $('#v3-status'), objective: $('#objective-text'), missionProgress: $('#mission-progress'),
  legend: $('#legend'), tileScan: $('#tile-scan'),
  playerName: $('#player-name'), playerMode: $('#player-mode'), playerHp: $('#player-hp-text'),
  playerHpFill: $('#player-hp-fill'), charge: $('#player-charge-pips'), heat: $('#player-heat-pips'),
  stability: $('#player-stab'), terrain: $('#player-terrain'), playerAction: $('#player-action-state'), enemies: $('#enemy-list'),
  log: $('#log'), logCount: $('#log-count'), skillbar: $('#skillbar'), hint: $('#hint'),
  end: $('#end-turn-btn'), melee: $('#melee-btn'), mode: $('#mode-btn'), guard: $('#guard-btn'),
  pause: $('#pause-btn'), pauseModal: $('#pause-modal'), pauseResume: $('#pause-resume-btn'), pauseReturn: $('#pause-return-btn'),
  weapon: $('#weapon-btn'),
  restart: $('#restart-btn'), rebuild: $('#rebuild-btn'), codex: $('#codex-btn'),
  codexModal: $('#codex-modal'), codexList: $('#codex-list'), codexClose: $('#codex-close'),
  victory: $('#victory-modal'), victoryTitle: $('#victory-title'), victoryDesc: $('#victory-desc'),
  victoryStats: $('#victory-stats'), victoryRestart: $('#victory-restart'),
  loadout: $('#loadout-modal'), loadoutGrid: $('#loadout-grid'), loadoutCount: $('#loadout-count'),
  loadoutConfirm: $('#loadout-confirm'),
};
let app = null;
let scenario = null;
let playerId = 'player';
let previewPath = null;
let previewSkill = null;
let previewTarget = null;
let selectedSkillId = null;
let aiming = false;
let weaponAiming = false;
let weaponTargetId = null;
let commandSequence = 0;
let loadout = [];
let ended = false;
let paused = false;
let resolving = false;
const LOADOUT_STORAGE_KEY = 'spacetactics.loadout.v1';

function status(message) { nodes.hint.textContent = message; }
function command(type, payload = {}) {
  if (!app) {
    status('当前没有活动战斗会话。');
    return { status: 'rejected', code: 'SESSION_NOT_ACTIVE' };
  }
  if (paused) {
    status('战斗已暂停；恢复后才能提交行动。');
    return { status: 'rejected', code: 'PRESENTATION_PAUSED' };
  }
  const result = app.dispatch({ type, ...payload, commandId: `product-${++commandSequence}` });
  if (result.status === 'rejected') status(`行动未能提交：${result.code} · ${result.message}`);
  return result;
}
function currentView() { return app.readForTeam('A'); }
function playerFrom(battle) { return battle.ships.find((ship) => ship.id === playerId); }
function plannedShipPosition(battle, shipId) {
  const movement = battle.movement?.find((entry) => entry.actorId === shipId);
  return movement?.segments?.at(-1)?.to ?? battle.ships.find((ship) => ship.id === shipId)?.position ?? null;
}
function weaponHasLineOfSight(battle, from, to) {
  const { width, height, cells } = battle.board;
  return hasTerrainLineOfSight({
    contains: (position) => Number.isInteger(position?.x) && Number.isInteger(position?.y)
      && position.x >= 0 && position.x < width && position.y >= 0 && position.y < height,
    blocksLineOfSight: (position) => cells?.[position.y]?.[position.x]?.blocksLineOfSight ?? true,
  }, from, to);
}
function weaponRangeTiles(battle, player) {
  if (!player?.weapon) return [];
  const origin = plannedShipPosition(battle, player.id);
  if (!origin) return [];
  const tiles = [];
  for (let y = 0; y < battle.board.height; y += 1) {
    for (let x = 0; x < battle.board.width; x += 1) {
      const target = { x, y };
      if (Math.abs(origin.x - x) + Math.abs(origin.y - y) <= player.weapon.range
        && weaponHasLineOfSight(battle, origin, target)) tiles.push(target);
    }
  }
  return tiles;
}

function startSession() {
  app?.close();
  paused = false;
  resolving = false;
  nodes.pauseModal.classList.add('hidden');
  nodes.loadout.classList.add('hidden');
  nodes.victory.classList.add('hidden');
  ended = false;
  previewPath = null;
  previewSkill = null;
  previewTarget = null;
  selectedSkillId = null;
  aiming = false;
  weaponAiming = false;
  weaponTargetId = null;
  const requestedSeed = Number(new URL(location.href).searchParams.get('seed'));
  const seed = Number.isInteger(requestedSeed) && requestedSeed >= 0 ? requestedSeed : (Date.now() % 100000);
  state.playerSkillIds = normalizeLoadout(loadout.length ? loadout : DEFAULT_LOADOUT);
  resetGame(seed);
  const legacyScenario = createLegacyScenarioDto(state, { seed, scenarioId: `space-${seed}` });
  // The formal product scenario explicitly equips its player ship; the generic
  // Legacy Runtime adapter still never invents weapons for arbitrary DTOs.
  scenario = Object.freeze({
    ...legacyScenario,
    objectives: Object.freeze([
      ...legacyScenario.objectives,
      Object.freeze({
        id: 'protect-player',
        kind: 'eliminate-faction',
        faction: 'player',
        requiredCount: 1,
        title: '保护曙光号',
      }),
    ]),
    missionOutcomePolicy: Object.freeze({
      success: Object.freeze({ mode: 'all', objectiveIds: Object.freeze(['clear-hostiles']) }),
      failure: Object.freeze({ objectiveIds: Object.freeze(['protect-player']) }),
    }),
    units: Object.freeze(legacyScenario.units.map((unit) => (
      unit.faction === 'player' && !unit.weapon
        ? Object.freeze({ ...unit, weapon: STARTER_WEAPON })
        : unit
    ))),
  });
  playerId = scenario.units.find((unit) => unit.faction === 'player')?.id ?? 'player';
  app = createLegacyBattleApplication(scenario, RUNTIME_CONFIG);
  const board = currentView().battle.board;
  canvas.width = board.width * TILE_SIZE;
  canvas.height = board.height * TILE_SIZE;
  render();
  status('战斗系统已接管：点击地砖提交移动计划；选择战技后点击目标格预览并释放。');
}

function appendText(parent, className, value) {
  const node = document.createElement('div');
  if (className) node.className = className;
  node.textContent = value;
  parent.appendChild(node);
  return node;
}
function renderPips(parent, value, kind, maximum = 5) {
  parent.replaceChildren();
  for (let index = 0; index < maximum; index += 1) {
    const pip = document.createElement('span');
    pip.className = `pip ${kind}${index < (value ?? 0) ? ' on' : ''}`;
    parent.appendChild(pip);
  }
}
function renderLegend() {
  const rows = [
    ['deck', '甲板'], ['grate', '格栅'], ['coolant', '冷却液'],
    ['scorched', '熔痕'], ['crate', '货箱'], ['wall', '舱壁'],
  ];
  nodes.legend.replaceChildren();
  for (const [kind, label] of rows) {
    const meta = TERRAIN_META[kind];
    const item = document.createElement('li');
    const swatch = document.createElement('span');
    swatch.className = 'swatch';
    swatch.style.background = meta.fill;
    swatch.style.borderColor = meta.line;
    const name = document.createElement('b');
    name.textContent = label;
    const note = document.createElement('span');
    note.className = 'regen';
    note.textContent = kind === 'crate' || kind === 'wall'
      ? '阻挡移动 / 视线'
      : `⚡ ${getResourceRegen(kind, 'charge') >= 0 ? '+' : ''}${getResourceRegen(kind, 'charge')} · 🔥 ${getResourceRegen(kind, 'heat') >= 0 ? '+' : ''}${getResourceRegen(kind, 'heat')}`;
    item.append(swatch, name, note);
    nodes.legend.appendChild(item);
  }
}
function scanTileAt(clientX, clientY) {
  if (!app) return;
  const rect = canvas.getBoundingClientRect();
  const x = Math.floor((clientX - rect.left) / rect.width * canvas.width / TILE_SIZE);
  const y = Math.floor((clientY - rect.top) / rect.height * canvas.height / TILE_SIZE);
  const battle = currentView().battle;
  if (x < 0 || y < 0 || x >= battle.board.width || y >= battle.board.height) return;
  const visible = battle.intel?.visibleCells?.[y]?.[x] === true;
  const explored = battle.intel?.exploredCells?.[y]?.[x] === true;
  if (!visible && !explored) {
    nodes.tileScan.textContent = '地砖扫描：未知区域';
    return;
  }
  const cell = battle.board.cells[y][x];
  const meta = TERRAIN_META[cell.kind];
  if (!meta) {
    nodes.tileScan.textContent = '地砖扫描：未知地形';
    return;
  }
  const charge = getResourceRegen(cell.kind, 'charge');
  const heat = getResourceRegen(cell.kind, 'heat');
  nodes.tileScan.textContent = `${meta.name} · ⚡${charge >= 0 ? '+' : ''}${charge} / 🔥${heat >= 0 ? '+' : ''}${heat} · ${meta.desc}`;
}
function renderPlayer(player) {
  if (!player) return;
  nodes.playerName.textContent = scenario.units.find((unit) => unit.id === player.id)?.name ?? '曙光号';
  nodes.playerMode.textContent = player.mode === 'mecha' ? '机甲' : '母舰';
  nodes.playerHp.textContent = `${Math.max(0, player.hull)} / ${player.maxHull}`;
  nodes.playerHpFill.style.width = `${Math.max(0, player.hull / player.maxHull * 100)}%`;
  renderPips(nodes.charge, player.resources?.charge, 'charge');
  renderPips(nodes.heat, player.resources?.heat, 'heat');
  nodes.stability.textContent = `维稳 ${'●'.repeat(Math.max(0, player.stability ?? 0))}${'○'.repeat(Math.max(0, (player.maxStability ?? 0) - (player.stability ?? 0)))}`;
  nodes.terrain.textContent = player.tacticalState?.guarding ? '戒备中' : 'BTU 战术系统';
  const action = player.actionState ?? {};
  nodes.playerAction.textContent = [
    action.hasMoved ? '移动槽已用' : '可移动',
    action.hasActed ? '行动槽已用' : '可行动',
    action.hasModeSwitched ? '形态已切换' : '',
    player.tacticalState?.stunned ? '停机' : '',
  ].filter(Boolean).join(' · ');
}
function renderEnemies(battle) {
  nodes.enemies.replaceChildren();
  const enemies = battle.ships.filter((ship) => ship.team !== 'A');
  for (const enemy of enemies) {
    const card = document.createElement('div');
    card.className = `enemy-card${enemy.status === 'destroyed' ? ' dead' : ''}`;
    card.dataset.shipId = enemy.id;
    card.dataset.x = String(enemy.position.x);
    card.dataset.y = String(enemy.position.y);
    const head = document.createElement('div');
    head.className = 'enemy-head';
    head.textContent = enemy.legacyKind ?? enemy.id;
    const stateText = enemy.status === 'destroyed' ? '已摧毁'
      : enemy.tacticalState?.stunned ? '停机'
        : enemy.tacticalState?.telegraph ? '已锁定攻击' : '活动';
    head.appendChild(Object.assign(document.createElement('span'), { className: 'enemy-status', textContent: stateText }));
    card.appendChild(head);
    const barRow = document.createElement('div');
    barRow.className = 'bar-row';
    const bar = document.createElement('div');
    bar.className = 'bar';
    const fill = document.createElement('i');
    fill.className = 'bar-fill hp';
    fill.style.width = `${Math.max(0, enemy.hull / enemy.maxHull * 100)}%`;
    bar.appendChild(fill);
    barRow.append(bar, Object.assign(document.createElement('span'), { className: 'bar-num', textContent: `${Math.max(0, enemy.hull)} / ${enemy.maxHull}` }));
    card.appendChild(barRow);
    appendText(card, 'enemy-meta', `维稳 ${enemy.stability ?? '未知'} · 电荷 / 热量 ${enemy.resources?.charge ?? '未知'} / ${enemy.resources?.heat ?? '未知'}`);
    nodes.enemies.appendChild(card);
  }
  for (const ghost of battle.intel?.ghosts ?? []) {
    const card = document.createElement('div');
    card.className = 'enemy-card ghost';
    const head = document.createElement('div');
    head.className = 'enemy-head';
    head.textContent = `${ghost.legacyKind ?? ghost.id} · 信号丢失`;
    card.appendChild(head);
    appendText(card, 'enemy-status', `最后位置 (${ghost.position.x}, ${ghost.position.y}) · 残影 ${ghost.ghostTurns} 回合`);
    appendText(card, 'enemy-meta', ghost.hull == null ? '最后船体未知' : `最后船体 ${ghost.hull}/${ghost.maxHull}`);
    appendText(card, 'enemy-meta', `最后维稳 ${ghost.stability ?? '未知'} · 电荷 / 热量 ${ghost.resources?.charge ?? '未知'} / ${ghost.resources?.heat ?? '未知'}`);
    nodes.enemies.appendChild(card);
  }
  if (!enemies.length && !(battle.intel?.ghosts?.length)) {
    appendText(nodes.enemies, 'enemy-card', '当前没有可见敌方单位或有效残影。');
  }
}
function renderSkills(player) {
  nodes.skillbar.replaceChildren();
  for (const [index, skillId] of loadout.entries()) {
    const skill = PLAYER_SKILLS.find((item) => item.id === skillId);
    if (!skill) continue;
    const enough = skill.element === 'charge'
      ? (player?.resources?.charge ?? 0) >= skill.cost
      : (player?.resources?.heat ?? 0) >= skill.cost;
    const unavailable = paused || ended || !player || player.mode === 'mecha'
      || player.actionState?.hasActed === true || !enough;
    const button = document.createElement('button');
    button.type = 'button';
    button.className = `skill-card ${selectedSkillId === skill.id ? 'selected' : ''} ${unavailable ? 'disabled' : ''}`;
    button.dataset.id = skill.id;
    button.style.setProperty('--accent', skill.element === 'charge' ? '#38bdf8' : '#fb923c');
    button.disabled = unavailable;

    const top = document.createElement('div');
    top.className = 'skill-top';
    appendText(top, 'skill-name', skill.name);
    appendText(top, `skill-el ${skill.element}`, skill.element === 'charge' ? '⚡' : '🔥');
    const cost = document.createElement('span');
    cost.className = 'skill-cost';
    for (let pipIndex = 0; pipIndex < Math.max(1, skill.cost); pipIndex += 1) {
      const pip = document.createElement('i');
      pip.className = `dot ${pipIndex < (player?.resources?.[skill.element] ?? 0) ? skill.element : 'off'}`;
      cost.appendChild(pip);
    }
    top.appendChild(cost);
    button.appendChild(top);
    appendText(button, 'skill-desc', skill.desc);
    const tags = document.createElement('div');
    tags.className = 'skill-tags';
    appendText(tags, 'tag', skill.rangeTag);
    appendText(tags, 'tag', skill.areaTag);
    if (!enough) appendText(tags, 'tag low', '资源不足');
    else if (player?.mode === 'mecha') appendText(tags, 'tag low', '机甲形态不可释放');
    else if (player?.actionState?.hasActed) appendText(tags, 'tag low', '本回合已行动');
    button.appendChild(tags);
    appendText(button, 'skill-key', String(index + 1));

    button.addEventListener('click', () => {
      if (selectedSkillId === skill.id && previewSkill) {
        const result = command('ReleasePlayerSkill', {
          playerId, skillId: skill.id, targetCell: previewTarget,
        });
        if (result.status === 'accepted') status(`${skill.name} 已加入本轮计划；结束计划后统一结算。`);
        previewSkill = null;
        previewTarget = null;
      } else {
        selectedSkillId = skill.id;
        weaponAiming = false;
        weaponTargetId = null;
        aiming = true;
        previewSkill = null;
        previewTarget = null;
        previewPath = null;
        if (skill.id === 'vent') {
          const result = app.previewPlayerSkill({ playerId, skillId: skill.id, targetCell: null });
          previewSkill = result.status === 'available' ? result.plan : null;
          if (previewSkill) status('泄压预览已就绪：再次点击技能卡提交。');
          else status('当前无法泄压：检查行动状态。');
        } else {
          status(`选择了 ${skill.name}：点击地图目标格预览，再次点击技能卡提交。`);
        }
      }
      render();
    });
    nodes.skillbar.appendChild(button);
  }
}
function renderCodex() {
  nodes.codexList.replaceChildren();
  for (const category of CODEX_CATEGORIES) {
    appendText(nodes.codexList, 'codex-group', category);
    for (const entry of CODEX.filter((item) => item.category === category)) {
      const article = document.createElement('article');
      article.className = 'codex-entry';
      appendText(article, 'codex-name', entry.name);
      appendText(article, 'codex-tag', entry.tagline);
      appendText(article, 'codex-body', entry.body);
      nodes.codexList.appendChild(article);
    }
  }
}
function combatLogText(event) {
  const skillName = PLAYER_SKILLS.find((skill) => skill.id === event.skillId)?.name ?? event.skillId;
  switch (event.kind) {
    case 'round.plan-locked': return '双方行动计划已锁定';
    case 'round.started': return `第 ${(event.roundIndex ?? 0) + 1} 回合开始`;
    case 'damage.received': {
      const sources = (event.visibleSources ?? []).map((source) => `(${source.position?.x ?? '?'}, ${source.position?.y ?? '?'})`).join('、');
      const guardNote = event.guarded ? '（戒备减伤）' : '';
      return sources
        ? `己方受到 ${event.damage ?? 0} 点伤害${guardNote}（可见攻击源位置：${sources}）`
        : `己方受到 ${event.damage ?? 0} 点伤害${guardNote}（来源未确认）`;
    }
    case 'damage.dealt': return `造成 ${event.damage ?? 0} 点伤害`;
    case 'ship.transformed': return `形态切换为${event.mode === 'mecha' ? '机甲' : '母舰'}`;
    case 'ship.guarding': return '进入戒备状态';
    case 'ship.moved': return `移动至 (${event.to?.x ?? '?'}, ${event.to?.y ?? '?'})`;
    case 'enemy.moved.spotted': return `发现敌方单位移动至 (${event.to?.x ?? '?'}, ${event.to?.y ?? '?'})`;
    case 'enemy.moved.lost': return `敌方单位从视野中消失，最后位置 (${event.lastVisiblePosition?.x ?? '?'}, ${event.lastVisiblePosition?.y ?? '?'})`;
    case 'enemy.entered.vision': return `发现敌方单位出现在 (${event.position?.x ?? '?'}, ${event.position?.y ?? '?'})`;
    case 'enemy.weapon.launched': return `发现敌方单位从 (${event.position?.x ?? '?'}, ${event.position?.y ?? '?'}) 发射武器`;
    case 'enemy.telegraph.spotted': return `发现敌方单位正在准备攻击（${skillName}）`;
    case 'skill.released': return `释放技能：${skillName}`;
    case 'skill.cancelled': return `技能未能释放：${skillName}`;
    case 'weapon.launched': return '武器已发射';
    case 'weapon.cancelled': return '武器发射已取消';
    case 'weapon.outOfRange': return '武器目标超出射程';
    case 'projectile.lock-lost': return '制导弹体失去目标锁定：' + (event.reason ?? '目标不可追踪');
    case 'projectile.missed': return event.reason === 'target-moved'
      ? '弹体未命中：目标已离开发射时锁定位置'
      : event.reason === 'projectile-shortfall'
        ? '制导弹体未命中：飞行截止时仍未抵达目标'
        : '弹体未命中：目标已失效';
    case 'projectile.blocked': return '弹体被地形阻挡：('
      + (event.blockedAt?.x ?? '?') + ', ' + (event.blockedAt?.y ?? '?') + ')';
    case 'projectile.struck-ship': return '弹体撞击飞船：('
      + (event.position?.x ?? '?') + ', ' + (event.position?.y ?? '?') + ')';
    case 'projectile.intercepted': return '主动防御成功拦截来袭弹体';
    case 'interception.unavailable': return '主动防御未能完成：' + (event.reason ?? '防御组件不可用');
    case 'movement.cancelled': return '移动计划已取消';
    case 'ship.dashed': return '完成战术位移';
    case 'ship.dash.blocked': return '战术位移受到阻挡';
    case 'ship.destroyed': return '己方单位已被摧毁';
    case 'ship.stunned-turn-skipped': return '失稳导致本回合无法行动';
    case 'legacy.overheat': return '飞船过热并受到损伤';
    case 'resource.regenerated': {
      const labels = { charge: '电荷', heat: '热量' };
      const changes = Object.entries(event.changes ?? {})
        .filter(([key, change]) => labels[key] && Number.isFinite(change?.delta) && change.delta !== 0)
        .map(([key, change]) => `${labels[key]} ${change.delta > 0 ? '+' : ''}${change.delta}`);
      return changes.length ? `资源变化：${changes.join(' · ')}` : '飞船资源已更新';
    }
    default: return '战斗状态已更新';
  }
}
function renderLog(combatLog = []) {
  nodes.log.replaceChildren();
  for (const event of combatLog.slice(-30)) {
    appendText(nodes.log, 'tone-system', combatLogText(event));
  }
  if (combatLog.length === 0) appendText(nodes.log, 'tone-system', '尚无公开战斗事件。');
  nodes.logCount.textContent = String(combatLog.length);
}
function render() {
  if (!app) return;
  const view = currentView();
  const battle = view.battle;
  const player = playerFrom(battle);
  if (player) {
    canvas.dataset.playerX = String(player.position.x);
    canvas.dataset.playerY = String(player.position.y);
    canvas.dataset.boardWidth = String(battle.board.width);
    canvas.dataset.boardHeight = String(battle.board.height);
    canvas.dataset.weaponRange = String(player.weapon?.range ?? 0);
  }
  nodes.turn.textContent = String((battle.roundIndex ?? 0) + 1);
  nodes.phase.textContent = view.missionOutcome?.state === 'success' ? '任务完成'
    : view.missionOutcome?.state === 'failure' ? '任务失败'
      : battle.result?.over ? '战斗结束' : `BTU ${battle.btu} · ${view.revision}`;
  const v3 = battle.v3 ?? { configured: false, pendingRequestIds: [], unknownRequestIds: [], inbox: [] };
  nodes.v3Status.textContent = !v3.configured
    ? 'V3 World 未连接 · 战术离线演练'
    : v3.unknownRequestIds.length > 0
      ? `V3 请求待对账 ${v3.unknownRequestIds.length}`
      : v3.pendingRequestIds.length > 0
        ? `V3 Inbox 待提交 ${v3.pendingRequestIds.length}`
        : `V3 World 已连接 · Inbox ${v3.inbox.length}`;
  const objective = view.objectives?.[0];
  nodes.objective.textContent = objective
    ? `${objective.title}${objective.activeStage?.title ? ` · ${objective.activeStage.title}` : ''} · ${objective.progress}/${objective.requiredCount}`
    : MISSION.title;
  if (nodes.missionProgress) nodes.missionProgress.textContent = objective
    ? `${objective.progress} / ${objective.requiredCount}` : '—';
  renderPlayer(player);
  renderEnemies(battle);
  renderSkills(player);
  renderLog(view.combatLog);
  renderLegend();
  renderBattleCanvas(context, view, {
    tileSize: TILE_SIZE, previewPath: previewPath ?? [],
    previewSkillTiles: previewSkill?.coveredTiles ?? [],
    previewWeaponTiles: weaponAiming ? weaponRangeTiles(battle, player) : [],
    previewWeaponTarget: weaponTargetId ? battle.ships.find((ship) => ship.id === weaponTargetId)?.position ?? null : null,
    selectedShipId: playerId,
  });
  const action = player?.actionState ?? {};
  nodes.pause.disabled = ended;
  nodes.pause.textContent = paused ? '已暂停' : '暂停';
  nodes.mode.disabled = paused || ended || Boolean(action.hasModeSwitched || action.hasActed);
  nodes.melee.disabled = paused || ended || player?.mode !== 'mecha' || Boolean(action.hasActed);
  nodes.weapon.disabled = paused || ended || !player?.weapon || Boolean(action.hasActed);
  nodes.weapon.textContent = weaponAiming ? (weaponTargetId ? '确认发射' : '取消瞄准') : '主武器';
  nodes.guard.disabled = paused || ended || Boolean(action.hasActed);
  nodes.end.disabled = paused || ended || resolving;
  nodes.end.textContent = app.hasPendingRoundResolution() ? '继续结算' : '结束回合';
  if (battle.result?.over && !ended) showResult(battle.result);
}
function showResult(result) {
  ended = true;
  nodes.victoryTitle.textContent = result.winner === 'A' ? '区域肃清' : '曙光号失联';
  nodes.victoryDesc.textContent = result.winner === 'A'
    ? '敌方威胁已清除，曙光号继续深入。'
    : '战斗失败。可以重新构筑后再次进入任务。';
  const view = currentView();
  const rewardPreview = view.missionRewards?.state === 'ready'
    ? `奖励待结算：${view.missionRewards.claims.map((claim) => claim.targetId).join('、')}` : '';
  nodes.victoryDesc.textContent = [nodes.victoryDesc.textContent, rewardPreview].filter(Boolean).join(' · ');
  nodes.victoryStats.textContent = `最终 BTU：${view.battle.btu} · Revision：${view.revision}`;
  nodes.victory.classList.remove('hidden');
}
function commitAndResolve() {
  if (!app || ended || paused || resolving) return;
  resolving = true;
  try {
    let roundPhase = currentView().battle.roundPhase;
    if (!app.hasPendingRoundResolution()) {
      const plan = command('PlanEnemyMoves', { playerId, segmentBTU: 1 });
      if (plan.status !== 'accepted') return;
      const locked = command('LockEnemyTelegraphs', { playerId });
      if (locked.status !== 'accepted') return;
      const committed = command('CommitRound');
      if (committed.status !== 'accepted') return;
      roundPhase = currentView().battle.roundPhase;
    }
    if (roundPhase === 'Locked') {
      const resolved = command('ResolveEnemyTelegraphs');
      if (resolved.status !== 'accepted') return;
    }

    let steps = 0;
    while (app.hasPendingRoundResolution() && steps < 500) {
      const result = command('AdvanceBattle');
      if (result.status !== 'accepted') break;
      steps += 1;
      if (currentView().battle.result?.over) break;
    }
    if (steps >= 500) status('本轮事件数量超过保护上限；可再次点击“继续结算”。');
    else if (app.hasPendingRoundResolution()) status('结算暂停：仍有待确认事件或 V3 屏障；条件解除后可继续。');
    else status('本轮计划已按 BTU 因果顺序结算。');
    previewPath = null;
    previewSkill = null;
    previewTarget = null;
    render();
  } finally {
    resolving = false;
    render();
  }
}

canvas.addEventListener('mousemove', (event) => scanTileAt(event.clientX, event.clientY));
canvas.addEventListener('mouseleave', () => { nodes.tileScan.textContent = '地砖扫描：把鼠标移到地砖上'; });
canvas.addEventListener('click', (event) => {
  if (!app || ended || paused) return;
  const rect = canvas.getBoundingClientRect();
  const x = Math.floor((event.clientX - rect.left) / rect.width * canvas.width / TILE_SIZE);
  const y = Math.floor((event.clientY - rect.top) / rect.height * canvas.height / TILE_SIZE);
  if (weaponAiming) {
    const battle = currentView().battle;
    const target = battle.ships.find((ship) => ship.team !== 'A' && ship.status === 'operational'
      && ship.position.x === x && ship.position.y === y);
    if (!target) {
      weaponTargetId = null;
      status('请选择当前可见且仍可行动的敌方单位；迷雾残影不能作为武器目标。');
    } else {
      const player = playerFrom(battle);
      const origin = plannedShipPosition(battle, playerId);
      const targetPosition = target.position;
      const range = player?.weapon?.range ?? 0;
      if (!origin || !targetPosition || Math.abs(origin.x - targetPosition.x) + Math.abs(origin.y - targetPosition.y) > range) {
        weaponTargetId = null;
        status(`目标超出主武器射程 ${range}；蓝色区域表示当前计划位置的射程。`);
      } else if (!weaponHasLineOfSight(battle, origin, targetPosition)) {
        weaponTargetId = null;
        status('目标被墙壁或货箱遮挡，当前主武器无法建立射线。');
      } else {
        weaponTargetId = target.id;
        status(`已选定 ${target.legacyKind ?? target.id}；再次点击“确认发射”提交武器行动。`);
      }
    }
    previewPath = null;
  } else if (aiming && selectedSkillId) {
    previewTarget = { x, y };
    const result = app.previewPlayerSkill({ playerId, skillId: selectedSkillId, targetCell: previewTarget });
    previewSkill = result.status === 'available' ? result.plan : null;
    previewPath = null;
    status(previewSkill
      ? `技能预览：覆盖 ${previewSkill.coveredTiles.length} 格，影响 ${previewSkill.targetEffects.length} 个目标；再次点击技能卡释放。`
      : '该技能在此位置不可用：检查射程、目标和资源。');
  } else {
    const player = playerFrom(currentView().battle);
    const result = app.previewMove({
      shipId: playerId, destination: { x, y },
      maxSteps: player?.movementAllowance ?? player?.movement ?? 4,
    });
    if (result.status !== 'available' || result.path.length < 2) {
      previewPath = null;
      status('目标格不可达，或没有形成有效移动。');
    } else {
      previewPath = result.path;
      const submitted = command('MoveShip', { shipId: playerId, waypoints: result.path, segmentBTU: 1 });
      if (submitted.status === 'accepted') status(`移动计划已提交：${result.path.length - 1} 格；结束计划后统一执行。`);
    }
  }
  render();
});
function pauseBattle() {
  if (!app || ended || paused) return;
  paused = true;
  render();
  nodes.pauseModal.classList.remove('hidden');
  status('战斗已暂停；BTU 与事件队列均未推进。');
}
function resumeBattle() {
  if (!app || !paused) return;
  paused = false;
  nodes.pauseModal.classList.add('hidden');
  render();
  status('战斗已恢复。');
}
function returnToHangar() {
  app?.close();
  app = null;
  paused = false;
  resolving = false;
  ended = false;
  previewPath = null;
  previewSkill = null;
  previewTarget = null;
  selectedSkillId = null;
  aiming = false;
  weaponAiming = false;
  weaponTargetId = null;
  nodes.pauseModal.classList.add('hidden');
  nodes.victory.classList.add('hidden');
  nodes.loadout.classList.remove('hidden');
  renderLoadout();
  status('已返回装配舱。调整战技后开始新战斗。');
}

nodes.pause.addEventListener('click', pauseBattle);
nodes.pauseResume.addEventListener('click', resumeBattle);
nodes.pauseReturn.addEventListener('click', returnToHangar);
nodes.end.addEventListener('click', commitAndResolve);
nodes.mode.addEventListener('click', () => {
  const player = playerFrom(currentView().battle);
  command('TransformShip', { shipId: playerId, mode: player?.mode === 'mecha' ? 'ship' : 'mecha' });
  render();
});
nodes.melee.addEventListener('click', () => { command('MeleeAttack', { playerId }); render(); });
nodes.weapon.addEventListener('click', () => {
  if (!app || ended || paused) return;
  if (weaponAiming && weaponTargetId) {
    const result = command('LaunchWeapon', { attackerId: playerId, targetId: weaponTargetId });
    if (result.status === 'accepted') status('主武器已提交；发射与弹体 Impact 将按 BTU 统一结算。');
    weaponAiming = false;
    weaponTargetId = null;
  } else if (weaponAiming) {
    weaponAiming = false;
    weaponTargetId = null;
    status('已取消武器瞄准。');
  } else {
    weaponAiming = true;
    aiming = false;
    selectedSkillId = null;
    previewSkill = null;
    previewTarget = null;
    previewPath = null;
    weaponTargetId = null;
    status('选择当前可见敌方单位；蓝色区域表示按计划移动终点计算的武器射程。');
  }
  render();
});
nodes.guard.addEventListener('click', () => { command('GuardShip', { shipId: playerId }); render(); });
nodes.restart.addEventListener('click', startSession);
nodes.victoryRestart.addEventListener('click', () => {
  nodes.victory.classList.add('hidden');
  startSession();
});
nodes.rebuild.addEventListener('click', () => {
  nodes.loadout.classList.remove('hidden');
  renderLoadout();
});
nodes.loadoutConfirm.addEventListener('click', () => {
  if (loadout.length !== 4) return;
  try { localStorage.setItem(LOADOUT_STORAGE_KEY, JSON.stringify(loadout)); } catch { /* Storage may be unavailable in private contexts. */ }
  nodes.loadout.classList.add('hidden');
  startSession();
});
nodes.codex.addEventListener('click', () => {
  renderCodex();
  nodes.codexModal.classList.remove('hidden');
});
nodes.codexClose.addEventListener('click', () => nodes.codexModal.classList.add('hidden'));
function renderLoadout() {
  nodes.loadoutGrid.replaceChildren();
  for (const skill of PLAYER_SKILLS) {
    const card = document.createElement('button');
    card.type = 'button';
    card.className = `loadout-card${loadout.includes(skill.id) ? ' picked' : ''}`;
    card.textContent = `${skill.name} · ${costLabel(skill)} · ${skill.desc}`;
    card.addEventListener('click', () => {
      loadout = loadout.includes(skill.id)
        ? loadout.filter((id) => id !== skill.id)
        : loadout.length < 4 ? [...loadout, skill.id] : loadout;
      nodes.loadoutCount.textContent = `${loadout.length} / 4`;
      renderLoadout();
    });
    nodes.loadoutGrid.appendChild(card);
  }
  nodes.loadoutCount.textContent = `${loadout.length} / 4`;
  nodes.loadoutConfirm.disabled = loadout.length !== 4;
}
function loadSavedLoadout() {
  try {
    const parsed = JSON.parse(localStorage.getItem(LOADOUT_STORAGE_KEY) ?? 'null');
    return Array.isArray(parsed) && parsed.length === 4
      && parsed.every((id) => PLAYER_SKILLS.some((skill) => skill.id === id))
      ? normalizeLoadout(parsed) : null;
  } catch { return null; }
}
window.addEventListener('keydown', (event) => {
  if (event.repeat || event.target instanceof HTMLInputElement || event.target instanceof HTMLSelectElement) return;
  if (paused) {
    if (event.key === 'Escape') resumeBattle();
    return;
  }
  if (event.code === 'Space') { event.preventDefault(); commitAndResolve(); }
  else if (event.key.toLowerCase() === 'f' && !nodes.mode.disabled) nodes.mode.click();
  else if (event.key.toLowerCase() === 'g' && !nodes.guard.disabled) nodes.guard.click();
  else if (event.key.toLowerCase() === 'r' && !nodes.melee.disabled) nodes.melee.click();
  else if (event.key.toLowerCase() === 't' && !nodes.weapon.disabled) nodes.weapon.click();
  else if (event.key.toLowerCase() === 'c') nodes.codex.click();
  else if (event.key === 'Escape') {
    nodes.codexModal.classList.add('hidden');
    nodes.loadout.classList.add('hidden');
  }
});
window.addEventListener('beforeunload', () => app?.close());

const savedLoadout = loadSavedLoadout();
loadout = savedLoadout ?? normalizeLoadout(DEFAULT_LOADOUT);
renderLoadout();
startSession();
if (!savedLoadout) nodes.loadout.classList.remove('hidden');
