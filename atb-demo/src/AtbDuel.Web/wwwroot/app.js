"use strict";

const SIDE_VALUES = ["Player0", "Player1"];
const PHASE_LABELS = { Setup: "准备", Reveal: "翻开", Battle: "战斗", GameOver: "结束" };
const TARGET_MODE_LABELS = { Single: "单体", Group: "群体", Random: "随机" };
const EFFECT_LABELS = { Damage: "伤害", Heal: "治疗" };
const TARGET_SIDE_LABELS = { Enemy: "敌方", Ally: "己方" };
const OPERATION_LABELS = { Swap: "换位", Switch: "换武器", Attack: "攻击", Skill: "技能" };
const SKIP_REASON_LABELS = {
  TargetUnavailable: "目标已不可用",
  TargetNotAdjacent: "目标不再相邻",
  NoReserveWeapon: "没有后备武器",
  NoCurrentWeapon: "没有当前武器",
  SkillUnavailable: "类别技能不可用",
  NoValidTarget: "没有合法目标",
  TargetInvalid: "目标无效",
};
const RANDOM_PURPOSE_LABELS = {
  ReadyTieBreak: "满格并列选择",
  RandomAttackTarget: "随机攻击目标",
  RandomSkillTarget: "随机技能目标",
};
const EVENT_KIND_LABELS = {
  setupLocked: "准备锁定",
  matchRevealed: "阵容翻开",
  battleStarted: "战斗开始",
  roundStarted: "回合开始",
  tickAdvanced: "Tick 推进",
  randomResolved: "随机裁决",
  readySelected: "满格选择",
  actionCommitted: "行动指派",
  operationSkipped: "步骤跳过",
  weaponSwitched: "换武器",
  positionSwapped: "换位",
  damageApplied: "伤害",
  healApplied: "治疗",
  unitDied: "阵亡",
  skillCast: "技能释放",
  weaponConsumed: "武器消耗",
  actionEnded: "行动结束",
  roundEnded: "回合结束",
  unitRemoved: "移除单位",
  unitAdvanced: "前移压缩",
  gameEnded: "对局结束",
};

const state = {
  meta: null,
  catalog: null,
  currentSeed: null,
  viewer: 0,
  snapshot: null,
  events: [],
  lastSequence: 0,
  unitNames: new Map(),
  setupSide: 0,
  setupDrafts: { 0: createSetupDraft(), 1: createSetupDraft() },
  handover: { open: false, onConfirm: null },
  toastTimer: null,
  battle: {
    pendingId: null,
    pendingOwner: null,
    pendingToken: 0,
    draft: null,
    prepOptions: null,
    basePreview: null,
    baseError: null,
    preview: null,
    previewLoading: false,
    previewToken: 0,
    history: [],
    submitting: false,
    ticking: false,
    autoTick: true,
    tickSpeed: 520,
    timer: null,
  },
};

function $(id) {
  return document.getElementById(id);
}

function esc(value) {
  return String(value ?? "").replace(/[&<>"']/g, (ch) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
  }[ch]));
}

function sideIndex(side) {
  return side === "Player1" ? 1 : 0;
}

function sideName(value) {
  const index = typeof value === "number" ? value : sideIndex(value);
  return index === 0 ? "玩家一" : "玩家二";
}

function errorText(error) {
  if (!error) return "未知错误";
  const head = [error.code, error.path].filter(Boolean).join(" @ ");
  if (head) return `${head}：${error.detail || ""}`.trim();
  return error.detail || "未知错误";
}

async function api(path, options = {}) {
  const headers = { ...(options.headers || {}) };
  if (typeof options.body === "string" && !headers["Content-Type"]) {
    headers["Content-Type"] = "application/json";
  }
  const response = await fetch(path, { ...options, headers });
  const text = await response.text();
  let data = null;
  if (text) {
    try {
      data = JSON.parse(text);
    } catch {
      data = text;
    }
  }
  if (!response.ok) {
    let message;
    if (Array.isArray(data?.errors) && data.errors.length) message = data.errors.map(errorText).join("；");
    else if (data?.error) message = data.error;
    else if (data?.detail) message = data.detail;
    else if (typeof data === "string" && data.trim()) message = data.trim();
    else message = `HTTP ${response.status}`;
    throw new Error(message);
  }
  return data;
}

function toast(message, isError = false) {
  const el = $("toast");
  if (!el) return;
  el.textContent = message;
  el.className = "toast" + (isError ? " error" : "");
  el.hidden = false;
  clearTimeout(state.toastTimer);
  state.toastTimer = setTimeout(() => { el.hidden = true; }, isError ? 5600 : 3000);
}

function createSetupDraft() {
  return { selected: [] };
}

function buildCatalog(pack) {
  return {
    pack,
    categories: new Map((pack.categories || []).map((item) => [item.id, item])),
    characters: new Map((pack.characters || []).map((item) => [item.id, item])),
    weapons: new Map((pack.weapons || []).map((item) => [item.id, item])),
    skillsById: new Map((pack.skills || []).map((item) => [item.id, item])),
    skillsByCategory: new Map((pack.skills || []).map((item) => [item.category, item])),
  };
}

function charDef(id) {
  return state.catalog?.characters.get(id) || null;
}

function charName(id) {
  return charDef(id)?.name || id || "—";
}

function categoryName(id) {
  return state.catalog?.categories.get(id)?.name || id;
}

function weaponName(defId) {
  if (!defId) return "徒手";
  return state.catalog?.weapons.get(defId)?.name || defId;
}

function skillName(skillId) {
  return state.catalog?.skillsById.get(skillId)?.name || skillId;
}

function targetModeLabel(mode) { return TARGET_MODE_LABELS[mode] || mode; }
function effectLabel(effect) { return EFFECT_LABELS[effect] || effect; }
function targetSideLabel(side) { return TARGET_SIDE_LABELS[side] || side; }
function operationLabel(op) { return OPERATION_LABELS[op] || op; }
function skipReasonLabel(reason) { return SKIP_REASON_LABELS[reason] || reason; }
function randomPurposeLabel(purpose) { return RANDOM_PURPOSE_LABELS[purpose] || purpose; }
function winnerLabel(winner) {
  if (winner === "Player0") return "玩家一获胜";
  if (winner === "Player1") return "玩家二获胜";
  if (winner === "Draw") return "平局";
  return "尚未分出胜负";
}
function signed(value) { return Number(value) > 0 ? `+${value}` : `${value}`; }

function trackUnitNames(snapshot) {
  if (!snapshot) return;
  for (const unit of snapshot.units || []) {
    state.unitNames.set(unit.id, { characterId: unit.characterId, owner: sideIndex(unit.owner) });
  }
}

function unitLabel(unitId) {
  if (!unitId) return "—";
  const meta = state.unitNames.get(unitId);
  if (!meta) return unitId;
  return `${charName(meta.characterId)}（${sideName(meta.owner)}）`;
}

function describePlan(plan) {
  if (!plan) return "—";
  const order = plan.order === "CombatFirst" ? "先交战后整备" : "先整备后交战";
  const prep = plan.prep || { kind: "None" };
  const combat = plan.combat || { kind: "None" };
  let prepText = "无整备";
  if (prep.kind === "Swap") prepText = `换位→${unitLabel(prep.targetUnitId)}`;
  else if (prep.kind === "Switch") prepText = "换武器";
  let combatText = "无交战";
  if (combat.kind === "Attack") combatText = combat.targetUnitId ? `攻击→${unitLabel(combat.targetUnitId)}` : "攻击";
  else if (combat.kind === "Skill") combatText = combat.targetUnitId ? `技能→${unitLabel(combat.targetUnitId)}` : "技能";
  return `${order}：${prepText}；${combatText}`;
}

