/* ==========================================================================
   界面：HUD、技能栏、战报、装载弹窗、输入绑定
   ========================================================================== */

import { TILE, MAP_W, MAP_H, MAX_RESOURCE, SKILL_PICK_COUNT } from './config.js';
import { state, camera } from './state.js';
import {
  PLAYER_SKILLS, getSkillById, resolveSkills, normalizeLoadout, DEFAULT_LOADOUT, costLabel
} from './skills.js';
import { TERRAIN_META, getResourceRegen } from './terrain.js';
import { refreshAim } from './geometry.js';
import { worldToTile, screenToWorld, setZoom, panByScreen } from './camera.js';
import { getReachableFor } from './battle.js';
import { elemColor, estimateDamage, endPlayerTurn, previewTargets } from './combat.js';
import {
  meleeTargets, movePlayerTo, setMode, executeSkill, meleeAttack, guardPlayer
} from './actions.js';
import { CODEX, CODEX_CATEGORIES, MISSION, missionProgress } from './codex.js';
import { el, handlers } from './ui/shared.js';
import {
  setDefaultHint, flashHint, resetHint, clearHintFlash, updateAimHint, updateHoverHint
} from './ui/hints.js';
import {
  initPanels, confirmLoadout, openCodex, closeCodex, updateTileScan
} from './ui/panels.js';

let dragging = false;
let dragMoved = false;
let dragStart = null;
let suppressClick = false;

const ELEM_ICON = { charge: '⚡', heat: '🔥' };

export function initUI(h) {
  Object.assign(handlers, h);
  [
    'game', 'turn-num', 'phase-text', 'player-name', 'player-mode', 'player-hp-fill', 'player-hp-text',
    'player-charge-pips', 'player-heat-pips', 'player-stab', 'player-terrain', 'enemy-list',
    'log', 'log-count', 'hint', 'skillbar', 'end-turn-btn', 'melee-btn', 'mode-btn', 'guard-btn',
    'restart-btn', 'rebuild-btn', 'loadout-modal', 'loadout-grid', 'loadout-count',
    'loadout-confirm', 'victory-modal', 'victory-title', 'victory-desc', 'victory-stats', 'victory-restart', 'objective-text', 'legend',
    'codex-btn', 'codex-modal', 'codex-list', 'codex-close', 'mission-progress', 'tile-scan'
  ].forEach((id) => { el[id] = document.getElementById(id); });

  el['restart-btn'].addEventListener('click', () => handlers.restart && handlers.restart({ fit: true }));
  el['rebuild-btn'].addEventListener('click', () => {
    if (handlers.editLoadout) handlers.editLoadout();
    else if (handlers.rebuild) handlers.rebuild();
  });
  el['loadout-confirm'].addEventListener('click', confirmLoadout);
  el['victory-restart'].addEventListener('click', () => handlers.restart && handlers.restart({ fit: true }));
  el['end-turn-btn'].addEventListener('click', requestEndTurn);
  el['melee-btn'].addEventListener('click', doMelee);
  el['mode-btn'].addEventListener('click', toggleMode);
  el['guard-btn'].addEventListener('click', doGuard);
  el['codex-btn'].addEventListener('click', openCodex);
  el['codex-close'].addEventListener('click', closeCodex);

  initPanels();
  bindCanvas();
  bindKeys();
  resetUIState();
}
export function resetUIState() {
  resetHint();
  if (state.codexOpen) closeCodex();
}

/* ---------------- 图鉴 / 地砖扫描 ---------------- */

export function refreshUI() {
  if (!el.skillbar) return;
  const p = state.player;
  if (!p) return;

  el['turn-num'].textContent = state.turn;
  el['phase-text'].textContent = phaseLabel();
  renderPlayer(p);
  renderEnemies();
  renderSkillbar();
  renderLog();
  renderButtons();
  renderMission();
  updateTileScan();
  state.uiDirty = false;

  if (state.phase === 'AI_TURN' && flashingHint) {
    flashingHint = false;
    clearTimeout(hintTimer);
    el.hint.classList.remove('warn');
    setDefaultHint();
  }
}

function phaseLabel() {
  if (state.phase === 'MOVE_PHASE') return state.skipPlayerTurn ? '停机 · 跳过' : '你的回合';
  if (state.phase === 'SKILL_PHASE') return '瞄准中';
  if (state.phase === 'ENEMY_TURN') return '敌方行动';
  if (state.phase === 'GAME_OVER') return '任务结束';
  return '';
}

