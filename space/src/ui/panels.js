// 图鉴 / 装载 / 图例 / 地砖扫描：只负责弹窗与静态面板
import { SKILL_PICK_COUNT } from '../config.js';
import { state } from '../state.js';
import { TERRAIN_META, getResourceRegen } from '../terrain.js';
import { PLAYER_SKILLS, DEFAULT_LOADOUT, getSkillById, normalizeLoadout, costLabel } from '../skills.js';
import { elemColor } from '../combat.js';
import { CODEX, CODEX_CATEGORIES, MISSION } from '../codex.js';
import { el, handlers } from './shared.js';
import { flashHint } from './hints.js';

const SAVE_KEY = 'spacetactics.loadout.v1';
const ELEM_ICON = { charge: '⚡', heat: '🔥' };
let picks = [];

function buildLegend() {
  const rows = [
    ['格栅', 'grate', '⚡ +2'],
    ['冷却液', 'coolant', '⚡ +1 / 🔥 −1'],
    ['甲板', 'deck', '⚡ +1 / 🔥 +1'],
    ['熔痕', 'scorched', '🔥 +2'],
    ['货箱', 'crate', '阻挡移动与视线'],
    ['舱壁', 'wall', '阻挡移动与视线']
  ];
  el.legend.innerHTML = rows.map(([name, key, regen]) => {
    const meta = TERRAIN_META[key];
    return `<li><span class="swatch" style="background:${meta.fill};border-color:${meta.line}"></span><b>${name}</b><span class="regen">${regen}</span></li>`;
  }).join('') +
    '<li><span class="swatch intent"></span><b>红格</b><span class="regen">敌机已锁定的火力</span></li>';
}

function buildCodex() {
  el['codex-list'].innerHTML = CODEX_CATEGORIES.map((cat) => {
    const entries = CODEX.filter((e) => e.category === cat);
    if (!entries.length) return '';
    return `<div class="codex-group">${cat}</div>` + entries.map((e) => `
      <article class="codex-entry" data-id="${e.id}">
        <div class="codex-name">${e.name}</div>
        <div class="codex-tag">${e.tagline}</div>
        <p class="codex-body">${e.body}</p>
        <p class="codex-body"><b>为什么：</b>${e.why}</p>
        ${e.where ? `<p class="codex-body"><b>为什么在这里：</b>${e.where}</p>` : ''}
        <p class="codex-body"><b>战术：</b>${e.tactic}</p>
        <div class="codex-tell">识别：${e.tell}</div>
      </article>`).join('');
  }).join('');
}

export function openCodex() {
  if (!state.player) return;
  el['codex-modal'].classList.remove('hidden');
  state.codexOpen = true;
}

export function closeCodex() {
  el['codex-modal'].classList.add('hidden');
  state.codexOpen = false;
}

export function updateTileScan() {
  if (!el['tile-scan']) return;
  const t = state.hoverTile;
  if (!t || !state.map || !state.map[t.r] || !state.map[t.r][t.c]) {
    el['tile-scan'].textContent = '地砖扫描：把鼠标移到地砖上';
    return;
  }
  const visible = state.visible?.[t.r]?.[t.c] === true;
  const explored = state.explored?.[t.r]?.[t.c] === true;
  if (!visible && !explored) {
    el['tile-scan'].textContent = '地砖扫描：未知区域';
    return;
  }
  const type = state.map[t.r][t.c].type;
  const meta = TERRAIN_META[type];
  if (!meta) {
    el['tile-scan'].textContent = '地砖扫描：未知地形';
    return;
  }
  const c = getResourceRegen(type, 'charge');
  const h = getResourceRegen(type, 'heat');
  el['tile-scan'].innerHTML = `<b>${meta.name}</b> · ⚡${c >= 0 ? '+' : ''}${c} / 🔥${h >= 0 ? '+' : ''}${h}<br><em>${meta.desc}</em>`;
}

export function getSavedLoadout() {
  try {
    const raw = localStorage.getItem(SAVE_KEY);
    if (!raw) return null;
    const ids = JSON.parse(raw);
    if (!Array.isArray(ids) || ids.length !== SKILL_PICK_COUNT) return null;
    const valid = ids.every((id) => !!getSkillById(id));
    return valid ? normalizeLoadout(ids) : null;
  } catch (err) {
    return null;
  }
}

export function saveLoadout(ids) {
  try { localStorage.setItem(SAVE_KEY, JSON.stringify(ids)); } catch (err) { /* 忽略 */ }
}

/* ---------------- 装载弹窗 ---------------- */

export function openLoadout() {
  picks = normalizeLoadout(state.playerSkillIds.length ? state.playerSkillIds : DEFAULT_LOADOUT);
  renderLoadout();
  const brief = el['loadout-modal'].querySelector('.briefing');
  if (brief) {
    brief.innerHTML = `<p class="briefing-title">任务简报 · ${MISSION.title}</p>
      <p>${MISSION.lines[0]}</p>
      <p class="briefing-meta">${MISSION.lines[1]}</p>
      <p class="briefing-meta">${MISSION.lines[2]}</p>`;
  }
  el['loadout-modal'].classList.remove('hidden');
  state.loadoutOpen = true;
}

function closeLoadout() {
  el['loadout-modal'].classList.add('hidden');
  state.loadoutOpen = false;
}

function renderLoadout() {
  el['loadout-count'].textContent = `${picks.length} / ${SKILL_PICK_COUNT}`;
  el['loadout-grid'].innerHTML = PLAYER_SKILLS.map((skill) => {
    const picked = picks.includes(skill.id);
    const accent = elemColor(skill.element);
    return `<div class="loadout-card ${picked ? 'picked' : ''}" data-id="${skill.id}" style="--accent:${accent}">
      ${picked ? '<span class="pick-badge">已装</span>' : ''}
      <div class="loadout-name">${skill.name}</div>
      <div class="loadout-line">${ELEM_ICON[skill.element]} ${costLabel(skill)} · ${skill.rangeTag} · ${skill.areaTag}</div>
      <div class="loadout-desc">${skill.desc}</div>
    </div>`;
  }).join('');

  el['loadout-grid'].querySelectorAll('.loadout-card').forEach((card) => {
    card.addEventListener('click', () => togglePick(card.dataset.id));
  });
}

function togglePick(id) {
  const i = picks.indexOf(id);
  if (i >= 0) picks.splice(i, 1);
  else if (picks.length >= SKILL_PICK_COUNT) {
    flashHint(`最多带 ${SKILL_PICK_COUNT} 个战技，先取消一个。`, true);
    return;
  } else picks.push(id);
  renderLoadout();
}

export function confirmLoadout() {
  if (picks.length !== SKILL_PICK_COUNT) {
    flashHint(`还要再选 ${SKILL_PICK_COUNT - picks.length} 个战技。`, true);
    return;
  }
  state.playerSkillIds = picks.slice();
  saveLoadout(state.playerSkillIds);
  closeLoadout();
  if (handlers.rebuild) handlers.rebuild();
}

/* ---------------- 刷新的入口 ---------------- */

export function initPanels() {
  buildLegend();
  buildCodex();
}

export function setPanelPicks(ids) { picks = ids; }
export function getPicks() { return picks; }