function formatEvent(evt) {
  if (!evt) return "";
  switch (evt.kind) {
    case "setupLocked":
      return `${sideName(evt.side)} 已暗置锁定准备配置。`;
    case "matchRevealed":
      return "双方阵容翻开：上场角色、站位与当前武器公开，后备武器继续暗置。";
    case "battleStarted":
      return "翻开确认完成，进入战斗阶段。";
    case "roundStarted":
      return `第 ${evt.round} 回合开始；行动条上限锁定：${(evt.tickCaps || []).map((cap) => `${unitLabel(cap.unitId)}=${cap.tickCap}`).join("，")}。`;
    case "tickAdvanced":
      return `Tick ${evt.tickNumber}（第 ${evt.round} 回合）：${(evt.progress || []).map((item) => `${unitLabel(item.unitId)} ${item.progress}`).join("，")}。`;
    case "randomResolved":
      return `随机裁决（${randomPurposeLabel(evt.purpose)}）：${evt.candidateCount} 选 ${evt.pickedIndex + 1}${evt.pickedUnitId ? ` → ${unitLabel(evt.pickedUnitId)}` : ""}。`;
    case "readySelected":
      return `${unitLabel(evt.unitId)} 达到满格，获得行动${evt.randomTieBreak ? "（满格并列随机选择）" : ""}；满格候选：${(evt.readyUnitIds || []).map(unitLabel).join("、")}。`;
    case "actionCommitted":
      return `${unitLabel(evt.unitId)} 提交行动 —— ${describePlan(evt.plan)}。`;
    case "operationSkipped":
      return `${unitLabel(evt.unitId)} 的「${operationLabel(evt.operation)}」跳过（${skipReasonLabel(evt.reason)}），不生效且不付代价。`;
    case "weaponSwitched":
      return `${unitLabel(evt.unitId)} 换武器：${weaponName(evt.newCurrentDefId)} 成为当前武器并公开${evt.newReserveWeaponId ? "；原当前武器转为后备（已公开）" : ""}。`;
    case "positionSwapped":
      return `${unitLabel(evt.unitId)} 与 ${unitLabel(evt.otherUnitId)} 换位：格位 ${evt.unitNewCell + 1} ↔ ${evt.otherNewCell + 1}。`;
    case "damageApplied":
      return `${unitLabel(evt.sourceUnitId)} 对 ${unitLabel(evt.targetUnitId)} 造成 ${evt.requestedAmount} 点伤害（HP ${evt.hpBefore} → ${evt.hpAfter}）${evt.weaponDefId ? ` · ${weaponName(evt.weaponDefId)}` : ""}${evt.causedDeath ? " · 击倒" : ""}。`;
    case "healApplied":
      return `${unitLabel(evt.sourceUnitId)} 为 ${unitLabel(evt.targetUnitId)} 恢复 ${evt.requestedAmount} 点生命（HP ${evt.hpBefore} → ${evt.hpAfter}）· ${skillName(evt.skillId)}。`;
    case "unitDied":
      return `${unitLabel(evt.unitId)} 阵亡，格位保留至回合末。`;
    case "skillCast":
      return `${unitLabel(evt.actorUnitId)} 施展「${skillName(evt.skillId)}」（载体：${weaponName(evt.weaponDefId)}）。`;
    case "weaponConsumed":
      return `${unitLabel(evt.unitId)} 消耗 ${weaponName(evt.consumedDefId)}${evt.promotedDefId ? `；后备 ${weaponName(evt.promotedDefId)} 转为当前并公开` : "；此后无当前武器（徒手）"}。`;
    case "actionEnded":
      return `${unitLabel(evt.unitId)} 行动结束。`;
    case "roundEnded":
      return `第 ${evt.round} 回合结束：移除阵亡单位并向敌方前移压缩。`;
    case "unitRemoved":
      return `${unitLabel(evt.unitId)} 从格位 ${evt.cell + 1} 移除。`;
    case "unitAdvanced":
      return `${unitLabel(evt.unitId)} 前移：格位 ${evt.fromCell + 1} → ${evt.toCell + 1}。`;
    case "gameEnded":
      return `对局结束：${winnerLabel(evt.winner)}。`;
    default:
      return EVENT_KIND_LABELS[evt.kind] || evt.kind || "事件";
  }
}

/* ---------- Header / navigation ---------- */

function renderHeader() {
  const snapshot = state.snapshot;
  const meta = state.meta;
  $("apiVersionPill").textContent = meta ? `API ${meta.apiVersion}` : "API —";
  if (meta) $("apiVersionPill").title = `内容 ${meta.contentVersion} · ${meta.contentHash}`;
  $("phasePill").textContent = snapshot ? `阶段 ${PHASE_LABELS[snapshot.phase] || snapshot.phase}` : "阶段 —";
  $("phasePill").className = "pill" + (snapshot?.phase === "GameOver" ? " danger" : snapshot?.phase === "Battle" ? " accent" : "");
  $("roundPill").textContent = snapshot ? `回合 ${snapshot.round}` : "回合 —";
  $("tickPill").textContent = snapshot ? `Tick ${snapshot.tickCount}` : "Tick —";
  $("revisionPill").textContent = snapshot ? `Rev ${snapshot.revision}` : "Rev —";
  $("viewerPill").textContent = `视角 ${sideName(state.viewer)}`;
}

function renderAll() {
  const snapshot = state.snapshot;
  renderHeader();
  if (!snapshot) return;

  const phase = snapshot.phase;
  $("setupPanel").hidden = phase !== "Setup";
  $("revealPanel").hidden = phase !== "Reveal";
  $("battlePanel").hidden = !(phase === "Battle" || phase === "GameOver");
  $("resultPanel").hidden = phase !== "GameOver";

  if (phase === "Setup") renderSetup();
  else if (phase === "Reveal") renderReveal();
  if (phase === "Battle" || phase === "GameOver") renderBattle();
  if (phase === "GameOver") renderResult();
  renderSideSummary();
  updateBattleControls();
  scheduleAutoTick();
}

/* ---------- Setup ---------- */

function nextFreeCell(side, draft) {
  const cells = state.catalog.pack.ruleset.cellsPerSide;
  const base = side === 0 ? 0 : cells;
  const used = new Set(draft.selected.map((unit) => Number(unit.cell)));
  for (let i = 0; i < cells; i++) {
    const value = base + i;
    if (!used.has(value)) return value;
  }
  return base;
}

function cellOptions(side, selectedCell) {
  const cells = state.catalog.pack.ruleset.cellsPerSide;
  const base = side === 0 ? 0 : cells;
  return Array.from({ length: cells }, (_, index) => {
    const value = base + index;
    return `<option value="${value}" ${Number(selectedCell) === value ? "selected" : ""}>格位 ${value + 1}</option>`;
  }).join("");
}

function weaponOptionLabel(weapon) {
  return `${weapon.name} · ${targetModeLabel(weapon.targetMode)} 射程${weapon.range} · ${weapon.hitCount}×${weapon.damagePerHit} · 速度${signed(weapon.tickModifier)}`;
}

function weaponOptions(selectedId, allowedCategories) {
  const pack = state.catalog.pack;
  const groups = (pack.categories || [])
    .filter((category) => allowedCategories.includes(category.id))
    .map((category) => {
      const options = (pack.weapons || [])
        .filter((weapon) => weapon.category === category.id)
        .map((weapon) => `<option value="${esc(weapon.id)}" ${weapon.id === selectedId ? "selected" : ""}>${esc(weaponOptionLabel(weapon))}</option>`)
        .join("");
      return options ? `<optgroup label="${esc(category.name)}">${options}</optgroup>` : "";
    })
    .join("");
  return `<option value="">— 选择武器 —</option>${groups}`;
}