function renderMission() {
  const objective = (state.objectives ?? []).find((entry) => entry.kind === 'eliminate-faction');
  const prog = objective
    ? { killed: objective.progress, total: objective.requiredCount }
    : missionProgress(state.enemies || []);
  el['mission-progress'].textContent = `${prog.killed} / ${prog.total}`;
  if (el['objective-text']) {
    const title = objective?.title ?? '清空 B-7 货舱';
    el['objective-text'].textContent = `${title} · ${prog.killed} / ${prog.total}`;
  }
  el['mission-progress'].classList.toggle('done', prog.total > 0 && prog.killed === prog.total);
}

function renderPlayer(p) {
  const modeName = p.mode === 'mecha' ? '机甲' : '母舰';
  el['player-name'].textContent = p.name;
  el['player-mode'].textContent = modeName;
  el['player-hp-fill'].style.width = `${Math.max(0, (p.hp / p.maxHp) * 100)}%`;
  el['player-hp-fill'].classList.toggle('low', p.hp / p.maxHp < 0.35);
  el['player-hp-text'].textContent = `${Math.max(0, Math.round(p.hp))} / ${p.maxHp}`;
  renderPips(el['player-charge-pips'], 'charge', p.energy.charge);
  renderPips(el['player-heat-pips'], 'heat', p.energy.heat);

  el['player-stab'].textContent = `维稳 ${'●'.repeat(p.stab)}${'○'.repeat(p.maxStab - p.stab)}`;
  el['player-stab'].classList.toggle('bad', p.stab <= 1);

  const tile = state.map[p.r][p.c];
  const meta = TERRAIN_META[tile.type];
  if (p.mode === 'mecha') {
    el['player-terrain'].textContent = `${meta.name} · 机甲减伤 20%`;
  } else {
    const c = getResourceRegen(tile.type, 'charge');
    const h = getResourceRegen(tile.type, 'heat');
    el['player-terrain'].textContent = `${meta.name} · 每回合 ⚡+${c} 🔥${h >= 0 ? '+' : ''}${h}`;
  }
  if (p.energy.heat >= MAX_RESOURCE) {
    el['player-terrain'].textContent += ' · 过热 −6/回合';
  } else if (p.energy.heat === MAX_RESOURCE - 1) {
    el['player-terrain'].textContent += ' · 热量将满';
  }
  if (p.guarding) el['player-terrain'].textContent += ' · 戒备中';
}

function renderPips(container, kind, val) {
  let html = '';
  for (let i = 0; i < MAX_RESOURCE; i++) {
    html += `<span class="pip ${kind} ${i < val ? 'on' : ''}"></span>`;
  }
  container.innerHTML = html;
}

function renderEnemies() {
  el['enemy-list'].innerHTML = state.enemies.map((e) => {
    if (e.alive === false) {
      return `<div class="enemy-card dead">
        <div class="enemy-head"><span class="enemy-dot"></span><span>${e.name}</span><span class="enemy-status">已摧毁</span></div>
      </div>`;
    }
    const visible = state.visible[e.r] && state.visible[e.r][e.c];
    const known = visible || e.ghostTimer > 0;
    const canFire = visible && !!e.intent;
    const status = e.stunned ? '停机'
      : visible ? (e.intent ? `将开火 · ${e.intent.skill.name}` : (canFire ? '已锁定 · 可开火' : '已锁定 · 追踪中'))
      : (e.ghostTimer > 0 ? `信号丢失 · 残影 ${e.ghostTimer}` : '信号丢失');
    const hpPct = Math.max(0, (e.hp / e.maxHp) * 100);
    const hpText = known ? `${Math.max(0, Math.round(e.hp))} / ${e.maxHp}` : '?? / ??';
    const energyPips = known
      ? [0, 1].map((i) => `<span class="pip charge ${i < e.energy.charge ? 'on' : ''}"></span>`).join('') +
        [0, 1].map((i) => `<span class="pip heat ${i < e.energy.heat ? 'on' : ''}"></span>`).join('')
      : '<span class="pip charge"></span><span class="pip charge"></span><span class="pip heat"></span><span class="pip heat"></span>';
    const stabText = known ? `${'●'.repeat(e.stab)}${'○'.repeat(e.maxStab - e.stab)}` : '???';
    return `<div class="enemy-card ${e.alerted ? 'alert' : ''}">
      <div class="enemy-head"><span class="enemy-dot ${e.alerted ? 'alert' : ''}"></span><span>${e.name}</span><span class="enemy-status">${status}</span></div>
      <div class="bar-row">
        <div class="bar"><i class="bar-fill hp" style="width:${hpPct}%"></i></div>
        <span class="bar-num">${hpText}</span>
      </div>
      <div class="pips-row">
        <span class="pips-label">能力</span>
        <div class="pips">${energyPips}</div>
        <span class="enemy-stab" style="margin-left:auto">${stabText}</span>
      </div>
    </div>`;
  }).join('');
}