function setupWeaponHint(unit) {
  const lines = [];
  const current = state.catalog.weapons.get(unit.currentWeaponDefId);
  if (current) {
    const skill = state.catalog.skillsByCategory.get(current.category);
    const skillText = skill
      ? `；类别技能「${skill.name}」：${effectLabel(skill.effect)}·${targetSideLabel(skill.targetSide)}·${targetModeLabel(skill.targetMode)}·数值 ${skill.value}${skill.targetMode === "Random" ? `·最多 ${skill.maxTargets} 名` : ""}${skill.allowSelf ? "·可含自身" : ""}`
      : "；该类别无技能";
    lines.push(`当前武器：${weaponOptionLabel(current)}${skillText}`);
  }
  const reserve = state.catalog.weapons.get(unit.reserveWeaponDefId);
  if (reserve) lines.push(`后备武器：${weaponOptionLabel(reserve)}`);
  return lines.length ? lines.join(" ｜ ") : "尚未选择武器。";
}

function setupProblems(side) {
  const draft = state.setupDrafts[side];
  const problems = [];
  if (draft.selected.length < 3) {
    problems.push(`还需选择 ${3 - draft.selected.length} 名上场角色`);
    return problems;
  }
  const weapons = draft.selected.flatMap((unit) => [unit.currentWeaponDefId, unit.reserveWeaponDefId]);
  if (weapons.some((id) => !id)) {
    problems.push("请为每名上场角色选择当前武器与后备武器");
  } else {
    if (new Set(weapons).size !== weapons.length) problems.push("同一方 6 把武器卡牌必须互不重复");
    for (const unit of draft.selected) {
      if (unit.currentWeaponDefId === unit.reserveWeaponDefId) {
        problems.push("当前武器与后备武器不能是同一张卡牌");
      }
    }
  }
  const cells = draft.selected.map((unit) => Number(unit.cell));
  if (new Set(cells).size !== cells.length) problems.push("3 名角色不能占用同一格位");
  return [...new Set(problems)];
}

function renderSetup() {
  const snapshot = state.snapshot;
  if (!snapshot || !state.catalog) return;
  const side = state.setupSide;
  const player = snapshot.players.find((item) => sideIndex(item.side) === side);
  const hand = player ? player.hand : [];
  const draft = state.setupDrafts[side];

  $("setupStepPill").textContent = side === 0 ? "步骤 1 / 3 · 玩家一暗置" : "步骤 2 / 3 · 玩家二暗置";
  $("setupHint").textContent = side === 0
    ? "双方手牌均公开。请为玩家一从 6 张角色牌中选出 3 名上场角色，配置互不重复的当前/后备武器并分配格位；提交后暗置锁定。"
    : "玩家一已暗置锁定。请将设备交给玩家二：从玩家二的 6 张手牌中选出 3 名上场角色，配置武器并分配格位；提交后双方阵容同时翻开。";

  const cards = hand.map((charId) => {
    const character = charDef(charId);
    const selectedIndex = draft.selected.findIndex((unit) => unit.charId === charId);
    const selected = selectedIndex >= 0;
    const disabled = !selected && draft.selected.length >= 3;
    const categories = (character?.allowedCategories || []).map(categoryName).join(" / ");
    return `<button type="button" class="char-card ${selected ? "selected" : ""}" data-setup-char="${esc(charId)}" ${disabled ? "disabled" : ""}>
      <span class="char-name"><span class="pick-indicator">${selected ? selectedIndex + 1 : ""}</span>${esc(character?.name || charId)}</span>
      <span class="char-persona">${esc(character?.persona || "")}</span>
      <span class="char-stats">HP ${character?.maxHp ?? "—"} · 行动条基准 ${character?.baseTick ?? "—"}</span>
      <span class="char-cats">可用类别：${esc(categories)}</span>
    </button>`;
  }).join("");

  const configs = draft.selected.map((unit) => {
    const character = charDef(unit.charId);
    const allowed = character?.allowedCategories || [];
    return `<article class="unit-config">
      <div class="unit-config-head">
        <div>
          <b>${esc(character?.name || unit.charId)}</b>
          <small>${esc(character?.persona || "")} · 可用类别 ${esc(allowed.map(categoryName).join(" / "))}</small>
        </div>
        <button type="button" class="btn tiny" data-setup-remove="${esc(unit.charId)}">移除</button>
      </div>
      <div class="unit-config-grid">
        <label>当前武器
          <select data-setup-field="currentWeaponDefId" data-char="${esc(unit.charId)}">${weaponOptions(unit.currentWeaponDefId, allowed)}</select>
        </label>
        <label>后备武器
          <select data-setup-field="reserveWeaponDefId" data-char="${esc(unit.charId)}">${weaponOptions(unit.reserveWeaponDefId, allowed)}</select>
        </label>
        <label>站位格位
          <select data-setup-field="cell" data-char="${esc(unit.charId)}">${cellOptions(side, unit.cell)}</select>
        </label>
      </div>
      <div class="weapon-hint">${esc(setupWeaponHint(unit))}</div>
    </article>`;
  }).join("");

  const problems = setupProblems(side);
  const ready = problems.length === 0;
  $("setupContent").innerHTML = `<div class="setup-stage">
    <div class="hand-area">
      <div class="hand-head"><h3>玩家${side === 0 ? "一" : "二"}手牌（公开）</h3><span class="muted small">已选 ${draft.selected.length} / 3</span></div>
      <div class="hand-grid">${cards}</div>
    </div>
    ${draft.selected.length
      ? `<div class="unit-configs">${configs}</div>`
      : `<div class="idle-card">先在上方选择 3 名角色；随后为每名角色配置当前武器、后备武器与站位。</div>`}
    <div class="setup-validation">${ready
      ? "配置完整：6 把武器互不重复、格位互不冲突，可以暗置锁定。"
      : esc(problems.join("；"))}</div>
    <div class="setup-actions">
      <button type="button" id="submitSetupBtn" class="btn primary" ${ready ? "" : "disabled"}>暗置锁定 · 玩家${side === 0 ? "一" : "二"}</button>
      <span class="muted small">暗置即锁定；提交后不得再更改阵容、装备与站位。</span>
    </div>
  </div>`;
}

function toggleSetupChar(charId) {
  const side = state.setupSide;
  const draft = state.setupDrafts[side];
  const existing = draft.selected.findIndex((unit) => unit.charId === charId);
  if (existing >= 0) {
    draft.selected.splice(existing, 1);
    renderSetup();
    return;
  }
  if (draft.selected.length >= 3) return;
  draft.selected.push({
    charId,
    currentWeaponDefId: "",
    reserveWeaponDefId: "",
    cell: nextFreeCell(side, draft),
  });
  renderSetup();
}

function onSetupClick(ev) {
  const target = ev.target instanceof Element ? ev.target : null;
  if (!target) return;
  const removeBtn = target.closest("[data-setup-remove]");
  if (removeBtn) {
    const side = state.setupSide;
    const draft = state.setupDrafts[side];
    draft.selected = draft.selected.filter((unit) => unit.charId !== removeBtn.dataset.setupRemove);
    renderSetup();
    return;
  }
  if (target.closest("#submitSetupBtn")) {
    void submitSetup();
    return;
  }
  const charBtn = target.closest("[data-setup-char]");
  if (charBtn) toggleSetupChar(charBtn.dataset.setupChar);
}

function onSetupChange(ev) {
  const el = ev.target;
  if (!(el instanceof HTMLSelectElement) || !el.dataset.setupField) return;
  const draft = state.setupDrafts[state.setupSide];
  const unit = draft.selected.find((item) => item.charId === el.dataset.char);
  if (!unit) return;
  if (el.dataset.setupField === "cell") unit.cell = Number(el.value);
  else unit[el.dataset.setupField] = el.value;
  renderSetup();
}

async function submitSetup() {
  const side = state.setupSide;
  const draft = state.setupDrafts[side];
  const submission = {
    units: draft.selected.map((unit) => ({
      characterId: unit.charId,
      currentWeaponDefId: unit.currentWeaponDefId,
      reserveWeaponDefId: unit.reserveWeaponDefId,
      cell: Number(unit.cell),
    })),
  };
  try {
    const result = await api("/api/setup", {
      method: "POST",
      body: JSON.stringify({ side: SIDE_VALUES[side], submission }),
    });
    if (!result.success) {
      toast(`准备配置被拒绝：${errorText(result.error)}`, true);
      return;
    }
    if (side === 0) {
      state.setupSide = 1;
      state.viewer = 1;
      state.snapshot = await api("/api/snapshot?viewer=1");
      trackUnitNames(state.snapshot);
      await loadEvents();
      renderAll();
      openHandover(
        "请将设备交给玩家二",
        "玩家一已完成暗置锁定。请玩家二从自己的 6 张手牌中选出 3 名上场角色，配置武器与站位后暗置锁定。",
        () => { renderAll(); }
      );
    } else {
      state.viewer = 0;
      state.snapshot = await api("/api/snapshot?viewer=0");
      trackUnitNames(state.snapshot);
      await loadEvents();
      preparePendingState();
      renderAll();
      toast("双方准备已锁定并翻开：当前武器公开，后备武器继续暗置。");
    }
  } catch (e) {
    toast(`提交准备失败：${e.message}`, true);
  }
}

/* ---------- Reveal ---------- */

function renderReveal() {
  const snapshot = state.snapshot;
  if (!snapshot || !state.catalog) return;
  const sideBlock = (sideValue) => {
    const index = sideIndex(sideValue);
    const units = snapshot.units
      .filter((unit) => unit.owner === sideValue)
      .sort((a, b) => a.cell - b.cell);
    const body = units.map((unit) => {
      const character = charDef(unit.characterId);
      const weapon = unit.currentWeapon ? state.catalog.weapons.get(unit.currentWeapon.defId) : null;
      const weaponText = unit.currentWeapon
        ? `${weaponName(unit.currentWeapon.defId)}${weapon ? `（${targetModeLabel(weapon.targetMode)} 射程${weapon.range}，${weapon.hitCount}×${weapon.damagePerHit}）` : ""}`
        : "徒手";
      return `<div class="reveal-unit">
        <b>${esc(character?.name || unit.characterId)}</b> · 格位 ${unit.cell + 1} · HP ${unit.hp}/${unit.maxHp}<br>
        <span class="muted">当前武器：${esc(weaponText)} · 后备武器：暗置（未公开）</span>
      </div>`;
    }).join("");
    return `<div class="reveal-side side-${index}"><h3>${sideName(index)} · 上场阵容</h3>${body}</div>`;
  };
  $("revealContent").innerHTML = `<div class="reveal-grid">${sideBlock("Player0")}${sideBlock("Player1")}</div>
    <div class="callout"><b>信息边界：</b>翻开只公开阵容、站位与当前武器；双方后备武器仍暗置，仅所有者可在战斗视角中看到，一旦换武器或技能转主即刻永久公开。</div>`;
}

async function beginBattle() {
  try {
    const result = await api("/api/battle/start", { method: "POST" });
    if (!result.success) {
      toast(`无法开始战斗：${errorText(result.error)}`, true);
      return;
    }
    state.viewer = 0;
    state.snapshot = await api("/api/snapshot?viewer=0");
    trackUnitNames(state.snapshot);
    await loadEvents();
    state.battle.autoTick = true;
    preparePendingState();
    renderAll();
    scheduleAutoTick();
    toast("战斗开始：行动条已锁定，自动推进已开启。");
  } catch (e) {
    toast(`开始战斗失败：${e.message}`, true);
  }
}

/* ---------- Battle ---------- */

function renderBattle() {
  const snapshot = state.snapshot;
  if (!snapshot) return;
  renderBoard(snapshot);
  renderActionShell(snapshot);
  renderSideSummary(snapshot);
}

function renderBoard(snapshot) {
  const container = $("board");
  const cellsPerSide = state.catalog.pack.ruleset.cellsPerSide;
  const totalCells = cellsPerSide * 2;
  const parts = [];
  for (let cell = 0; cell < totalCells; cell++) {
    const unit = snapshot.units.find((item) => item.cell === cell);
    const sideClass = cell < cellsPerSide ? "side0" : "side1";
    if (!unit) {
      parts.push(`<div class="cell ${sideClass} empty"><span class="cellnum">格位 ${cell + 1}</span><span>空位</span></div>`);
      continue;
    }
    const character = charDef(unit.characterId);
    const hpPercent = unit.maxHp > 0 ? Math.max(0, Math.min(100, Math.round(unit.hp / unit.maxHp * 100))) : 0;
    const tickPercent = unit.tickCap > 0 ? Math.max(0, Math.min(100, Math.round(unit.progress / unit.tickCap * 100))) : 0;
    const pending = snapshot.pendingUnitId === unit.id;
    const full = unit.tickCap > 0 && unit.progress >= unit.tickCap;
    const badges = [`<span class="badge">${sideName(unit.owner)}</span>`];
    if (unit.dead) badges.push(`<span class="badge danger">阵亡</span>`);
    else if (pending) badges.push(`<span class="badge gold">待行动</span>`);
    else if (unit.acted) badges.push(`<span class="badge">已行动</span>`);
    else if (full) badges.push(`<span class="badge gold">满格</span>`);
    const currentText = unit.currentWeapon ? esc(weaponName(unit.currentWeapon.defId)) : "徒手";
    let reserveText;
    let reserveClass = "weapon-line";
    if (unit.reserveWeapon) {
      reserveText = `${esc(weaponName(unit.reserveWeapon.defId))}${unit.reserveWeapon.revealed ? "（已公开）" : "（未公开）"}`;
    } else if (unit.hasHiddenReserve) {
      reserveText = "暗置（未公开）";
      reserveClass = "weapon-hidden";
    } else {
      reserveText = "—";
      reserveClass = "weapon-hidden";
    }
    parts.push(`<div class="cell ${sideClass} ${pending ? "pending" : ""}">
      <span class="cellnum">格位 ${cell + 1}</span>
      <div class="unit-card ${unit.dead ? "dead" : ""}">
        <div class="unit-top"><span class="unit-name">${esc(character?.name || unit.characterId)}</span><span class="unit-owner">${sideName(unit.owner)}</span></div>
        <div class="unit-persona">${esc(character?.persona || "")}</div>
        <div class="unit-badges">${badges.join("")}</div>
        <div class="bar-label"><span>HP ${unit.hp}/${unit.maxHp}</span><span>${unit.dead ? "阵亡" : ""}</span></div>
        <div class="bar hp"><i class="${hpPercent <= 35 ? "low" : ""}" style="width:${hpPercent}%"></i></div>
        <div class="bar-label"><span>行动条 ${unit.progress}/${unit.tickCap}</span><span>${unit.acted ? "已行动" : full ? "满格" : ""}</span></div>
        <div class="bar tick"><i class="${unit.acted ? "acted" : full ? "done" : ""}" style="width:${tickPercent}%"></i></div>
        <div class="weapon-line"><span class="label">当前</span> ${currentText}</div>
        <div class="${reserveClass}"><span class="label">后备</span> ${reserveText}</div>
      </div>
    </div>`);
  }
  container.innerHTML = parts.join("");
}

function renderActionShell(snapshot) {
  const banner = $("pendingBanner");
  const panel = $("actionPanel");
  if (!snapshot) return;
  if (snapshot.phase === "GameOver") {
    banner.hidden = true;
    panel.innerHTML = `<div class="idle-card">对局已结束。查看下方结果，或在「对局与回放」中开始新对局 / 导入回放。</div>`;
    return;
  }
  if (snapshot.phase !== "Battle") {
    banner.hidden = true;
    panel.innerHTML = "";
    return;
  }
  if (!snapshot.pendingUnitId) {
    banner.hidden = true;
    const b = state.battle;
    panel.innerHTML = `<div class="idle-card">行动条推进中：${b.autoTick
      ? `页面每 ${b.tickSpeed} ms 调用一次 <code>/api/tick</code>（宿主表现层定时，可暂停/调速）`
      : "自动推进已暂停，点击「继续推进」或「推进 1 tick」"}。产生满格单位后世界暂停并等待该方指派行动。</div>`;
    return;
  }
  const unit = snapshot.units.find((item) => item.id === snapshot.pendingUnitId);
  if (!unit) {
    banner.hidden = true;
    panel.innerHTML = `<div class="error-card">待行动单位不在当前快照中。</div>`;
    return;
  }
  const character = charDef(unit.characterId);
  const weaponText = unit.currentWeapon ? weaponName(unit.currentWeapon.defId) : "徒手";
  banner.hidden = false;
  banner.innerHTML = `<b>待指派行动</b>：${esc(character?.name || unit.characterId)}（${sideName(unit.owner)}）· 格位 ${unit.cell + 1} · 当前武器 ${esc(weaponText)} · 进度 ${unit.progress}/${unit.tickCap}`;
  renderActionPanel();
}