function renderSkillbar() {
  const p = state.player;
  const usable = (state.phase === 'MOVE_PHASE' || state.phase === 'SKILL_PHASE') && !state.hasActed;
  el.skillbar.innerHTML = p.loadout.map((skill, i) => {
    const color = elemColor(skill.element);
    const enough = skill.cost <= p.energy[skill.element];
    const selected = state.selectedSkill && state.selectedSkill.id === skill.id;
    const disabled = !enough || !usable;
    const blockReason = !usable ? '本回合已行动' : !enough ? `${ELEM_ICON[skill.element]} 不足` : '';
    return `<div class="skill-card ${selected ? 'selected' : ''} ${disabled ? 'disabled' : ''}" data-id="${skill.id}" style="--accent:${color}">
      <div class="skill-top">
        <span class="skill-name">${skill.name}</span>
        <span class="skill-el ${skill.element}">${ELEM_ICON[skill.element]}</span>
        <span class="skill-cost">${renderCostDots(skill, p)}</span>
      </div>
      <div class="skill-desc">${skill.desc}</div>
      <div class="skill-tags"><span class="tag">${skill.rangeTag}</span><span class="tag">${skill.areaTag}</span>${blockReason ? `<span class="tag low">${blockReason}</span>` : ''}</div>
      <span class="skill-key">${i + 1}</span>
    </div>`;
  }).join('');

  el.skillbar.querySelectorAll('.skill-card').forEach((card) => {
    card.addEventListener('click', () => {
      const skill = getSkillById(card.dataset.id);
      if (skill) toggleSkill(skill);
    });
  });
}

function renderCostDots(skill, p) {
  let html = '';
  for (let i = 0; i < Math.max(1, skill.cost); i++) {
    const on = i < p.energy[skill.element];
    html += `<span class="dot ${on ? skill.element : 'off'}"></span>`;
  }
  return html;
}

function renderLog() {
  el.log.innerHTML = state.log.map((entry) => `<p class="tone-${entry.tone}">${entry.text}</p>`).join('');
  el['log-count'].textContent = state.log.length;
  el.log.scrollTop = el.log.scrollHeight;
}

function renderButtons() {
  const p = state.player;
  const busy = state.phase === 'ENEMY_TURN' || state.phase === 'GAME_OVER' || state.hasActed;
  el['end-turn-btn'].disabled = busy;
  el['guard-btn'].disabled = busy || state.phase === 'ENEMY_TURN';
  el['melee-btn'].disabled = !(state.phase === 'MOVE_PHASE' && !state.hasActed && p.mode === 'mecha' && meleeTargets().length > 0);
  el['mode-btn'].disabled = state.phase !== 'MOVE_PHASE' || state.hasModeSwitched || state.hasActed;
  el['mode-btn'].textContent = p.mode === 'mecha' ? '切回母舰 F' : '切换机甲 F';
}

/* ---------------- 技能选择 ---------------- */

function updateApplicationSkillPreview() {
  if (!handlers.application?.previewSkill || state.phase !== 'SKILL_PHASE' || !state.selectedSkill) return;
  if (!state.hoverTile) {
    state.applicationSkillPreview = null;
    state.coveredTiles = new Map();
    state.aim = null;
    return;
  }
  const preview = handlers.application.previewSkill({
    skill: state.selectedSkill,
    targetCell: state.hoverTile,
  });
  if (!preview?.ok) {
    state.applicationSkillPreview = null;
    state.coveredTiles = new Map();
    state.aim = null;
    return;
  }
  state.applicationSkillPreview = preview.plan ?? null;
  state.coveredTiles = preview.coveredTiles ?? new Map();
  state.aim = preview.aim ?? state.aim;
}

function toggleSkill(skill) {
  if (state.phase === 'SKILL_PHASE' && state.selectedSkill && state.selectedSkill.id === skill.id) {
    cancelSkill();
    return;
  }
  if (state.phase !== 'MOVE_PHASE' && state.phase !== 'SKILL_PHASE') return;
  if (state.hasActed) { flashHint('本回合已经行动过了。', true); return; }
  if (skill.cost > state.player.energy[skill.element]) {
    flashHint(`${skill.element === 'charge' ? '电荷' : '热量'}不足：${skill.name}需要 ${skill.cost} 点。`, true);
    return;
  }
  state.phase = 'SKILL_PHASE';
  state.selectedSkill = skill;
  state.reachable = [];
  refreshAim();
  updateApplicationSkillPreview();
  setDefaultHint();
  state.uiDirty = true;
}