function renderActionPanel() {
  const snapshot = state.snapshot;
  const b = state.battle;
  const panel = $("actionPanel");
  if (!snapshot || snapshot.phase !== "Battle" || !snapshot.pendingUnitId) return;
  const active = snapshot.units.find((item) => item.id === snapshot.pendingUnitId);
  if (!active) return;
  const character = charDef(active.characterId);
  const draft = b.draft;
  if (!draft) {
    panel.innerHTML = `<div class="loading-card">正在准备行动面板…</div>`;
    return;
  }

  const orderButtons = [
    ["PrepFirst", "先整备后交战"],
    ["CombatFirst", "先交战后整备"],
  ].map(([value, label]) => `<button type="button" class="btn subtle ${draft.order === value ? "sel" : ""}" data-action-order="${value}">${label}</button>`).join("");

  let prepHtml = `<div class="option-row">`;
  if (b.prepOptions === null) {
    prepHtml += `<span class="loading-card">正在向服务端探测整备锁合法选项…</span>`;
  } else {
    prepHtml += b.prepOptions.map((option) => {
      let label = "无整备";
      let targetAttr = "";
      if (option.kind === "Switch") label = "换武器";
      else if (option.kind === "Swap") {
        label = `换位 → ${unitLabel(option.targetUnitId)}`;
        targetAttr = ` data-prep-target="${esc(option.targetUnitId)}"`;
      }
      const activeOption = draft.prep.kind === option.kind &&
        (option.kind !== "Swap" || draft.prep.targetUnitId === option.targetUnitId);
      return `<button type="button" class="btn subtle ${activeOption ? "sel" : ""}" data-prep-kind="${option.kind}"${targetAttr}>${esc(label)}</button>`;
    }).join("");
  }
  prepHtml += `</div>`;

  const base = b.basePreview;
  const attackMode = base
    ? (base.effectiveWeaponDefId && state.catalog.weapons.get(base.effectiveWeaponDefId)?.targetMode) || "Single"
    : null;
  const skillDef = base?.skillId ? state.catalog.skillsById.get(base.skillId) : null;

  let combatHtml = `<div class="option-row">`;
  combatHtml += `<button type="button" class="btn subtle ${draft.combat.kind === "None" ? "sel" : ""}" data-combat-kind="None">无交战操作</button>`;
  if (base) {
    if (attackMode === "Single") {
      const candidates = base.attackCandidates || [];
      if (!candidates.length) {
        combatHtml += `<span class="option-label">攻击：射程内无合法敌人</span>`;
      } else {
        for (const targetId of candidates) {
          const activeOption = draft.combat.kind === "Attack" && draft.combat.targetUnitId === targetId;
          combatHtml += `<button type="button" class="btn subtle ${activeOption ? "sel" : ""}" data-combat-kind="Attack" data-combat-target="${esc(targetId)}">攻击 → ${esc(unitLabel(targetId))}</button>`;
        }
      }
    } else {
      const activeOption = draft.combat.kind === "Attack" && !draft.combat.targetUnitId;
      const label = `${targetModeLabel(attackMode)}攻击（候选 ${(base.attackCandidates || []).length}）`;
      combatHtml += `<button type="button" class="btn subtle ${activeOption ? "sel" : ""}" data-combat-kind="Attack">${esc(label)}</button>`;
    }
    if (base.skillId && skillDef && (base.skillCandidates || []).length > 0) {
      if (skillDef.targetMode === "Single") {
        for (const targetId of base.skillCandidates) {
          const activeOption = draft.combat.kind === "Skill" && draft.combat.targetUnitId === targetId;
          combatHtml += `<button type="button" class="btn subtle ${activeOption ? "sel" : ""}" data-combat-kind="Skill" data-combat-target="${esc(targetId)}">技能·${esc(skillDef.name)} → ${esc(unitLabel(targetId))}</button>`;
        }
      } else {
        const activeOption = draft.combat.kind === "Skill" && !draft.combat.targetUnitId;
        combatHtml += `<button type="button" class="btn subtle ${activeOption ? "sel" : ""}" data-combat-kind="Skill">技能·${esc(skillDef.name)}（${esc(targetModeLabel(skillDef.targetMode))}）</button>`;
      }
    } else {
      combatHtml += `<span class="option-label">技能：${base.skillId ? "无合法目标" : "当前武器/类别无可用技能"}</span>`;
    }
  } else {
    combatHtml += `<span class="option-label">等待服务端基础预览以获取合法目标…</span>`;
  }
  combatHtml += `</div>`;

  const canSubmit = !b.previewLoading && b.preview?.success && !b.submitting;
  const weaponText = active.currentWeapon ? weaponName(active.currentWeapon.defId) : "徒手";
  panel.innerHTML = `<div class="action-card">
    <div class="action-unit-row">
      <div><span class="who">${esc(character?.name || active.characterId)}</span>
        <span class="meta">${sideName(active.owner)} · 格位 ${active.cell + 1} · HP ${active.hp}/${active.maxHp} · 当前 ${esc(weaponText)} · 行动条 ${active.progress}/${active.tickCap}</span>
      </div>
      <span class="pill accent">两把行动锁</span>
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>① 执行顺序</span><span class="sub">两把锁都占用时决定先后；只占一把时无影响</span></div>
      <div class="option-row">${orderButtons}</div>
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>② 整备锁（至多一项）</span><span class="sub">换位 / 换武器互斥</span></div>
      ${prepHtml}
    </div>
    <div class="lock-group">
      <div class="lock-title"><span>③ 交战锁（至多一项）</span><span class="sub">攻击 / 技能互斥</span></div>
      ${combatHtml}
    </div>
    ${b.baseError ? `<div class="callout danger">基础预览被拒绝：${esc(errorText(b.baseError))}</div>` : ""}
    ${renderPreviewBox()}
    <div class="draft-actions">
      <button type="button" class="btn subtle" id="undoDraftBtn" ${b.history.length ? "" : "disabled"}>撤销草稿改动</button>
      <button type="button" class="btn subtle" id="resetDraftBtn">清空草稿</button>
      <button type="button" class="btn primary" id="submitPlanBtn" ${canSubmit ? "" : "disabled"}>${b.submitting ? "提交中…" : "提交行动 · 结算"}</button>
      <span class="muted small">当前草稿：${esc(describePlan(draft))}</span>
    </div>
  </div>`;
}

function renderPreviewBox() {
  const b = state.battle;
  if (b.previewLoading && !b.preview) {
    return `<div class="preview-box"><div class="preview-title">服务端预览</div><div class="muted">正在请求服务端预览…</div></div>`;
  }
  if (!b.preview) {
    return `<div class="preview-box"><div class="preview-title">服务端预览</div><div class="muted">等待服务端预览…</div></div>`;
  }
  if (!b.preview.success) {
    return `<div class="preview-box error"><div class="preview-title">预览拒绝</div><div>${esc(errorText(b.preview.error))}</div></div>`;
  }
  const preview = b.preview.preview;
  const lines = [];
  lines.push(`<div class="preview-line"><b>计划：</b>${esc(describePlan(b.draft))}</div>`);
  const weaponText = preview.isBarehand ? "徒手" : weaponName(preview.effectiveWeaponDefId);
  lines.push(`<div class="preview-line"><b>交战视角：</b>格位 ${preview.viewCell + 1} · 射程 ${preview.attackRange} · ${esc(weaponText)}${preview.skillId ? ` · 技能 ${esc(skillName(preview.skillId))}` : ""}</div>`);
  if ((preview.attackCandidates || []).length) {
    lines.push(`<div class="preview-line"><b>攻击候选：</b>${preview.attackCandidates.map((id) => esc(unitLabel(id))).join("、")}</div>`);
  }
  if ((preview.skillCandidates || []).length) {
    lines.push(`<div class="preview-line"><b>技能候选：</b>${preview.skillCandidates.map((id) => esc(unitLabel(id))).join("、")}</div>`);
  }
  if (preview.containsRandom) {
    lines.push(`<div class="callout warn">随机部分：结算时由服务端随机源决定；预览不消耗随机数、不预支随机结果。</div>`);
  }
  const events = preview.deterministicEvents || [];
  lines.push(`<div class="preview-subtitle">确定性部分预计事件（只读预测，不是已发生事实）</div>`);
  lines.push(events.length
    ? `<ul class="preview-events">${events.map((evt) => `<li>${esc(formatEvent(evt))}</li>`).join("")}</ul>`
    : `<div class="muted small">无确定性事件（空计划或仅含随机步骤）。</div>`);
  if (b.previewLoading) lines.push(`<div class="muted small">正在刷新预览…</div>`);
  return `<div class="preview-box"><div class="preview-title">服务端预览（只读）</div>${lines.join("")}</div>`;
}

function pushDraftHistory() {
  const b = state.battle;
  if (!b.draft) return;
  b.history.push(JSON.parse(JSON.stringify(b.draft)));
  if (b.history.length > 25) b.history.shift();
}

function clearBattleDraftState() {
  const b = state.battle;
  b.pendingId = null;
  b.pendingOwner = null;
  b.pendingToken++;
  b.draft = null;
  b.prepOptions = null;
  b.basePreview = null;
  b.baseError = null;
  b.preview = null;
  b.previewLoading = false;
  b.previewToken++;
  b.history = [];
  b.submitting = false;
}

function preparePendingState() {
  const snapshot = state.snapshot;
  const b = state.battle;
  if (!snapshot || snapshot.phase !== "Battle" || !snapshot.pendingUnitId) {
    if (b.pendingId !== null || b.draft !== null) clearBattleDraftState();
    else {
      b.pendingToken++;
      b.previewToken++;
    }
    return;
  }
  if (b.pendingId === snapshot.pendingUnitId) return;
  b.pendingId = snapshot.pendingUnitId;
  const unit = snapshot.units.find((item) => item.id === snapshot.pendingUnitId);
  b.pendingOwner = unit ? sideIndex(unit.owner) : state.viewer;
  b.pendingToken++;
  const token = b.pendingToken;
  b.draft = { order: "PrepFirst", prep: { kind: "None", targetUnitId: null }, combat: { kind: "None", targetUnitId: null } };
  b.prepOptions = null;
  b.basePreview = null;
  b.baseError = null;
  b.preview = null;
  b.previewLoading = true;
  b.previewToken++;
  b.history = [];
  b.submitting = false;
  if (unit) void loadPendingOptions(snapshot, unit, token);
}

async function loadPendingOptions(snapshot, unit, pendingToken) {
  const b = state.battle;
  const prepOptions = [{ kind: "None", targetUnitId: null }];
  const probes = [{ kind: "Switch", targetUnitId: null }];
  for (const other of snapshot.units) {
    if (!other.dead && other.owner === unit.owner && other.id !== unit.id) {
      probes.push({ kind: "Swap", targetUnitId: other.id });
    }
  }
  try {
    for (const probe of probes) {
      if (pendingToken !== b.pendingToken) return;
      const result = await api("/api/plan/preview", {
        method: "POST",
        body: JSON.stringify({
          side: unit.owner,
          plan: { order: "PrepFirst", prep: probe, combat: { kind: "None", targetUnitId: null } },
        }),
      });
      if (pendingToken !== b.pendingToken) return;
      if (result.success) prepOptions.push(probe);
    }
  } catch (e) {
    if (pendingToken === b.pendingToken) toast(`探测合法整备选项失败：${e.message}`, true);
  }
  if (pendingToken !== b.pendingToken) return;
  b.prepOptions = prepOptions;
  await refreshDraftPreview();
  if (pendingToken === b.pendingToken) {
    renderActionPanel();
    renderSideSummary();
  }
}

async function refreshDraftPreview() {
  const b = state.battle;
  const snapshot = state.snapshot;
  if (!b.draft || !snapshot || snapshot.phase !== "Battle" || !snapshot.pendingUnitId || b.pendingId !== snapshot.pendingUnitId) return;
  const pendingId = snapshot.pendingUnitId;
  const ownerSide = SIDE_VALUES[b.pendingOwner ?? state.viewer];
  const token = ++b.previewToken;
  b.previewLoading = true;
  renderActionPanel();
  const basePlan = { order: b.draft.order, prep: b.draft.prep, combat: { kind: "None", targetUnitId: null } };
  try {
    const [baseResult, fullResult] = await Promise.all([
      api("/api/plan/preview", { method: "POST", body: JSON.stringify({ side: ownerSide, plan: basePlan }) }),
      api("/api/plan/preview", { method: "POST", body: JSON.stringify({ side: ownerSide, plan: b.draft }) }),
    ]);
    if (token !== b.previewToken || b.pendingId !== pendingId) return;
    b.basePreview = baseResult.success ? baseResult.preview : null;
    b.baseError = baseResult.success ? null : baseResult.error;
    b.preview = fullResult;
  } catch (e) {
    if (token !== b.previewToken || b.pendingId !== pendingId) return;
    b.basePreview = null;
    b.baseError = { code: "NetworkError", detail: e.message };
    b.preview = { success: false, error: { code: "NetworkError", detail: e.message }, preview: null };
  } finally {
    if (token === b.previewToken && b.pendingId === pendingId) {
      b.previewLoading = false;
      renderActionPanel();
      renderSideSummary();
    }
  }
}

function onActionPanelClick(ev) {
  const button = ev.target instanceof Element ? ev.target.closest("button") : null;
  if (!button || button.disabled) return;
  const b = state.battle;
  if (button.id === "submitPlanBtn") {
    void submitDraftPlan();
    return;
  }
  if (button.id === "undoDraftBtn") {
    if (!b.history.length) return;
    b.draft = b.history.pop();
    void refreshDraftPreview();
    return;
  }
  if (button.id === "resetDraftBtn") {
    pushDraftHistory();
    b.draft = { order: "PrepFirst", prep: { kind: "None", targetUnitId: null }, combat: { kind: "None", targetUnitId: null } };
    void refreshDraftPreview();
    return;
  }
  if (!b.draft) return;
  if (button.dataset.actionOrder) {
    const value = button.dataset.actionOrder;
    if (b.draft.order === value) return;
    pushDraftHistory();
    b.draft.order = value;
    void refreshDraftPreview();
    return;
  }
  if (button.dataset.prepKind) {
    const kind = button.dataset.prepKind;
    const targetUnitId = kind === "Swap" ? (button.dataset.prepTarget || null) : null;
    if (b.draft.prep.kind === kind && (b.draft.prep.targetUnitId || null) === targetUnitId) return;
    pushDraftHistory();
    b.draft.prep = { kind, targetUnitId };
    void refreshDraftPreview();
    return;
  }
  if (button.dataset.combatKind) {
    const kind = button.dataset.combatKind;
    const targetUnitId = kind === "Attack" || kind === "Skill" ? (button.dataset.combatTarget || null) : null;
    if (b.draft.combat.kind === kind && (b.draft.combat.targetUnitId || null) === targetUnitId) return;
    pushDraftHistory();
    b.draft.combat = { kind, targetUnitId };
    void refreshDraftPreview();
  }
}