export function selectSkillById(id) {
  const skill = state.player && state.player.loadout.find((s) => s.id === id);
  if (skill) toggleSkill(skill);
}

function cancelSkill() {
  state.selectedSkill = null;
  state.aim = null;
  state.coveredTiles = new Map();
  state.applicationSkillPreview = null;
  if (state.phase === 'SKILL_PHASE') {
    state.phase = 'MOVE_PHASE';
    state.reachable = getReachableFor(state.player);
  }
  setDefaultHint();
  state.uiDirty = true;
}

async function castSelected() {
  const skill = state.selectedSkill;
  const p = state.player;
  if (!skill) return;
  if (skill.cost > p.energy[skill.element]) {
    flashHint(`${skill.element === 'charge' ? '电荷' : '热量'}不足。`, true);
    return;
  }
  refreshAim();
  updateApplicationSkillPreview();
  if (!state.aim) {
    flashHint('没有可用的瞄准点：把鼠标移到目标区域。', true);
    return;
  }
  let result;
  try {
    result = handlers.application?.releaseSkill
      ? await handlers.application.releaseSkill({ skill, aim: state.aim, targetCell: state.hoverTile })
      : executeSkill(p, skill, state.aim);
  } catch (error) {
    flashHint(error?.message ?? '技能提交失败。', true);
    return;
  }
  if (!result.ok) {
    flashHint(result.reason, true);
    return;
  }
  state.selectedSkill = null;
  state.aim = null;
  state.coveredTiles = new Map();
  state.applicationSkillPreview = null;
  state.reachable = [];
  flashHint(`${skill.name} 已施放${result.hits ? '' : '（未命中）'}。`);
  state.uiDirty = true;
}

/* ---------------- 动作 ---------------- */

async function requestEndTurn() {
  if (state.phase !== 'MOVE_PHASE' && state.phase !== 'SKILL_PHASE') return;
  const idle = !state.hasActed && !state.hasMoved;
  if (state.phase === 'SKILL_PHASE') {
    state.selectedSkill = null;
    state.aim = null;
    state.coveredTiles = new Map();
  }
  if (handlers.application?.endTurn) {
    let result;
    try {
      result = await handlers.application.endTurn({ idle });
    } catch (error) {
      flashHint(error?.message ?? '无法结束当前回合。', true);
      return;
    }
    if (!result?.ok) {
      flashHint(result?.reason ?? '无法结束当前回合。', true);
      return;
    }
    flashHint(result.message ?? (idle ? '回合结束：本回合行动未使用，敌方开始行动。' : '回合结束，敌方开始行动。'));
    state.uiDirty = true;
    return;
  }
  endPlayerTurn();
  flashHint(idle ? '回合结束：本回合行动未使用，敌方开始行动。' : '回合结束，敌方开始行动。');
  state.uiDirty = true;
}

async function doMelee() {
  let result;
  try {
    result = handlers.application?.melee
      ? await handlers.application.melee()
      : meleeAttack();
  } catch (error) {
    flashHint(error?.message ?? '近战提交失败。', true);
    return;
  }
  if (!result.ok) {
    flashHint(result.reason, true);
    return;
  }
  flashHint(`激光刀命中：${result.target.name} −${result.damage}。`);
  state.uiDirty = true;
}

async function doGuard() {
  let result;
  try {
    result = handlers.application?.guard
      ? await handlers.application.guard()
      : guardPlayer();
  } catch (error) {
    flashHint(error?.message ?? '戒备提交失败。', true);
    return;
  }
  if (!result.ok) {
    flashHint(result.reason, true);
    return;
  }
  flashHint('戒备：维稳 +1，本回合受伤 −30%，敌方开始行动。');
  state.uiDirty = true;
}

function toggleMode() {
  const mode = state.player.mode === 'mecha' ? 'ship' : 'mecha';
  if (handlers.application?.transform) {
    const result = handlers.application.transform({ mode });
    if (!result?.ok) {
      flashHint(result?.reason ?? '当前无法切换形态。', true);
      return;
    }
    flashHint(mode === 'mecha' ? '已切换为机甲：移动 3、受伤 −20%，可近战。' : '已切回母舰：移动 4、远程火力。');
    state.uiDirty = true;
    return;
  }
  if (!setMode(mode)) {
    flashHint('当前无法切换形态。', true);
    return;
  }
  flashHint(mode === 'mecha' ? '已切换为机甲：移动 3、受伤 −20%，可近战。' : '已切回母舰：移动 4、远程火力。');
  state.uiDirty = true;
}