async function submitDraftPlan() {
  const b = state.battle;
  const snapshot = state.snapshot;
  if (b.submitting || !b.draft || !snapshot || snapshot.phase !== "Battle" || !snapshot.pendingUnitId || !b.preview?.success) return;
  const unit = snapshot.units.find((item) => item.id === snapshot.pendingUnitId);
  if (!unit) return;
  b.submitting = true;
  renderActionPanel();
  try {
    const result = await api("/api/plan", {
      method: "POST",
      body: JSON.stringify({ side: unit.owner, plan: b.draft }),
    });
    if (!result.success) {
      toast(`行动被拒绝：${errorText(result.error)}`, true);
      return;
    }
    b.pendingId = null;
    b.draft = null;
    b.preview = null;
    b.basePreview = null;
    b.baseError = null;
    b.prepOptions = null;
    b.history = [];
    b.pendingToken++;
    await syncAfterCommand({ handover: true });
  } catch (e) {
    toast(`提交行动失败：${e.message}`, true);
  } finally {
    b.submitting = false;
    renderActionPanel();
    scheduleAutoTick();
  }
}

/* ---------- Tick / refresh ---------- */

async function syncAfterCommand({ handover = true } = {}) {
  let snapshot = await api(`/api/snapshot?viewer=${state.viewer}`);
  state.snapshot = snapshot;
  trackUnitNames(snapshot);
  if (handover && snapshot.phase === "Battle" && snapshot.pendingUnitId) {
    const pendingUnit = snapshot.units.find((item) => item.id === snapshot.pendingUnitId);
    if (pendingUnit) {
      const ownerIndex = sideIndex(pendingUnit.owner);
      if (ownerIndex !== state.viewer) {
        state.viewer = ownerIndex;
        snapshot = await api(`/api/snapshot?viewer=${ownerIndex}`);
        state.snapshot = snapshot;
        trackUnitNames(snapshot);
        await loadEvents();
        preparePendingState();
        renderAll();
        openHandover(
          `请将设备交给${sideName(ownerIndex)}`,
          `轮到${sideName(ownerIndex)}行动：${unitLabel(snapshot.pendingUnitId)} 已满格待指派。`,
          () => { renderAll(); }
        );
        return;
      }
    }
  }
  await loadEvents();
  preparePendingState();
  renderAll();
}

async function tickOnce() {
  const b = state.battle;
  const snapshot = state.snapshot;
  if (b.ticking) return;
  if (!snapshot || snapshot.phase !== "Battle") return;
  if (snapshot.pendingUnitId || state.handover.open) return;
  b.ticking = true;
  clearTimeout(b.timer);
  b.timer = null;
  updateBattleControls();
  try {
    const result = await api("/api/tick", { method: "POST" });
    if (!result.success) {
      toast(`推进被拒绝：${errorText(result.error)}`, true);
      b.autoTick = false;
    } else {
      await syncAfterCommand({ handover: true });
    }
  } catch (e) {
    toast(`推进失败：${e.message}`, true);
    b.autoTick = false;
  } finally {
    b.ticking = false;
    updateBattleControls();
    scheduleAutoTick();
  }
}

function scheduleAutoTick() {
  const b = state.battle;
  clearTimeout(b.timer);
  b.timer = null;
  updateBattleControls();
  const snapshot = state.snapshot;
  if (!snapshot || snapshot.phase !== "Battle") return;
  if (state.handover.open || !b.autoTick || b.ticking || b.submitting) return;
  if (snapshot.pendingUnitId) return;
  b.timer = setTimeout(() => { void tickOnce(); }, b.tickSpeed);
}

function updateBattleControls() {
  const b = state.battle;
  const snapshot = state.snapshot;
  const inBattle = Boolean(snapshot && snapshot.phase === "Battle");
  const autoBtn = $("autoTickBtn");
  if (!autoBtn) return;
  autoBtn.textContent = b.autoTick ? "暂停推进" : "继续推进";
  autoBtn.disabled = !inBattle;
  $("tickSpeed").disabled = !inBattle;
  $("tickOnceBtn").disabled = !inBattle || Boolean(snapshot?.pendingUnitId) || state.handover.open || b.ticking;
}

/* ---------- Events / summary / result ---------- */

async function loadEvents(reset = false) {
  if (reset) {
    state.events = [];
    state.lastSequence = 0;
  }
  const events = await api(`/api/events?viewer=${state.viewer}&after=${state.lastSequence}`);
  const list = Array.isArray(events) ? events : [];
  let changed = reset;
  for (const evt of list) {
    if (evt.sequence != null && evt.sequence <= state.lastSequence) continue;
    state.events.push(evt);
    if (evt.sequence != null) state.lastSequence = Math.max(state.lastSequence, evt.sequence);
    changed = true;
  }
  if (state.events.length > 600) state.events = state.events.slice(-600);
  if (changed) renderEvents();
}

function updateEventCount() {
  const pill = $("eventCountPill");
  if (pill) pill.textContent = `${state.events.length} 条`;
}

function renderEvents() {
  const log = $("eventLog");
  if (!log) return;
  updateEventCount();
  if (!state.events.length) {
    log.innerHTML = `<div class="empty-state">暂无事件。准备锁定、翻开、tick 与战斗行动会按时间顺序记录在这里（结构化事件，不是文本解析）。</div>`;
    return;
  }
  const recent = state.events.slice(-200);
  log.innerHTML = recent.map((evt) => `<div class="event-item">
    <span class="event-seq">#${evt.sequence ?? "预览"}</span>
    <span class="event-kind">${esc(EVENT_KIND_LABELS[evt.kind] || evt.kind)}</span>
    <span class="event-text">${esc(formatEvent(evt))}</span>
  </div>`).join("");
  log.scrollTop = log.scrollHeight;
}

function renderSideSummary(snapshot = state.snapshot) {
  const el = $("sideSummary");
  if (!el) return;
  if (!snapshot || !state.catalog || (snapshot.phase !== "Battle" && snapshot.phase !== "GameOver")) {
    el.innerHTML = "";
    return;
  }
  const info = `<div class="summary-card">
    <h3>对局信息</h3>
    <div class="kv"><span>随机种子</span><b>${esc(state.currentSeed ?? "—")}</b></div>
    <div class="kv"><span>内容哈希</span><code title="${esc(snapshot.contentHash)}">${esc(snapshot.contentHash.slice(0, 12))}…</code></div>
    <div class="kv"><span>修订号</span><b>${snapshot.revision}</b></div>
    <div class="kv"><span>当前视角</span><b>${sideName(state.viewer)}（热座）</b></div>
  </div>`;
  const sides = [0, 1].map((index) => {
    const sideValue = SIDE_VALUES[index];
    const player = snapshot.players.find((item) => item.side === sideValue);
    const units = snapshot.units.filter((unit) => sideIndex(unit.owner) === index).sort((a, b) => a.cell - b.cell);
    const hand = player ? player.hand.map(charName).join("、") : "";
    const unitsHtml = units.length
      ? units.map((unit) => `<div class="side-unit ${unit.dead ? "dead" : ""}"><span>${esc(charName(unit.characterId))}</span><span class="muted">HP ${unit.hp}/${unit.maxHp} · ${unit.acted ? "已行动" : `进度 ${unit.progress}/${unit.tickCap}`}</span></div>`).join("")
      : `<div class="muted small">尚未翻开单位</div>`;
    return `<div class="side-card side-${index}">
      <h3>${sideName(index)}</h3>
      <div class="muted small">手牌：${esc(hand)}</div>
      <div class="side-units">${unitsHtml}</div>
    </div>`;
  }).join("");
  const rules = `<details class="rules-card">
    <summary>规则速览</summary>
    <ul>
      <li>每回合每名存活单位恰好行动一次；行动条上限 = 角色基准 + 回合开始时当前武器修正，回合内换武器不影响本回合。</li>
      <li>一次行动由整备锁（换位/换武器二选一）与交战锁（攻击/技能二选一）组成，顺序自选；可以空过。</li>
      <li>先指派、看预览、再结算；失效步骤跳过，不生效也不付代价。</li>
      <li>技能结算后消耗当前武器，后备转主并立即公开；武器公开不可逆。</li>
      <li>伤害、治疗、阵亡、回合末移除与前移压缩均由服务端唯一结算；前端只展示快照、预览与事件。</li>
    </ul>
  </details>`;
  el.innerHTML = `${info}<div class="side-summary-grid">${sides}</div>${rules}`;
}

function renderResult() {
  const snapshot = state.snapshot;
  if (!snapshot) return;
  $("resultTitle").textContent = winnerLabel(snapshot.winner);
  $("resultText").textContent = `第 ${snapshot.round} 回合 · Tick ${snapshot.tickCount} · 修订号 ${snapshot.revision} · 随机种子 ${state.currentSeed ?? "—"} · 内容哈希 ${snapshot.contentHash.slice(0, 12)}…`;
}

/* ---------- Handover ---------- */

function openHandover(title, text, onConfirm) {
  const b = state.battle;
  clearTimeout(b.timer);
  b.timer = null;
  state.handover.open = true;
  state.handover.onConfirm = onConfirm;
  $("handoverTitle").textContent = title;
  $("handoverText").textContent = text;
  $("handoverOverlay").hidden = false;
  updateBattleControls();
  $("handoverBtn").focus();
}

function closeHandover() {
  state.handover.open = false;
  state.handover.onConfirm = null;
  $("handoverOverlay").hidden = true;
}

function onHandoverConfirm() {
  const callback = state.handover.onConfirm;
  closeHandover();
  if (typeof callback === "function") callback();
  if (state.snapshot?.phase === "Battle" && state.snapshot?.pendingUnitId) {
    renderActionPanel();
  }
  updateBattleControls();
  scheduleAutoTick();
}

/* ---------- Session / replay / init ---------- */

function resetClientState() {
  const b = state.battle;
  clearTimeout(b.timer);
  b.timer = null;
  b.ticking = false;
  b.submitting = false;
  b.autoTick = true;
  clearBattleDraftState();
  state.events = [];
  state.lastSequence = 0;
  state.unitNames = new Map();
  state.viewer = 0;
  state.snapshot = null;
  state.setupSide = 0;
  state.setupDrafts = { 0: createSetupDraft(), 1: createSetupDraft() };
  state.handover.open = false;
  state.handover.onConfirm = null;
  $("handoverOverlay").hidden = true;
  $("eventLog").innerHTML = "";
  $("setupContent").innerHTML = "";
  $("revealContent").innerHTML = "";
  $("board").innerHTML = "";
  $("actionPanel").innerHTML = "";
  $("pendingBanner").hidden = true;
  $("sideSummary").innerHTML = "";
  $("resultPanel").hidden = true;
  $("toast").hidden = true;
  $("tickSpeed").value = String(b.tickSpeed);
  updateEventCount();
}

async function loadInitialSnapshot() {
  let viewer = 0;
  let snapshot = await api("/api/snapshot?viewer=0");
  if (snapshot.phase === "Setup") {
    const p0 = snapshot.players.find((item) => sideIndex(item.side) === 0);
    const p1 = snapshot.players.find((item) => sideIndex(item.side) === 1);
    if (p0?.setupLocked && !p1?.setupLocked) {
      viewer = 1;
      state.setupSide = 1;
      snapshot = await api("/api/snapshot?viewer=1");
    } else {
      state.setupSide = 0;
    }
  } else if (snapshot.phase === "Battle" && snapshot.pendingUnitId) {
    const unit = snapshot.units.find((item) => item.id === snapshot.pendingUnitId);
    if (unit) {
      viewer = sideIndex(unit.owner);
      if (viewer !== 0) snapshot = await api("/api/snapshot?viewer=1");
    }
  }
  state.viewer = viewer;
  state.snapshot = snapshot;
  trackUnitNames(snapshot);
}

async function resetAndReloadAll() {
  resetClientState();
  await loadInitialSnapshot();
  await loadEvents(true);
  preparePendingState();
  updateSeedNote();
  renderAll();
  scheduleAutoTick();
}

function updateSeedNote() {
  const el = $("seedNote");
  if (el) el.textContent = `当前种子：${state.currentSeed ?? "—"}`;
}

async function startNewSession() {
  const raw = $("seedInput").value.trim();
  let seed = null;
  if (raw !== "") {
    const parsed = Number(raw);
    if (!Number.isSafeInteger(parsed) || parsed < 0) {
      toast("种子必须是非负安全整数（不超过 2^53 - 1）。", true);
      return;
    }
    seed = parsed;
  }
  try {
    const result = await api("/api/session/new", { method: "POST", body: JSON.stringify({ seed }) });
    state.currentSeed = result.seed;
    $("seedInput").value = "";
    await resetAndReloadAll();
    toast(`新对局已开始（随机种子 ${result.seed}）`);
  } catch (e) {
    toast(`新建对局失败：${e.message}`, true);
  }
}

async function exportReplay() {
  try {
    const replay = await api("/api/replay");
    $("replayText").value = JSON.stringify(replay, null, 2);
    toast("回放已导出到文本框。");
  } catch (e) {
    toast(`导出回放失败：${e.message}`, true);
  }
}

async function importReplay() {
  const text = $("replayText").value.trim();
  if (!text) {
    toast("请先粘贴回放 JSON。", true);
    return;
  }
  let replay;
  try {
    replay = JSON.parse(text);
  } catch {
    toast("回放 JSON 语法无效。", true);
    return;
  }
  try {
    const result = await api("/api/replay", { method: "POST", body: JSON.stringify(replay) });
    if (!result.success) {
      const message = (result.errors || []).map(errorText).join("；") || "未知错误";
      toast(`回放被拒绝：${message}`, true);
      return;
    }
    if (typeof replay.seed === "number") state.currentSeed = replay.seed;
    await resetAndReloadAll();
    toast("回放已导入并重建对局。");
  } catch (e) {
    toast(`回放导入失败：${e.message}`, true);
  }
}

function bindGlobalHandlers() {
  $("setupContent").addEventListener("click", onSetupClick);
  $("setupContent").addEventListener("change", onSetupChange);
  $("actionPanel").addEventListener("click", onActionPanelClick);
  $("beginBattleBtn").addEventListener("click", () => { void beginBattle(); });
  $("autoTickBtn").addEventListener("click", () => {
    const b = state.battle;
    b.autoTick = !b.autoTick;
    renderActionShell(state.snapshot);
    scheduleAutoTick();
  });
  $("tickSpeed").addEventListener("change", (ev) => {
    const b = state.battle;
    b.tickSpeed = Number(ev.target.value) || 520;
    renderActionShell(state.snapshot);
    scheduleAutoTick();
  });
  $("tickOnceBtn").addEventListener("click", () => { void tickOnce(); });
  $("newSessionBtn").addEventListener("click", () => { void startNewSession(); });
  $("resultNewBtn").addEventListener("click", () => { void startNewSession(); });
  $("exportReplayBtn").addEventListener("click", () => { void exportReplay(); });
  $("importReplayBtn").addEventListener("click", () => { void importReplay(); });
  $("handoverBtn").addEventListener("click", onHandoverConfirm);
}

async function init() {
  bindGlobalHandlers();
  try {
    const meta = await api("/api/meta");
    state.meta = meta;
    state.catalog = buildCatalog(meta.content);
    state.currentSeed = meta.seed;
    await resetAndReloadAll();
    toast("已连接到本地宿主：双人热座对局已就绪。");
  } catch (e) {
    const fatal = $("fatalBox");
    fatal.hidden = false;
    fatal.textContent = `初始化失败：${e.message}`;
    console.error(e);
    toast(`初始化失败：${e.message}`, true);
  }
}

void init();