/* ---------------- 画布输入 ---------------- */

function bindCanvas() {
  const canvas = el.game;

  canvas.addEventListener('pointerdown', (e) => {
    if (e.button === 2 || e.button === 1) {
      dragging = true;
      dragMoved = false;
      dragStart = { x: e.clientX, y: e.clientY };
      canvas.setPointerCapture(e.pointerId);
    }
  });

  canvas.addEventListener('pointermove', (e) => {
    const rect = canvas.getBoundingClientRect();
    const sx = e.clientX - rect.left;
    const sy = e.clientY - rect.top;
    const world = screenToWorld(sx, sy);
    state.mouseWorld = world;
    state.hoverTile = worldToTile(world.x, world.y);
    updateTileScan();
    if (state.phase === 'SKILL_PHASE') {
      refreshAim();
      updateApplicationSkillPreview();
      updateAimHint();
    } else {
      updateHoverHint();
    }

    if (dragging && dragStart) {
      const dx = e.clientX - dragStart.x;
      if (Math.abs(dx) + Math.abs(e.clientY - dragStart.y) > 3) dragMoved = true;
      if (dragMoved) {
        panByScreen(-dx, 0);
        dragStart = { x: e.clientX, y: e.clientY };
        suppressClick = true;
      }
    }
  });

  canvas.addEventListener('pointerup', (e) => {
    if (e.button === 2 || e.button === 1) {
      dragging = false;
      dragStart = null;
      setDefaultHint();
      return;
    }
    if (suppressClick) { suppressClick = false; return; }
    const rect = canvas.getBoundingClientRect();
    handleWorldClick(screenToWorld(e.clientX - rect.left, e.clientY - rect.top));
  });

  canvas.addEventListener('contextmenu', (e) => e.preventDefault());

  canvas.addEventListener('wheel', (e) => {
    e.preventDefault();
    const rect = canvas.getBoundingClientRect();
    const anchor = { x: e.clientX - rect.left, y: e.clientY - rect.top };
    const factor = e.deltaY > 0 ? 1 / 1.12 : 1.12;
    setZoom(camera.zoom * factor, anchor);
  }, { passive: false });
}

function handleWorldClick(world) {
  if (state.loadoutOpen || state.codexOpen || state.phase === 'GAME_OVER' || state.phase === 'ENEMY_TURN') return;

  if (state.phase === 'SKILL_PHASE') {
    state.mouseWorld = world;
    state.hoverTile = worldToTile(world.x, world.y);
    updateApplicationSkillPreview();
    void castSelected();
    return;
  }

  const tile = worldToTile(world.x, world.y);
  if (!tile) return;
  if (state.hasActed || state.hasMoved) return;
  if (handlers.application?.move) {
    const result = handlers.application.move({ r: tile.r, c: tile.c, world });
    if (!result?.ok) {
      flashHint(result?.reason ?? '该位置不可达。', true);
      return;
    }
    flashHint(result.message ?? '移动计划已提交，结束回合后统一结算。');
    state.uiDirty = true;
    return;
  }
  const result = movePlayerTo(tile.r, tile.c);
  if (!result.ok) {
    if (result.reason) flashHint(result.reason, true);
    return;
  }
  flashHint(`移动到「${TERRAIN_META[state.map[tile.r][tile.c].type].name}」。`);
  state.uiDirty = true;
}

/* ---------------- 键盘 ---------------- */

function bindKeys() {
  window.addEventListener('keydown', (e) => {
    if (state.loadoutOpen) return;
    if (state.codexOpen) {
      if (e.key === 'Escape' || e.key === 'c' || e.key === 'C') {
        e.preventDefault();
        closeCodex();
      }
      return;
    }
    const tag = (e.target && e.target.tagName) || '';
    if (tag === 'INPUT' || tag === 'TEXTAREA') return;

    if (e.key === 'Escape') { cancelSkill(); return; }
    if (e.key === ' ' || e.key === 'Spacebar') { e.preventDefault(); requestEndTurn(); return; }
    if (e.key === 'c' || e.key === 'C') { e.preventDefault(); openCodex(); return; }
    if (e.key === 'f' || e.key === 'F') { toggleMode(); return; }
    if (e.key === 'g' || e.key === 'G') { doGuard(); return; }
    if (e.key === 'r' || e.key === 'R') { doMelee(); return; }
    const n = Number(e.key);
    if (n >= 1 && n <= 4 && state.player) {
      const skill = state.player.loadout[n - 1];
      if (skill) toggleSkill(skill);
    }
  });
}